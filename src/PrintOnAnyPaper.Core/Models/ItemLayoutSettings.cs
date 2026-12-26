namespace PrintOnAnyPaper.Core.Models;

public sealed class ItemLayoutSettings
{
    public PaperOrientationMode OrientationMode { get; set; } = PaperOrientationMode.Auto;
    public ImageScalingMode ScalingMode { get; set; } = ImageScalingMode.FitToPrintable;
    public double ScalePercent { get; set; } = 100.0;
    public double? CustomWidthMm { get; set; }
    public double? CustomHeightMm { get; set; }
    public bool LockAspectRatio { get; set; } = true;
    public ContentAlignment9 Alignment { get; set; } = ContentAlignment9.Center;
    public double OffsetXMm { get; set; }
    public double OffsetYMm { get; set; }

    public ItemLayoutSettings Clone() => new()
    {
        OrientationMode = OrientationMode,
        ScalingMode = ScalingMode,
        ScalePercent = ScalePercent,
        CustomWidthMm = CustomWidthMm,
        CustomHeightMm = CustomHeightMm,
        LockAspectRatio = LockAspectRatio,
        Alignment = Alignment,
        OffsetXMm = OffsetXMm,
        OffsetYMm = OffsetYMm
    };
}
