using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class ReferenceSelectionChecks
{
    internal static void Run(MainViewModel vm, ProjectDocument seed, Action<bool, string> check)
    {
        var t = seed.Targets[0];
        var reference = new ReferenceWorkspace { Name = "selection", Version = "1", Transcripts = [
            new() { Id = t.Id, GeneId = "G", Sequence = t.Sequence },
            new() { Id = "short.t2", GeneId = "G", Sequence = t.Sequence[..100] }] };
        var own = seed.Parameters with { Count = 8 };
        vm.Restore(new() { Targets = [t with { ParameterOverride = own }], Runs = [seed.Runs[0]], Reference = reference });
        vm.SelectReferenceTarget(t.Id); vm.ManualForward = "unfinished";
        vm.SelectReferenceTarget("G");
        check(vm.Targets.Count == 1 && vm.SelectedTarget!.ExpectedSubjects.SequenceEqual(new[] { t.Id, "short.t2" }) &&
            vm.ExpectedText == t.Id + ",short.t2" && vm.ExpressionMode == ExpressionMode.TotalGene && vm.ManualForward == "unfinished" &&
            vm.SelectedTarget.ParameterOverride == own, "Selecting a gene after its transcript updates expected IDs while preserving its independent parameters and primer draft");
        check(CandidateEvidenceOwnership.Invalidations(seed.Runs[0].Candidates[0], seed.Runs[0], vm.SelectedTarget!, reference, [])
            .Any(s => s.Contains("预期数据库 ID")), "Prior single-transcript evidence does not cover the newly selected gene");
        vm.SelectReferenceTarget(t.Id);
        check(vm.SelectedTarget!.ExpectedSubjects.SequenceEqual(new[] { t.Id }) && vm.ExpectedText == t.Id &&
            vm.ExpressionMode == ExpressionMode.TemplateOnly, "Selecting one transcript again removes other transcripts from the expected set");
        reference.Transcripts[0] = reference.Transcripts[0] with { Sequence = t.Sequence + "A" };
        vm.TemplateText += "C"; var prompted = false;
        bool BlocksReplacement()
        {
            try { vm.SelectReferenceTarget(t.Id, (_, _) => { prompted = true; return true; }); }
            catch (InvalidOperationException) { return true; }
            return false;
        }
        check(BlocksReplacement() && !prompted && vm.TemplateText == t.Sequence + "C", "An edited template is protected before replacing a same-ID reference");
        vm.TemplateText = t.Sequence;
        check(BlocksReplacement() && !prompted && vm.ManualForward == "unfinished", "An unfinished primer draft on the old template is preserved");
        vm.ManualForward = "";
        check(!vm.SelectReferenceTarget(t.Id, (_, _) => false) && vm.SelectedTarget.Sequence == t.Sequence, "Declining the reference replacement leaves the old sequence intact");
        check(vm.SelectReferenceTarget(t.Id, (_, _) => true) && vm.SelectedTarget.Sequence == reference.Transcripts[0].Sequence &&
            vm.TemplateText == reference.Transcripts[0].Sequence && vm.SelectedRun is null && vm.Runs.Single() == seed.Runs[0] &&
            vm.Runs[0].Target.Sequence == t.Sequence, "Explicit replacement shows the new template and keeps candidates attached to the old run");
        ProjectValidation.Validate(vm.Snapshot());
    }
}
