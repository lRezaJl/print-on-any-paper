using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class CollagePackerTests
{
    private static PrintPageItem MakeItem(string name, int wPx = 1050, int hPx = 1485, double collageScalePct = CollageItemLayout.DefaultScalePercent) => new()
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
        CollageLayout = new CollageItemLayout
        {
            ScalePercent = collageScalePct
        },
        Copies = 1
    };

    [Fact]
    public void FourDefaultScaledImages_PackOntoSingleA4Sheet_WithZeroGapAndFourCutLines()
    {
        var items = new[]
        {
            MakeItem("1.png"),
            MakeItem("2.png"),
            MakeItem("3.png"),
            MakeItem("4.png")
        };

        var settings = new CollageSettings
        {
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
            Assert.True(p.SourceCropSubRect.IsDefault);
        }
    }

    [Fact]
    public void SixImagesAt48Percent_PaginateAcrossTwoA4Sheets_WithGap()
    {
        var items = Enumerable.Range(1, 6).Select(i => MakeItem($"{i}.png", collageScalePct: 48.0)).ToList();
        var settings = new CollageSettings
        {
            GapMm = 1.0,
            AutoRotate = true
        };

        var result = CollagePacker.Pack(items, settings, MarginSpec.DefaultPrinter());

        Assert.Equal(2, result.Pages.Count);
        Assert.Equal(6, result.TotalItemsPlaced);
    }

    [Fact]
    public void CollageScale_IsNotConstrainedByItemPaperSizePreset_AndScalesToFullCollageContainer()
    {
        // Even with a tiny 50×50 mm individual paper preset, scaling to 100% in A4 Collage fills the A4 container.
        var item = MakeItem("photo.png", 1050, 1485, collageScalePct: 100.0);
        item.PaperSize = new PaperSizeSpec { Name = "Tiny50", WidthMm = 50.0, HeightMm = 50.0 };

        var result = CollagePacker.Pack(
            new[] { item },
            new CollageSettings { GapMm = 0.0, AutoRotate = false },
            MarginSpec.DefaultPrinter()); // A4 printable = 202 × 289 mm

        Assert.Single(result.Pages);
        var p = result.Pages[0].Placements[0];
        Assert.Equal(202.0, p.DestRectMm.Width, 1);
        Assert.Equal(285.7, p.DestRectMm.Height, 1);
        Assert.True(p.SourceCropSubRect.IsDefault);
    }

    [Fact]
    public void CollageSizing_IsCompletelyIndependentOfIndividualScaleAlignmentAndOffset()
    {
        var baseline = MakeItem("img.png", 1600, 1200, collageScalePct: 60.0);
        var mutatedIndividual = MakeItem("img.png", 1600, 1200, collageScalePct: 60.0);
        mutatedIndividual.PaperSize = new PaperSizeSpec { Name = "Small", WidthMm = 60.0, HeightMm = 80.0 };
        mutatedIndividual.Layout.ScalingMode = ImageScalingMode.Custom;
        mutatedIndividual.Layout.ScalePercent = 250.0;
        mutatedIndividual.Layout.CustomWidthMm = 180.0;
        mutatedIndividual.Layout.CustomHeightMm = 90.0;
        mutatedIndividual.Layout.OffsetXMm = 35.0;
        mutatedIndividual.Layout.OffsetYMm = -20.0;
        mutatedIndividual.Layout.Alignment = ContentAlignment9.BottomRight;

        var settings = new CollageSettings { GapMm = 0.0, AutoRotate = false };
        var r1 = CollagePacker.Pack(new[] { baseline }, settings, MarginSpec.DefaultPrinter());
        var r2 = CollagePacker.Pack(new[] { mutatedIndividual }, settings, MarginSpec.DefaultPrinter());

        var p1 = r1.Pages[0].Placements[0];
        var p2 = r2.Pages[0].Placements[0];
        Assert.Equal(p1.DestRectMm.Width, p2.DestRectMm.Width, 3);
        Assert.Equal(p1.DestRectMm.Height, p2.DestRectMm.Height, 3);
        Assert.Equal(p1.DestRectMm.X, p2.DestRectMm.X, 3);
        Assert.Equal(p1.DestRectMm.Y, p2.DestRectMm.Y, 3);
        Assert.True(p2.SourceCropSubRect.IsDefault);

        // Conversely, changing CollageLayout and ManualOffsets does NOT affect Individual LayoutCalculator!
        var indivBefore = LayoutCalculator.Calculate(baseline, MarginSpec.DefaultPrinter(), MarginSpec.DefaultPrinter());
        baseline.CollageLayout.ScalePercent = 95.0;
        settings.ManualOffsets[$"{baseline.Id}#0"] = new CollageTileOffset { OffsetXMm = 25.0, OffsetYMm = 15.0 };
        var indivAfter = LayoutCalculator.Calculate(baseline, MarginSpec.DefaultPrinter(), MarginSpec.DefaultPrinter());

        Assert.Equal(indivBefore.ImageDrawRectMm, indivAfter.ImageDrawRectMm);
    }

    [Fact]
    public void SharedCropAndRotation_DetermineCroppedDimensionsScaledInCollageContainer()
    {
        // 1000×1000 image cropped to a 1000×250 (4:1) horizontal strip -> at 100% on A4 (202×289 printable) = 202×50.5 mm.
        var item = MakeItem("banner.png", 1000, 1000, collageScalePct: 100.0);
        item.PaperSize = PaperSizeSpec.CreateA6(); // Must NOT limit width to 105 mm!
        item.Edits.Crop = new CropRect { Left = 0.0, Top = 0.25, Width = 1.0, Height = 0.25 };

        var result = CollagePacker.Pack(
            new[] { item },
            new CollageSettings { GapMm = 0.0, AutoRotate = false },
            MarginSpec.DefaultPrinter());

        var p = result.Pages[0].Placements[0];
        Assert.Equal(202.0, p.DestRectMm.Width, 1);
        Assert.Equal(50.5, p.DestRectMm.Height, 1);

        // Scaling to 50% scales the cropped dimensions proportionally (101 × 25.25 mm)
        item.CollageLayout.ScalePercent = 50.0;
        var halfResult = CollagePacker.Pack(
            new[] { item },
            new CollageSettings { GapMm = 0.0, AutoRotate = false },
            MarginSpec.DefaultPrinter());

        var hp = halfResult.Pages[0].Placements[0];
        Assert.Equal(101.0, hp.DestRectMm.Width, 1);
        Assert.Equal(25.25, hp.DestRectMm.Height, 1);
    }

    [Fact]
    public void ComputeFitAllOnOnePageScalePercent_FindsOptimalScaleWithGap()
    {
        var items = Enumerable.Range(1, 4).Select(i => MakeItem($"{i}.png")).ToList();
        var settings = new CollageSettings { GapMm = 4.0, AutoRotate = true };
        var margin = MarginSpec.DefaultPrinter();

        double optimal = CollagePacker.ComputeFitAllOnOnePageScalePercent(items, settings, margin);
        Assert.InRange(optimal, 45.0, 49.5);

        foreach (var item in items) item.CollageLayout.ScalePercent = optimal;
        var packed = CollagePacker.Pack(items, settings, margin);
        Assert.Single(packed.Pages);
        Assert.Equal(4, packed.Pages[0].Placements.Count);
    }

    [Fact]
    public void UnifiedPageMargin_BelowPrinterPrintableArea_PacksToPageMarginAndFlagsClipping()
    {
        var items = new[] { MakeItem("1.png"), MakeItem("2.png") };
        var pageMargin = MarginSpec.Uniform(2.0);
        var printerMargin = MarginSpec.Uniform(4.0);

        var result = CollagePacker.Pack(
            items,
            new CollageSettings { GapMm = 0.0 },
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
        var items = new[] { MakeItem("1.png"), MakeItem("2.png") };
        var pageMargin = MarginSpec.Uniform(10.0);
        var printerMargin = MarginSpec.Uniform(4.0);

        var result = CollagePacker.Pack(
            items,
            new CollageSettings { GapMm = 0.0 },
            pageMargin,
            printerMargin);

        Assert.Single(result.Pages);
        var page = result.Pages[0];
        Assert.Equal(10.0, page.PrintableRectMm.X, 2);
        Assert.Equal(190.0, page.PrintableRectMm.Width, 2);
        Assert.Equal(4.0, page.HardwarePrintableRectMm.X, 2);
        Assert.False(page.IsClippedByPrinterMargin);
    }

    [Fact]
    public void ManualTileOffset_ShiftsTileWithinSheetBounds_AndPreservesIdAndCollageScaleAcrossClone()
    {
        var item = MakeItem("1.png", collageScalePct: 65.0);
        var cloned = item.CloneSettingsOnly();
        Assert.Equal(item.Id, cloned.Id);
        Assert.Equal(65.0, cloned.CollageLayout.ScalePercent, 2);

        var settings = new CollageSettings { GapMm = 0.0 };
        var baseResult = CollagePacker.Pack(new[] { item }, settings, MarginSpec.Uniform(5.0));
        var baseTile = baseResult.Pages[0].Placements[0];

        settings.ManualOffsets[baseTile.TileKey] = new CollageTileOffset
        {
            OffsetXMm = 12.5,
            OffsetYMm = 8.0
        };

        var shifted = CollagePacker.Pack(new[] { cloned }, settings.Clone(), MarginSpec.Uniform(5.0));
        var movedTile = shifted.Pages[0].Placements[0];

        Assert.True(movedTile.HasManualOffset);
        Assert.Equal(baseTile.DestRectMm.X + 12.5, movedTile.DestRectMm.X, 2);
        Assert.Equal(baseTile.DestRectMm.Y + 8.0, movedTile.DestRectMm.Y, 2);
        Assert.Equal(baseTile.ImageRectMm.X + 12.5, movedTile.ImageRectMm.X, 2);
        Assert.Equal(baseTile.ImageRectMm.Y + 8.0, movedTile.ImageRectMm.Y, 2);

        // Extreme offset must clamp cleanly inside A4 sheet bounds
        settings.ManualOffsets[baseTile.TileKey] = new CollageTileOffset
        {
            OffsetXMm = 500.0,
            OffsetYMm = -500.0
        };
        var clamped = CollagePacker.Pack(new[] { cloned }, settings, MarginSpec.Uniform(5.0));
        var clampedTile = clamped.Pages[0].Placements[0];
        Assert.InRange(clampedTile.DestRectMm.Right, 0.0, 210.01);
        Assert.InRange(clampedTile.DestRectMm.Y, 0.0, 297.01);
    }

    [Fact]
    public void CustomAndA5CollageSheets_PackItemsToSelectedSheetDimensions_AndClonePreservesSheetInfo()
    {
        var items = Enumerable.Range(1, 4).Select(i => MakeItem($"img_{i}.png", 740, 1050)).ToList();

        var a5Settings = new CollageSettings
        {
            SheetPresetId = "builtin-a5",
            SheetName = "A5",
            SheetWidthMm = 148.0,
            SheetHeightMm = 210.0,
            GapMm = 0.0,
            AutoRotate = true
        };

        var cloned = a5Settings.Clone();
        Assert.Equal("builtin-a5", cloned.SheetPresetId);
        Assert.Equal("A5", cloned.SheetName);
        Assert.Equal(148.0, cloned.SheetWidthMm);
        Assert.Equal(210.0, cloned.SheetHeightMm);

        var result = CollagePacker.Pack(items, cloned, MarginSpec.DefaultPrinter());
        Assert.Single(result.Pages);
        Assert.Equal(148.0, result.Pages[0].SheetRectMm.Width, 2);
        Assert.Equal(210.0, result.Pages[0].SheetRectMm.Height, 2);
        Assert.Equal(4, result.Pages[0].Placements.Count);
        foreach (var p in result.Pages[0].Placements)
        {
            Assert.True(result.Pages[0].PrintableRectMm.Contains(p.DestRectMm, 0.1));
        }
    }

    [Fact]
    public void ManuallyPinnedTile_DoesNotJumpPositionOrPage_WhenSiblingTileScalesAcrossAreaThreshold()
    {
        var itemA = MakeItem("a.png", 1050, 1485, collageScalePct: 45.0);
        var itemB = MakeItem("b.png", 1050, 1485, collageScalePct: 45.0);
        var settings = new CollageSettings { GapMm = 0.0, AutoRotate = true };
        var margin = MarginSpec.DefaultPrinter();

        string keyA = $"{itemA.Id}#0";
        settings.ManualOffsets[keyA] = new CollageTileOffset
        {
            PositionXMm = 32.5,
            PositionYMm = 74.0,
            PageIndex = 0,
            Rotated90 = false,
            OffsetXMm = 28.5,
            OffsetYMm = 70.0
        };

        var clonedSettings = settings.Clone();
        Assert.Equal(32.5, clonedSettings.ManualOffsets[keyA].PositionXMm);
        Assert.Equal(74.0, clonedSettings.ManualOffsets[keyA].PositionYMm);
        Assert.Equal(0, clonedSettings.ManualOffsets[keyA].PageIndex);
        Assert.False(clonedSettings.ManualOffsets[keyA].Rotated90);

        foreach (double siblingScale in new[] { 45.0, 90.0, 20.0, 75.0 })
        {
            itemB.CollageLayout.ScalePercent = siblingScale;
            var packed = CollagePacker.Pack(new[] { itemA, itemB }, clonedSettings, margin);
            var tileA = packed.Pages[0].Placements.FirstOrDefault(p => p.TileKey == keyA);
            Assert.NotNull(tileA);
            Assert.True(tileA!.HasManualOffset);
            Assert.False(tileA.Rotated90);
            Assert.Equal(32.5, tileA.DestRectMm.X, 2);
            Assert.Equal(74.0, tileA.DestRectMm.Y, 2);
            Assert.Equal(32.5, tileA.ImageRectMm.X, 2);
            Assert.Equal(74.0, tileA.ImageRectMm.Y, 2);
        }
    }

    [Fact]
    public void AutoFitPack_PreservesQueueOrderSlots_WhenSiblingScaleChangesWithinSamePageCount()
    {
        var items = Enumerable.Range(1, 4).Select(i => MakeItem($"img_{i}.png", collageScalePct: 50.0)).ToList();
        var settings = new CollageSettings { GapMm = 0.0, AutoRotate = true };
        var margin = MarginSpec.DefaultPrinter();

        var before = CollagePacker.Pack(items, settings, margin);
        Assert.Single(before.Pages);
        var beforeOrder = before.Pages[0].Placements.Select(p => p.TileKey).ToList();
        var slot0Before = before.Pages[0].Placements[0].DestRectMm;
        var slot1Before = before.Pages[0].Placements[1].DestRectMm;

        // Shrink item #2 below item #3 and #4's area — slots must stay in queue order rather than swapping!
        items[1].CollageLayout.ScalePercent = 45.0;
        var after = CollagePacker.Pack(items, settings, margin);
        Assert.Single(after.Pages);
        var afterOrder = after.Pages[0].Placements.Select(p => p.TileKey).ToList();

        Assert.Equal(beforeOrder, afterOrder);
        Assert.Equal(slot0Before.X, after.Pages[0].Placements[0].DestRectMm.X, 2);
        Assert.Equal(slot0Before.Y, after.Pages[0].Placements[0].DestRectMm.Y, 2);
        Assert.Equal(slot1Before.X, after.Pages[0].Placements[1].DestRectMm.X, 2);
        Assert.Equal(slot1Before.Y, after.Pages[0].Placements[1].DestRectMm.Y, 2);
    }

    [Fact]
    public void ComputeAnchoredResizePosition_KeepsOppositeCornerFixed_ForAllCornersAndRotatedTiles()
    {
        var sheet = new RectMm(0, 0, 210, 297);
        var start = new RectMm(50, 60, 60, 80); // Right=110, Bottom=140

        // Unrotated resize to 90 × 120
        var (nwX, nwY, nwRot) = CollagePacker.ComputeAnchoredResizePosition(start, false, 90, 120, sheet, CollageResizeHandle.TopLeft);
        Assert.False(nwRot);
        Assert.Equal(start.Right, nwX + 90, 2);
        Assert.Equal(start.Bottom, nwY + 120, 2);

        var (neX, neY, _) = CollagePacker.ComputeAnchoredResizePosition(start, false, 90, 120, sheet, CollageResizeHandle.TopRight);
        Assert.Equal(start.X, neX, 2);
        Assert.Equal(start.Bottom, neY + 120, 2);

        var (swX, swY, _) = CollagePacker.ComputeAnchoredResizePosition(start, false, 90, 120, sheet, CollageResizeHandle.BottomLeft);
        Assert.Equal(start.Right, swX + 90, 2);
        Assert.Equal(start.Y, swY, 2);

        var (seX, seY, _) = CollagePacker.ComputeAnchoredResizePosition(start, false, 90, 120, sheet, CollageResizeHandle.BottomRight);
        Assert.Equal(start.X, seX, 2);
        Assert.Equal(start.Y, seY, 2);

        // Rotated90 resize: unrotated 120×60 draws as 60×120 when rotated 90°
        var rotStart = new RectMm(80, 70, 40, 80); // Right=120, Bottom=150
        var (rX, rY, rRot) = CollagePacker.ComputeAnchoredResizePosition(rotStart, true, 120, 60, sheet, CollageResizeHandle.TopLeft);
        Assert.True(rRot);
        Assert.Equal(rotStart.Right, rX + 60, 2);
        Assert.Equal(rotStart.Bottom, rY + 120, 2);

        // When rotated dimensions exceed sheet width (unrotated 160×240 -> rotated width 240 > 210), gracefully unrotates and clamps
        var (ovX, ovY, ovRot) = CollagePacker.ComputeAnchoredResizePosition(rotStart, true, 160, 240, sheet, CollageResizeHandle.TopLeft);
        Assert.False(ovRot);
        Assert.InRange(ovX, 0.0, sheet.Width - 160.0 + 0.01);
        Assert.InRange(ovY, 0.0, sheet.Height - 240.0 + 0.01);
    }

    [Fact]
    public void ComputePlacementEffectiveDpi_HandlesUnrotatedRotated90AndCroppedTiles()
    {
        // 2000×1000 px landscape image -> at 101.6×50.8 mm (4×2 in), exact DPI is 500
        var item = MakeItem("wide.png", 2000, 1000);
        var unrotated = new CollagePlacement
        {
            TileKey = $"{item.Id}#0",
            Item = item,
            DestRectMm = new RectMm(10, 10, 101.6, 50.8),
            ImageRectMm = new RectMm(10, 10, 101.6, 50.8),
            Rotated90 = false
        };
        Assert.Equal(500, CollagePacker.ComputePlacementEffectiveDpi(unrotated));

        // Same image rotated 90° into 50.8×101.6 mm -> must STILL report 500 DPI (not 250!)
        var rotated = new CollagePlacement
        {
            TileKey = $"{item.Id}#0",
            Item = item,
            DestRectMm = new RectMm(10, 10, 50.8, 101.6),
            ImageRectMm = new RectMm(10, 10, 50.8, 101.6),
            Rotated90 = true
        };
        Assert.Equal(500, CollagePacker.ComputePlacementEffectiveDpi(rotated));

        // Cropped to half width & half height (1000×500 effective px) at same 101.6×50.8 mm -> 250 DPI
        item.Edits.Crop = new CropRect { Left = 0.25, Top = 0.25, Width = 0.5, Height = 0.5 };
        Assert.Equal(250, CollagePacker.ComputePlacementEffectiveDpi(unrotated));
    }

    [Fact]
    public void ManuallyPinnedTile_WithHigherPageIndex_NeverLeavesEmptyLeadingPages()
    {
        var item = MakeItem("solo.png", collageScalePct: 40.0);
        var settings = new CollageSettings { GapMm = 0.0, AutoRotate = false };
        settings.ManualOffsets[$"{item.Id}#0"] = new CollageTileOffset
        {
            PositionXMm = 20.0,
            PositionYMm = 30.0,
            PageIndex = 2
        };

        var result = CollagePacker.Pack(new[] { item }, settings, MarginSpec.DefaultPrinter());
        Assert.Single(result.Pages);
        Assert.Equal(0, result.Pages[0].PageIndex);
        Assert.Single(result.Pages[0].Placements);
        Assert.Equal(20.0, result.Pages[0].Placements[0].DestRectMm.X, 2);
        Assert.Equal(30.0, result.Pages[0].Placements[0].DestRectMm.Y, 2);
    }
}
