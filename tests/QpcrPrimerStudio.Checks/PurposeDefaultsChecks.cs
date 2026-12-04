using System.IO;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class PurposeDefaultsChecks
{
    internal static async Task<int> RunAsync(string root, string work, SequenceTarget target, string executable)
    {
        int passed = 0;
        void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
            Console.WriteLine("PASS Purpose defaults: " + message); passed++;
        }
        var vm = new MainViewModel(Path.Combine(root, "src/QpcrPrimerStudio.Desktop/bin/Debug/net10.0-windows/tools"), Path.Combine(work, "purpose-profile"));
        Check(vm.ReadParameters() is { MinProduct: 70, MaxProduct: 150, MinLength: 18, MaxLength: 24, MinTm: 58, MaxTm: 62, MaxTmDifference: 2 },
            "A new workspace starts with the expression profile");
        vm.PrimerNm = "310"; vm.PurposeInput.PurposeIndex = 1;
        Check(vm.ReadParameters() is { MinLength: 18, OptLength: 20, MaxLength: 27, MinTm: 57, OptTm: 60, MaxTm: 63, MaxTmDifference: 3, PrimerNm: 310 } &&
            vm.PcrGoal is { MarkerMinProduct: 150, MarkerMaxProduct: 800 }, "Selecting identification uses marker defaults and retains the reaction conditions");

        var clone = PurposeDefaults.Cloning.ApplyTo(new DesignParameters());
        var probe = await new Primer3Engine(executable).DesignAsync(target, clone, default);
        var pair = probe.Candidates.First(c => c.Assessment.Accepted);
        var goal = new PcrDesignGoal(PcrPurpose.Cloning, pair.Forward.Start, pair.Reverse.End);
        var own = new DesignParameters { MinLength = 17, OptLength = 22, MaxLength = 32, MinTm = 55, MaxTm = 66 };
        vm.Restore(new ProjectDocument { FollowPurposeDefaults = true, Targets = [target, target with { Id = "own", ParameterOverride = own }] });
        var wizard = DesignWizardSession.Open(vm);
        foreach (var item in wizard.Inputs) item.Included = true;
        wizard.Goal = goal;
        var review = wizard.Review();
        Check(review[0].Tm == "57–63 °C" && review[1].Tm == "55–66 °C" && vm.PcrGoal is null && vm.MaxLength == "24",
            "Wizard review previews the cloning profile and target override while leaving the workspace unchanged");
        await wizard.StartAsync();
        var run = wizard.Results[0]; var other = wizard.Results[1];
        Check(run.UsedParameters is { MinLength: 20, OptLength: 24, MaxLength: 30, MinTm: 57, OptTm: 60, MaxTm: 63, MinGc: 40, MaxGc: 60, MaxTmDifference: 3 } &&
            run.AcceptedCount > 0 && run.Candidates.All(c => c.Forward.Start == goal.Start && c.Reverse.End == goal.End) &&
            other.UsedParameters is { MinLength: 17, MaxLength: 32, MinTm: 55, MaxTm: 66 } && vm.MaxLength == "30",
            "Real batch design uses the previewed cloning profile, exact endpoints, and each target's independent settings");

        vm.PurposeInput.PurposeIndex = 0;
        vm.MinTm = "55"; vm.PurposeInput.PurposeIndex = 2;
        Check(!vm.PurposeInput.FollowPurposeDefaults && vm.MinTm == "55" && vm.MaxLength == "24", "A manual profile edit is retained across purpose changes");
        var path = Path.Combine(work, "purpose-settings.qpcrproject");
        await ProjectStore.SaveAsync(path, vm.Snapshot());
        vm.Restore(await ProjectStore.LoadAsync(path));
        Check(!vm.PurposeInput.FollowPurposeDefaults && vm.MinTm == "55" && vm.Runs[0].UsedParameters!.MinTm == 57, "Reopen preserves custom values and independent historical run values");
        vm.Restore(new ProjectDocument { Parameters = new DesignParameters { MinProduct = 80, MaxProduct = 200 }, Targets = [target] });
        vm.PurposeInput.PurposeIndex = 2;
        Check(vm.ReadParameters() is { MaxLength: 24, MinProduct: 80, MaxProduct: 200, MinTm: 58 } && vm.PurposeInput.ShowDefaultsAction,
            "Legacy projects retain their recorded ranges until the user adopts purpose defaults");
        vm.PurposeInput.UsePurposeDefaultsCommand.Execute(null);
        vm.PurposeInput.StartText = "4"; vm.PurposeInput.EndText = "340";
        Check(vm.PurposeInput.FollowPurposeDefaults && vm.ReadParameters().MaxLength == 30 && vm.PcrGoal is { Start: 4, End: 340 }, "Explicit adoption restores the current purpose profile");
        vm.PurposeInput.PurposeIndex = 1;
        vm.PurposeInput.MinText = "140"; vm.PurposeInput.MaxText = "700";
        vm.PurposeInput.UsePurposeDefaultsCommand.Execute(null);
        Check(vm.PcrGoal is { Start: 4, End: 340, MarkerMinProduct: 150, MarkerMaxProduct: 800 } && vm.MaxLength == "27",
            "Restoring identification defaults keeps both explicit coordinates");
        vm.PurposeInput.StartText = "280"; vm.PurposeInput.EndText = "320";
        await vm.DesignCurrentCommand.ExecuteAsync(null);
        var marker = vm.Runs.Last();
        Check(marker.UsedParameters is { MinLength: 18, MaxLength: 27, MinTm: 57, MaxTm: 63, MaxTmDifference: 3, MinProduct: 150 } &&
            marker.AcceptedCount > 0 && marker.Candidates.All(c => c.Forward.End < 280 && c.Reverse.Start > 320),
            "Workbench search applies the identification profile and brackets the requested marker");
        var shortTarget = target with { Sequence = target.Sequence[..65] };
        var shortRecommendation = await new ParameterRecommendationEngine(executable).RecommendAsync(shortTarget, new(), RecommendationSearchKind.Pairs, "", "", default,
            new TargetRegionSettings { Mode = TargetRegionMode.EntireTranscript, AvoidFivePrime = 0, AvoidThreePrime = 0 });
        Check(shortRecommendation.Trials[0].Parameters is { MinProduct: 60, MaxProduct: 65 }, "Short-template recommendation keeps the 60 bp exception under the new default");
        return passed;
    }
}
