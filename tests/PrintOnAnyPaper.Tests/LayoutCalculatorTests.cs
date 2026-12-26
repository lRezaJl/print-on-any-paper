using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class LayoutCalculatorTests
{
    [Fact]
    public void FitToPrintable_A6With4mmPageMargin_StaysStrictlyInsideSafeArea()
    {
        var paper = PaperSizeSpec.CreateA6();
        var printerMargin = MarginSpec.DefaultPrinter(); // 4mm
        var pageMargin = MarginSpec.Uniform(4.0);
        var layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.FitToPrintable,
            Alignment = ContentAlignment9.Center
        };

        var result = LayoutCalculator.Calculate(paper, printerMargin, pageMargin, layout, 105.0 / 148.5);

        Assert.Equal(105.0, result.PaperRectMm.Width, 2);
        Assert.Equal(148.5, result.PaperRectMm.Height, 2);
        Assert.Equal(4.0, result.HardwarePrintableRectMm.X, 2);
        Assert.Equal(4.0, result.HardwarePrintableRectMm.Y, 2);
        Assert.Equal(97.0, result.HardwarePrintableRectMm.Width, 2);
        Assert.Equal(140.5, result.HardwarePrintableRectMm.Height, 2);
        Assert.True(result.HardwarePrintableRectMm.Contains(result.ImageDrawRectMm));
        Assert.False(result.IsClippedByPrinterMargin);
    }

    [Fact]
    public void FitToPrintable_PageMarginBelowPrinterMargin_HonorsUserMarginAndFlagsClipping()
    {
        var paper = PaperSizeSpec.CreateA6();
        var printerMargin = MarginSpec.Uniform(4.0);
        var pageMargin = MarginSpec.Uniform(2.0);
        var layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.FitToPrintable,
            Alignment = ContentAlignment9.Center
        };

        var result = LayoutCalculator.Calculate(paper, printerMargin, pageMargin, layout, 105.0 / 148.5);

        Assert.Equal(2.0, result.CustomMarginRectMm.X, 2);
        Assert.Equal(2.0, result.CustomMarginRectMm.Y, 2);
        Assert.Equal(101.0, result.CustomMarginRectMm.Width, 2);
        Assert.Equal(144.5, result.CustomMarginRectMm.Height, 2);
        Assert.True(result.IsClippedByPrinterMargin);
        Assert.Equal(4.0, result.VisiblePrintedRectMm.X, 2);
        Assert.Equal(97.0, result.VisiblePrintedRectMm.Width, 2);
    }

    [Fact]
    public void MarginSpec_IsBelowAndGetSidesBelow_DetectSidesBelowPrintableAreaWithTolerance()
    {
        var printer = new MarginSpec { TopMm = 4.23, RightMm = 4.23, BottomMm = 12.7, LeftMm = 4.23, IsUniform = false };

        // Rounded display value (4.2 vs 4.23) stays within 0.05 mm tolerance -> no false warning
        var matchingRounded = new MarginSpec { TopMm = 4.2, RightMm = 4.2, BottomMm = 12.7, LeftMm = 4.2, IsUniform = false };
        Assert.False(matchingRounded.IsBelow(printer));
        Assert.Empty(matchingRounded.GetSidesBelow(printer));

        // Bottom & Left below printer printable area -> flags exact sides
        var tooSmall = new MarginSpec { TopMm = 5.0, RightMm = 5.0, BottomMm = 6.0, LeftMm = 2.0, IsUniform = false };
        Assert.True(tooSmall.IsBelow(printer));
        Assert.Equal(new[] { "Bottom", "Left" }, tooSmall.GetSidesBelow(printer));
    }

    [Fact]
    public void FitToPaper_A6With4mmPrinterMargin_ShowsExactWysiwygClipping()
    {
        var paper = PaperSizeSpec.CreateA6();
        var printerMargin = MarginSpec.DefaultPrinter(); // 4mm
        var userMargin = MarginSpec.Zero();
        var layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.FitToPaper,
            Alignment = ContentAlignment9.Center
        };

        var result = LayoutCalculator.Calculate(paper, printerMargin, userMargin, layout, 105.0 / 148.5);

        // Full paper placement
        Assert.Equal(0.0, result.ImageDrawRectMm.X, 2);
        Assert.Equal(0.0, result.ImageDrawRectMm.Y, 2);
        Assert.Equal(105.0, result.ImageDrawRectMm.Width, 2);
        Assert.Equal(148.5, result.ImageDrawRectMm.Height, 2);

        // Visible printed area accurately clipped by 4mm hardware dead zone
        Assert.True(result.IsClippedByPrinterMargin);
        Assert.Equal(4.0, result.VisiblePrintedRectMm.X, 2);
        Assert.Equal(4.0, result.VisiblePrintedRectMm.Y, 2);
        Assert.Equal(97.0, result.VisiblePrintedRectMm.Width, 2);
        Assert.Equal(140.5, result.VisiblePrintedRectMm.Height, 2);
    }

    [Fact]
    public void FillCrop_FillsFullPaperEdgeToEdge_IndependentOfPrinterUnprintableMargin()
    {
        var paper = PaperSizeSpec.CreateA6();
        var layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.FillCrop,
            Alignment = ContentAlignment9.Center
        };

        var r4 = LayoutCalculator.Calculate(paper, MarginSpec.Uniform(4.0), MarginSpec.Zero(), layout, 1.0);
        var r8 = LayoutCalculator.Calculate(paper, MarginSpec.Uniform(8.0), MarginSpec.Zero(), layout, 1.0);

        // Both fill the EXACT 105 × 148.5 mm physical paper edge-to-edge!
        Assert.Equal(0.0, r4.ImageDrawRectMm.X, 2);
        Assert.Equal(0.0, r4.ImageDrawRectMm.Y, 2);
        Assert.Equal(105.0, r4.ImageDrawRectMm.Width, 2);
        Assert.Equal(148.5, r4.ImageDrawRectMm.Height, 2);
        Assert.Equal(r4.ImageDrawRectMm, r8.ImageDrawRectMm);
        Assert.True(r4.IsClippedByPrinterMargin);
        Assert.Equal(97.0, r4.VisiblePrintedRectMm.Width, 2);
        Assert.Equal(89.0, r8.VisiblePrintedRectMm.Width, 2);
    }

    [Fact]
    public void CustomMargin_MeasuredDirectlyFromPhysicalPaperEdge()
    {
        var paper = PaperSizeSpec.CreateA6();
        var result = LayoutCalculator.Calculate(
            paper,
            MarginSpec.Uniform(4.0),
            MarginSpec.Uniform(10.0),
            new ItemLayoutSettings { OrientationMode = PaperOrientationMode.Portrait, ScalingMode = ImageScalingMode.FitToPrintable },
            1.0);

        // Custom Margin = 10 mm from paper edge (NOT 4+10=14 mm!) -> 85 × 128.5 mm target
        Assert.Equal(10.0, result.CustomMarginRectMm.X, 2);
        Assert.Equal(10.0, result.CustomMarginRectMm.Y, 2);
        Assert.Equal(85.0, result.CustomMarginRectMm.Width, 2);
        Assert.Equal(128.5, result.CustomMarginRectMm.Height, 2);
        Assert.Equal(85.0, result.ImageDrawRectMm.Width, 2);
        Assert.Equal(85.0, result.ImageDrawRectMm.Height, 2);
        Assert.Equal(10.0, result.ImageDrawRectMm.X, 2);
    }

    [Fact]
    public void AutoOrientation_SwitchesPaperToLandscapeForWideImage()
    {
        var paper = PaperSizeSpec.CreateA6();
        var result = LayoutCalculator.Calculate(
            paper,
            MarginSpec.DefaultPrinter(),
            MarginSpec.Zero(),
            new ItemLayoutSettings { OrientationMode = PaperOrientationMode.Auto },
            16.0 / 9.0);

        Assert.True(result.IsLandscapePaper);
        Assert.Equal(148.5, result.PaperRectMm.Width, 2);
        Assert.Equal(105.0, result.PaperRectMm.Height, 2);
    }

    [Fact]
    public void CustomSizeAndOffset_AppliesExactDimensionsIndependentOfPrinterMargin()
    {
        var layout = new ItemLayoutSettings
        {
            OrientationMode = PaperOrientationMode.Portrait,
            ScalingMode = ImageScalingMode.Custom,
            CustomWidthMm = 50.0,
            LockAspectRatio = true,
            Alignment = ContentAlignment9.TopLeft,
            OffsetXMm = 3.5,
            OffsetYMm = 2.5
        };

        var r4 = LayoutCalculator.Calculate(PaperSizeSpec.CreateA6(), MarginSpec.Uniform(4.0), MarginSpec.Zero(), layout, 2.0);
        var r10 = LayoutCalculator.Calculate(PaperSizeSpec.CreateA6(), MarginSpec.Uniform(10.0), MarginSpec.Zero(), layout, 2.0);

        // Exact 50 × 25 mm at (3.5, 2.5) from physical paper edge, unaffected by printer preview margin!
        Assert.Equal(50.0, r4.ImageDrawRectMm.Width, 2);
        Assert.Equal(25.0, r4.ImageDrawRectMm.Height, 2);
        Assert.Equal(3.5, r4.ImageDrawRectMm.X, 2);
        Assert.Equal(2.5, r4.ImageDrawRectMm.Y, 2);
        Assert.Equal(r4.ImageDrawRectMm, r10.ImageDrawRectMm);
    }
}
