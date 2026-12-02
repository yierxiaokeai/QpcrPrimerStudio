using System.Windows;
using System.Windows.Controls;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class PasteDirectionWindow : Window
{
    public SequenceOrientation? Orientation { get; private set; }

    public PasteDirectionWindow(SequencePasteKind kind)
    {
        InitializeComponent();
        Prompt.Text = kind switch
        {
            SequencePasteKind.Primer => "粘贴引物序列",
            SequencePasteKind.Fasta => "粘贴序列或 FASTA",
            _ => "粘贴靶标序列"
        };
    }

    private void Choose(object sender, RoutedEventArgs e)
    {
        Orientation = ((Button)sender).Tag as SequenceOrientation?;
        DialogResult = true;
    }
}
