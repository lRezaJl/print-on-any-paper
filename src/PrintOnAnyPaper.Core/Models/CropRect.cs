namespace PrintOnAnyPaper.Core.Models;

public sealed class CropRect
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Width { get; set; } = 1.0;
    public double Height { get; set; } = 1.0;

    public static CropRect Full() => new() { Left = 0.0, Top = 0.0, Width = 1.0, Height = 1.0 };

    public bool IsDefault =>
        Math.Abs(Left) < 0.0005 &&
        Math.Abs(Top) < 0.0005 &&
        Math.Abs(Width - 1.0) < 0.0005 &&
        Math.Abs(Height - 1.0) < 0.0005;

    public double Right => Left + Width;
    public double Bottom => Top + Height;

    public CropRect Clamp(double minSize = 0.05)
    {
        double l = Math.Clamp(Left, 0.0, 1.0 - minSize);
        double t = Math.Clamp(Top, 0.0, 1.0 - minSize);
        double w = Math.Clamp(Width, minSize, 1.0 - l);
        double h = Math.Clamp(Height, minSize, 1.0 - t);
        return new CropRect { Left = l, Top = t, Width = w, Height = h };
    }

    public CropRect Clone() => new() { Left = Left, Top = Top, Width = Width, Height = Height };
}
