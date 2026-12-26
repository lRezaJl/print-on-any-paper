using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class ImageProcessorTests
{
    private static byte[] CreateTestPngBytes(int w, int h, Rgba32 fill)
    {
        using var img = new Image<Rgba32>(w, h, fill);
        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());
        return ms.ToArray();
    }

    [Fact]
    public void RenderEditedPngBytes_AppliesCropRotationAndGrayscaleNonDestructively()
    {
        var raw = CreateTestPngBytes(400, 200, new Rgba32(220, 40, 40, 255));
        var item = ImageProcessor.LoadFromBytes(raw, "test.png", PaperSizeSpec.CreateA6());
        item.Edits.Crop = new CropRect { Left = 0.0, Top = 0.0, Width = 0.5, Height = 1.0 }; // 200x200
        item.Edits.RotateBy(90);
        item.Edits.ColorMode = ColorRenderMode.Grayscale;

        var editedBytes = ImageProcessor.RenderEditedPngBytes(item, 800);
        using var resultImg = Image.Load<Rgba32>(editedBytes);

        Assert.Equal(200, resultImg.Width);
        Assert.Equal(200, resultImg.Height);

        // Grayscale pixels must have R == G == B
        var px = resultImg[100, 100];
        Assert.Equal(px.R, px.G);
        Assert.Equal(px.G, px.B);

        // Source item remains untouched (non-destructive)
        Assert.Equal(400, item.SourcePixelWidth);
        Assert.Equal(200, item.SourcePixelHeight);
    }

    [Fact]
    public void RenderEditedDrawingBitmap_SupportsExtra90RotationAndBrightness()
    {
        var raw = CreateTestPngBytes(300, 150, new Rgba32(80, 100, 120, 255));
        var item = ImageProcessor.LoadFromBytes(raw, "rect.png", PaperSizeSpec.CreateA6());
        item.Edits.Brightness = 40;

        using var bmp = ImageProcessor.RenderEditedDrawingBitmap(item, 800, rotateExtra90Cw: true);
        Assert.Equal(150, bmp.Width);
        Assert.Equal(300, bmp.Height);

        var px = bmp.GetPixel(75, 150);
        Assert.True(px.R > 80); // Brighter than original
    }

    [Fact]
    public void RotateThenCrop_CropsInPostRotationCoordinateSpace()
    {
        // Create 400x200 image: top half red, bottom half blue.
        // After 90° CW rotation: width=200, height=400, RIGHT half is red, LEFT half is blue.
        using var img = new Image<Rgba32>(400, 200);
        for (int y = 0; y < 200; y++)
            for (int x = 0; x < 400; x++)
                img[x, y] = y < 100 ? new Rgba32(230, 20, 20, 255) : new Rgba32(20, 20, 230, 255);

        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());
        var item = ImageProcessor.LoadFromBytes(ms.ToArray(), "split.png", PaperSizeSpec.CreateA6());

        item.Edits.RotateBy(90);
        // Crop RIGHT half of rotated image -> should be purely red (100x400)!
        item.Edits.Crop = new CropRect { Left = 0.5, Top = 0.0, Width = 0.5, Height = 1.0 };

        var (effW, effH) = item.GetEffectiveSourcePixels();
        Assert.Equal(100, effW, 1);
        Assert.Equal(400, effH, 1);

        var bytes = ImageProcessor.RenderEditedPngBytes(item, 800);
        using var outImg = Image.Load<Rgba32>(bytes);
        Assert.Equal(100, outImg.Width);
        Assert.Equal(400, outImg.Height);
        var centerPx = outImg[50, 200];
        Assert.True(centerPx.R > 200 && centerPx.B < 40);
    }

    [Theory]
    [InlineData(72.0)]
    [InlineData(300.0)]
    [InlineData(600.0)]
    public void RenderEditedDrawingBitmap_VariousImageDpis_TransferPixelExactWithoutDpiScalingBug(double dpi)
    {
        // Previously, GDI+ DrawImageUnscaled shrank 300/600 DPI images to 32%/16% and zoomed/cropped 72 DPI images.
        using var img = new Image<Rgba32>(200, 120, new Rgba32(10, 180, 90, 255));
        img.Metadata.HorizontalResolution = dpi;
        img.Metadata.VerticalResolution = dpi;
        // Mark all 4 extreme corners distinctly
        img[0, 0] = new Rgba32(255, 0, 0, 255);
        img[199, 0] = new Rgba32(0, 255, 0, 255);
        img[0, 119] = new Rgba32(0, 0, 255, 255);
        img[199, 119] = new Rgba32(255, 255, 0, 255);

        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());
        var item = ImageProcessor.LoadFromBytes(ms.ToArray(), $"dpi_{dpi}.png", PaperSizeSpec.CreateA6());

        using var bmp = ImageProcessor.RenderEditedDrawingBitmap(item, maxDimensionPx: 1000);

        Assert.Equal(200, bmp.Width);
        Assert.Equal(120, bmp.Height);

        var tl = bmp.GetPixel(0, 0);
        var tr = bmp.GetPixel(199, 0);
        var bl = bmp.GetPixel(0, 119);
        var br = bmp.GetPixel(199, 119);
        var mid = bmp.GetPixel(100, 60);

        Assert.True(tl.R == 255 && tl.G == 0 && tl.B == 0 && tl.A == 255);
        Assert.True(tr.R == 0 && tr.G == 255 && tr.B == 0 && tr.A == 255);
        Assert.True(bl.R == 0 && bl.G == 0 && bl.B == 255 && bl.A == 255);
        Assert.True(br.R == 255 && br.G == 255 && br.B == 0 && br.A == 255);
        Assert.True(mid.R == 10 && mid.G == 180 && mid.B == 90 && mid.A == 255);
    }
}
