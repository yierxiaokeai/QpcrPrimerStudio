using System.IO;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class SearchEntryUiChecks
{
    internal static int Run(MainWindow owner, string root, string work, ProjectDocument seed, Action<Window, string> capture)
    {
        var vm = new MainViewModel(Path.Combine(root, "src/QpcrPrimerStudio.Desktop/bin/Debug/net10.0-windows/tools"),
            Path.Combine(work, "search-entry-profile"));
        vm.Restore(new ProjectDocument { AutoSpecificity = false });
        var window = new MainWindow(vm) { Owner = owner, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        var previousContext = SynchronizationContext.Current;
        var dispatcher = window.Dispatcher;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
        var passed = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label + " · " + vm.Status);
            passed++; Console.WriteLine("PASS Search entry: " + label);
        }
        static void Click(Button b) => ((IInvokeProvider)new ButtonAutomationPeer(b).GetPattern(PatternInterface.Invoke)).Invoke();
        void Settle() { dispatcher.Invoke(DispatcherPriority.ApplicationIdle, () => { }); window.UpdateLayout(); }
        try
        {
            window.Show(); Settle();
            var tabs = (TabControl)window.FindName("WorkspaceTabs");
            var view = (WorkbenchView)((TabItem)tabs.Items[0]).Content;
            var list = (ListBox)window.FindName("TargetList");
            var name = (TextBox)view.FindName("TargetIdInput");
            var sequence = (TextBox)view.FindName("TargetSequenceInput");
            var search = (Button)view.FindName("DesignCurrentButton");
            var grid = (DataGrid)view.FindName("CandidateGrid");
            int Search(bool shouldOpen, bool shared = false)
            {
                var opened = 0;
                Exception? error = null;
                var timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(30) };
                timer.Tick += (_, _) =>
                {
                    var dialog = Application.Current.Windows.OfType<SearchCriteriaDialog>().FirstOrDefault(w => w.IsVisible);
                    if (dialog is null) return;
                    try
                    {
                        if (!shouldOpen) { opened++; dialog.Close(); return; }
                        if (++opened != 1) throw new InvalidOperationException("Search conditions were not accepted: " + ((TextBlock)dialog.FindName("Feedback")).Text);
                        ((SearchCriteriaModel)dialog.DataContext).ApplyToWholeProject = shared;
                        Click((Button)dialog.FindName("StartSearchButton"));
                    }
                    catch (Exception ex) { error = ex; dialog.Close(); }
                };
                timer.Start();
                try
                {
                    if (!search.IsVisible || !search.IsEnabled) throw new InvalidOperationException("Search is unavailable on the workbench: " + vm.Status);
                    Click(search);
                    Settle();
                    if (vm.ConfigureSearchCommand.ExecutionTask is { IsCompleted: false } task)
                    {
                        var frame = new DispatcherFrame();
                        var timeout = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromSeconds(40) };
                        timeout.Tick += (_, _) => frame.Continue = false;
                        task.GetAwaiter().OnCompleted(() => frame.Continue = false);
                        timeout.Start();
                        try { Dispatcher.PushFrame(frame); } finally { timeout.Stop(); }
                        if (!task.IsCompleted) throw new TimeoutException("Workbench search did not finish: " + vm.Status);
                        task.GetAwaiter().GetResult();
                    }
                    Settle();
                    if (error is not null) throw error;
                    return opened;
                }
                finally { timer.Stop(); }
            }

            var firstSequence = seed.Runs.First(r => r.Candidates.Count > 0).Target.Sequence;
            Click((Button)window.FindName("AddSequenceButton")); Settle();
            name.Text = "target_1"; sequence.Text = firstSequence; Settle();
            Check(Search(true) == 1 && vm.Runs.Count == 1 && vm.Candidates.Count > 0 && grid.Items.Count > 0 &&
                vm.SelectedTarget?.Id == "target_1" && ReferenceEquals(list.SelectedItem, vm.SelectedTarget),
                "A new target reaches Search, the conditions dialog, and actual engine results in the visible candidate table");
            var first = vm.Runs[0];
            var firstIds = first.Candidates.Select(c => c.Id).ToArray();
            Check(Search(true, shared: true) == 1 && vm.Runs.Count == 2 && vm.SelectedRun == vm.Runs[1] &&
                vm.Targets.Count == 1 && ReferenceEquals(list.SelectedItem, vm.Targets[0]) &&
                vm.SelectedTarget?.Id == "target_1" && vm.Candidates.Count > 0 && firstIds.SequenceEqual(vm.Runs[0].Candidates.Select(c => c.Id)),
                "Repeating a search with project-shared parameters retains the selected target and previous results");

            Click((Button)window.FindName("AddSequenceButton")); Settle();
            Check(vm.SelectedTarget is null && name.Text != "target_1" && sequence.Text.Length == 0, "After repeat searches, Add sequence opens an empty draft with an unused ID");
            name.Text = "target_1"; sequence.Text = firstSequence + "ACGT"; vm.ManualForward = "ACG"; Settle();
            vm.Restore(vm.Snapshot()); Settle();
            var feedback = (TextBlock)view.FindName("TargetIdFeedback");
            var suggest = (Button)view.FindName("UseSuggestedTargetIdButton");
            Check(Search(false) == 0 && vm.Runs.Count == 2 && vm.SelectedTarget is null && feedback.IsVisible &&
                feedback.Text.Contains("target_1") && suggest.IsVisible && suggest.IsEnabled && sequence.Text == firstSequence + "ACGT",
                "A conflicting unassigned draft gets an actionable explanation before the search dialog, without starting a run");
            capture(window, "search-id-conflict.png");
            Click(suggest); Settle();
            var newId = name.Text;
            Check(newId.Length > 0 && newId != "target_1" && vm.Targets.Count == 1 && vm.Runs.Count == 2 &&
                sequence.Text == firstSequence + "ACGT" && vm.ManualForward == "ACG" && !feedback.IsVisible,
                "One click resolves the name while keeping the draft sequence and primer, without launching a search");
            Check(Search(true) == 1 && vm.Runs.Count == 3 && vm.Targets.Count == 2 && vm.SelectedRun == vm.Runs[2] &&
                vm.SelectedTarget?.Id == newId && ReferenceEquals(list.SelectedItem, vm.SelectedTarget) &&
                vm.Targets.Single(t => t.Id == "target_1").Sequence == firstSequence && firstIds.SequenceEqual(vm.Runs[0].Candidates.Select(c => c.Id)) &&
                vm.Candidates.Count > 0 && vm.Candidates.All(c => c.TargetId == newId) && grid.Items.Count > 0,
                "Search after renaming returns candidates for the new target and keeps the original target and its history");
            capture(window, "search-recovered-results.png");
            CheckCloningEntry(window, view, vm, seed, () => Search(false), Settle, Check, capture);
            return passed;
        }
        finally { vm.Restore(new ProjectDocument()); window.Close(); SynchronizationContext.SetSynchronizationContext(previousContext); }
    }

    private static void CheckCloningEntry(MainWindow window, WorkbenchView view, MainViewModel vm, ProjectDocument seed,
        Func<int> directSearch, Action settle, Action<bool, string> check, Action<Window, string> capture)
    {
        var source = seed.Runs.First(r => r.AcceptedCount > 0);
        var known = source.Candidates.First(c => c.Assessment.Accepted);
        var full = known.Amplicon.Insert(known.Forward.Sequence.Length, source.Target.Sequence.Substring(70, 310));
        var whole = new SequenceTarget { Id = "whole-fragment", Sequence = full };
        var region = new SequenceTarget { Id = "interval", Sequence = source.Target.Sequence };
        var noPair = new SequenceTarget { Id = "without-pair", Sequence = new string('A', 100) };
        vm.Restore(new ProjectDocument { Targets = [whole, region, noPair], AutoSpecificity = false });
        settle();
        var list = (ListBox)window.FindName("TargetList");
        var picker = Descendants<PcrPurposePicker>(view).Single();
        var combo = (ComboBox)picker.FindName("PurposeBox");
        var start = (TextBox)picker.FindName("StartBox");
        var end = (TextBox)picker.FindName("EndBox");
        var grid = (DataGrid)view.FindName("CandidateGrid");
        var context = (TextBlock)view.FindName("ResultContextText");
        var attempt = (TextBlock)view.FindName("SearchAttemptFeedback");
        void Bounds(string first, string last)
        {
            start.SetCurrentValue(TextBox.TextProperty, first);
            end.SetCurrentValue(TextBox.TextProperty, last);
            settle();
        }
        bool ExactResults(SequenceTarget target, int left, int right) => vm.SelectedTarget?.Id == target.Id &&
            vm.SelectedRun is { AcceptedCount: > 0 } run && run.Target.Id == target.Id &&
            run.RegionSettings.PcrGoal?.Purpose == PcrPurpose.Cloning && grid.Items.Count == run.Candidates.Count &&
            context.IsVisible && context.Text.Contains("克隆") && context.Text.Contains($"{left}–{right}") && !attempt.IsVisible &&
            run.Candidates.All(c => c.Forward.Start == left && c.Reverse.End == right &&
                c.ProductLength == right - left + 1 && c.Amplicon == target.Sequence[(left - 1)..right]);

        combo.SetCurrentValue(ComboBox.SelectedIndexProperty, 2); settle();
        Bounds("", "");
        check(directSearch() == 0 && vm.Runs.Count == 1 && ExactResults(whole, 1, whole.Sequence.Length),
            "The cloning workbench searches the whole template with blank endpoints and shows the exact full-length products");
        list.SelectedItem = region; settle();
        Bounds(known.Forward.Start.ToString(), known.Reverse.End.ToString());
        check(directSearch() == 0 && vm.Runs.Count == 2 && ExactResults(region, known.Forward.Start, known.Reverse.End),
            "Workbench cloning directly returns candidates whose positions, product lengths and sequences match the requested interval");
        capture(window, "search-clone-interval.png");
        var prior = vm.SelectedRun;
        Bounds("abc", known.Reverse.End.ToString());
        check(directSearch() == 0 && vm.Runs.Count == 2 && vm.SelectedRun == prior && grid.Items.Count > 0 &&
            ((TextBlock)picker.FindName("Problem")).IsVisible && attempt.IsVisible &&
            attempt.Text.Contains("整数") && attempt.Text.Contains("此前"),
            "An invalid coordinate identifies the input error and labels the earlier candidates beside the table without creating a run");
        Bounds("1", (region.Sequence.Length + 1).ToString());
        check(directSearch() == 0 && vm.Runs.Count == 3 && grid.Items.Count == 0 && vm.SelectedCandidate is null &&
            context.IsVisible && context.Text.Contains("超出") && context.Text.Contains($"1–{region.Sequence.Length}") && !attempt.IsVisible,
            "An out-of-bounds clone interval shows the reason on the workbench and clears the previous candidate table");
        capture(window, "search-clone-bounds.png");
        list.SelectedItem = noPair; settle(); Bounds("", "");
        check(directSearch() == 0 && vm.SelectedRun?.Target.Id == noPair.Id && vm.SelectedRun.State == "无候选" &&
            grid.Items.Count == 0 && context.IsVisible && context.Text.Contains("固定两端") && context.Text.Contains("正向：") &&
            context.Text.Contains("反向：") && context.Text.Contains("GC 含量") &&
            vm.SelectedRun.Message.Contains("GC content failed") && !context.Text.Contains("超出当前模板") && !attempt.IsVisible,
            "A valid cloning range with no engine pair displays both primer directions and the observed GC restriction in the current view");
        capture(window, "search-clone-no-pair.png");
        var previousRuns = vm.Runs.Count;
        ((IInvokeProvider)new ButtonAutomationPeer((Button)window.FindName("AddSequenceButton")).GetPattern(PatternInterface.Invoke)).Invoke();
        settle();
        ((TextBox)view.FindName("TargetIdInput")).SetCurrentValue(TextBox.TextProperty, whole.Id);
        ((TextBox)view.FindName("TargetSequenceInput")).SetCurrentValue(TextBox.TextProperty, full);
        settle();
        check(directSearch() == 0 && vm.Runs.Count == previousRuns && grid.Items.Count == 0 &&
            ((TextBlock)view.FindName("TargetIdFeedback")).IsVisible && ((Button)view.FindName("UseSuggestedTargetIdButton")).IsVisible,
            "Cloning refuses a duplicate unsaved target name and gives an inline recovery action without changing prior runs");
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T result) yield return result;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }
}
