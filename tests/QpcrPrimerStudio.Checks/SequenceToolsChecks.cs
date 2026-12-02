using QpcrPrimerStudio.Core;
using QpcrPrimerStudio.Desktop;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

internal static class SequenceToolsChecks
{
    public static int Run(MainWindow owner, Action<Window, string> capture)
    {
        int passed = 0;
        void Check(bool value, string label)
        {
            if (!value) throw new InvalidOperationException(label);
            passed++; Console.WriteLine("PASS Sequence tools: " + label);
        }
        var frames = new[] { 1, 2, 3, -1, -2, -3 };
        // ATGGCTTAAC → reverse complement GTTAAGCCAT.
        var expected = new[] { "MA*", "WLN", "GL", "VKP", "LSH", "*A" };
        Check(frames.Select(f => SequenceTools.Translate("ATGGCTTAAC", f).Protein).SequenceEqual(expected),
            "all three frames on both strands translate in the chosen 5′ direction");
        var ambiguous = SequenceTools.Translate("gcn TAR TAN nnn A", 1);
        Check(ambiguous is { Protein: "A*XX", Stops: 1, Unknowns: 2, TrailingBases: 1 },
            "degenerate codons distinguish a unique amino acid, certain stop, unresolved amino acid, and trailing base");
        Check(SequenceTools.Translate("AT", 3).Protein == "" && SequenceTools.Translate("ATGTAGGCT", 1).Protein == "M*A",
            "short offsets yield no codons; an internal stop does not discard downstream residues");
        var f = SequenceFiles.OrientFastaText(">one first\nACGA\n>two second\nATCC", SequenceOrientation.ReverseComplement);
        Check(f == ">one first\nTCGT\n>two second\nGGAT", "each FASTA record retains its full header and record order");
        var multi = new TextBox { AcceptsReturn = true };
        SequencePaste.SetKind(multi, SequencePasteKind.Fasta);
        SequencePaste.Insert(multi, ">one\r\nAATC\r\n>two\r\nAACC", SequenceOrientation.Reverse);
        Check(multi.Text.Replace("\r\n", "\n") == ">one\nCTAA\n>two\nCCAA" && multi.CaretIndex == multi.Text.Length,
            "pasting multiple records places the caret after the normalized line breaks");
        var box = new TextBox { Text = "AACCTT" };
        SequencePaste.SetKind(box, SequencePasteKind.Primer);
        var editor = new Window { Owner = owner, Content = box, ShowActivated = false, ShowInTaskbar = false,
            Width = 300, Height = 100, Left = -20000, Top = -20000 };
        editor.Show();
        try
        {
            editor.UpdateLayout(); box.Focus(); box.Select(2, 2);
            SequencePaste.Insert(box, "a cg", SequenceOrientation.Reverse);
            Check(box.Text == "AAGCATT" && box.CaretIndex == 5, "transformed clipboard text replaces exactly the selected interval");
            Check(box.Undo() && box.Text == "AACCTT", "directional paste is one undo operation");
            box.Select(2, 0);
            SequencePaste.Insert(box, "ACG", SequenceOrientation.Complement);
            Check(box.Text == "AATGCCCTT", "complement is inserted at the caret without reversing characters");
            var before = box.Text; box.Select(1, 3);
            try { SequencePaste.Insert(box, "NN", SequenceOrientation.ReverseComplement); }
            catch (ArgumentException) { }
            Check(box.Text == before && box.SelectionStart == 1 && box.SelectionLength == 3, "invalid primer paste keeps original text and selection");
        }
        finally { editor.Close(); }
        Check(SequenceTools.Orient("a ryk", SequenceOrientation.ReverseComplement) == "MRYT",
            "IUPAC symbols are reverse-complemented for template input");

        var tabs = (TabControl)owner.FindName("WorkspaceTabs");
        var workspace = (WorkbenchView)((TabItem)tabs.Items[0]).Content;
        var vm = (MainViewModel)owner.DataContext;
        var original = vm.TemplateText; var priorTab = tabs.SelectedIndex;
        var priorInput = vm.InputTabIndex; var priorExpanded = vm.InputExpanded;
        try
        {
            tabs.SelectedIndex = 0; vm.InputExpanded = true; vm.InputTabIndex = 0;
            vm.TemplateText = "CCATGGCTTAACGG"; owner.UpdateLayout();
            var template = (TextBox)workspace.FindName("TargetSequenceInput"); template.Select(2, 10);
            var commands = template.ContextMenu!.Items.OfType<MenuItem>().ToList();
            Check(commands.Count(i => i.Tag is SequenceOrientation) == 3 && commands.Any(i => i.Command == ApplicationCommands.Paste) &&
                commands.Any(i => i.Header?.ToString()?.Contains("Forward") == true),
                "the live template menu retains normal paste and manual primer selection alongside all three paste orientations");
            Exception? error = null;
            owner.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () =>
            {
                var dialog = owner.OwnedWindows.OfType<TranslationWindow>().Single();
                try
                {
                    var aa = (TextBox)dialog.FindName("Protein"); var frame = (ComboBox)dialog.FindName("ReadingFrame");
                    Check(aa.Text == "MA*" && ((TextBlock)dialog.FindName("Scope")).Text.Contains("3–12"),
                        "the toolbar translates the selected template coordinates and displays the stop");
                    frame.SelectedIndex = 3;
                    Check(aa.Text == "VKP" && aa.IsReadOnly && ((Button)dialog.FindName("CopyButton")).IsEnabled,
                        "switching to reverse strand immediately updates the copyable result");
                    frame.SelectedIndex = 0; capture(dialog, "translation-result.png");
                }
                catch (Exception ex) { error = ex; }
                finally { dialog.Close(); }
            });
            ((Button)workspace.FindName("TranslateTemplateButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            if (error is not null) throw error;
            Check(vm.TemplateText == "CCATGGCTTAACGG", "viewing and switching frames leaves the DNA draft intact");

            void ChooseOnPaste(TextBox target, string input, string button, string? replacement, bool snapshot = false, bool repeat = false)
            {
                var initial = (target.Text, target.SelectionStart, target.SelectionLength);
                var window = Window.GetWindow(target);
                var count = 0;
                Exception? failure = null;
                var returned = false;
                var timer = new DispatcherTimer(DispatcherPriority.Background, target.Dispatcher) { Interval = TimeSpan.FromMilliseconds(15) };
                timer.Tick += (_, _) =>
                {
                    foreach (var dialog in window.OwnedWindows.OfType<PasteDirectionWindow>().Where(w => w.IsVisible).ToArray())
                    {
                        try
                        {
                            count++;
                            if (!returned || initial != (target.Text, target.SelectionStart, target.SelectionLength))
                                throw new InvalidOperationException("The direction picker must open after the native paste returns, with the selection intact.");
                            if (count == 1 && snapshot) capture(dialog, "paste-direction.png");
                            if (count > 1 || button == "CancelPaste") dialog.Close();
                            else ((Button)dialog.FindName(button)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        }
                        catch (Exception ex) { failure = ex; dialog.Close(); }
                    }
                };
                timer.Start();
                try
                {
                    var accepted = PasteOnEditor(target, input);
                    if (repeat) accepted |= PasteOnEditor(target, input);
                    returned = true;
                    Check(!accepted && !window.OwnedWindows.OfType<PasteDirectionWindow>().Any(w => w.IsVisible) &&
                        initial == (target.Text, target.SelectionStart, target.SelectionLength),
                        $"native {SequencePaste.GetKind(target)} paste returns with no modal or mutation");
                    target.Dispatcher.Invoke(DispatcherPriority.SystemIdle, () => { });
                }
                finally { timer.Stop(); }
                if (failure is not null) throw failure;
                Check(count == 1, $"exactly one {SequencePaste.GetKind(target)} picker for {button}");
                if (replacement is null)
                {
                    Check(initial == (target.Text, target.SelectionStart, target.SelectionLength), "cancel keeps the original text and selection");
                    return;
                }
                static string Lines(string s) => s.Replace("\r\n", "\n");
                var prefix = initial.Text[..initial.SelectionStart];
                var suffix = initial.Text[(initial.SelectionStart + initial.SelectionLength)..];
                Check(Lines(target.Text) == Lines(prefix + replacement + suffix) && target.SelectionLength == 0 &&
                    Lines(target.Text[..target.CaretIndex]) == Lines(prefix + replacement), $"{button} inserts at the selection and places the caret after the pasted sequence");
                Check(target.Undo() && target.Text == initial.Text, $"{button} is one undoable edit");
            }
            template.Focus(); template.Select(2, 5);
            ChooseOnPaste(template, "a cg\r\nry", "CancelPaste", null, repeat: true);
            ChooseOnPaste(template, "a cg\r\nry", "AsIs", "a cg\r\nry", snapshot: true);
            vm.InputTabIndex = 1; owner.UpdateLayout();
            var forward = (TextBox)workspace.FindName("ForwardEditor");
            var reverse = (TextBox)workspace.FindName("ReverseEditor");
            forward.Focus(); forward.SelectAll(); ChooseOnPaste(forward, "ACG", "Reverse", "GCA");
            reverse.Focus(); reverse.SelectAll(); ChooseOnPaste(reverse, "ACG", "Complement", "TGC");
            var batch = new DesignWizardWindow(vm) { Owner = owner };
            batch.Show();
            try
            {
                var bulkBox = (TextBox)batch.FindName("PasteText");
                bulkBox.Focus(); ChooseOnPaste(bulkBox, ">one first\nACGA\n>two second\nATCC", "ReverseComplement", f);
            }
            finally { batch.Close(); }
        }
        finally { vm.TemplateText = original; tabs.SelectedIndex = priorTab; vm.InputTabIndex = priorInput; vm.InputExpanded = priorExpanded; }
        PasteHoverChecks.Run(owner, capture, Check);
        return passed;
    }

    // Same edit transaction and _DoPaste path as WPF's Ctrl+V / ApplicationCommands.Paste.
    // Supply only the test data object so that the user's clipboard is never opened.
    private static bool PasteOnEditor(TextBox box, string text)
    {
        const System.Reflection.BindingFlags instance = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
        var assembly = typeof(TextBox).Assembly;
        var editorProperty = typeof(System.Windows.Controls.Primitives.TextBoxBase).GetProperty("TextEditor", instance)!;
        var editor = editorProperty.GetValue(box)!;
        var selection = editorProperty.PropertyType.GetProperty("Selection", instance)!.GetValue(editor);
        var changeBlock = assembly.GetType("System.Windows.Documents.ITextRange", true)!.GetMethod("DeclareChangeBlock", Type.EmptyTypes)!;
        var paste = assembly.GetType("System.Windows.Documents.TextEditorCopyPaste", true)!.GetMethod("_DoPaste",
            System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)!;
        using var change = (IDisposable)changeBlock.Invoke(selection, null)!;
        return (bool)paste.Invoke(null, [editor, new DataObject(DataFormats.UnicodeText, text), false])!;
    }
}
