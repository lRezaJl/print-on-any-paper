using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using PrintOnAnyPaper.Core.Models;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SharpImage = SixLabors.ImageSharp.Image;
using SharpRect = SixLabors.ImageSharp.Rectangle;
using SharpSize = SixLabors.ImageSharp.Size;

namespace PrintOnAnyPaper.Core.Services;

public static class ImageProcessor
{
    public static readonly string[] SupportedExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".tif", ".tiff", ".webp"
    };

    public static bool IsSupportedImageFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;
        string ext = Path.GetExtension(path);
        return SupportedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase);
    }

    public static PrintPageItem LoadFromFile(string path, PaperSizeSpec defaultPaper)
    {
        using var img = SharpImage.Load<Rgba32>(path);
        img.Mutate(x => x.AutoOrient());
        return new PrintPageItem
        {
            DisplayName = Path.GetFileName(path),
            SourcePath = path,
            SourcePixelWidth = img.Width,
            SourcePixelHeight = img.Height,
            PaperSize = defaultPaper.Clone(),
            UserMargin = MarginSpec.Zero(),
            Copies = 1,
            IsSelected = true
        };
    }

    public static PrintPageItem LoadFromBytes(byte[] imageBytes, string displayName, PaperSizeSpec defaultPaper)
    {
        using var img = SharpImage.Load<Rgba32>(imageBytes);
        img.Mutate(x => x.AutoOrient());
        // Persist normalized PNG bytes so orientation is consistent across preview & print.
        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());
        return new PrintPageItem
        {
            DisplayName = displayName,
            SourceImageBytes = ms.ToArray(),
            SourcePixelWidth = img.Width,
            SourcePixelHeight = img.Height,
            PaperSize = defaultPaper.Clone(),
            UserMargin = MarginSpec.Zero(),
            Copies = 1,
            IsSelected = true
        };
    }

    public static byte[] RenderEditedPngBytes(
        PrintPageItem item,
        int maxDimensionPx = 1400,
        ColorRenderMode? colorOverride = null,
        bool includeCrop = true,
        CropRect? extraSubCrop = null)
    {
        using var img = LoadSourceImage(item);
        ApplyEdits(img, item.Edits, maxDimensionPx, colorOverride, includeCrop, extraSubCrop);
        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder { CompressionLevel = PngCompressionLevel.BestSpeed });
        return ms.ToArray();
    }

    public static byte[] RenderThumbnailPngBytes(PrintPageItem item, int maxSizePx = 140)
    {
        return RenderEditedPngBytes(item, maxSizePx, null, includeCrop: true);
    }

    public static Bitmap RenderEditedDrawingBitmap(
        PrintPageItem item,
        int maxDimensionPx = 4000,
        ColorRenderMode? colorOverride = null,
        CropRect? extraSubCrop = null,
        bool rotateExtra90Cw = false)
    {
        using var img = LoadSourceImage(item);
        ApplyEdits(img, item.Edits, maxDimensionPx, colorOverride, includeCrop: true, extraSubCrop);
        if (rotateExtra90Cw)
        {
            img.Mutate(x => x.Rotate(RotateMode.Rotate90));
        }

        // Direct pixel-for-pixel transfer to GDI+ Bitmap (Format32bppArgb == little-endian Bgra32).
        // Avoids PNG roundtrip AND eliminates the GDI+ DrawImageUnscaled DPI-scaling bug on
        // 72/150/300/600 DPI images or Windows High-DPI displays (125%/150%/200%).
        using var bgra = img.CloneAs<Bgra32>();
        int width = bgra.Width;
        int height = bgra.Height;
        var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        bitmap.SetResolution(96f, 96f);

        var rect = new System.Drawing.Rectangle(0, 0, width, height);
        var bmpData = bitmap.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            int rowBytes = width * 4;
            byte[] rowBuffer = new byte[rowBytes];
            bgra.ProcessPixelRows(accessor =>
            {
                for (int y = 0; y < height; y++)
                {
                    var pixelSpan = accessor.GetRowSpan(y);
                    MemoryMarshal.AsBytes(pixelSpan).CopyTo(rowBuffer);
                    IntPtr destRow = IntPtr.Add(bmpData.Scan0, y * bmpData.Stride);
                    Marshal.Copy(rowBuffer, 0, destRow, rowBytes);
                }
            });
        }
        finally
        {
            bitmap.UnlockBits(bmpData);
        }

        return bitmap;
    }

    private static Image<Rgba32> LoadSourceImage(PrintPageItem item)
    {
        Image<Rgba32> img = item.SourceImageBytes is not null
            ? SharpImage.Load<Rgba32>(item.SourceImageBytes)
            : !string.IsNullOrWhiteSpace(item.SourcePath)
                ? SharpImage.Load<Rgba32>(item.SourcePath)
                : throw new InvalidOperationException($"Item '{item.DisplayName}' has no image source.");

        img.Mutate(x => x.AutoOrient());
        return img;
    }

    private static void ApplyEdits(
        Image<Rgba32> img,
        ImageEditSettings edits,
        int maxDimensionPx,
        ColorRenderMode? colorOverride,
        bool includeCrop,
        CropRect? extraSubCrop)
    {
        img.Mutate(ctx =>
        {
            // Apply Rotate & Flip BEFORE user Crop so interactive Crop Tool works directly
            // in the displayed (post-rotation/post-flip) coordinate space with 100% fidelity.
            int rot = edits.NormalizedRotation;
            if (rot == 90) ctx.Rotate(RotateMode.Rotate90);
            else if (rot == 180) ctx.Rotate(RotateMode.Rotate180);
            else if (rot == 270) ctx.Rotate(RotateMode.Rotate270);

            if (edits.FlipHorizontal) ctx.Flip(FlipMode.Horizontal);
            if (edits.FlipVertical) ctx.Flip(FlipMode.Vertical);

            if (includeCrop && !edits.Crop.IsDefault)
            {
                var c = edits.Crop.Clamp();
                var curSize = ctx.GetCurrentSize();
                int x = Math.Clamp((int)Math.Round(c.Left * curSize.Width), 0, Math.Max(0, curSize.Width - 1));
                int y = Math.Clamp((int)Math.Round(c.Top * curSize.Height), 0, Math.Max(0, curSize.Height - 1));
                int w = Math.Clamp((int)Math.Round(c.Width * curSize.Width), 1, curSize.Width - x);
                int h = Math.Clamp((int)Math.Round(c.Height * curSize.Height), 1, curSize.Height - y);
                ctx.Crop(new SharpRect(x, y, w, h));
            }

            if (extraSubCrop is not null && !extraSubCrop.IsDefault)
            {
                var sc = extraSubCrop.Clamp(0.01);
                var curSize = ctx.GetCurrentSize();
                int x = Math.Clamp((int)Math.Round(sc.Left * curSize.Width), 0, Math.Max(0, curSize.Width - 1));
                int y = Math.Clamp((int)Math.Round(sc.Top * curSize.Height), 0, Math.Max(0, curSize.Height - 1));
                int w = Math.Clamp((int)Math.Round(sc.Width * curSize.Width), 1, curSize.Width - x);
                int h = Math.Clamp((int)Math.Round(sc.Height * curSize.Height), 1, curSize.Height - y);
                ctx.Crop(new SharpRect(x, y, w, h));
            }

            if (maxDimensionPx > 0)
            {
                var curSize = ctx.GetCurrentSize();
                int maxCur = Math.Max(curSize.Width, curSize.Height);
                if (maxCur > maxDimensionPx)
                {
                    ctx.Resize(new ResizeOptions
                    {
                        Size = new SharpSize(maxDimensionPx, maxDimensionPx),
                        Mode = ResizeMode.Max
                    });
                }
            }

            if (Math.Abs(edits.Brightness) > 0.1)
            {
                float b = Math.Clamp(1.0f + (float)(edits.Brightness / 100.0), 0.1f, 2.2f);
                ctx.Brightness(b);
            }

            if (Math.Abs(edits.Contrast) > 0.1)
            {
                float c = Math.Clamp(1.0f + (float)(edits.Contrast / 100.0), 0.1f, 2.5f);
                ctx.Contrast(c);
            }

            var effectiveColor = colorOverride is ColorRenderMode ov && ov != ColorRenderMode.Auto
                ? ov
                : edits.ColorMode;

            if (effectiveColor == ColorRenderMode.Grayscale)
            {
                ctx.Grayscale();
            }
            else if (effectiveColor == ColorRenderMode.HighContrastBW)
            {
                ctx.Grayscale().Contrast(1.45f);
            }
        });
    }
}
