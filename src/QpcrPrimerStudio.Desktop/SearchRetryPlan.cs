using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

internal sealed record PrimerSearchCounts(string Stage, int? Considered, int? Passed, Dictionary<string, int> Reasons)
{
    internal static List<PrimerSearchCounts> Read(string output)
    {
        var counts = new List<PrimerSearchCounts>();
        var lines = output.Split('\n', StringSplitOptions.TrimEntries);
        foreach (var (field, stage) in new[] { ("PRIMER_LEFT_EXPLAIN=", "正向"), ("PRIMER_RIGHT_EXPLAIN=", "反向"), ("PRIMER_PAIR_EXPLAIN=", "配对") })
        {
            var line = lines.FirstOrDefault(l => l.StartsWith(field, StringComparison.Ordinal));
            if (line is null) continue;
            int? considered = null, passed = null;
            var reasons = new Dictionary<string, int>();
            foreach (var part in line[field.Length..].Split(',', StringSplitOptions.TrimEntries))
            {
                var space = part.LastIndexOf(' ');
                if (space < 0 || !int.TryParse(part[(space + 1)..], out var count) || count < 0) continue;
                var key = part[..space];
                if (key == "considered") considered = count;
                else if (key == "ok") passed = count;
                else if (count > 0) reasons[key] = count;
            }
            counts.Add(new(stage, considered, passed, reasons));
        }
        return counts;
    }
}

internal sealed record SearchRetryPlan(DesignParameters? Next, string Notice)
{
    public static SearchRetryPlan For(TargetRun run)
    {
        if (run.Candidates.Count != 0 || run.State != "无候选")
            return new(null, run.State == "失败" ? "请先解决结果页中的任务错误，再重新搜索。" :
                run.State == "候选全部被质量规则排除" ? "已有候选被质量规则排除，请查看质量报告；重试不会放宽质量筛查。" :
                "按原因重试适用于已完成且没有候选的搜索。");
        if (run.UsedParameters is not { } p || string.IsNullOrEmpty(run.RawInput))
            return new(null, "原任务缺少完整输入，请用 Search 按已确认的条件重新搜索。");
        var stats = PrimerSearchCounts.Read(run.RawOutput);
        var oligos = stats.Where(x => x.Stage != "配对").ToList();
        if (oligos.Count != 2 || oligos.Any(x => x.Passed is null))
            return new(null, "原任务缺少正反向筛选统计，请用 Search 重新搜索。");
        var blocked = oligos.Where(x => x.Passed == 0).ToList();
        if (blocked.Count == 0 && stats.FirstOrDefault(x => x.Stage == "配对" && x.Passed == 0 && x.Considered > 0) is { } pair)
            blocked.Add(pair);
        if (blocked.Count == 0 || blocked.Any(x => x.Reasons.Count == 0))
            return new(null, "引擎未记录可据以放宽的具体原因，原条件保持不变。");
        var next = p;
        var changed = new List<string>();
        foreach (var b in blocked)
        {
            var lowTm = b.Stage != "配对" && b.Reasons.ContainsKey("low tm");
            var highTm = b.Stage != "配对" && b.Reasons.ContainsKey("high tm");
            var gc = b.Stage != "配对" && b.Reasons.ContainsKey("GC content failed");
            var size = b.Stage == "配对" && b.Reasons.ContainsKey("unacceptable product size") && run.RegionSettings.PcrGoal is null;
            var minTm = lowTm ? Math.Min(p.MinTm, Math.Max(50, p.MinTm - 1)) : p.MinTm;
            var maxTm = highTm ? Math.Max(p.MaxTm, Math.Min(75, p.MaxTm + 1)) : p.MaxTm;
            var minGc = gc ? Math.Min(p.MinGc, Math.Max(25, p.MinGc - 5)) : p.MinGc;
            var maxGc = gc ? Math.Max(p.MaxGc, Math.Min(75, p.MaxGc + 5)) : p.MaxGc;
            var maxProduct = size && p.MaxProduct < 350 ? Math.Max(p.MaxProduct, Math.Min(Math.Min(run.Target.Sequence.Length, 350), p.MaxProduct + 25)) : p.MaxProduct;
            if (minTm == p.MinTm && maxTm == p.MaxTm && minGc == p.MinGc && maxGc == p.MaxGc && maxProduct == p.MaxProduct)
            {
                var why = string.Join("、", b.Reasons.Keys.Select(SearchResultSummary.Label));
                return new(null, $"{b.Stage}受限：{why}。当前可调整范围已用尽或此条件需手动确认；未创建新任务。");
            }
            next = next with { MinTm = Math.Min(next.MinTm, minTm), MaxTm = Math.Max(next.MaxTm, maxTm),
                MinGc = Math.Min(next.MinGc, minGc), MaxGc = Math.Max(next.MaxGc, maxGc), MaxProduct = Math.Max(next.MaxProduct, maxProduct) };
        }
        if (next.MinGc != p.MinGc || next.MaxGc != p.MaxGc) changed.Add($"GC {p.MinGc:g}–{p.MaxGc:g}% → {next.MinGc:g}–{next.MaxGc:g}%");
        if (next.MinTm != p.MinTm || next.MaxTm != p.MaxTm) changed.Add($"Tm {p.MinTm:g}–{p.MaxTm:g} °C → {next.MinTm:g}–{next.MaxTm:g} °C");
        if (next.MaxProduct != p.MaxProduct) changed.Add($"产物上限 {p.MaxProduct} → {next.MaxProduct} bp");
        return new(next, string.Join("、", blocked.Select(b => b.Stage)) + "受限，本次调整：" + string.Join("；", changed) + "。");
    }
}
