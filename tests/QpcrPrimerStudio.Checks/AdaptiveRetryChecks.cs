using System.IO;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class AdaptiveRetryChecks
{
    internal static async Task<int> RunAsync(string root, string work, ProjectDocument seed, string primer3)
    {
        var count = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            count++; Console.WriteLine("PASS Adaptive retry: " + label);
        }
        var known = seed.Runs[0].Candidates.First(c => c.Forward.Sequence.Length == c.Reverse.Sequence.Length &&
            c.Forward.Gc < c.Reverse.Gc && c.Reverse.Gc - c.Forward.Gc <= 5 && c.Assessment.Accepted);
        var target = new SequenceTarget { Id = "retry-demo", Sequence = known.Amplicon };
        var p = seed.Parameters with { MinLength = known.Forward.Sequence.Length, OptLength = known.Forward.Sequence.Length,
            MaxLength = known.Forward.Sequence.Length, MinGc = known.Reverse.Gc };
        var regions = new TargetRegionSettings { PcrGoal = new(PcrPurpose.Cloning) };
        var engine = new Primer3Engine(primer3);
        var run = await engine.DesignAsync(target, p, default, regions: regions);
        var saved = new ProjectDocument { Name = "按原因重试示例", Targets = [target], Parameters = p, RegionSettings = regions,
            Runs = [run], AutoSpecificity = false };
        Check(run.State == "无候选" && SearchRetryPlan.For(run).Next is { } realNext && realNext.MinGc == p.MinGc - 5,
            "Real empty clone result points to GC");
        await ProjectStore.SaveAsync(Path.Combine(work, "adaptive-retry-demo.qpcrproject"), saved);
        var vm = new MainViewModel(Path.Combine(root, "src/QpcrPrimerStudio.Desktop/bin/Debug/net10.0-windows/tools"), Path.Combine(work, "retry-profile"));
        vm.Restore(saved);
        vm.PurposeInput.StartText = "abc"; // The selected historical task has valid recorded bounds of its own.
        await vm.RelaxCurrentCommand.ExecuteAsync(null);
        Check(vm.Runs.Count == 2 && vm.SelectedRun is { AcceptedCount: > 0 } retry && run.Candidates.Count == 0 &&
            retry.RegionSettings.PcrGoal?.Purpose == PcrPurpose.Cloning && retry.Candidates.All(c => c.ProductLength == target.Sequence.Length) &&
            retry.UsedParameters!.MinGc == p.MinGc - 5 && retry.UsedParameters.MinTm == p.MinTm && retry.UsedParameters.MaxTm == p.MaxTm &&
            vm.ResultContext.Contains("本次调整：GC") && saved.Parameters.MinGc == p.MinGc,
            "Real retry recovers candidates at the original endpoints, preserving the project parameters and source run");
        var compatible = await engine.DesignAsync(target, p, default, reverse: known.Reverse.Sequence, regions: regions);
        vm.Restore(new() { Targets = [target], Runs = [compatible], Parameters = p, AutoSpecificity = false });
        await vm.RelaxCurrentCommand.ExecuteAsync(null);
        Check(compatible.State == "无候选" && vm.Runs.Count == 2 && vm.SelectedRun is { AcceptedCount: > 0 } paired &&
            Primer3Engine.ReadRecord(paired.RawInput).GetValueOrDefault("SEQUENCE_PRIMER_REVCOMP") == known.Reverse.Sequence &&
            paired.Candidates.All(c => c.Reverse.Sequence == known.Reverse.Sequence),
            "Retrying a compatible search preserves the originally fixed primer");
        var baseRun = new TargetRun { Target = target, State = "无候选", RawInput = run.RawInput, UsedParameters = run.UsedParameters, RegionSettings = run.RegionSettings };
        void Stats(string left, string right, string pair = "considered 0, ok 0") =>
            baseRun.RawOutput = $"PRIMER_LEFT_EXPLAIN={left}\nPRIMER_RIGHT_EXPLAIN={right}\nPRIMER_PAIR_EXPLAIN={pair}\n=\n";
        Stats("considered 7, GC content failed 6, long poly-x seq 1, ok 0", "considered 7, low tm 1, high tm 5, ok 1");
        var next = SearchRetryPlan.For(baseRun).Next!;
        Check(next == (run.UsedParameters! with { MinGc = p.MinGc - 5, MaxGc = p.MaxGc + 5 }), "GC on the blocked side does not relax Tm on the passing side or the homopolymer rule");
        Stats("considered 1, low tm 1, ok 0", "considered 1, ok 1");
        Check(SearchRetryPlan.For(baseRun).Next == (run.UsedParameters with { MinTm = p.MinTm - 1 }), "Low Tm changes only the lower bound");
        Stats("considered 1, ok 1", "considered 1, high tm 1, ok 0");
        Check(SearchRetryPlan.For(baseRun).Next == (run.UsedParameters with { MaxTm = p.MaxTm + 1 }), "High Tm changes only the upper bound");
        Stats("considered 1, ok 1", "considered 1, ok 1", "considered 1, unacceptable product size 1, ok 0");
        Check(SearchRetryPlan.For(baseRun).Next is null, "Pair size cannot move a requested cloning boundary");
        var expression = new TargetRun { Target = seed.Targets[0], UsedParameters = seed.Parameters, RawInput = seed.Runs[0].RawInput,
            RawOutput = baseRun.RawOutput, State = "无候选" };
        Check(SearchRetryPlan.For(expression).Next == (seed.Parameters with { MaxProduct = seed.Parameters.MaxProduct + 25 }),
            "A product-size bottleneck on an unconstrained pair changes only the product upper limit");
        Stats("considered 1, high hairpin stability 1, ok 0", "considered 1, ok 1");
        Check(SearchRetryPlan.For(baseRun).Next is null, "A structural failure keeps its original threshold");
        Stats("considered 1, GC content failed 1, ok 0", "considered 1, ok 1");
        baseRun.UsedParameters = p with { MinGc = 20, MaxGc = 80 };
        Check(SearchRetryPlan.For(baseRun).Next is null, "A GC interval at or beyond the automatic limit is never narrowed or rerun");
        baseRun.RawOutput = "";
        vm.Restore(new() { Targets = [target], Runs = [baseRun], Parameters = p, AutoSpecificity = false });
        await vm.RelaxCurrentCommand.ExecuteAsync(null);
        Check(vm.Runs.Count == 1 && vm.SearchAttemptNotice.Contains("缺少"), "No duplicate task is launched without EXPLAIN evidence");
        return count;
    }
}
