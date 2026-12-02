using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class MainViewModel
{
    private long editorVersion;
    private OligoInspection? editorInspection;
    [ObservableProperty] private string draftScoreText = "";
    public string ForwardDraftMetrics => DraftMetrics(ManualForward, editorInspection?.ForwardTemperatures, editParent?.Forward.Sequence);
    public string ReverseDraftMetrics => DraftMetrics(ManualReverse, editorInspection?.ReverseTemperatures, editParent?.Reverse.Sequence);

    private static string DraftMetrics(string input, OligoTemperatures? temperatures, string? original)
    {
        var bases = new string(input.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());
        if (bases.Length == 0) return "尚未输入";
        var invalid = bases.FirstOrDefault(c => !"ACGT".Contains(c));
        if (invalid != default) return $"“{invalid}” 无法用于引物分析 · 仅接受 A/C/G/T";
        var delta = bases.Length - original?.Length;
        var change = delta is null or 0 ? "" : $"（较原引物 {delta:+0;-0} nt）";
        var metrics = $"{bases.Length} nt{change} · GC {100d * bases.Count(c => c is 'G' or 'C') / bases.Length:F1}%";
        if (bases.Length is < 15 or > 36) return metrics + " · 分析需 15–36 nt";
        return temperatures is null ? metrics : metrics + $" · Tm {temperatures.Tm:F1} °C · 发卡 Tm {temperatures.HairpinTm:F1} °C";
    }

    private void RefreshDraftMetrics()
    {
        OnPropertyChanged(nameof(ForwardDraftMetrics)); OnPropertyChanged(nameof(ReverseDraftMetrics));
    }
    private void InvalidateEditorAnalysis()
    {
        editorVersion++;
        if (editorInspection is not null && ReferenceEquals(SelectedOligoInspection, editorInspection))
        {
            SelectedOligoInspection = null;
            StructureText = "引物或条件已变化。重新分析当前草稿，或在记录列表中查看此前的结构结果。";
            EditSummary = "重新分析可查看当前草稿的热力学指标和评分。";
        }
        editorInspection = null; DraftScoreText = ""; EditorAnalysisText = "";
        RefreshDraftMetrics();
    }

    private void WatchEditorConditions()
    {
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not { } name) return;
            if (typeof(DesignParameters).GetProperty(name) is not null || name is nameof(ReturnCount) or nameof(ExcludedText) or
                nameof(SelectedTarget) or nameof(TemplateText) or nameof(TargetName) or nameof(JunctionText) or
                nameof(ExpectedText) or nameof(CoverageText) or nameof(ScoreWeightsText) or nameof(RegionMode) or nameof(PcrGoal) or
                nameof(ExpressionMode) or nameof(AvoidFivePrime) or nameof(AvoidThreePrime) or nameof(AvoidVariants) or
                nameof(RejectTerminalVariants) or nameof(VariantTerminalBases) or nameof(ReferenceSummary))
                InvalidateEditorAnalysis();
        };
    }

    private async Task<string> ScorePrimerDraftAsync(Primer3Engine engine, OligoInspection inspection, CancellationToken token)
    {
        if (inspection.Forward.Length == 0 || inspection.Reverse.Length == 0)
            return "单条引物已分析。输入另一条后可计算成对评分。";
        if (SelectedTarget is not { } target)
            return "尚无已保存的模板。保存靶标序列后可计算成对评分。";
        try
        {
            RequireSavedTargetInputs(true, new HashSet<string>(StringComparer.Ordinal) { target.Id });
            if (!target.Sequence.Contains(inspection.Forward, StringComparison.Ordinal) ||
                !target.Sequence.Contains(SequenceFiles.ReverseComplement(inspection.Reverse), StringComparison.Ordinal))
                return "未评分：至少一条引物未能与当前模板完全匹配。";
            // Assess this pair against the same saved template and current design settings as Apply.
            // The preview is independent of prior candidates and their specificity reports.
            var run = await engine.DesignAsync(target with { ParameterOverride = null }, inspection.Parameters, token,
                inspection.Forward, inspection.Reverse, ReadRegionSettings(), reference);
            var candidate = run.Candidates.FirstOrDefault(c => c.Forward.Sequence == inspection.Forward && c.Reverse.Sequence == inspection.Reverse);
            if (candidate is null) return $"未评分：当前条件下未得到这对引物的成对产物（{run.State}）。";
            var a = candidate.Assessment;
            var status = a.Accepted ? "" : " · 未通过：" + string.Join("；", a.Rejections);
            var score = a.Score is double value ? $"草稿评分 {value:F1} / 100" : "草稿未评分";
            return $"{score} · 产物 {candidate.ProductLength} bp · 已评证据 {a.EvidenceCoverage:F0}% · 未查数据库{status}";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or FormatException or System.Text.Json.JsonException)
        {
            return "未评分：" + ex.Message;
        }
    }
}
