using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

// A read-only view of the exact plan used to save the batch.
public sealed class WizardGeneRow
{
    public required string Gene { get; init; }
    public required string Status { get; init; }
    public required string Summary { get; init; }
    public required IReadOnlyList<string> Targets { get; init; }
    public int CandidateCount { get; init; }
    public bool Recommended { get; init; }
    public string Reason { get; init; } = "";
    public string Target { get; init; } = "";
    public string Forward { get; init; } = "";
    public string Reverse { get; init; } = "";
    public string ForwardEvidence { get; init; } = "";
    public string ReverseEvidence { get; init; } = "";
    public string ForwardStructure { get; init; } = "";
    public string ReverseStructure { get; init; } = "";
    public string BindingNote { get; init; } = "";

    public static IReadOnlyList<WizardGeneRow> From(SmartExportPlan plan)
    {
        var choices = plan.Choices.ToDictionary(c => c.Gene, StringComparer.Ordinal);
        var byGene = plan.Report.Targets.ToLookup(t => t.Gene, StringComparer.Ordinal);
        return plan.Report.Genes.Select(g =>
        {
            var records = byGene[g.Gene].ToList();
            var targets = records.Select(t => t.Target).ToArray();
            var count = records.Sum(t => t.Candidates);
            if (!choices.TryGetValue(g.Gene, out var choice))
                return new WizardGeneRow { Gene = g.Gene, Status = "未推荐", Targets = targets, CandidateCount = count,
                    Summary = string.Join("；", records.Select(t => ShortReason(t, plan)).Distinct()),
                    Reason = string.Join("\n\n", records.Select(t => ReasonFor(t, plan, targets.Length > 1))) };

            var run = plan.Project.Runs[choice.RunIndex];
            var c = SmartExportEngine.Candidate(plan.Project, choice);
            var decision = run.SmartExportScreening?.DecisionFor(c) ??
                throw new InvalidOperationException($"{g.Gene} 的推荐引物缺少对应发卡记录，请重新筛选。");
            return new WizardGeneRow { Gene = g.Gene, Status = "已推荐", Targets = targets, CandidateCount = count,
                Recommended = true, Target = run.Target.Id, Summary = $"评分 {c.Assessment.Score:F1} / 100 · 产物 {c.ProductLength} bp",
                Forward = decision.Forward.Sequence, Reverse = decision.Reverse.Sequence,
                ForwardEvidence = Evidence(decision.Forward), ReverseEvidence = Evidence(decision.Reverse),
                ForwardStructure = Structure(decision.Forward), ReverseStructure = Structure(decision.Reverse),
                BindingNote = run.RegionSettings.PcrGoal is { } goal ? goal.PositionLabel(run.Target.Sequence.Length) +
                    " · 与模板完全匹配 · " + (c.Specificity.Count == 0 ? "数据库特异性未检查" : c.SpecificitySummary) :
                    "与模板完全匹配 · " + g.TranscriptBinding };
        }).ToList();
    }

    public static IReadOnlyList<WizardGeneRow> Pending(IReadOnlyList<TargetRun> runs, ReferenceWorkspace? reference) =>
        runs.GroupBy(r => SmartExportEngine.GeneFor(r.Target, reference), StringComparer.Ordinal)
            .Select(group => new WizardGeneRow { Gene = group.Key, Status = "未完成筛选",
                Summary = $"已有 {group.Sum(r => r.Candidates.Count)} 对候选",
                CandidateCount = group.Sum(r => r.Candidates.Count), Targets = group.Select(r => r.Target.Id).ToArray(),
                Reason = string.Join("\n", group.Where(r => r.State is "失败" or "取消")
                    .Select(r => $"{r.Target.Id}：{r.State}。{r.Message}")) }).ToList();

    private static string Evidence(HairpinEvidence e) => e.HasStructure
        ? $"发卡 Tm {e.TmC:F1} °C · ΔG₃₇ {e.DeltaGKcal:F2} kcal/mol · 3′ 末端{(e.ThreePrimePaired ? "参与" : "未参与")}配对"
        : "在当前条件下未预测到稳定发卡。";
    private static string Structure(HairpinEvidence e) => e.HasStructure
        ? e.PairingPattern + "\n" + e.Sequence : "";

    private static string ShortReason(SmartTargetResult t, SmartExportPlan plan)
    {
        if (t.RunIndex is not int i) return t.Reason;
        var run = plan.Project.Runs[i];
        if (run.State is "失败" or "取消") return $"设计{run.State}";
        if (t.Candidates == 0) return "未生成候选";
        if (t.Reason.StartsWith("发卡核对失败", StringComparison.Ordinal)) return "发卡核对失败";
        var counts = new List<string>();
        if (t.QualityExcluded > 0) counts.Add($"质量筛选 {t.QualityExcluded} 对");
        if (t.Unscored > 0) counts.Add($"缺少有效评分 {t.Unscored} 对");
        if (t.MismatchExcluded > 0) counts.Add($"结合错配或未核对 {t.MismatchExcluded} 对");
        if (t.HairpinExcluded > 0) counts.Add($"高风险发卡 {t.HairpinExcluded} 对");
        return counts.Count == 0 ? t.Reason : string.Join("、", counts);
    }

    private static string ReasonFor(SmartTargetResult t, SmartExportPlan plan, bool includeTarget)
    {
        var lines = new List<string> { (includeTarget ? t.Target + "：" : "") + t.Reason };
        if (t.RunIndex is not int i) return lines[0];
        var run = plan.Project.Runs[i];
        if (t.HairpinExcluded > 0 && run.SmartExportScreening is { } screen)
            foreach (var candidate in run.Candidates)
                if (screen.DecisionFor(candidate) is { Excluded: true } d)
                    lines.Add($"候选 #{candidate.Rank}：" + string.Join("；", d.Reasons));
        // When a pool fails in more than one stage, the final hairpin reason alone misses the quality evidence.
        if (t.HairpinExcluded > 0 && t.QualityExcluded > 0)
            lines.AddRange(run.Candidates.Where(c => !c.Assessment.Accepted && c.Assessment.Rejections.Count > 0)
                .Select(c => $"候选 #{c.Rank}：" + string.Join("；", c.Assessment.Rejections)));
        return string.Join("\n", lines);
    }
}
