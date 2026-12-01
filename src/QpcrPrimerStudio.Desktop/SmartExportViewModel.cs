using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class MainViewModel
{
    private List<SmartExportReport> smartExportReports = [];

    [RelayCommand(CanExecute = nameof(CanWork))]
    private Task SmartExportAsync() => PreviewExportAsync(Application.Current.MainWindow, null);

    public Task ShowWizardExportAsync(Window owner, IReadOnlyList<TargetRun> runs) => PreviewExportAsync(owner, runs);
    internal ReferenceWorkspace? WizardReference => reference;

    private async Task PreviewExportAsync(Window owner, IReadOnlyList<TargetRun>? runs)
    {
        var plan = await PrepareExportAsync(runs);
        if (plan is null) return;
        var preview = new SmartExportDialog(plan) { Owner = owner };
        if (preview.ShowDialog() != true) return;
        SaveScreenedResults(owner, runs, plan);
    }

    public void SaveWizardResults(Window owner, IReadOnlyList<TargetRun> runs, SmartExportPlan plan) =>
        SaveScreenedResults(owner, runs, plan);

    private void SaveScreenedResults(Window owner, IReadOnlyList<TargetRun>? runs, SmartExportPlan plan)
    {
        TryAction(() =>
        {
            if (plan.Choices.Count == 0) throw new InvalidOperationException("本次没有可导出的推荐引物。");
            if (SmartExportEngine.DesignFingerprint(ExportSource(runs)) != plan.ContentFingerprint)
                throw new InvalidOperationException("设计数据已变化，请重新筛选后再导出。");
            var dialog = new SaveFileDialog { Filter = "Excel 工作簿|*.xlsx|CSV 表格|*.csv", FileName = "qPCR-智能引物.xlsx" };
            if (dialog.ShowDialog(owner) != true) return;
            var files = ResultExporter.ExportSmart(dialog.FileName, plan);
            Status = $"智能导出完成：{plan.Choices.Count} 个基因各一对，{plan.MissingGenes} 个基因未导出；" + string.Join("；", files);
        });
    }

    public Task<SmartExportPlan?> PrepareSmartExportAsync() => PrepareExportAsync(null);
    public Task<SmartExportPlan?> PrepareWizardExportAsync(IReadOnlyList<TargetRun> runs) => PrepareExportAsync(runs);

    private ProjectDocument ExportSource(IReadOnlyList<TargetRun>? runs)
    {
        if (runs is null) return Snapshot();
        if (runs.Count == 0) throw new InvalidOperationException("本次尚无设计任务。");
        var ids = runs.Select(r => r.Target.Id).ToHashSet(StringComparer.Ordinal);
        var targets = Targets.Where(t => ids.Contains(t.Id)).ToList();
        if (targets.Count != runs.Count || ids.Count != runs.Count)
            throw new InvalidOperationException("本次设计的靶标已变化，请重新设计。");
        foreach (var target in targets)
        {
            var latest = Runs.LastOrDefault(r => r.Target.Id == target.Id && r.Target.Sequence == target.Sequence);
            if (latest is null || !runs.Contains(latest)) throw new InvalidOperationException($"“{target.Id}”的设计已更新，请重新选择。");
        }
        var candidates = runs.SelectMany(r => r.Candidates).Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        return new ProjectDocument { Targets = targets, Runs = runs.ToList(), Parameters = ReadParameters(), RegionSettings = ReadRegionSettings(),
            Reference = reference, Databases = databases.Values.ToList(), AutoSpecificity = AutoSpecificity, HairpinSettings = HairpinSettings,
            UseSharedSearchParameters = UseSharedSearchParameters, Assays = assays.Where(a => candidates.Contains(a.CandidateId)).ToList(),
            Experiments = experiments.Where(e => candidates.Contains(e.CandidateId)).ToList() };
    }
    private async Task<SmartExportPlan?> PrepareExportAsync(IReadOnlyList<TargetRun>? runs)
    {
        SmartExportPlan? result = null;
        await Busy(async token =>
        {
            await FlushSelectionSavesAsync();
            var ids = runs?.Select(r => r.Target.Id).ToHashSet(StringComparer.Ordinal);
            RequireSavedTargetInputs(true, ids);
            var source = ExportSource(runs);
            var plan = await new SmartExportEngine(Path.Combine(Path.GetDirectoryName(paths.Primer3)!, "ntthal.exe"))
                .PrepareAsync(source, HairpinSettings, token, (done, total, id) =>
                {
                    Progress = done * 100d / total; Status = $"正在筛选引物：{done}/{total} · {id}";
                });
            token.ThrowIfCancellationRequested();
            RequireSavedTargetInputs(true, ids);
            if (SmartExportEngine.DesignFingerprint(ExportSource(runs)) != plan.Report.SourceFingerprint)
                throw new InvalidOperationException("设计数据已变化，请重新筛选。");
            foreach (var index in plan.Report.Targets.Where(t => t.RunIndex is not null).Select(t => t.RunIndex!.Value).Distinct())
            {
                var run = source.Runs[index];
                run.SmartExportScreening = plan.Project.Runs[index].SmartExportScreening;
                for (var c = 0; c < run.Candidates.Count; c++)
                    run.Candidates[c].Assessment = plan.Project.Runs[index].Candidates[c].Assessment;
            }
            smartExportReports.Add(runs is null ? plan.Report : plan.Report.WithRunIndices(i => Runs.IndexOf(source.Runs[i])));
            dirty = true; RefreshHairpinView();
            Status = $"筛选完成：{plan.Choices.Count} 个基因有推荐引物，{plan.MissingGenes} 个基因未推荐。";
            result = plan;
        });
        return result;
    }
}
