namespace QpcrPrimerStudio.Core;

public sealed record PurposeDefaults(int MinLength, int OptLength, int MaxLength,
    double MinTm, double OptTm, double MaxTm, double MaxTmDifference)
{
    public const int MinGc = 40, MaxGc = 60;
    public const int ExpressionMinProduct = 70, ExpressionMaxProduct = 150;
    public const int MarkerMinProduct = 150, MarkerMaxProduct = 800;
    public static PurposeDefaults Expression { get; } = new(18, 20, 24, 58, 60, 62, 2);
    public static PurposeDefaults Identification { get; } = new(18, 20, 27, 57, 60, 63, 3);
    public static PurposeDefaults Cloning { get; } = new(20, 24, 30, 57, 60, 63, 3);

    public static PurposeDefaults For(PcrPurpose? purpose) => purpose switch
    {
        null => Expression, PcrPurpose.Identification => Identification, PcrPurpose.Cloning => Cloning,
        _ => throw new ArgumentOutOfRangeException(nameof(purpose))
    };

    public DesignParameters ApplyTo(DesignParameters p) => p with
    {
        MinLength = MinLength, OptLength = OptLength, MaxLength = MaxLength,
        MinTm = MinTm, OptTm = OptTm, MaxTm = MaxTm, MaxTmDifference = MaxTmDifference,
        MinGc = MinGc, MaxGc = MaxGc,
        MinProduct = this == Expression ? ExpressionMinProduct : p.MinProduct,
        MaxProduct = this == Expression ? ExpressionMaxProduct : p.MaxProduct
    };
}
