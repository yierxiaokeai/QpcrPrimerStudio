using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

internal static class SearchResultSummary
{
    public static string Describe(TargetRun run)
    {
        var result = DescribeResult(run);
        return run.RetryAdjustment is { Length: > 0 } change ? result + "\n" + change : result;
    }

    private static string DescribeResult(TargetRun run)
    {
        var goal = run.RegionSettings.PcrGoal;
        var region = run.RegionEvidence.FirstOrDefault(line =>
            line.StartsWith("克隆片段 ") || line.StartsWith("鉴定标记 ")) ?? goal?.Label;
        var title = run.Target.Id + (region is null ? "" : $" · {region}") + $" · {run.State} · {run.Candidates.Count} 对";
        if (run.State == "失败")
        {
            var reason = run.Message.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).LastOrDefault();
            return reason is null ? title : $"{title}\n{reason}";
        }
        if (run.State == "候选全部被质量规则排除" && run.RejectionCounts.Count > 0)
            return title + "\n" + string.Join("；", run.RejectionCounts.OrderByDescending(r => r.Value).Take(3).Select(r => $"{r.Key}（{r.Value} 对）"));
        if (run.State != "无候选") return title;
        var why = goal?.Purpose switch
        {
            PcrPurpose.Cloning => "固定两端未找到满足当前条件的引物对。",
            PcrPurpose.Identification => "标记两侧未找到满足当前条件的引物对。",
            _ => "当前搜索条件下未找到引物对。"
        };
        var details = new List<string>();
        foreach (var stage in PrimerSearchCounts.Read(run.RawOutput))
        {
            var which = stage.Stage;
            var unit = which == "配对" ? "对" : "条";
            var reasons = stage.Reasons; var ok = stage.Passed;
            if (ok > 0) details.Add($"{which}：{ok} {unit}通过");
            else if (reasons.Count > 0)
                details.Add(which + "：" + string.Join("、", reasons.OrderByDescending(r => r.Value).Take(2).Select(r => $"{r.Value} {unit}{Label(r.Key)}")));
            else if (ok == 0 && which != "配对") details.Add($"{which}：0 条通过");
        }
        return title + "\n" + why + string.Join("；", details);
    }

    internal static string Label(string raw) => raw switch
    {
        "low tm" => "Tm 偏低", "high tm" => "Tm 偏高", "GC content failed" => "GC 含量超出范围",
        "high hairpin stability" => "发卡过稳", "long poly-x seq" => "连续相同碱基过多",
        "high any compl" => "自身互补过强", "high end compl" => "末端自身互补过强",
        "high any compl of pair" => "引物间互补过强", "high end compl of pair" => "引物间末端互补过强",
        "unacceptable product size" => "产物长度不符", "tm diff too large" => "引物 Tm 差过大",
        "overlap excluded region" => "与排除区域重叠", "too many Ns" => "含过多不确定碱基",
        "too short" => "长度不足", "too long" => "长度超限", _ => raw
    };
}
