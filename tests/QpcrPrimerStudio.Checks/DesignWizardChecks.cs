using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ClosedXML.Excel;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class DesignWizardChecks
{
    public static int Run(MainWindow owner, string root, string work, ProjectDocument fixture, Action<Window,string> capture)
    {
        var count = 0;
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException(label);
            count++; Console.WriteLine("PASS Wizard: " + label);
        }
        var dispatcher = owner.Dispatcher;
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var vm = new MainViewModel(Path.Combine(root, "src", "QpcrPrimerStudio.Desktop", "bin", "Debug", "net10.0-windows", "tools"), Path.Combine(work, "wizard-profile"));
        var sequence = fixture.Runs.First(r => r.Candidates.Count > 0).Target.Sequence;
        var alpha = new SequenceTarget { Id = "Wizard-A", GeneId = "Wizard-family", Sequence = sequence, ParameterOverride = new() { MinProduct = 80, MaxProduct = 180 } };
        var other = alpha with { Id = "Unrelated", GeneId = "", ParameterOverride = null };
        var bad = alpha with { Id = "Wizard-short", GeneId = "", Sequence = sequence[..45], ParameterOverride = new() { IncludedStart = 80, IncludedLength = 10 } };
        var shell = new MainWindow(vm) { Owner = owner, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        try
        {
            vm.Restore(new() { Targets = [alpha, other, bad], AutoSpecificity = false });
            vm.SelectedTarget = other;
            Wait(vm.DesignCurrentCommand.ExecuteAsync(null), dispatcher);
            vm.TemplateText += "A"; vm.SelectedTarget = alpha;
            var single = DesignWizardSession.Open(vm);
            Check(single.SelectedCount == 0, "Opening a guide leaves existing project targets unselected");
            var first = single.Inputs.Single(i => i.Target.Id == alpha.Id); first.Included = true;
            Check(single.Review().Single() is { Id: "Wizard-A", Product: "80–180 bp" }, "Review uses the selected target's own product range");
            Wait(single.StartAsync(), dispatcher);
            var old = single.Results.Single(); Check(old.Target.Id == alpha.Id && old.AcceptedCount > 0 && old.UsedParameters?.MaxProduct == 180,
                "A single selected target designs real pairs with its parameter override beside an unrelated pending draft");
            Check(Wait(vm.AutoSaveSelectionAsync(old.Candidates[0], true), dispatcher), "Manual selection from an earlier guided run saves normally");
            var batch = DesignWizardSession.Open(vm);
            var file = Path.Combine(work, "wizard-import.fa");
            File.WriteAllText(file, $">Wizard-file\n{sequence}\n");
            batch.AddFiles([file]);
            var rowCount = batch.Inputs.Count;
            var duplicateRejected = false;
            try { batch.AddPaste("", $">unused\n{sequence}\n>{alpha.Id}\n{sequence}"); }
            catch (InvalidDataException) { duplicateRejected = true; }
            Check(duplicateRejected && batch.Inputs.Count == rowCount && !vm.Targets.Any(t => t.Id == "Wizard-file"),
                "Duplicated multi-FASTA rejects the whole addition and staging a file does not alter the project");
            batch.Inputs.Single(i => i.Target.Id == other.Id).Included = true;
            bool pendingRejected = false;
            try { batch.Review(); } catch (InvalidOperationException e) { pendingRejected = e.Message.Contains(other.Id); }
            Check(pendingRejected && batch.Results.Count == 0, "A selected target with a pending template is identified before running");
            batch.Inputs.Single(i => i.Target.Id == other.Id).Included = false;
            batch.Inputs.Single(i => i.Target.Id == alpha.Id).Included = true;
            batch.Inputs.Single(i => i.Target.Id == bad.Id).Included = true;
            var review = batch.Review();
            Check(review.Count == 3 && review.Any(r => r.Id == "Wizard-file" && r.Product == "70–150 bp"),
                "Mixed current and imported targets preview actual common and individual parameters");
            Wait(batch.StartAsync(), dispatcher);
            Check(batch.Results.Count == 3 && batch.Results.Count(r => r.AcceptedCount > 0) == 2 &&
                  batch.Results.Single(r => r.Target.Id == bad.Id).State == "失败" && vm.Targets.Count == 4,
                "One failed target stays local and each new selected sequence joins the project once");
            var plan = Wait(vm.PrepareWizardExportAsync(batch.Results), dispatcher) ?? throw new Exception(vm.Status);
            Check(plan.Report.Genes.Count == 3 && plan.Choices.Count == 2 && plan.Report.Genes.Single(g => g.Gene == bad.Id).Status == "未导出",
                "Guided smart export ranks only this design batch, explaining the failed member");
            var rows = WizardGeneRow.From(plan).ToList();
            foreach (var choice in plan.Choices)
            {
                var picked = SmartExportEngine.Candidate(plan.Project, choice);
                var decision = plan.Project.Runs[choice.RunIndex].SmartExportScreening!.DecisionFor(picked)!;
                var row = rows.Single(r => r.Gene == choice.Gene);
                Check(row.Recommended && row.Target == picked.TargetId && row.Forward == picked.Forward.Sequence &&
                    row.Reverse == picked.Reverse.Sequence && !decision.Excluded &&
                    ShowsEvidence(row.ForwardEvidence, row.ForwardStructure, decision.Forward) &&
                    ShowsEvidence(row.ReverseEvidence, row.ReverseStructure, decision.Reverse),
                    $"The {row.Gene} inline recommendation shows the actual winning pair and its strand-specific screening evidence");
            }
            var failedRow = rows.Single(r => r.Gene == bad.Id);
            Check(!failedRow.Recommended && failedRow.Reason.Contains(batch.Results.Single(r => r.Target.Id == bad.Id).Message) &&
                string.IsNullOrEmpty(failedRow.Forward) && string.IsNullOrEmpty(failedRow.Reverse),
                "A failed design has its exact target diagnostic and no borrowed primer sequences");
            CheckHairpinRejections(plan, Check);
            Check(vm.Snapshot().SmartExportReports.Last().Targets.All(t => t.RunIndex is int n && vm.Runs[n].Target.Id == t.Target &&
                ReferenceEquals(vm.Runs[n], batch.Results.Single(r => r.Target.Id == t.Target))),
                "Saved batch audit refers to the actual project history indices");
            var xlsx = Path.Combine(work, "wizard-current.xlsx"); ResultExporter.ExportSmart(xlsx, plan);
            using (var wb = new XLWorkbook(xlsx))
            {
                var ids = wb.Worksheet("Targets").RowsUsed().Skip(1).Select(row => row.Cell(1).GetString()).Order().ToArray();
                var quality = wb.Worksheet("Quality").RowsUsed().Skip(1).Select(row => row.Cell(1).GetString()).ToHashSet();
                Check(ids.SequenceEqual(review.Select(r => r.Id).Order()) && !old.Candidates.Any(c => quality.Contains(c.Id)) &&
                    wb.Worksheet("Primers").RowsUsed().Skip(1).Count() == 2,
                    "The saved Excel excludes other genes and earlier same-target candidates from primers and supporting sheets");
            }
            Check(old.Candidates[0].Selected && vm.SelectedOnly && old.HairpinScreening is null &&
                  vm.Snapshot().TargetDrafts.TryGetValue(other.Id, out var draft) && draft.TemplateText == sequence + "A",
                "The guide preserves ordinary export selections, filters and the unrelated original editor text");

            var canceled = DesignWizardSession.Open(vm);
            foreach (var input in canceled.Inputs.Where(i => i.Target.Id is "Wizard-A" or "Wizard-file")) input.Included = true;
            var before = vm.Runs.Count; bool paused = false;
            PropertyChangedEventHandler pause = (_, e) =>
            {
                if (!paused && e.PropertyName == nameof(vm.Status) && vm.Status.StartsWith("设计 1/"))
                { paused = true; vm.PauseResumeCommand.Execute(null); }
            };
            NotifyCollectionChangedEventHandler stop = (_, _) => { if (paused && vm.Runs.Count == before + 1) vm.CancelCommand.Execute(null); };
            vm.PropertyChanged += pause; vm.Runs.CollectionChanged += stop;
            try { Wait(canceled.StartAsync(), dispatcher); }
            finally { vm.PropertyChanged -= pause; vm.Runs.CollectionChanged -= stop; }
            var canceledPlan = Wait(vm.PrepareWizardExportAsync(canceled.Results), dispatcher);
            Check(paused && canceled.Results.Count == 2 && canceled.Results[0].AcceptedCount > 0 && canceled.Results[1].State == "取消" &&
                canceledPlan?.Report.Genes.Single(g => g.Gene == "Wizard-file").Status == "未导出",
                "Cancel at a guided batch boundary keeps the completed run and does not export the previous run for its canceled neighbor");
            Check(Wait(vm.PrepareWizardExportAsync(batch.Results), dispatcher) is null,
                "A superseded wizard batch cannot export newer results under its old scope");

            shell.Show(); shell.UpdateLayout();
            var launch = (Button)shell.FindName("OpenWizardButton");
            void OpenAnd(Action<DesignWizardWindow> use)
            {
                Exception? failure = null;
                dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
                {
                    var w = shell.OwnedWindows.OfType<DesignWizardWindow>().Single();
                    try { use(w); }
                    catch (Exception ex) { failure = ex; }
                    finally { if (w.IsVisible && !vm.IsBusy) w.Close(); }
                });
                Click(launch);
                if (failure != null) throw new InvalidOperationException("Wizard window interaction failed.", failure);
            }
            void Paste(DesignWizardWindow w, string id, string text)
            {
                ((TextBox)w.FindName("PasteName")).Text = id;
                ((TextBox)w.FindName("PasteText")).Text = text;
                Click((Button)w.FindName("AddPasteButton")); w.UpdateLayout();
            }
            var originalCount = vm.Targets.Count;
            OpenAnd(w => { Paste(w, "discard-me", sequence); w.Close(); });
            Check(vm.Targets.Count == originalCount && !vm.Targets.Any(t => t.Id == "discard-me"), "Closing before starting leaves a pasted template outside the project");
            TargetRun? shown = null;
            var isoform = alpha with { Id = "Wizard-A-isoform" };
            vm.Targets.Add(isoform);
            // Revisit a known folded candidate from the suite's synthetic reference sequence.
            var fold = fixture.Runs.First(r => r.Target.Sequence == sequence).Candidates.First(c =>
                c.Forward.Sequence.Length == c.Reverse.Sequence.Length && (c.Forward.HairpinTm > 0 || c.Reverse.HairpinTm > 0));
            var foldTarget = alpha with { Id = "UI-hairpin", GeneId = "", ParameterOverride = new() {
                MinLength = fold.Forward.Sequence.Length, OptLength = fold.Forward.Sequence.Length, MaxLength = fold.Forward.Sequence.Length,
                ForwardRegionStart = fold.Forward.Start, ForwardRegionLength = fold.Forward.Sequence.Length,
                ReverseRegionStart = fold.Reverse.Start, ReverseRegionLength = fold.Reverse.Sequence.Length } };
            vm.Targets.Add(foldTarget);
            originalCount = vm.Targets.Count;
            OpenAnd(w =>
            {
                w.Width = 760; w.Height = 580;
                Paste(w, "", $">UI-A\n{sequence}\n>UI-B\n{sequence}\n");
                var inputs = (DataGrid)w.FindName("InputGrid");
                var pasted = inputs.Items.Cast<WizardInput>().First(i => i.Target.Id == "UI-A");
                inputs.ScrollIntoView(inputs.Items[^1]); Settle(w);
                var box = Children<CheckBox>(inputs).Single(b => ReferenceEquals(b.DataContext, pasted));
                var toggle = (IToggleProvider)new ToggleButtonAutomationPeer(box).GetPattern(PatternInterface.Toggle);
                toggle.Toggle(); Settle(w);
                Check(!pasted.Included, "The visible checkbox removes only its own template from the guided selection");
                toggle.Toggle(); Settle(w);
                var next = (Button)w.FindName("NextButton");
                Check(next.IsVisible && next.IsEnabled && ((TextBlock)w.FindName("SelectionCount")).Text.Contains("2"),
                    "The input page shows the real multi-FASTA selection and enables review");
                capture(w, "wizard-input.png");
                Click(next); Settle(w);
                Check(((FrameworkElement)w.FindName("ReviewPage")).IsVisible, "The real Next button opens review");
                var plannedTa = (TextBox)w.FindName("PlannedTaInput");
                var projectTa = vm.HairpinSettings.AnnealingC;
                Check(plannedTa.IsVisible && double.Parse(plannedTa.Text) == projectTa, "Review starts with the project's planned annealing temperature");
                plannedTa.Text = "95"; Click((Button)w.FindName("StartButton")); Settle(w);
                Check(vm.Targets.Count == originalCount && vm.HairpinSettings.AnnealingC == projectTa &&
                    ((TextBlock)w.FindName("Feedback")).Text.Contains("20–90"), "An invalid Ta leaves templates and project settings unchanged");
                const double batchTa = 62.5;
                plannedTa.Text = batchTa.ToString(System.Globalization.CultureInfo.CurrentCulture);
                Check(string.IsNullOrEmpty(((TextBlock)w.FindName("Feedback")).Text), "Correcting the planned Ta clears the obsolete validation message");
                var reviewGrid = (DataGrid)w.FindName("ReviewGrid");
                Check(reviewGrid.Columns[0].ActualWidth >= 95 && reviewGrid.Columns.Skip(1).Where(c => c.Visibility == Visibility.Visible).All(c => c.ActualWidth >= 64),
                    "Review gives each effective parameter a readable column at compact width");
                capture(w, "wizard-review.png");
                Click((Button)w.FindName("BackButton")); w.UpdateLayout();
                Check(((FrameworkElement)w.FindName("InputPage")).IsVisible && vm.Targets.Count == originalCount && vm.HairpinSettings.AnnealingC == projectTa,
                    "Returning from review preserves choices without running or committing templates");
                foreach (var item in inputs.Items.Cast<WizardInput>().Where(i => i.Target.Id == alpha.Id || i.Target.Id == isoform.Id || i.Target.Id == bad.Id || i.Target.Id == foldTarget.Id))
                    item.Included = true;
                var tablesBefore = Directory.GetFiles(work, "*.xlsx").Concat(Directory.GetFiles(work, "*.csv")).ToHashSet();
                Click(next); Click((Button)w.FindName("StartButton"));
                Pump(() => ((FrameworkElement)w.FindName("ResultPage")).IsVisible, dispatcher);
                Settle(w);
                var grid = (DataGrid)w.FindName("ResultsGrid");
                var uiRows = grid.Items.Cast<WizardGeneRow>().ToList();
                Check(vm.HairpinSettings.AnnealingC == batchTa && vm.Snapshot().SmartExportReports.Last().Settings.AnnealingC == batchTa &&
                    ((TextBlock)w.FindName("Summary")).Text.Contains(batchTa.ToString(System.Globalization.CultureInfo.CurrentCulture)) &&
                    plan.Report.Settings.AnnealingC == projectTa, "Results use the entered batch Ta, alongside the unchanged earlier screening record");
                Check(uiRows.Count == 5 && uiRows.Count(r => r.Recommended) == 4 && ((Button)w.FindName("ExportButton")).IsEnabled,
                    "Six guided targets show five gene outcomes automatically before export, including a design failure");
                var family = uiRows.Single(r => r.Gene == alpha.GeneId);
                Check(family.Targets.ToHashSet().SetEquals([alpha.Id, isoform.Id]) && family.Recommended,
                    "Two transcripts mapped to the same gene share one recommendation and both source targets");
                grid.SelectedItem = family; Settle(w);
                Check(((FrameworkElement)w.FindName("RecommendedPanel")).IsVisible &&
                    ((ComboBox)w.FindName("SourceTargetBox")).Items.Count == 2 &&
                    ElementText(w, "ForwardStructureText") == family.ForwardStructure && ElementText(w, "ReverseStructureText") == family.ReverseStructure &&
                    ElementText(w, "ForwardEvidenceText") == family.ForwardEvidence && ElementText(w, "ReverseEvidenceText") == family.ReverseEvidence,
                    "Selecting the gene shows both source targets and both recommendation structures directly in the guide");
                var folded = uiRows.Single(r => r.Gene == foldTarget.Id);
                grid.SelectedItem = folded; grid.ScrollIntoView(folded); Settle(w);
                var nonemptyStructure = folded.ForwardStructure.Length > 0 ? "ForwardStructureText" : "ReverseStructureText";
                Check(folded.Recommended && (folded.ForwardStructure.Length > 0 || folded.ReverseStructure.Length > 0) &&
                    ((FrameworkElement)w.FindName(nonemptyStructure)).IsVisible && ElementText(w, nonemptyStructure).Contains('/'),
                    "The guide renders a real, nonempty hairpin pairing diagram for a recommended strand");
                CaptureViewport(w, work, "wizard-results.png");
                w.Width = 530; w.Height = 420; Settle(w);
                grid.ScrollIntoView(folded);
                var scroll = (ScrollViewer)w.FindName("DetailsScroll");
                var structure = (FrameworkElement)w.FindName(nonemptyStructure);
                structure.BringIntoView(); Settle(w);
                var viewport = Children<ScrollContentPresenter>(scroll).First();
                var diagram = structure.TransformToAncestor(viewport).TransformBounds(new Rect(structure.RenderSize));
                Check(diagram.Top >= -1 && diagram.Bottom <= viewport.ActualHeight + 1 && diagram.Height > 0 &&
                    ((Button)w.FindName("ViewButton")).IsVisible && ((Button)w.FindName("ExportButton")).IsVisible,
                    "At minimum size the complete hairpin diagram scrolls into view with result actions still available");
                CaptureViewport(w, work, "wizard-results-compact.png");
                var failed = uiRows.Single(r => r.Gene == bad.Id);
                grid.SelectedItem = failed; grid.ScrollIntoView(failed); Settle(w);
                Check(((FrameworkElement)w.FindName("ReasonPanel")).IsVisible &&
                    !((FrameworkElement)w.FindName("RecommendedPanel")).IsVisible && ElementText(w, "ReasonText") == failed.Reason &&
                    failed.Reason.Contains(vm.Runs.Last(r => r.Target.Id == bad.Id).Message),
                    "At compact size switching to a failed gene replaces the previous pair with the concrete failure reason");
                CaptureViewport(w, work, "wizard-results-failure.png");
                grid.SelectedItem = uiRows.Single(r => r.Gene == "UI-A"); Settle(w);
                Check(!((FrameworkElement)w.FindName("ReasonPanel")).IsVisible &&
                    ((FrameworkElement)w.FindName("RecommendedPanel")).IsVisible && !w.OwnedWindows.Cast<Window>().Any() &&
                    tablesBefore.SetEquals(Directory.GetFiles(work, "*.xlsx").Concat(Directory.GetFiles(work, "*.csv"))),
                    "Switching back to a recommendation leaves no stale failure, export window or output table");
                shown = vm.Runs.Last(r => r.Target.Id == "UI-A");
                Click((Button)w.FindName("ViewButton"));
            });
            Check(shown is not null && vm.SelectedRun == shown && vm.SelectedTarget?.Id == "UI-A" && vm.ResultsTabIndex == 0,
                "Viewing a guided result opens the exact run and candidate table in the original workbench");

            var known = fixture.Runs.First(r => r.AcceptedCount > 0).Candidates.First(c => c.Assessment.Accepted);
            var template = new SequenceTarget { Id = "Marker-template", Sequence = sequence };
            var shortTarget = new SequenceTarget { Id = "Short-template", Sequence = sequence[..40] };
            vm.Restore(new() { Targets = [template, shortTarget], AutoSpecificity = false });
            vm.SelectedTarget = template;
            void PickPurpose(Window window, PcrPurposePicker picker, int index, int start, int end)
            {
                var combo = (ComboBox)picker.FindName("PurposeBox");
                combo.IsDropDownOpen = true;
                Settle(window);
                Check(combo.IsDropDownOpen && !window.OwnedWindows.Cast<Window>().Any(w => w.IsVisible),
                    "Purpose selection opens a native drop-down on the current page");
                combo.SetCurrentValue(ComboBox.SelectedIndexProperty, index); combo.IsDropDownOpen = false;
                ((TextBox)picker.FindName("StartBox")).SetCurrentValue(TextBox.TextProperty, start.ToString());
                ((TextBox)picker.FindName("EndBox")).SetCurrentValue(TextBox.TextProperty, end.ToString());
                Settle(window);
                Check(((FrameworkElement)picker.FindName("RegionPanel")).IsVisible &&
                    ((FrameworkElement)picker.FindName("ProductPanel")).IsVisible == (index == 1),
                    "Only the selected purpose's editable parameters are shown inline");
                capture(window, index == 1 ? "pcr-identification.png" : "pcr-purpose.png");
            }
            var workbenchPicker = Children<PcrPurposePicker>(shell).Single();
            Check(!((FrameworkElement)workbenchPicker.FindName("RegionPanel")).IsVisible &&
                !((FrameworkElement)workbenchPicker.FindName("ProductPanel")).IsVisible, "Expression mode keeps the toolbar compact");
            PickPurpose(shell, workbenchPicker, 1, 280, 320);
            var endBox = (TextBox)workbenchPicker.FindName("EndBox");
            endBox.SetCurrentValue(TextBox.TextProperty, "200"); Settle(shell);
            Wait(vm.ConfigureSearchCommand.ExecuteAsync(null), dispatcher);
            Check(vm.Runs.Count == 0 && vm.Status.Contains("末位") && ((TextBlock)workbenchPicker.FindName("Problem")).IsVisible,
                "An invalid inline interval is shown and blocks a workbench design using the previous bounds");
            var draftProject = vm.Snapshot();
            Check(draftProject.RegionSettings.PcrGoal?.End == 320 && draftProject.PurposeDraft?.EndText == "200",
                "Manual project saving retains an invalid endpoint separately from the last valid interval");
            endBox.SetCurrentValue(TextBox.TextProperty, "320"); Settle(shell);
            Wait(vm.ConfigureSearchCommand.ExecuteAsync(null), dispatcher);
            var markerRun = vm.Runs.Single();
            Check(markerRun.AcceptedCount > 0 && markerRun.Candidates.All(c => c.Forward.End < 280 && c.Reverse.Start > 320 &&
                c.ProductLength is >= 150 and <= 800 && c.Assessment.Components.All(s => s.Metric != "gDNA")),
                "Workbench identification designs real amplicons spanning both sides of the selected marker under conventional PCR scoring");
            vm.PurposeInput.MinText = "";
            Check(Wait(vm.AutoSaveSelectionAsync(markerRun.Candidates[0], true), dispatcher),
                "Checking an existing candidate still saves while a purpose field is unfinished");
            var savedDraft = Wait(ProjectStore.LoadAsync(vm.ProjectPath), dispatcher);
            vm.Restore(savedDraft); Settle(shell);
            Check(vm.Runs.Single().Candidates[0].Selected && savedDraft.RegionSettings.PcrGoal is { Start: 280, End: 320, MarkerMinProduct: 150 }
                && vm.PurposeInput.MinText == "" && vm.PurposeInput.Problem.Contains("产物长度"),
                "Reopening restores the checked pair, last valid settings, unfinished product text and validation feedback");
            Wait(vm.ConfigureSearchCommand.ExecuteAsync(null), dispatcher);
            Check(vm.Runs.Count == 1 && vm.Status.Contains("产物长度"), "Reopened invalid purpose input cannot silently start a design");
            vm.PcrGoal = new(PcrPurpose.Identification, 1, 2);
            Check(vm.Snapshot().PurposeDraft is null, "Correcting purpose input removes the obsolete project draft");
            Wait(vm.ConfigureSearchCommand.ExecuteAsync(null), dispatcher);
            Check(vm.Runs.Last().State == "失败" && vm.Runs.Last().Message.Contains("侧翼"), "A marker at the template edge reports missing flanking sequence");
            OpenAnd(w =>
            {
                var picker = (PcrPurposePicker)w.FindName("WizardPurposePicker");
                PickPurpose(w, picker, 2, known.Forward.Start, known.Reverse.End);
                Click((Button)w.FindName("SelectAllButton"));
                var startBox = (TextBox)picker.FindName("StartBox");
                startBox.SetCurrentValue(TextBox.TextProperty, "abc"); Settle(w); Click((Button)w.FindName("NextButton"));
                Check(((FrameworkElement)w.FindName("InputPage")).IsVisible && ElementText(w, "Feedback").Contains("坐标") &&
                    vm.PcrGoal?.Purpose == PcrPurpose.Identification, "Invalid wizard edits block review and leave the project purpose unchanged");
                startBox.SetCurrentValue(TextBox.TextProperty, known.Forward.Start.ToString()); Settle(w);
                Click((Button)w.FindName("NextButton")); Click((Button)w.FindName("StartButton"));
                Pump(() => ((FrameworkElement)w.FindName("ResultPage")).IsVisible, dispatcher);
                Check(((DataGrid)w.FindName("ResultsGrid")).Items.Count == 2, "Cloning wizard keeps both a successful fragment and an invalid neighbor in the same batch");
                var finish = (Button)w.FindName("CloseButton");
                Pump(() => finish.IsEnabled && !vm.IsBusy, dispatcher);
                Click(finish);
            });
            var cloned = vm.Runs.Last(r => r.Target.Id == template.Id);
            Check(cloned.AcceptedCount > 0 && cloned.Candidates.All(c => c.Forward.Start == known.Forward.Start && c.Reverse.End == known.Reverse.End &&
                c.Amplicon == known.Amplicon && c.Assessment.Gdna.Level == "N/A" && c.Assessment.PolicyVersion == "conventional-PCR-1"),
                "Cloning fixes both requested native fragment boundaries and retains the exact target sequence");
            Check(vm.Runs.Last().Target.Id == shortTarget.Id && vm.Runs.Last().State == "失败" && vm.Runs.Last().Message.Contains("超出"),
                "An out-of-bounds cloning interval names the local failure without shifting its endpoints");
            var fullLength = known.Amplicon.Insert(known.Forward.Sequence.Length, sequence.Substring(70, 310));
            var whole = DesignWizardSession.Open(vm);
            whole.Goal = new(PcrPurpose.Cloning);
            whole.AddPaste("Whole-fragment", fullLength);
            var wholeReview = whole.Review().Single();
            Wait(whole.StartAsync(), dispatcher);
            var wholeRun = whole.Results.Single();
            Check(fullLength.Length > 200 && wholeRun.AcceptedCount > 0 && wholeRun.Candidates.All(c =>
                c.Forward.Start == 1 && c.Reverse.End == fullLength.Length && c.ProductLength == fullLength.Length &&
                c.Amplicon == fullLength && c.Assessment.PolicyVersion == "conventional-PCR-1") &&
                wholeReview.Product == $"{fullLength.Length}–{fullLength.Length} bp", "Blank cloning bounds amplify the complete long template beyond the qPCR product range");
            var limit = 200;
            var genome = Path.Combine(work, "whole-fragment.fa");
            File.WriteAllText(genome, $">Whole-fragment\n{fullLength}\n");
            var bindingEngine = new SpecificityEngine(EnginePaths.FromFolder(Path.Combine(root, "src", "QpcrPrimerStudio.Desktop", "bin", "Debug", "net10.0-windows", "tools")));
            var db = Wait(bindingEngine.BuildDatabaseAsync(genome, "Fragment reference", "基因组", work, CancellationToken.None), dispatcher);
            var checkedCandidate = wholeRun.Candidates.First();
            var coverage = Wait(bindingEngine.CheckAsync(checkedCandidate, wholeRun.Target,
                db, new(MaxProduct: limit), work, CancellationToken.None), dispatcher);
            Check(coverage.Status.Contains("不完整") && coverage.Evidence.Contains($"{fullLength.Length} bp") && coverage.Settings.MaxProduct == limit &&
                coverage.Products.Count == 0, "A database search shorter than the intended amplicon explains its limit without claiming specificity");
            var genomic = Wait(bindingEngine.CheckAsync(checkedCandidate, wholeRun.Target, db, new(MaxProduct: fullLength.Length),
                work, CancellationToken.None), dispatcher);
            Check(genomic.Products.Any(p => p.Expected && p.SubjectId == "Whole-fragment" && p.Start == 1 && p.End == fullLength.Length &&
                p.Mismatches == 0 && p.FirstPrimer == "F" && p.SecondPrimer == "R"), "Genome database recognizes the intended full-length PCR product by record, coordinates and orientation");
            var saved = Path.Combine(work, "purpose.qpcrproject"); var pcrProject = vm.Snapshot();
            Wait(ProjectStore.SaveAsync(saved, pcrProject), dispatcher);
            var restored = Wait(ProjectStore.LoadAsync(saved), dispatcher);
            Check(restored.RegionSettings.PcrGoal?.Purpose == PcrPurpose.Cloning && restored.Runs.First().RegionSettings.PcrGoal?.Purpose == PcrPurpose.Identification,
                "Current and historical PCR goals survive project reload independently");
            var csv = Path.Combine(work, "purpose.csv"); ResultExporter.Export(csv, restored, false);
            var exportedText = File.ReadAllText(csv);
            Check(exportedText.Contains("RequestedRegion") && exportedText.Contains("基因鉴定 PCR") && exportedText.Contains("基因克隆 PCR") &&
                exportedText.Contains($"克隆片段 {known.Forward.Start}–{known.Reverse.End}"), "Ordinary export retains design purpose and template coordinates");
        }
        finally
        {
            vm.Restore(new ProjectDocument());
            shell.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        return count;
    }
    private static string ElementText(Window w, string name) => w.FindName(name) switch
    {
        TextBlock block => block.Text,
        TextBox box => box.Text,
        _ => throw new InvalidOperationException($"Expected text control: {name}")
    };
    private static void CaptureViewport(Window w, string work, string filename)
    {
        // Render the HWND root at its own size, including ancestor clipping and window margins.
        var visual = (FrameworkElement)PresentationSource.FromVisual(w)!.RootVisual;
        var image = new RenderTargetBitmap((int)Math.Ceiling(visual.ActualWidth), (int)Math.Ceiling(visual.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        var output = new PngBitmapEncoder(); output.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(work, filename)); output.Save(stream);
    }
    private static bool ShowsEvidence(string metrics, string structure, HairpinEvidence evidence)
    {
        if (!evidence.HasStructure) return metrics.Contains("未预测到稳定发卡") && structure.Length == 0;
        return evidence.TmC is double tm && evidence.DeltaGKcal is double dg && metrics.Contains(tm.ToString("F1")) &&
            metrics.Contains(dg.ToString("F2")) && structure.Contains(evidence.PairingPattern) && structure.Contains(evidence.Sequence);
    }
    private static void CheckHairpinRejections(SmartExportPlan original, Action<bool,string> check)
    {
        const string gene = "Rejected-family";
        var project = new ProjectDocument();
        var report = new SmartExportReport { Genes = [new(gene, "", "", null, null, "", "", null, "未导出", "")] };
        var expectedReasons = new List<string>();
        foreach (var choice in original.Choices)
        {
            var prior = original.Project.Runs[choice.RunIndex];
            var c = SmartExportEngine.Candidate(original.Project, choice);
            var screen = prior.SmartExportScreening!;
            var evidence = screen.DecisionFor(c)!;
            var index = project.Runs.Count;
            // Exercise both risk rules independently without recomputing any structures.
            var f = evidence.Forward with { HasStructure = index == 0, TmC = 61, DeltaGKcal = -3 };
            var r = evidence.Reverse with { HasStructure = index == 1, TmC = 58, DeltaGKcal = -3, ThreePrimePaired = true };
            var rejected = HairpinScreeningEngine.Decide(c.Id, f, r, new());
            expectedReasons.Add(rejected.Reasons.Single());
            project.Runs.Add(new() { Target = prior.Target, State = "完成", Candidates = [c],
                SmartExportScreening = new() { Parameters = screen.Parameters, Decisions = [rejected] } });
            report.Targets.Add(new(gene, prior.Target.Id, index, 1, 0, 0, 1, 0, "全部触发高风险发卡排除条件。"));
        }
        var row = WizardGeneRow.From(new(project, [], report)).Single();
        check(!row.Recommended && row.CandidateCount == 2 && row.Summary.Contains("高风险发卡") && expectedReasons.All(row.Reason.Contains) &&
            report.Targets.All(t => row.Reason.Contains(t.Target)) && row.ForwardStructure.Length == 0 && row.ReverseStructure.Length == 0,
            "A gene excluded solely by hairpins lists both transcripts and each strand-specific temperature or 3′-end threshold decision");
    }
    private static void Click(Button b)
    {
        if (!b.IsEnabled) throw new InvalidOperationException("Disabled control: " + b.Name);
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, b));
    }
    private static void Settle(Window w)
    {
        w.UpdateLayout(); w.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle); w.UpdateLayout();
    }
    private static IEnumerable<T> Children<T>(DependencyObject node) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
        {
            var child = VisualTreeHelper.GetChild(node,i);
            if (child is T found) yield return found;
            foreach (var descendant in Children<T>(child)) yield return descendant;
        }
    }
    private static T Wait<T>(Task<T> task, Dispatcher d) { Pump(() => task.IsCompleted, d); return task.GetAwaiter().GetResult(); }
    private static void Wait(Task task, Dispatcher d) { Pump(() => task.IsCompleted, d); task.GetAwaiter().GetResult(); }
    private static void Pump(Func<bool> done, Dispatcher d)
    {
        if (done()) return;
        var until = DateTime.UtcNow.AddSeconds(60);
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(DispatcherPriority.Background, d) { Interval = TimeSpan.FromMilliseconds(20) };
        timer.Tick += (_, _) => { if (done() || DateTime.UtcNow >= until) frame.Continue = false; };
        timer.Start(); try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
        if (!done()) throw new TimeoutException("The wizard action did not reach the expected state.");
    }
}
