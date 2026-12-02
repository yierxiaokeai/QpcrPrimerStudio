using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public enum SequencePasteKind { None, Template, Primer, Fasta }

public static class SequencePaste
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.RegisterAttached("Kind",
        typeof(SequencePasteKind), typeof(SequencePaste), new PropertyMetadata(SequencePasteKind.None, KindChanged));
    private static readonly DependencyProperty PastePendingProperty = DependencyProperty.RegisterAttached("PastePending",
        typeof(bool), typeof(SequencePaste), new PropertyMetadata(false));
    public static void SetKind(TextBox box, SequencePasteKind value) => box.SetValue(KindProperty, value);
    public static SequencePasteKind GetKind(TextBox box) => (SequencePasteKind)box.GetValue(KindProperty);

    private static void KindChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
    {
        if (o is not TextBox box) return;
        box.Loaded -= Loaded;
        DataObject.RemovePastingHandler(box, ChoosePasteDirection);
        if ((SequencePasteKind)e.NewValue == SequencePasteKind.None) return;
        box.Loaded += Loaded;
        DataObject.AddPastingHandler(box, ChoosePasteDirection);
        if (box.IsLoaded) AddMenu(box);
    }

    private static void ChoosePasteDirection(object sender, DataObjectPastingEventArgs e)
    {
        var box = (TextBox)sender;
        if (e.IsDragDrop || box.IsReadOnly || !box.IsEnabled) return;
        // WPF raises Pasting inside a text change block. Opening a modal window here re-enters its dispatcher.
        e.CancelCommand();
        if (Window.GetWindow(box) is not { } owner || (bool)owner.GetValue(PastePendingProperty)) return;
        string? text;
        try
        {
            text = e.DataObject.GetData(DataFormats.UnicodeText) as string
                ?? e.DataObject.GetData(DataFormats.Text) as string;
        }
        catch (Exception ex) when (IsPasteError(ex))
        {
            QueuePasteUI(owner, () => ShowPasteError(box, ex));
            return;
        }
        if (string.IsNullOrEmpty(text)) return;
        var initialText = box.Text;
        var context = box.DataContext;
        var start = box.SelectionStart;
        var length = box.SelectionLength;
        bool SameInput() => box.IsVisible && box.IsEnabled && !box.IsReadOnly && Window.GetWindow(box) == owner
            && ReferenceEquals(context, box.DataContext) && box.Text == initialText && box.SelectionStart == start && box.SelectionLength == length;

        QueuePasteUI(owner, () =>
        {
            try
            {
                if (!SameInput()) return;
                var chooser = new PasteDirectionWindow(GetKind(box)) { Owner = owner };
                if (chooser.ShowDialog() == true && SameInput())
                    ReplaceSelection(box, chooser.Orientation is { } direction ? Orient(box, text, direction) : text);
            }
            catch (Exception ex) when (IsPasteError(ex)) { ShowPasteError(box, ex); }
        });
    }

    private static void QueuePasteUI(Window owner, Action show)
    {
        owner.SetValue(PastePendingProperty, true);
        owner.Dispatcher.BeginInvoke(DispatcherPriority.Normal, () =>
        {
            try { if (owner.IsVisible) show(); }
            finally { owner.ClearValue(PastePendingProperty); }
        });
    }

    private static void Loaded(object sender, RoutedEventArgs _) => AddMenu((TextBox)sender);
    private static void AddMenu(TextBox box)
    {
        var menu = box.ContextMenu ??= new ContextMenu();
        if (menu.Items.OfType<MenuItem>().Any(i => i.Tag is SequenceOrientation)) return;
        var commands = new (string, RoutedUICommand)[] { ("剪切", ApplicationCommands.Cut), ("复制", ApplicationCommands.Copy),
            ("粘贴", ApplicationCommands.Paste), ("全选", ApplicationCommands.SelectAll) };
        foreach (var (label, command) in commands)
        {
            var item = menu.Items.OfType<MenuItem>().FirstOrDefault(i => i.Command == command);
            if (item is null) menu.Items.Add(new MenuItem { Header = label, Command = command, CommandTarget = box });
            else item.CommandTarget = box;
        }
        menu.Items.Add(new Separator());
        foreach (var (label, orientation) in new[] { ("粘贴为反向", SequenceOrientation.Reverse), ("粘贴为互补", SequenceOrientation.Complement),
                     ("粘贴为反向互补", SequenceOrientation.ReverseComplement) })
        {
            var item = new MenuItem { Header = label, Tag = orientation };
            item.Click += (_, _) =>
            {
                try { Insert(box, Clipboard.GetText(), orientation); }
                catch (Exception ex) when (IsPasteError(ex)) { ShowPasteError(box, ex); }
            };
            menu.Items.Add(item);
        }
    }

    private static bool IsPasteError(Exception ex) =>
        ex is ArgumentException or InvalidDataException or InvalidOperationException or FormatException or ExternalException;

    private static void ShowPasteError(TextBox box, Exception ex)
    {
        if (Window.GetWindow(box) is { IsVisible: true } owner)
            MessageBox.Show(owner, ex.Message, "无法粘贴序列", MessageBoxButton.OK, MessageBoxImage.Information);
    }

    private static string Orient(TextBox box, string text, SequenceOrientation orientation)
    {
        var kind = GetKind(box);
        return kind == SequencePasteKind.Fasta && text.TrimStart().StartsWith('>')
            ? SequenceFiles.OrientFastaText(text, orientation)
            : SequenceTools.Orient(text, orientation, kind == SequencePasteKind.Primer);
    }

    public static void Insert(TextBox box, string clipboardText, SequenceOrientation orientation)
    {
        if (box.IsReadOnly || !box.IsEnabled) return;
        ReplaceSelection(box, Orient(box, clipboardText, orientation));
    }

    private static void ReplaceSelection(TextBox box, string insert)
    {
        box.BeginChange();
        try
        {
            box.SelectedText = insert;
            // Text is published at EndChange; the live selection already spans the inserted characters.
            box.Select(box.SelectionStart + box.SelectionLength, 0);
        }
        finally { box.EndChange(); }
        box.Focus();
    }
}
