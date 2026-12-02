using System.ComponentModel;
using System.Windows.Controls;
using CommunityToolkit.Mvvm.ComponentModel;
using QpcrPrimerStudio.Core;

namespace QpcrPrimerStudio.Desktop;

public partial class PcrPurposePicker : UserControl
{
    public PcrPurposePicker() => InitializeComponent();
}

public sealed partial class PcrPurposeInput : ObservableObject
{
    [ObservableProperty, NotifyPropertyChangedFor(nameof(UsesCoordinates), nameof(IsIdentification), nameof(RegionLabel), nameof(Hint))]
    private int purposeIndex;
    [ObservableProperty] private string startText = "";
    [ObservableProperty] private string endText = "";
    [ObservableProperty] private string minText = "150";
    [ObservableProperty] private string maxText = "800";
    public bool UsesCoordinates => PurposeIndex > 0;
    public bool IsIdentification => PurposeIndex == 1;
    public string RegionLabel => IsIdentification ? "标记区间" : "克隆片段";
    public string Hint => IsIdentification ? "坐标从 1 开始，含末位。只填一端表示单个位点，两端留空取每条模板的中点。"
        : "坐标从 1 开始，含末位。起点留空从第 1 位开始，末位留空至模板末端。";
    public string Problem { get; private set; } = "";
    public PcrDesignGoal? LastValidGoal { get; private set; }
    public event Action? Edited;
    private bool replacing;

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!replacing && e.PropertyName is (nameof(PurposeIndex) or nameof(StartText) or nameof(EndText) or nameof(MinText) or nameof(MaxText)))
        {
            ValidateEdit();
        }
    }

    private void ValidateEdit()
    {
        try { LastValidGoal = ReadGoal(); Problem = ""; }
        catch (ArgumentException ex) { Problem = ex.Message; }
        OnPropertyChanged(nameof(Problem)); Edited?.Invoke();
    }

    public PcrPurposeDraft? PendingDraft() => Problem.Length == 0 ? null :
        new(IsIdentification ? PcrPurpose.Identification : PcrPurpose.Cloning, StartText, EndText, MinText, MaxText);

    public PcrDesignGoal? ReadGoal()
    {
        if (!UsesCoordinates) return null;
        static int? Coordinate(string value) => string.IsNullOrWhiteSpace(value) ? null :
            int.TryParse(value, out var n) && n > 0 ? n : throw new ArgumentException("坐标请填写从 1 开始的整数，或留空。");
        var first = Coordinate(StartText); var last = Coordinate(EndText);
        if (last < first) throw new ArgumentException("末位不能小于起点。");
        if (!IsIdentification) return new(PcrPurpose.Cloning, first, last);
        if (!int.TryParse(MinText, out var min) || !int.TryParse(MaxText, out var max) || min < 40 || max < min)
            throw new ArgumentException("鉴定产物长度须满足：40 bp ≤ 最小值 ≤ 最大值。");
        return new(PcrPurpose.Identification, first, last, min, max);
    }

    public void Load(PcrDesignGoal? goal, PcrPurposeDraft? draft = null)
    {
        replacing = true;
        try
        {
            LastValidGoal = goal;
            PurposeIndex = (draft?.Purpose ?? goal?.Purpose) switch { PcrPurpose.Identification => 1, PcrPurpose.Cloning => 2, _ => 0 };
            StartText = draft?.StartText ?? goal?.Start?.ToString() ?? ""; EndText = draft?.EndText ?? goal?.End?.ToString() ?? "";
            MinText = draft?.MinText ?? (goal?.MarkerMinProduct ?? 150).ToString(); MaxText = draft?.MaxText ?? (goal?.MarkerMaxProduct ?? 800).ToString();
        }
        finally { replacing = false; }
        ValidateEdit();
    }

    public PcrPurposeInput Copy()
    {
        var copy = new PcrPurposeInput { PurposeIndex = PurposeIndex, StartText = StartText, EndText = EndText, MinText = MinText, MaxText = MaxText };
        copy.LastValidGoal = LastValidGoal;
        return copy;
    }
}

public partial class MainViewModel
{
    public PcrPurposeInput PurposeInput { get; } = new();
    public PcrDesignGoal? PcrGoal { get => PurposeInput.ReadGoal(); set => PurposeInput.Load(value); }
}
