using System.Windows;
using Microsoft.Win32;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class DesignWizardWindow : Window
{
    private readonly DesignWizardSession session;
    private bool working;
    private int page;
    public TargetRun? ResultToView { get; private set; }
    public DesignWizardWindow(MainViewModel workspace)
    {
        InitializeComponent();
        session = DesignWizardSession.Open(workspace);
        DataContext = session;
        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, area.Height);
        MinWidth = Math.Min(MinWidth, area.Width);
        Height = Math.Min(Height, area.Height);
        Width = Math.Min(Width, area.Width);
        Closing += (_, e) => { if (working || workspace.IsBusy) { e.Cancel = true; Feedback.Text = "请等待当前操作结束后关闭。"; } };
        ShowPage(1);
    }
    private static Visibility Visible(bool show) => show ? Visibility.Visible : Visibility.Collapsed;
    private void ShowPage(int number)
    {
        page = number;
        StepLabel.Text = $"新手向导  /  第 {page} 步，共 3 步";
        Heading.Text = page switch { 1 => "选择序列", 2 => "确认设计", _ => "查看本次结果" };
        InputPage.Visibility = NextButton.Visibility = Visible(page == 1);
        ReviewPage.Visibility = BackButton.Visibility = StartButton.Visibility = Visible(page == 2);
        ResultPage.Visibility = AgainButton.Visibility = Visible(page == 3);
        NextButton.IsDefault = page == 1; StartButton.IsDefault = page == 2;
        Feedback.Text = "";
    }
    private void Files(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Multiselect = true, Filter = "序列文件|*.fa;*.fasta;*.fna;*.fas;*.gb;*.gbk;*.genbank|所有文件|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        try { session.AddFiles(dialog.FileNames); Feedback.Text = ""; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }
    private void Paste(object sender, RoutedEventArgs e)
    {
        try { session.AddPaste(PasteName.Text, PasteText.Text); PasteName.Clear(); PasteText.Clear(); Feedback.Text = ""; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }
    private void SelectAll(object sender, RoutedEventArgs e) { foreach (var row in session.Inputs) row.Included = true; }
    private void ClearSelection(object sender, RoutedEventArgs e) { foreach (var row in session.Inputs) row.Included = false; }
    private void Next(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(PasteText.Text)) { Feedback.Text = "请先将已粘贴的序列添加到清单，或清空文本框。"; return; }
        try { ReviewGrid.ItemsSource = session.Review(); Specificity.Text = session.Workspace.WizardSpecificity; ShowPage(2); StartButton.Focus(); }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }
    private void Back(object sender, RoutedEventArgs e) => ShowPage(1);
    private void LockActions(bool locked)
    {
        working = locked;
        CloseButton.IsEnabled = BackButton.IsEnabled = StartButton.IsEnabled = !locked;
        ResultPage.IsEnabled = AgainButton.IsEnabled = !locked;
    }
    private async void Start(object sender, RoutedEventArgs e)
    {
        if (working) return;
        LockActions(true); Feedback.Text = "";
        try
        {
            await session.StartAsync();
            var results = session.Results;
            if (results.Count == 0) { Feedback.Text = session.Workspace.Status; return; }
            ResultsGrid.ItemsSource = results;
            ResultsGrid.SelectedItem = results.FirstOrDefault(r => r.Candidates.Count > 0) ?? results[0];
            var failed = results.Count(r => r.State == "失败");
            var cancelled = results.Count(r => r.State == "取消");
            Summary.Text = $"本次 {results.Count} 条序列，{results.Count(r => r.State == "完成" && r.AcceptedCount > 0)} 条完成设计并有合格候选。" +
                (failed > 0 ? $" {failed} 条失败，选中记录可查看原因。" : "") +
                (cancelled > 0 ? $" {cancelled} 条已取消，已生成的候选保留。" : "");
            ExportButton.IsEnabled = results.Any(r => r.Candidates.Count > 0);
            ShowPage(3);
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private void ResultChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var run = ResultsGrid.SelectedItem as TargetRun;
        ViewButton.IsEnabled = run is { Candidates.Count: > 0 };
        RunDetails.IsExpanded = run is not null && run.State != "完成";
        ResultHint.Text = run switch
        {
            null => "",
            { State: "完成", AcceptedCount: > 0 } => $"{run.Target.Id} 有 {run.AcceptedCount} 对合格候选。可查看并勾选，也可智能筛选本批次每个基因的一对。",
            { State: "取消" } => "本条任务已取消。可重新设计；智能导出会跳过本条。",
            _ => "本条未获得可用结果。请查看任务详情，再到工作台调整条件或重新设计。"
        };
    }
    private void View(object sender, RoutedEventArgs e)
    {
        if (ResultsGrid.SelectedItem is not TargetRun { Candidates.Count: > 0 } run) return;
        ResultToView = run; Close();
    }
    private async void Save(object sender, RoutedEventArgs e)
    {
        LockActions(true);
        try { await session.Workspace.SaveProjectCommand.ExecuteAsync(null); Feedback.Text = session.Workspace.Status; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private async void Export(object sender, RoutedEventArgs e)
    {
        LockActions(true);
        try { await session.Workspace.ShowWizardExportAsync(this, session.Results); Feedback.Text = session.Workspace.Status; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private void Again(object sender, RoutedEventArgs e)
    {
        session.ResetSelection(); InputGrid.Items.Refresh(); ShowPage(1); FilesButton.Focus();
    }
    private void Finish(object sender, RoutedEventArgs e) => Close();
}
