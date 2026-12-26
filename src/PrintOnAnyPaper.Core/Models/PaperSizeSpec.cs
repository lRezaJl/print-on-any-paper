namespace PrintOnAnyPaper.Core.Models;

public sealed class PaperSizeSpec
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "A6";
    public double WidthMm { get; set; } = 105.0;
    public double HeightMm { get; set; } = 148.5;
    public bool IsBuiltIn { get; set; }
    public bool IsFavorite { get; set; }
    public bool IsTemporary { get; set; }

    public static PaperSizeSpec CreateA6(bool isFavorite = true) => new()
    {
        Id = "builtin-a6",
        Name = "A6",
        WidthMm = 105.0,
        HeightMm = 148.5,
        IsBuiltIn = true,
        IsFavorite = isFavorite
    };

    public static PaperSizeSpec CreateA4() => new()
    {
        Id = "builtin-a4",
        Name = "A4",
        WidthMm = 210.0,
        HeightMm = 297.0,
        IsBuiltIn = true
    };

    public PaperSizeSpec Clone() => new()
    {
        Id = Id,
        Name = Name,
        WidthMm = WidthMm,
        HeightMm = HeightMm,
        IsBuiltIn = IsBuiltIn,
        IsFavorite = IsFavorite,
        IsTemporary = IsTemporary
    };

    public bool Matches(double widthMm, double heightMm, double toleranceMm = 1.0, bool ignoreOrientation = true)
    {
        if (Math.Abs(WidthMm - widthMm) <= toleranceMm && Math.Abs(HeightMm - heightMm) <= toleranceMm)
            return true;

        if (ignoreOrientation &&
            Math.Abs(WidthMm - heightMm) <= toleranceMm &&
            Math.Abs(HeightMm - widthMm) <= toleranceMm)
            return true;

        return false;
    }

    public string DisplayDimensions => $"{WidthMm:0.#} × {HeightMm:0.#} mm";

    public override string ToString() => IsTemporary
        ? $"Temporary ({DisplayDimensions})"
        : $"{Name} ({DisplayDimensions})";
}
