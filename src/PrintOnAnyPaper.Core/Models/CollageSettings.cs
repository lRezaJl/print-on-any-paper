namespace PrintOnAnyPaper.Core.Models;

public sealed class CollageSettings
{
    public double SheetWidthMm { get; set; } = 210.0;
    public double SheetHeightMm { get; set; } = 297.0;
    public CollageSizingSource SizingSource { get; set; } = CollageSizingSource.ActualPrintedImage;
    public bool AutoScaleFrameIfNeeded { get; set; } = true;
    public double GapMm { get; set; } = 0.0;
    public bool ShowCutLines { get; set; } = true;
    public bool AutoRotate { get; set; } = true;

    public CollageSettings Clone() => new()
    {
        SheetWidthMm = SheetWidthMm,
        SheetHeightMm = SheetHeightMm,
        SizingSource = SizingSource,
        AutoScaleFrameIfNeeded = AutoScaleFrameIfNeeded,
        GapMm = GapMm,
        ShowCutLines = ShowCutLines,
        AutoRotate = AutoRotate
    };
}
