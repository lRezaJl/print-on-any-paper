namespace PrintOnAnyPaper.Core.Models;

public sealed class PrintPageItem : IPrintableItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string DisplayName { get; set; } = string.Empty;
    public string? SourcePath { get; set; }
    public byte[]? SourceImageBytes { get; set; }
    public bool IsSelected { get; set; } = true;
    public int SourcePixelWidth { get; set; }
    public int SourcePixelHeight { get; set; }
    public PaperSizeSpec PaperSize { get; set; } = PaperSizeSpec.CreateA6();
    public MarginSpec UserMargin { get; set; } = MarginSpec.Zero();
    public ItemLayoutSettings Layout { get; set; } = new();
    public CollageItemLayout CollageLayout { get; set; } = new();
    public ImageEditSettings Edits { get; set; } = new();
    public int Copies { get; set; } = 1;

    public bool IsClipboardImage => SourcePath is null && SourceImageBytes is not null;

    /// <summary>
    /// Effective pixel dimensions after applying 90°/270° rotation and post-rotation normalized CropRect.
    /// </summary>
    public (double WidthPx, double HeightPx) GetEffectiveSourcePixels()
    {
        int rot = Edits.NormalizedRotation;
        double rw = rot is 90 or 270 ? SourcePixelHeight : SourcePixelWidth;
        double rh = rot is 90 or 270 ? SourcePixelWidth : SourcePixelHeight;
        var crop = Edits.Crop.Clamp();
        double cw = Math.Max(1.0, rw * crop.Width);
        double ch = Math.Max(1.0, rh * crop.Height);
        return (cw, ch);
    }

    public double GetEffectiveAspectRatio()
    {
        var (w, h) = GetEffectiveSourcePixels();
        return h > 0 ? w / h : 1.0;
    }

    public PrintPageItem CloneSettingsOnly() => new()
    {
        Id = Id,
        DisplayName = DisplayName,
        SourcePath = SourcePath,
        SourceImageBytes = SourceImageBytes,
        IsSelected = IsSelected,
        SourcePixelWidth = SourcePixelWidth,
        SourcePixelHeight = SourcePixelHeight,
        PaperSize = PaperSize.Clone(),
        UserMargin = UserMargin.Clone(),
        Layout = Layout.Clone(),
        CollageLayout = CollageLayout.Clone(),
        Edits = Edits.Clone(),
        Copies = Copies
    };
}
