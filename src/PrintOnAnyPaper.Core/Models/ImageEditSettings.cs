namespace PrintOnAnyPaper.Core.Models;

public sealed class ImageEditSettings
{
    public CropRect Crop { get; set; } = CropRect.Full();
    public double Brightness { get; set; } // -100 .. +100
    public double Contrast { get; set; }   // -100 .. +100
    public ColorRenderMode ColorMode { get; set; } = ColorRenderMode.Auto;
    public int RotationDegrees { get; set; } // 0, 90, 180, 270
    public bool FlipHorizontal { get; set; }
    public bool FlipVertical { get; set; }

    public int NormalizedRotation
    {
        get
        {
            int r = RotationDegrees % 360;
            if (r < 0) r += 360;
            return (int)(Math.Round(r / 90.0) * 90) % 360;
        }
    }

    public void RotateBy(int deltaDegrees)
    {
        int normDelta = ((deltaDegrees % 360) + 360) % 360;
        int steps = (int)Math.Round(normDelta / 90.0) % 4;
        for (int i = 0; i < steps; i++)
        {
            RotationDegrees = (NormalizedRotation + 90) % 360;
            // Transform existing post-rotation CropRect 90° CW so the cropped region stays pinned to the image.
            if (!Crop.IsDefault)
            {
                var c = Crop.Clamp();
                Crop = new CropRect
                {
                    Left = 1.0 - c.Bottom,
                    Top = c.Left,
                    Width = c.Height,
                    Height = c.Width
                }.Clamp();
            }
        }
    }

    public void ToggleFlipHorizontal()
    {
        FlipHorizontal = !FlipHorizontal;
        if (!Crop.IsDefault)
        {
            var c = Crop.Clamp();
            Crop = new CropRect
            {
                Left = 1.0 - c.Right,
                Top = c.Top,
                Width = c.Width,
                Height = c.Height
            }.Clamp();
        }
    }

    public void ToggleFlipVertical()
    {
        FlipVertical = !FlipVertical;
        if (!Crop.IsDefault)
        {
            var c = Crop.Clamp();
            Crop = new CropRect
            {
                Left = c.Left,
                Top = 1.0 - c.Bottom,
                Width = c.Width,
                Height = c.Height
            }.Clamp();
        }
    }

    public void ResetAdjustments()
    {
        Brightness = 0;
        Contrast = 0;
        ColorMode = ColorRenderMode.Auto;
    }

    public void ResetAll()
    {
        Crop = CropRect.Full();
        Brightness = 0;
        Contrast = 0;
        ColorMode = ColorRenderMode.Auto;
        RotationDegrees = 0;
        FlipHorizontal = false;
        FlipVertical = false;
    }

    public ImageEditSettings Clone() => new()
    {
        Crop = Crop.Clone(),
        Brightness = Brightness,
        Contrast = Contrast,
        ColorMode = ColorMode,
        RotationDegrees = NormalizedRotation,
        FlipHorizontal = FlipHorizontal,
        FlipVertical = FlipVertical
    };
}
