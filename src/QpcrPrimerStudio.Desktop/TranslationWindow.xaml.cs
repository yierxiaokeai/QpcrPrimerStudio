using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class TranslationWindow : Window
{
    private readonly string dna;
    public TranslationWindow(string dna, string scope)
    {
        this.dna = dna;
        InitializeComponent();
        Scope.Text = scope;
        ReadingFrame.SelectedIndex = 0;
    }

    private void FrameChanged(object sender, SelectionChangedEventArgs e)
    {
        int index = ReadingFrame.SelectedIndex;
        if (index < 0) return;
        try
        {
            var result = SequenceTools.Translate(dna, index < 3 ? index + 1 : 2 - index);
            Protein.Text = result.Protein;
            Counts.Text = result.Protein.Length == 0 ? "该阅读框内没有完整密码子。" :
                $"{result.InputBases} nt · {result.Protein.Length} 个完整密码子 · {result.Stops} 个终止密码子" +
                (result.TrailingBases > 0 ? $" · 末尾 {result.TrailingBases} nt 未翻译" : "");
        }
        catch (ArgumentException ex) { Protein.Clear(); Counts.Text = ex.Message; }
        CopyButton.IsEnabled = Protein.Text.Length > 0;
        CopyButton.Content = "复制氨基酸序列";
    }

    private void Copy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(Protein.Text); CopyButton.Content = "已复制"; }
        catch (ExternalException) { Counts.Text = "剪贴板正被使用，请再试一次。"; }
    }
}
