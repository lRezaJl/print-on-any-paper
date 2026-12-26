using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class CollagePackerTests
{
    private static PrintPageItem MakeA6Item(string name, int wPx = 1050, int hPx = 1485) => new()
    {
        DisplayName = name,
        SourcePixelWidth = wPx,
        SourcePixelHeight = hPx,
        PaperSize = PaperSizeSpec.CreateA6(),
        UserMargin = MarginSpec.Zero(),
        Layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.FitToPrintable
        },
        Copies = 1
    };

    [Fact]
    public void FourA6PrintableImages_PackOntoSingleA4Sheet_WithZeroGapAndFourCutLines()
    {
        var items = new[]
        {
            MakeA6Item("1.png"),
            MakeA6Item("2.png"),
            MakeA6Item("3.png"),
            MakeA6Item("4.png")
        };

        var settings = new CollageSettings
        {
            SizingSource = CollageSizingSource.ActualPrintedImage,
            GapMm = 0.0,
            ShowCutLines = true,
            AutoRotate = true
        };

        var result = CollagePacker.Pack(items, settings, MarginSpec.DefaultPrinter());

        Assert.Single(result.Pages);
        Assert.Equal(4, result.Pages[0].Placements.Count);
        Assert.Equal(4, result.Pages[0].CutLineRectsMm.Count);

        foreach (var p in result.Pages[0].Placements)
        {
            Assert.True(result.Pages[0].PrintableRectMm.Contains(p.DestRectMm, 0.1));
        }
    }

    [Fact]
    public void SixA6PrintableImages_PaginateAcrossTwoA4Sheets()
    {
        var items = Enumerable.Range(1, 6).Select(i => MakeA6Item($"{i}.png")).ToList();
        var settings = new CollageSettings
        {
            SizingSource = CollageSizingSource.ActualPrintedImage,
            GapMm = 1.0,
            AutoRotate = true
        };

        var result = CollagePacker.Pack(items, settings, MarginSpec.DefaultPrinter());

        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(6, result.TotalItemsPlaced);
    }

    [Fact]
    public void ItemPaperFrame_OversizedFrame_AutoScalesToFitA4PrintableArea()
    {
        var big = new PrintPageItem
        {
            DisplayName = "Poster.png",
            SourcePixelWidth = 3000,
            SourcePixelHeight = 4000,
            PaperSize = new PaperSizeSpec { Name = "Big", WidthMm = 250, HeightMm = 350 },
            Layout = new ItemLayoutSettings { OrientationMode = PaperOrientationMode.Portrait }
        };

        var settings = new CollageSettings
        {
            SizingSource = CollageSizingSource.ItemPaperFrame,
            AutoScaleFrameIfNeeded = true,
            GapMm = 0.0
        };

        var result = CollagePacker.Pack(new[] { big }, settings, MarginSpec.DefaultPrinter());

        Assert.Single(result.Pages);
        Assert.True(result.AnyItemAutoScaled);
        Assert.True(result.Pages[0].PrintableRectMm.Contains(result.Pages[0].Placements[0].DestRectMm, 0.2));
    }

    [Fact]
    public void ActualPrintedImage_FitToPaperItem_PreservesFullItemDimensionsInsideA4Sheet()
    {
        var item = MakeA6Item("fullbleed.png", 1050, 1485);
        item.Layout.ScalingMode = ImageScalingMode.FitToPaper; // 105 × 148.5 mm on A6

        var result = CollagePacker.Pack(
            new[] { item },
            new CollageSettings { SizingSource = CollageSizingSource.ActualPrintedImage, GapMm = 0.0 },
            MarginSpec.DefaultPrinter());

        Assert.Single(result.Pages);
        var p = result.Pages[0].Placements[0];
        // Placed inside A4 printable area: keeps full 105 × 148.5 mm without chopping 4mm per side!
        Assert.Equal(105.0, p.DestRectMm.Width, 1);
        Assert.Equal(148.5, p.DestRectMm.Height, 1);
        Assert.True(p.SourceCropSubRect.IsDefault);
    }

    [Fact]
    public void ActualPrintedImage_OversizedOffsetItem_ClipsToPaperEdgeWithoutSquashing()
    {
        var item = MakeA6Item("oversized.png", 1000, 1000);
        item.Layout.ScalingMode = ImageScalingMode.Custom;
        item.Layout.CustomWidthMm = 140.0;
        item.Layout.CustomHeightMm = 140.0; // Wider than 105 mm A6 paper -> clipped horizontally to 105 mm

        var result = CollagePacker.Pack(
            new[] { item },
            new CollageSettings { SizingSource = CollageSizingSource.ActualPrintedImage, GapMm = 0.0 },
            MarginSpec.DefaultPrinter());

        Assert.Single(result.Pages);
        var p = result.Pages[0].Placements[0];
        Assert.Equal(105.0, p.DestRectMm.Width, 1);
        Assert.Equal(140.0, p.DestRectMm.Height, 1);
        Assert.False(p.SourceCropSubRect.IsDefault);
        Assert.InRange(p.SourceCropSubRect.Width, 0.74, 0.76); // 105 / 140 = 0.75
        Assert.InRange(p.SourceCropSubRect.Left, 0.12, 0.13);  // (1 - 0.75) / 2 = 0.125
    }

    [Fact]
    public void UnifiedPageMargin_BelowPrinterPrintableArea_PacksToPageMarginAndFlagsClipping()
    {
        var items = new[] { MakeA6Item("1.png"), MakeA6Item("2.png") };
        var pageMargin = MarginSpec.Uniform(2.0);
        var printerMargin = MarginSpec.Uniform(4.0);

        var result = CollagePacker.Pack(
            items,
            new CollageSettings { SizingSource = CollageSizingSource.ActualPrintedImage, GapMm = 0.0 },
            pageMargin,
            printerMargin);

        Assert.Single(result.Pages);
        var page = result.Pages[0];
        Assert.Equal(2.0, page.PrintableRectMm.X, 2);
        Assert.Equal(4.0, page.HardwarePrintableRectMm.X, 2);
        Assert.True(page.IsClippedByPrinterMargin);
    }

    [Fact]
    public void UnifiedPageMargin_AbovePrinterPrintableArea_PacksInsideLargerMarginWithoutClipping()
    {
        var items = new[] { MakeA6Item("1.png"), MakeA6Item("2.png") };
        var pageMargin = MarginSpec.Uniform(10.0);
        var printerMargin = MarginSpec.Uniform(4.0);

        var result = CollagePacker.Pack(
            items,
            new CollageSettings { SizingSource = CollageSizingSource.ActualPrintedImage, GapMm = 0.0 },
            pageMargin,
            printerMargin);

        Assert.Single(result.Pages);
        var page = result.Pages[0];
        Assert.Equal(10.0, page.PrintableRectMm.X, 2);
        Assert.Equal(190.0, page.PrintableRectMm.Width, 2);
        Assert.Equal(4.0, page.HardwarePrintableRectMm.X, 2);
        Assert.False(page.IsClippedByPrinterMargin);
    }
}
