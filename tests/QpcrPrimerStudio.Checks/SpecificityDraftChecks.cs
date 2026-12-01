using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class SpecificityDraftChecks
{
    internal static async Task RunAsync(MainViewModel vm, ProjectDocument seed, SpecificityReport checkedReport,
        string folder, Action<bool, string> check)
    {
        seed.Runs[0].Candidates[0].Specificity.Add(checkedReport);
        foreach (Action edit in new Action[] { () => vm.MaxMismatches = "4", () => vm.MaxThreePrimeMismatches = "2",
            () => vm.SpecificityMaxProduct = "900", () => vm.MaxSubjects = "75" })
        {
            vm.Restore(seed);
            edit(); check(vm.HasUnsavedChanges, "Editing a specificity threshold marks the project dirty");
        }
        vm.MaxMismatches = "4"; vm.MaxThreePrimeMismatches = "2"; vm.SpecificityMaxProduct = "900";
        var expected = new SpecificityInputDraft("4", "2", "900", "75");
        var path = Path.Combine(folder, "project-check-settings.qpcrproject");
        await ProjectStore.SaveAsync(path, vm.Snapshot());
        vm.Restore(await ProjectStore.LoadAsync(path));
        check(vm.Snapshot().SpecificityInputs == expected &&
            vm.Candidates[0].Specificity.Last().Settings == checkedReport.Settings && vm.Candidates[0].Specificity.Last().Settings.MaxSubjects == 2,
            "Reopening a project restores all four current thresholds without changing the earlier BLAST evidence");
        vm.MaxSubjects = "";
        check(await vm.AutoSaveSelectionAsync(vm.Candidates[0], true), "An unfinished specificity field does not prevent checkbox autosave");
        var draft = await ProjectStore.LoadAsync(vm.ProjectPath);
        check(draft.SpecificityInputs == (expected with { MaxSubjects = "" }) && draft.Runs[0].Candidates[0].Selected,
            "The autosaved project retains the incomplete threshold text and selected primer");
        await vm.NewProjectCommand.ExecuteAsync(null);
        check(vm.Snapshot().SpecificityInputs == new SpecificityInputDraft(), "New project resets previous specificity inputs");
        var old = JsonNode.Parse(JsonSerializer.Serialize(seed, ProjectStore.JsonOptions))!.AsObject();
        old.Remove(nameof(ProjectDocument.SpecificityInputs));
        var legacyPath = Path.Combine(folder, "before-check-settings.qpcrproject");
        await File.WriteAllTextAsync(legacyPath, old.ToJsonString());
        vm.MaxMismatches = "7"; vm.Restore(await ProjectStore.LoadAsync(legacyPath));
        check(vm.Snapshot().SpecificityInputs == new SpecificityInputDraft(), "Legacy project uses defaults instead of inheriting thresholds from the active editor");
    }
}
