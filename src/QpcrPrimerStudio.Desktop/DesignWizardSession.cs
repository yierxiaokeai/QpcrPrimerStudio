using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public sealed partial class WizardInput(SequenceTarget target, bool isNew) : ObservableObject
{
    public SequenceTarget Target { get; } = target;
    private bool pending = isNew;
    public bool IsNew { get => pending; internal set { if (SetProperty(ref pending, value)) OnPropertyChanged(nameof(Origin)); } }
    public string Origin => IsNew ? "本次添加" : "工程内";
    [ObservableProperty] private bool included = isNew;
}

public sealed record WizardReviewRow(string Id, string Length, string Product, string Tm, string Settings)
{
    public string Region { get; init; } = "";
}

// Sequence selection belongs to this window. Only starting a design adds new targets to the project.
public sealed class DesignWizardSession(MainViewModel workspace) : ObservableObject
{
    public MainViewModel Workspace { get; } = workspace;
    public PcrPurposeInput PurposeInput { get; } = workspace.PurposeInput.Copy();
    public PcrDesignGoal? Goal { get => PurposeInput.ReadGoal(); set => PurposeInput.Load(value); }
    public ObservableCollection<WizardInput> Inputs { get; } = [];
    public int SelectedCount => Inputs.Count(i => i.Included);
    public string SelectionText => $"已选 {SelectedCount} / {Inputs.Count} 条";
    public IReadOnlyList<TargetRun> Results { get; private set; } = [];

    public static DesignWizardSession Open(MainViewModel workspace)
    {
        var session = new DesignWizardSession(workspace);
        foreach (var target in workspace.Targets) session.AddRow(new(target, false));
        return session;
    }

    private void AddRow(WizardInput row)
    {
        Inputs.Add(row);
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WizardInput.Included)) ChangedSelection(); };
    }
    private void ChangedSelection()
    {
        OnPropertyChanged(nameof(SelectionText)); OnPropertyChanged(nameof(SelectedCount));
    }
    public void AddFiles(IEnumerable<string> paths) => AddNew(paths.SelectMany(SequenceFiles.Read).ToList());
    public void AddPaste(string name, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("请先粘贴序列。");
        if (text.TrimStart().StartsWith('>')) { AddNew(SequenceFiles.ReadFastaText(text)); return; }
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("请为这条序列填写名称。");
        var target = new SequenceTarget { Id = name.Trim(), Sequence = SequenceFiles.Normalize(text) };
        target.Validate(); AddNew([target]);
    }
    private void AddNew(IReadOnlyList<SequenceTarget> incoming)
    {
        var ids = Inputs.Select(i => i.Target.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var target in incoming)
            if (!ids.Add(target.Id)) throw new InvalidDataException($"名称“{target.Id}”重复。已有序列可直接勾选；不同序列请使用不同名称。");
        foreach (var target in incoming) AddRow(new(target, true));
        ChangedSelection();
    }
    public List<WizardReviewRow> Review()
    {
        var selected = Inputs.Where(i => i.Included).ToList();
        var goal = Goal;
        var common = Workspace.CheckWizardInputs(selected, goal, PurposeInput.FollowPurposeDefaults);
        return selected.Select(i =>
        {
            var p = i.Target.ParameterOverride ?? common;
            var source = i.Target.ParameterOverride is not null ? "靶标独立参数" : PurposeInput.FollowPurposeDefaults ? "用途默认值" : "工程参数";
            if (goal is not null)
            {
                try { p = goal.Effective(p, i.Target.Sequence.Length); }
                catch (ArgumentException ex) { return new WizardReviewRow(i.Target.Id, $"{i.Target.Sequence.Length:N0} nt", "范围不适用", "—", source) { Region = ex.Message }; }
            }
            return new WizardReviewRow(i.Target.Id, $"{i.Target.Sequence.Length:N0} nt", $"{p.MinProduct}–{p.MaxProduct} bp",
                $"{p.MinTm:g}–{p.MaxTm:g} °C", source) { Region = goal?.PositionLabel(i.Target.Sequence.Length) ?? "" };
        }).ToList();
    }
    public Task StartAsync() => StartAsync(Workspace.HairpinSettings.AnnealingC);

    public async Task StartAsync(double plannedAnnealingC)
    {
        var screening = Workspace.HairpinSettings with { AnnealingC = plannedAnnealingC };
        screening.Validate();
        Results = [];
        var selected = Inputs.Where(i => i.Included).ToList();
        Results = await Workspace.RunWizardDesignAsync(selected, Goal, screening, PurposeInput.FollowPurposeDefaults);
        foreach (var row in selected.Where(i => i.IsNew && Workspace.Targets.Contains(i.Target))) row.IsNew = false;
    }
    public void ResetSelection()
    {
        Results = [];
        foreach (var row in Inputs) row.Included = false;
        ChangedSelection();
    }
}

public partial class MainViewModel
{
    internal DesignParameters CheckWizardInputs(List<WizardInput> selected, PcrDesignGoal? goal, bool followDefaults)
    {
        if (selected.Count == 0) throw new InvalidOperationException("请至少勾选一条序列。");
        foreach (var item in selected)
        {
            var current = Targets.FirstOrDefault(t => t.Id == item.Target.Id);
            if (item.IsNew ? current is not null : !ReferenceEquals(current, item.Target))
                throw new InvalidOperationException($"工程中的“{item.Target.Id}”已变化，请重新打开向导。");
        }
        RequireSavedTargetInputs(true, selected.Select(i => i.Target.Id).ToHashSet(StringComparer.Ordinal));
        _ = ReadRegionSettings(goal);
        _ = AutoCheckSettings();
        var parameters = ReadParameters();
        return followDefaults ? PurposeDefaults.For(goal?.Purpose).ApplyTo(parameters) : parameters;
    }
    internal string WizardSpecificity => databases.Count == 0 ? "本次会核对引物与输入序列的匹配情况。未绑定数据库，数据库特异性将标为未检查。" :
        AutoSpecificity ? $"本次会用已绑定的{string.Join("、", databases.Keys)}数据库检查特异性。" :
        "已绑定数据库，但自动特异性检查已关闭。缺少数据库核对记录的引物不会被推荐。";

    internal async Task<List<TargetRun>> RunWizardDesignAsync(List<WizardInput> selected, PcrDesignGoal? goal, HairpinScreenSettings screening, bool followDefaults)
    {
        if (!CanWork()) throw new InvalidOperationException("请等待当前任务结束。");
        var start = Runs.Count;
        await Busy(async token =>
        {
            var parameters = CheckWizardInputs(selected, goal, followDefaults);
            PurposeInput.FollowPurposeDefaults = followDefaults;
            PcrGoal = goal;
            HairpinSettings = screening;
            foreach (var item in selected.Where(i => i.IsNew)) { Targets.Add(item.Target); dirty = true; }
            await DesignTargetsAsync(selected.Select(i => i.Target).ToList(), parameters, token);
        });
        return Runs.Skip(start).ToList();
    }
}
