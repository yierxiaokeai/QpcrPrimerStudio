using System.Globalization;
using System.Windows;
using Microsoft.Win32;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class DesignWizardWindow : Window
{
    private const string WaitBeforeClosing = "请等待当前操作结束后关闭。";
    private readonly DesignWizardSession session;
    private SmartExportPlan? resultPlan;
    private bool working;
    private int page;
    public TargetRun? ResultToView { get; private set; }
    public DesignWizardWindow(MainViewModel workspace)
    {
        InitializeComponent();
        session = DesignWizardSession.Open(workspace);
        PlannedTaInput.Text = workspace.HairpinSettings.AnnealingC.ToString(CultureInfo.CurrentCulture);
        DataContext = session;
        var area = SystemParameters.WorkArea;
        MinHeight = Math.Min(MinHeight, area.Height);
        MinWidth = Math.Min(MinWidth, area.Width);
        Height = Math.Min(Height, area.Height);
        Width = Math.Min(Width, area.Width);
        Closing += (_, e) => { if (working || workspace.IsBusy) { e.Cancel = true; Feedback.Text = WaitBeforeClosing; } };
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
        try
        {
            ReviewGrid.ItemsSource = session.Review();
            ReviewRegionColumn.Visibility = Visible(session.Goal is not null);
            Specificity.Text = (session.Goal?.Label ?? "基因表达 RT-qPCR") + " · " + session.Workspace.WizardSpecificity;
            ShowPage(2); StartButton.Focus();
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
    }
    private void Back(object sender, RoutedEventArgs e) => ShowPage(1);
    private void ReviewInputChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (page == 2 && !working) Feedback.Text = "";
    }
    private void LockActions(bool locked)
    {
        working = locked;
        CloseButton.IsEnabled = BackButton.IsEnabled = StartButton.IsEnabled = !locked;
        ReviewPage.IsEnabled = ResultPage.IsEnabled = AgainButton.IsEnabled = !locked;
        if (!locked && Feedback.Text == WaitBeforeClosing) Feedback.Text = "";
    }
    private async void Start(object sender, RoutedEventArgs e)
    {
        if (working) return;
        if (!double.TryParse(PlannedTaInput.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var ta))
        {
            Feedback.Text = "请填写计划退火温度 Ta，例如 60 或 62.5（°C）。";
            PlannedTaInput.Focus(); PlannedTaInput.SelectAll(); return;
        }
        LockActions(true); Feedback.Text = "";
        try
        {
            await session.StartAsync(ta);
            if (session.Results.Count == 0) { Feedback.Text = session.Workspace.Status; return; }
            await ScreenResultsAsync();
        }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private async Task ScreenResultsAsync()
    {
        var previousGene = (ResultsGrid.SelectedItem as WizardGeneRow)?.Gene;
        resultPlan = null;
        Feedback.Text = "设计结果已保留。正在逐个基因筛选推荐引物…";
        string failure;
        IReadOnlyList<WizardGeneRow>? rows = null;
        try
        {
            resultPlan = await session.Workspace.PrepareWizardExportAsync(session.Results);
            failure = session.Workspace.Status;
            if (resultPlan is not null) rows = WizardGeneRow.From(resultPlan);
        }
        catch (Exception ex) { resultPlan = null; failure = ex.Message; }
        rows ??= WizardGeneRow.Pending(session.Results, session.Workspace.WizardReference);
        ResultsListRow.MaxHeight = Math.Min(132, 34 + rows.Count * ResultsGrid.RowHeight);
        ResultsGrid.ItemsSource = rows;
        ResultsGrid.SelectedItem = rows.FirstOrDefault(r => r.Gene == previousGene) ?? rows.FirstOrDefault();
        var selected = rows.Count(r => r.Recommended);
        Summary.Text = resultPlan is null ? $"本批 {rows.Count} 个基因，筛选未完成。已有候选仍可查看。" :
            $"本批 {rows.Count} 个基因：{selected} 个有推荐引物，{rows.Count - selected} 个未通过。发卡筛选 Ta：{resultPlan.Report.Settings.AnnealingC:g} °C。";
        ExportButton.IsEnabled = resultPlan is not null && selected > 0;
        RetryScreenButton.Visibility = Visible(resultPlan is null);
        ShowPage(3);
        if (resultPlan is null) Feedback.Text = failure;
    }
    private async void RetryScreen(object sender, RoutedEventArgs e)
    {
        if (working) return;
        LockActions(true);
        try { await ScreenResultsAsync(); }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private void ResultChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        var row = ResultsGrid.SelectedItem as WizardGeneRow;
        ResultDetails.Visibility = Visible(row is not null);
        RecommendedPanel.Visibility = Visible(row?.Recommended == true);
        ReasonPanel.Visibility = Visible(row?.Recommended == false);
        ReasonHeading.Text = resultPlan is not null ? "未通过原因" :
            string.IsNullOrEmpty(row?.Reason) ? "本基因尚未完成筛选，可以查看已有候选。" : "任务记录";
        RecommendedTarget.Visibility = Visible(row?.Recommended == true && (row.Gene != row.Target || row.Targets.Count > 1));
        ForwardStructureText.Visibility = Visible(!string.IsNullOrEmpty(row?.ForwardStructure));
        ReverseStructureText.Visibility = Visible(!string.IsNullOrEmpty(row?.ReverseStructure));
        StructureLegend.Visibility = Visible(ForwardStructureText.Visibility == Visibility.Visible || ReverseStructureText.Visibility == Visibility.Visible);
        var runs = row is null ? [] : session.Results.Where(r => row.Targets.Contains(r.Target.Id)).ToList();
        SourceTargetBox.ItemsSource = runs;
        SourceTargetBox.SelectedItem = runs.FirstOrDefault(r => r.Target.Id == row?.Target)
            ?? runs.FirstOrDefault(r => r.Candidates.Count > 0) ?? runs.FirstOrDefault();
        SourceTargetBox.Visibility = Visible(runs.Count > 1);
        UpdateViewAction();
        if (row is not null) ResultsGrid.ScrollIntoView(row);
        DetailsScroll.ScrollToTop();
    }
    private void TargetChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => UpdateViewAction();
    private void UpdateViewAction() => ViewButton.IsEnabled = SourceTargetBox.SelectedItem is TargetRun { Candidates.Count: > 0 };
    private void View(object sender, RoutedEventArgs e)
    {
        if (SourceTargetBox.SelectedItem is not TargetRun { Candidates.Count: > 0 } run) return;
        ResultToView = run; Close();
    }
    private async void Save(object sender, RoutedEventArgs e)
    {
        LockActions(true);
        try { await session.Workspace.SaveProjectCommand.ExecuteAsync(null); Feedback.Text = session.Workspace.Status; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private void Export(object sender, RoutedEventArgs e)
    {
        if (working || resultPlan is null) return;
        LockActions(true);
        try { session.Workspace.SaveWizardResults(this, session.Results, resultPlan); Feedback.Text = session.Workspace.Status; }
        catch (Exception ex) { Feedback.Text = ex.Message; }
        finally { LockActions(false); }
    }
    private void Again(object sender, RoutedEventArgs e)
    {
        resultPlan = null; ResultsGrid.ItemsSource = null;
        session.ResetSelection(); InputGrid.Items.Refresh(); ShowPage(1); FilesButton.Focus();
    }
    private void Finish(object sender, RoutedEventArgs e) => Close();
}
