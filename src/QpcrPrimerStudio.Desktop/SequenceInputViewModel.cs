using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class MainViewModel
{
    [ObservableProperty] private string templateInputError = "";
    [ObservableProperty] private int templateErrorOffset = -1;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(HasTargetIdConflict))] private string targetIdError = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SuggestedIdLabel))] private string suggestedTargetId = "";
    public bool HasTargetIdConflict => TargetIdError.Length != 0;
    public string SuggestedIdLabel => $"使用 {SuggestedTargetId}";

    private string NextAvailableTargetId()
    {
        var used = Targets.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        var number = used.Count + 1;
        while (used.Contains($"target_{number}")) number++;
        return $"target_{number}";
    }

    private void RefreshTargetIdFeedback()
    {
        var id = TargetName.Trim();
        var conflict = id.Length != 0 && SelectedTarget?.Id != id && Targets.Any(t => t.Id == id);
        SuggestedTargetId = conflict ? NextAvailableTargetId() : "";
        TargetIdError = conflict ? $"靶标 ID“{id}”已属于其他序列。新基因请换一个 ID；重搜原基因请在左侧选中它。" : "";
    }

    private void RequireAvailableTargetId()
    {
        RefreshTargetIdFeedback();
        if (!HasTargetIdConflict) return;
        InputExpanded = true;
        InputTabIndex = 0;
        throw new InvalidOperationException(TargetIdError);
    }

    [RelayCommand(CanExecute = nameof(CanWork))]
    private void UseSuggestedTargetId()
    {
        RefreshTargetIdFeedback();
        if (!HasTargetIdConflict) return;
        TargetName = SuggestedTargetId;
        SearchAttemptNotice = "";
        Status = $"靶标 ID 已改为 {TargetName}，序列已保留。点击 Search 继续。";
    }

    private void ClearTemplateInputError()
    {
        TemplateInputError = ""; TemplateErrorOffset = -1;
    }
    private string NormalizeTemplate()
    {
        ClearTemplateInputError();
        try { return SequenceFiles.Normalize(TemplateText); }
        catch (SequenceInputException ex)
        {
            InputExpanded = true; InputTabIndex = 0;
            TemplateInputError = ex.Message; TemplateErrorOffset = ex.Offset;
            throw;
        }
    }
}
