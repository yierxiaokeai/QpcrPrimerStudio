using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;

internal static class PrimerDraftUiChecks
{
    public static int Run(MainWindow owner, string root, string work, ProjectDocument project, Action<Window,string> capture)
    {
        var seed = project.Runs.First(r => r.Candidates.Any(c => c.Forward.Sequence.Length > 15));
        var run = System.Text.Json.JsonSerializer.Deserialize<TargetRun>(System.Text.Json.JsonSerializer.Serialize(seed))!;
        var candidate = run.Candidates.First(c => c.Forward.Sequence.Length > 15);
        var original = candidate.Forward.Sequence;
        var vm = new MainViewModel(Path.Combine(root, "src/QpcrPrimerStudio.Desktop/bin/Debug/net10.0-windows/tools"),
            Path.Combine(work, "primer-draft-ui"));
        vm.Restore(new() { Targets = [run.Target], Runs = [run], Parameters = run.UsedParameters ?? new(), AutoSpecificity = false });
        var window = new MainWindow(vm) { Owner = owner, Width = 1160, Height = 760, ShowInTaskbar = false, ShowActivated = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
        var count = 0;
        void Check(bool ok, string label) { if (!ok) throw new InvalidOperationException(label); count++; Console.WriteLine("PASS Editor: " + label); }
        void Finish(Task task)
        {
            var frame = new DispatcherFrame();
            task.GetAwaiter().OnCompleted(() => frame.Continue = false);
            Dispatcher.PushFrame(frame); task.GetAwaiter().GetResult(); window.UpdateLayout();
        }
        var prior = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(window.Dispatcher));
        try
        {
            window.Show(); vm.SelectedCandidate = candidate; vm.LoadManualCommand.Execute(null); window.UpdateLayout();
            var view = FindWorkbench(window) ?? throw new InvalidOperationException("Workbench not found.");
            var forward = (TextBox)view.FindName("ForwardEditor");
            var label = (TextBlock)view.FindName("ForwardDraftMetricsText");
            var result = (TextBlock)view.FindName("DraftScoreTextBlock");
            Check(forward.IsVisible && forward.Text == original, "The candidate loads into the Forward editor");
            forward.Select(0,1); forward.SelectedText = ""; window.UpdateLayout();
            var trimmed = original[1..];
            var expectedGc = 100d * trimmed.Count(c => c is 'C' or 'G') / trimmed.Length;
            Check(vm.ManualForward == trimmed && label.Text.Contains($"{trimmed.Length} nt") && label.Text.Contains("-1 nt") &&
                  label.Text.Contains($"GC {expectedGc:F1}%") && !label.Text.Contains("Tm"), "Deleting a base immediately reports the new length, delta and GC");
            var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer((Button)view.FindName("AnalyzeDraftButton"));
            ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
            var timeout = DateTime.UtcNow.AddSeconds(40);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background, window.Dispatcher) { Interval = TimeSpan.FromMilliseconds(35) };
            timer.Tick += (_, _) => { if (vm.DraftScoreText.Length != 0 || DateTime.UtcNow >= timeout) frame.Continue = false; };
            timer.Start(); try { Dispatcher.PushFrame(frame); } finally { timer.Stop(); }
            window.UpdateLayout();
            Check(result.IsVisible && result.Text.Contains("草稿评分") && label.Text.Contains("发卡 Tm") &&
                vm.Runs.Count == 1 && candidate.Forward.Sequence == original, "Current pair score and temperatures appear in place without saving a candidate revision: " + vm.Status);
            capture(window, "primer-draft-analysis.png");
            forward.Select(0,1); forward.SelectedText = ""; window.UpdateLayout();
            Check(!result.IsVisible && !label.Text.Contains("Tm") && vm.EditorAnalysisText == "", "The next edit clears the previous score and thermal result");
            var initialCount = run.Candidates.Count;
            var originalRanks = run.Candidates.Select(c => (c.Id, c.Rank)).ToArray();
            candidate.Selected = true;
            forward.Text = trimmed;
            void AddFromEditor()
            {
                window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, () => { }); window.UpdateLayout();
                var add = (Button)view.FindName("AddCandidateButton");
                if (!add.IsVisible || !add.IsEnabled || !ReferenceEquals(view.DataContext, vm))
                    throw new InvalidOperationException($"Add button in active editor: visible={add.IsVisible}, enabled={add.IsEnabled}, canExecute={add.Command?.CanExecute(null)}, busy={vm.IsBusy}, inputTab={vm.InputTabIndex}, expanded={vm.InputExpanded}.");
                var peer = new System.Windows.Automation.Peers.ButtonAutomationPeer(add);
                ((System.Windows.Automation.Provider.IInvokeProvider)peer.GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)).Invoke();
                window.Dispatcher.Invoke(DispatcherPriority.Background, () => { });
                Finish(vm.EvaluateCommand.ExecutionTask!);
            }
            AddFromEditor();
            var revision = vm.SelectedCandidate!;
            Check(vm.Runs.Count == 1 && vm.Candidates.Count == initialCount + 1 && vm.Candidates.Contains(candidate) && candidate.Selected &&
                revision.Origin == CandidateOrigin.Edited && revision.ParentCandidateId == candidate.Id && revision.Forward.Sequence == trimmed &&
                originalRanks.SequenceEqual(vm.Candidates.Take(initialCount).Select(c => (c.Id, c.Rank))), "Edited pair is selected alongside original candidates without replacing ranks or checkmarks: " + vm.Status);
            vm.StartManualPairCommand.Execute(null); window.UpdateLayout();
            forward.Text = original; ((TextBox)view.FindName("ReverseEditor")).Text = candidate.Reverse.Sequence;
            AddFromEditor();
            var manual = vm.SelectedCandidate!;
            Check(vm.Candidates.Count == initialCount + 2 && manual.Origin == CandidateOrigin.Manual && manual.ParentCandidateId is null &&
                candidate.Origin == CandidateOrigin.Automatic && manual.Forward.Sequence == candidate.Forward.Sequence && manual.Id != candidate.Id && !manual.Selected,
                "Independently entering an identical pair retains a distinct manual origin");
            var grid = (DataGrid)view.FindName("CandidateGrid");
            window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, () => { }); window.UpdateLayout();
            var selectedRow = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(manual)!;
            var rowTop = selectedRow.TranslatePoint(new Point(0, 0), grid).Y;
            Check(grid.SelectedItem == manual && selectedRow.IsVisible && rowTop >= 0 && rowTop < grid.ActualHeight,
                "Newly added manual pair is selected and visible without scrolling");
            void ActiveWorkbench()
            {
                window.Dispatcher.Invoke(DispatcherPriority.ContextIdle, () => { }); window.UpdateLayout();
                view = FindWorkbench(window) ?? throw new InvalidOperationException("Active workbench is missing after theme change.");
                grid = (DataGrid)view.FindName("CandidateGrid");
                forward = (TextBox)view.FindName("ForwardEditor");
            }
            void InspectOrigins()
            {
                var colors = new HashSet<Color>();
                foreach (var item in new[] { candidate, revision, manual })
                {
                    grid.SelectedItem = item; grid.ScrollIntoView(item); window.UpdateLayout();
                    var row = (DataGridRow)grid.ItemContainerGenerator.ContainerFromItem(item)!;
                    var badges = Descendants<Border>(row).Where(b => b.Name == "OriginBadge").ToArray();
                    Check(badges.Length == 1 && ((TextBlock)badges[0].Child).Text == item.OriginLabel &&
                        colors.Add(((SolidColorBrush)badges[0].Background).Color) &&
                        ((SolidColorBrush)((TextBlock)badges[0].Child).Foreground).Color != ((SolidColorBrush)badges[0].Background).Color,
                        $"Selected {item.OriginLabel} label uses its own foreground and source color");
                }
            }
            InspectOrigins(); capture(window, "primer-candidate-origins.png");
            vm.ToggleThemeCommand.Execute(null);
            try { ActiveWorkbench(); InspectOrigins(); capture(window, "primer-candidate-origins-dark.png"); }
            finally { vm.ToggleThemeCommand.Execute(null); ActiveWorkbench(); }
            vm.StartManualPairCommand.Execute(null); window.UpdateLayout();
            ActiveWorkbench();
            forward.Text = new string('A', 19); ((TextBox)view.FindName("ReverseEditor")).Text = candidate.Reverse.Sequence;
            AddFromEditor();
            Check(vm.Runs.Count == 1 && vm.Candidates.Count == initialCount + 2 && vm.Status.Contains("未加入候选表"), "Unmatched input leaves the comparison table and original selections intact");
            var asked = false;
            Check(!vm.TryStartManualPair(() => { asked = true; return false; }) && asked && vm.ManualForward == new string('A', 19),
                "Cancelling the discard confirmation preserves unsaved input");
            Check(vm.TryStartManualPair(() => true) && vm.ManualForward.Length == 0 && vm.ManualReverse.Length == 0 && vm.Candidates.Count == initialCount + 2,
                "Confirmed new pair clears the editors only");
            var savedPath = Path.Combine(work, "candidate-origins.qpcrproject");
            Finish(ProjectStore.SaveAsync(savedPath, vm.Snapshot()));
            var reopen = ProjectStore.LoadAsync(savedPath); Finish(reopen); vm.Restore(reopen.Result);
            Check(vm.Candidates.Any(c => c.Id == manual.Id && c.Origin == CandidateOrigin.Manual && c.ParentCandidateId is null) &&
                vm.Candidates.Any(c => c.Id == revision.Id && c.Origin == CandidateOrigin.Edited && c.ParentCandidateId == candidate.Id) &&
                vm.Candidates.Any(c => c.Id == candidate.Id && c.Selected && c.Origin == CandidateOrigin.Automatic),
                "Reopened project restores all three source types, original checkmarks, and revision lineage");
        }
        finally { vm.Restore(new ProjectDocument()); window.Close(); SynchronizationContext.SetSynchronizationContext(prior); }
        return count;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) yield return found;
            foreach (var item in Descendants<T>(child)) yield return item;
        }
    }

    private static WorkbenchView? FindWorkbench(DependencyObject parent)
    {
        if (parent is WorkbenchView v) return v;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            if (FindWorkbench(VisualTreeHelper.GetChild(parent, i)) is { } child) return child;
        return null;
    }
}
