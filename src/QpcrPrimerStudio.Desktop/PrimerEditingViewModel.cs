using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class MainViewModel
{
    public System.Collections.ObjectModel.ObservableCollection<OligoInspection> OligoInspections { get; } = [];
    [ObservableProperty] private OligoInspection? selectedOligoInspection;
    partial void OnSelectedOligoInspectionChanged(OligoInspection? value)
    {
        if (value is not null) StructureText = value.Report;
    }
    [ObservableProperty] private string forwardRegionStart = "1";
    [ObservableProperty] private string forwardRegionLength = "0";
    [ObservableProperty] private string reverseRegionStart = "1";
    [ObservableProperty] private string reverseRegionLength = "0";
    private const string PrimerEditorHint = "F、R 均按 5′→3′ 输入。分析草稿可预览评分；加入候选表可保留这对引物。";
    [ObservableProperty] private string editSummary = PrimerEditorHint;
    private PrimerCandidate? editParent;
    private string? editTemplateHash;
    partial void OnManualForwardChanged(string value) => MarkPrimerEdit();
    partial void OnManualReverseChanged(string value) => MarkPrimerEdit();
    private void MarkPrimerEdit()
    {
        if (!loading && !loadingPrimerDraft && !synchronizingTargetAndRun) { dirty = true; primerDraftModified = true; }
        InvalidateEditorAnalysis();
        EditSummary = editParent is null ? PrimerEditorHint : $"正在修改 #{editParent.Rank}。加入候选表会新增一行，原候选保留。";
    }

    [RelayCommand(CanExecute = nameof(CanWork))]
    private void TransformPrimer(string action) => TryAction(() =>
    {
        var forward = action.StartsWith("F:", StringComparison.Ordinal);
        var sequence = SequenceFiles.NormalizePrimer(forward ? ManualForward : ManualReverse);
        var changed = action[2..] switch
        {
            "Reverse" => new string(sequence.Reverse().ToArray()),
            "Complement" => new string(SequenceFiles.ReverseComplement(sequence).Reverse().ToArray()),
            "ReverseComplement" => SequenceFiles.ReverseComplement(sequence),
            _ => throw new ArgumentException("未知序列方向操作。")
        };
        if (forward) ManualForward = changed; else ManualReverse = changed;
        EditSummary = "序列方向已变换。点“分析草稿”查看新序列的参数和评分。";
    });

    [RelayCommand(CanExecute = nameof(CanWork))]
    private void StartManualPair() => TryStartManualPair(() =>
        System.Windows.MessageBox.Show(System.Windows.Application.Current.Windows.OfType<System.Windows.Window>().FirstOrDefault(w => w.IsActive) ??
            System.Windows.Application.Current.MainWindow, "清空编辑框中尚未加入候选表的引物，开始录入新的一对？", "新建手工引物对",
            System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.Cancel) == System.Windows.MessageBoxResult.OK);

    public bool TryStartManualPair(Func<bool> confirmDiscard)
    {
        if (primerDraftModified && (ManualForward.Length != 0 || ManualReverse.Length != 0) && !confirmDiscard()) return false;
        editParent = null; editTemplateHash = SelectedTarget?.Sha256;
        ManualForward = ""; ManualReverse = ""; primerDraftModified = false; dirty = true;
        InvalidateEditorAnalysis(); EditSummary = PrimerEditorHint; InputExpanded = true; InputTabIndex = 1;
        return true;
    }

    [RelayCommand(CanExecute = nameof(CanWork))]
    private void LoadManual() => TryAction(() =>
    {
        var candidate = RequiredCandidate();
        var run = Runs.First(r => r.Candidates.Contains(candidate));
        var target = Targets.FirstOrDefault(t => t.Id == run.Target.Id && t.Sha256 == run.Target.Sha256);
        if (target is null)
            throw new InvalidOperationException("此任务的靶标序列已被修改。请恢复原序列后编辑候选。");
        SelectedTarget = target;
        RequireCommittedTemplateForEditing(target);
        RequirePrimerDraftPreserved(candidate.Forward.Sequence, candidate.Reverse.Sequence);
        TargetName = target.Id; TemplateText = target.Sequence;
        JunctionText = string.Join(",", target.Junctions); ExpectedText = string.Join(",", target.ExpectedSubjects);
        PurposeInput.FollowPurposeDefaults = false;
        LoadParameters(candidate.Provenance?.Parameters ?? run.UsedParameters ?? ReadParameters());
        LoadRegions(candidate.Provenance?.Regions ?? run.RegionSettings);
        ManualForward = candidate.Forward.Sequence; ManualReverse = candidate.Reverse.Sequence;
        editParent = candidate; editTemplateHash = target.Sha256;
        RefreshDraftMetrics();
        primerDraftModified = false;
        InputTabIndex = 1;
        InputExpanded = true;
        EditSummary = $"正在编辑 {candidate.TargetId} #{candidate.Rank} · 修订 {candidate.Revision}；原候选保留。";
    });

    [RelayCommand(CanExecute = nameof(CanWork))]
    private async Task EvaluateAsync() => await Busy(async token =>
    {
        // Empty input must not silently turn an evaluation into an unconstrained search.
        var draftForward = ManualForward; var draftReverse = ManualReverse;
        if (string.IsNullOrWhiteSpace(draftForward) || string.IsNullOrWhiteSpace(draftReverse))
            throw new ArgumentException("加入候选表需要 F 和 R 两条引物。只有一条时，可点“分析草稿”或“寻找配对”。");
        var forward = SequenceFiles.NormalizePrimer(ManualForward);
        var reverse = SequenceFiles.NormalizePrimer(ManualReverse);
        var specificity = AutoCheckSettings();
        var table = SelectedRun;
        ApplyTemplate();
        var target = SelectedTarget! with { ParameterOverride = null };
        if (!target.Sequence.Contains(forward, StringComparison.Ordinal) ||
            !target.Sequence.Contains(SequenceFiles.ReverseComplement(reverse), StringComparison.Ordinal))
            throw new ArgumentException("未加入候选表：至少一条引物与当前模板不完全匹配。请核对模板和 F、R 输入方向。");
        var parent = editParent; var parentTemplateHash = editTemplateHash;
        var parameters = ReadParameters();
        var run = await new Primer3Engine(paths.Primer3).DesignAsync(target, parameters, token,
            forward, reverse, ReadRegionSettings(), reference);
        if (run.Candidates.Count == 0)
        {
            EditSummary = Status = "未加入候选表：当前模板和搜索条件下未找到成对产物。请核对方向、产物长度和区域设置。";
            return;
        }
        if (run.Candidates.Any(c => c.Forward.Sequence != forward || c.Reverse.Sequence != reverse))
            throw new InvalidOperationException("未加入候选表：引擎返回的引物与输入不一致。");
        if (parent is not null && parent.TargetId == target.Id && parentTemplateHash == target.Sha256)
            foreach (var candidate in run.Candidates)
            {
                candidate.Origin = CandidateOrigin.Edited;
                candidate.ParentCandidateId = parent.Id;
                candidate.Revision = parent.Revision + 1;
            }
        await RecordEditedRunAsync(run, specificity, token, CanAppendTo(table, run) ? table : null);
        var added = run.Candidates[0];
        var feedback = $"{target.Id} 已加入候选表：#{added.Rank} {added.OriginLabel}。" + (added.Assessment.Accepted ?
            $" 特异性：{added.SpecificitySummary}。" : $" 质量未通过：{string.Join("；", added.Assessment.Rejections)}");
        if (SelectedTarget?.Id == target.Id && SelectedTarget.Sequence == target.Sequence && ManualForward == draftForward && ManualReverse == draftReverse)
        {
            editParent = added; editTemplateHash = target.Sha256; RefreshDraftMetrics();
            primerDraftModified = false; InputExpanded = false; ResultsTabIndex = 0; EditSummary = feedback;
        }
        Status = feedback;
    });

    private static bool CanAppendTo(TargetRun? table, TargetRun evaluation)
    {
        if (table is null || table.State is "失败" or "取消" || table.Candidates.Count == 0) return false;
        // The comparison table must describe the same assay and the same annotation context.
        var a = table.Target; var b = evaluation.Target;
        return a.Id == b.Id && a.Sequence == b.Sequence && a.GeneId == b.GeneId &&
            a.ReferenceGenomeSha256 == b.ReferenceGenomeSha256 && a.Junctions.SequenceEqual(b.Junctions) &&
            a.ExpectedSubjects.ToHashSet().SetEquals(b.ExpectedSubjects) &&
            a.CoverageTranscripts.ToHashSet().SetEquals(b.CoverageTranscripts) &&
            a.ExonBlocks.SequenceEqual(b.ExonBlocks) && table.RegionSettings.PcrGoal == evaluation.RegionSettings.PcrGoal;
    }

    [RelayCommand(CanExecute = nameof(CanWork))]
    private async Task SearchWithForwardAsync() => await SearchCompatibleAsync(true);

    [RelayCommand(CanExecute = nameof(CanWork))]
    private async Task SearchWithReverseAsync() => await SearchCompatibleAsync(false);

    private async Task SearchCompatibleAsync(bool keepForward) => await Busy(async token =>
    {
        var draftForward = ManualForward; var draftReverse = ManualReverse;
        var fixedPrimer = SequenceFiles.NormalizePrimer(keepForward ? ManualForward : ManualReverse);
        var specificity = AutoCheckSettings();
        ApplyTemplate();
        var target = SelectedTarget!;
        var run = await new Primer3Engine(paths.Primer3).DesignAsync(target, ReadParameters(), token,
            keepForward ? fixedPrimer : null, keepForward ? null : fixedPrimer, ReadRegionSettings(), reference);
        await RecordEditedRunAsync(run, specificity, token);
        if (run.Candidates.Count > 0 && SelectedTarget?.Id == target.Id && ManualForward == draftForward && ManualReverse == draftReverse)
            primerDraftModified = false;
        ResultsTabIndex = 0;
        Status = $"固定 {(keepForward ? "Forward" : "Reverse")} 搜索配对结束：{run.State}。";
    });
    private async Task RecordEditedRunAsync(TargetRun run, SpecificitySettings? specificity, CancellationToken token, TargetRun? table = null)
    {
        HairpinScreeningReport? screen = null;
        try
        {
            await CheckRunSpecificityAsync(run, token, specificity);
            if (table?.HairpinScreening is { } previous)
            {
                var ntthal = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(paths.Primer3)!, "ntthal.exe");
                var engine = new HairpinScreeningEngine(ntthal);
                screen = await engine.ScreenAsync(run.Candidates, previous.Parameters, previous.Settings, token);
                if (previous.EngineSha256 == screen.EngineSha256 && table.Candidates.All(c => previous.DecisionFor(c) is not null))
                    screen.Decisions.InsertRange(0, previous.Decisions);
                else
                    screen = await engine.ScreenAsync(table.Candidates.Concat(run.Candidates), previous.Parameters, previous.Settings, token);
            }
            token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            run.State = "取消"; run.Message += "\n用户取消后续检查，保留已生成候选和已完成检查。";
            Runs.Add(run); SelectedRun = run; dirty = true; throw;
        }
        catch (Exception ex)
        {
            run.State = "失败"; run.Message += "\n后续检查失败：" + ex.Message;
            Runs.Add(run); SelectedRun = run; dirty = true; throw;
        }
        if (table is null) { Runs.Add(run); SelectedRun = run; dirty = true; return; }
        foreach (var c in run.Candidates)
        {
            c.ManualEvaluation = new(run.RawInput, run.RawOutput, run.Message);
            c.Rank = table.Candidates.Max(old => old.Rank) + 1;
            table.Candidates.Add(c);
        }
        table.HairpinScreening = screen; table.SmartExportScreening = null;
        table.RejectionCounts = table.Candidates.SelectMany(c => c.Assessment.Rejections).GroupBy(reason => reason).ToDictionary(g => g.Key, g => g.Count());
        table.State = table.AcceptedCount == 0 ? "候选全部被质量规则排除" : "完成";
        if (SelectedTarget?.Id == table.Target.Id && SelectedTarget.Sequence == table.Target.Sequence)
        {
            if (SelectedRun != table) SelectedRun = table;
            else foreach (var c in run.Candidates) Candidates.Add(c);
            if (screen?.DecisionFor(run.Candidates[0])?.Excluded == true) ShowHairpinExcluded = true;
            SelectedCandidate = run.Candidates[0]; RefreshHairpinView(); RefreshResultContext();
        }
        dirty = true;
    }
}
