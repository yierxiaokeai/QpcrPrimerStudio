using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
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
        var alpha = new SequenceTarget { Id = "Wizard-A", Sequence = sequence, ParameterOverride = new() { MaxProduct = 180 } };
        var other = alpha with { Id = "Unrelated", ParameterOverride = null };
        var bad = alpha with { Id = "Wizard-short", Sequence = sequence[..45], ParameterOverride = new() { IncludedStart = 80, IncludedLength = 10 } };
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
            Check(review.Count == 3 && review.Any(r => r.Id == "Wizard-file" && r.Product == "80–200 bp"),
                "Mixed current and imported targets preview actual common and individual parameters");
            Wait(batch.StartAsync(), dispatcher);
            Check(batch.Results.Count == 3 && batch.Results.Count(r => r.AcceptedCount > 0) == 2 &&
                  batch.Results.Single(r => r.Target.Id == bad.Id).State == "失败" && vm.Targets.Count == 4,
                "One failed target stays local and each new selected sequence joins the project once");
            var plan = Wait(vm.PrepareWizardExportAsync(batch.Results), dispatcher) ?? throw new Exception(vm.Status);
            Check(plan.Report.Genes.Count == 3 && plan.Choices.Count == 2 && plan.Report.Genes.Single(g => g.Gene == bad.Id).Status == "未导出",
                "Guided smart export ranks only this design batch, explaining the failed member");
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
                var reviewGrid = (DataGrid)w.FindName("ReviewGrid");
                Check(reviewGrid.Columns[0].ActualWidth >= 95 && reviewGrid.Columns.Skip(1).All(c => c.ActualWidth >= 64),
                    "Review gives each effective parameter a readable column at compact width");
                capture(w, "wizard-review.png");
                Click((Button)w.FindName("BackButton")); w.UpdateLayout();
                Check(((FrameworkElement)w.FindName("InputPage")).IsVisible && vm.Targets.Count == originalCount,
                    "Returning from review preserves choices without running or committing templates");
                Click(next); Click((Button)w.FindName("StartButton"));
                Pump(() => ((FrameworkElement)w.FindName("ResultPage")).IsVisible, dispatcher);
                Settle(w);
                var grid = (DataGrid)w.FindName("ResultsGrid");
                Check(grid.Items.Count == 2 && ((Button)w.FindName("ExportButton")).IsEnabled,
                    "The actual result page provides both completed rows and scoped smart export");
                capture(w, "wizard-results.png");
                grid.SelectedIndex = 0;
                shown = vm.Runs.Last(r => r.Target.Id == "UI-A");
                Click((Button)w.FindName("ViewButton"));
            });
            Check(shown is not null && vm.SelectedRun == shown && vm.SelectedTarget?.Id == "UI-A" && vm.ResultsTabIndex == 0,
                "Viewing a guided result opens the exact run and candidate table in the original workbench");
        }
        finally
        {
            vm.Restore(new ProjectDocument());
            shell.Close();
            SynchronizationContext.SetSynchronizationContext(previous);
        }
        return count;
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
