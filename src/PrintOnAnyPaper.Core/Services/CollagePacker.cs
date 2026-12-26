using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public sealed class CollagePlacement
{
    public PrintPageItem Item { get; init; } = null!;
    public RectMm DestRectMm { get; init; }
    public RectMm ImageRectMm { get; init; }
    public CropRect SourceCropSubRect { get; init; } = CropRect.Full();
    public bool Rotated90 { get; init; }
    public double ScaleFactor { get; init; } = 1.0;
    public CollageSizingSource SizingSource { get; init; }
}

public sealed class CollagePage
{
    public int PageIndex { get; init; }
    public RectMm SheetRectMm { get; init; }
    public RectMm PrintableRectMm { get; init; }
    public RectMm HardwarePrintableRectMm { get; init; }
    public MarginSpec PageMargin { get; init; } = MarginSpec.DefaultPrinter();
    public MarginSpec PrinterMargin { get; init; } = MarginSpec.DefaultPrinter();
    public List<CollagePlacement> Placements { get; } = new();
    public List<RectMm> CutLineRectsMm => Placements.Select(p => p.DestRectMm).ToList();
    public bool IsClippedByPrinterMargin => Placements.Any(p => !HardwarePrintableRectMm.Contains(p.DestRectMm, 0.08));
}

public sealed class CollageLayoutResult
{
    public List<CollagePage> Pages { get; } = new();
    public int TotalItemsPlaced => Pages.Sum(p => p.Placements.Count);
    public bool AnyItemAutoScaled => Pages.Any(p => p.Placements.Any(x => x.ScaleFactor < 0.999));
}

internal sealed class MaxRectsBin
{
    private readonly double _originX;
    private readonly double _originY;
    private readonly double _binW;
    private readonly double _binH;
    private readonly double _gap;
    private readonly bool _allowRotate;
    private readonly List<RectMm> _freeRects = new();

    public MaxRectsBin(double originX, double originY, double width, double height, double gap, bool allowRotate)
    {
        _originX = originX;
        _originY = originY;
        _binW = width;
        _binH = height;
        _gap = Math.Max(0.0, gap);
        _allowRotate = allowRotate;
        // Expand virtual bin slightly so the rightmost/bottommost item does not need trailing gap.
        _freeRects.Add(new RectMm(0, 0, width + _gap, height + _gap));
    }

    public bool TryPlace(double w, double h, out RectMm placedMm, out bool rotated90)
    {
        double reqW = w + _gap;
        double reqH = h + _gap;
        const double eps = 0.05;

        int bestIdx = -1;
        double bestShortSide = double.MaxValue;
        double bestLongSide = double.MaxValue;
        bool bestRotated = false;
        RectMm bestRect = default;

        for (int i = 0; i < _freeRects.Count; i++)
        {
            var free = _freeRects[i];

            if (free.Width + eps >= reqW && free.Height + eps >= reqH)
            {
                double remX = Math.Max(0, free.Width - reqW);
                double remY = Math.Max(0, free.Height - reqH);
                double shortSide = Math.Min(remX, remY);
                double longSide = Math.Max(remX, remY);
                if (shortSide < bestShortSide || (Math.Abs(shortSide - bestShortSide) < 0.01 && longSide < bestLongSide))
                {
                    bestIdx = i;
                    bestShortSide = shortSide;
                    bestLongSide = longSide;
                    bestRotated = false;
                    bestRect = new RectMm(free.X, free.Y, reqW, reqH);
                }
            }

            if (_allowRotate && Math.Abs(w - h) > 0.1 && free.Width + eps >= reqH && free.Height + eps >= reqW)
            {
                double remX = Math.Max(0, free.Width - reqH);
                double remY = Math.Max(0, free.Height - reqW);
                double shortSide = Math.Min(remX, remY);
                double longSide = Math.Max(remX, remY);
                if (shortSide < bestShortSide || (Math.Abs(shortSide - bestShortSide) < 0.01 && longSide < bestLongSide))
                {
                    bestIdx = i;
                    bestShortSide = shortSide;
                    bestLongSide = longSide;
                    bestRotated = true;
                    bestRect = new RectMm(free.X, free.Y, reqH, reqW);
                }
            }
        }

        if (bestIdx < 0)
        {
            placedMm = default;
            rotated90 = false;
            return false;
        }

        double actualW = bestRotated ? h : w;
        double actualH = bestRotated ? w : h;

        // Guard against floating-point overshoot beyond physical printable bin.
        if (bestRect.X + actualW > _binW + eps || bestRect.Y + actualH > _binH + eps)
        {
            placedMm = default;
            rotated90 = false;
            return false;
        }

        SplitAndPrune(bestRect);
        placedMm = new RectMm(_originX + bestRect.X, _originY + bestRect.Y, actualW, actualH);
        rotated90 = bestRotated;
        return true;
    }

    private void SplitAndPrune(RectMm used)
    {
        var newFree = new List<RectMm>(_freeRects.Count + 4);
        const double eps = 0.01;

        foreach (var free in _freeRects)
        {
            if (used.X >= free.Right - eps || used.Right <= free.X + eps ||
                used.Y >= free.Bottom - eps || used.Bottom <= free.Y + eps)
            {
                newFree.Add(free);
                continue;
            }

            // Left split
            if (used.X > free.X + eps)
                newFree.Add(new RectMm(free.X, free.Y, used.X - free.X, free.Height));
            // Right split
            if (used.Right < free.Right - eps)
                newFree.Add(new RectMm(used.Right, free.Y, free.Right - used.Right, free.Height));
            // Top split
            if (used.Y > free.Y + eps)
                newFree.Add(new RectMm(free.X, free.Y, free.Width, used.Y - free.Y));
            // Bottom split
            if (used.Bottom < free.Bottom - eps)
                newFree.Add(new RectMm(free.X, used.Bottom, free.Width, free.Bottom - used.Bottom));
        }

        // Remove redundant free rectangles completely contained inside another free rectangle.
        _freeRects.Clear();
        for (int i = 0; i < newFree.Count; i++)
        {
            bool contained = false;
            for (int j = 0; j < newFree.Count; j++)
            {
                if (i == j) continue;
                if (newFree[j].Contains(newFree[i], 0.01))
                {
                    contained = true;
                    break;
                }
            }
            if (!contained && !newFree[i].IsEmpty)
            {
                _freeRects.Add(newFree[i]);
            }
        }
    }
}

public static class CollagePacker
{
    private sealed record PackCandidate(
        PrintPageItem Item,
        double TileW,
        double TileH,
        RectMm LocalImageRect,
        CropRect SourceCropSubRect,
        double ScaleFactor);

    public static CollageLayoutResult Pack(
        IEnumerable<PrintPageItem> items,
        CollageSettings settings,
        MarginSpec pageMargin,
        MarginSpec? printerUnprintableMargin = null)
    {
        double sheetW = Math.Max(20.0, settings.SheetWidthMm);
        double sheetH = Math.Max(20.0, settings.SheetHeightMm);
        var sheetRect = new RectMm(0, 0, sheetW, sheetH);
        var activeMargin = pageMargin.Clone();
        var hwMargin = (printerUnprintableMargin ?? pageMargin).Clone();
        var printableRect = sheetRect.Inset(activeMargin);
        var hwPrintableRect = sheetRect.Inset(hwMargin);

        var candidates = new List<PackCandidate>();
        foreach (var item in items)
        {
            int copies = Math.Max(1, item.Copies);
            var layout = LayoutCalculator.Calculate(item, hwMargin, activeMargin);

            double tileW;
            double tileH;
            RectMm localImageRect;
            double scaleFactor = 1.0;

            CropRect effectiveSubCrop = layout.SourceCropSubRect.Clone();

            if (settings.SizingSource == CollageSizingSource.ItemPaperFrame)
            {
                tileW = layout.PaperRectMm.Width;
                tileH = layout.PaperRectMm.Height;
                localImageRect = layout.ImageDrawRectMm;

                if (settings.AutoScaleFrameIfNeeded)
                {
                    scaleFactor = ComputeFitScale(tileW, tileH, printableRect.Width, printableRect.Height, settings.AutoRotate);
                    if (scaleFactor < 0.9999)
                    {
                        tileW *= scaleFactor;
                        tileH *= scaleFactor;
                        localImageRect = new RectMm(
                            localImageRect.X * scaleFactor,
                            localImageRect.Y * scaleFactor,
                            localImageRect.Width * scaleFactor,
                            localImageRect.Height * scaleFactor);
                    }
                }
            }
            else
            {
                var draw = layout.ImageDrawRectMm;
                // Clip only to the item's own physical paper bounds (NOT its per-sheet hardware dead zone,
                // because in A4 Collage the item is placed inside the A4 sheet's printable area!).
                var onPaper = draw.Intersect(layout.PaperRectMm);
                var printed = onPaper.IsEmpty ? draw : onPaper;

                // If the item extends past its own paper edges (e.g. Custom oversized or Offset),
                // compose the visible sub-rectangle into SourceCropSubRect so Collage crops instead of squashing.
                if (!draw.IsEmpty && !printed.IsEmpty &&
                    (Math.Abs(printed.X - draw.X) > 0.05 ||
                     Math.Abs(printed.Y - draw.Y) > 0.05 ||
                     Math.Abs(printed.Width - draw.Width) > 0.05 ||
                     Math.Abs(printed.Height - draw.Height) > 0.05))
                {
                    double fx = Math.Clamp((printed.X - draw.X) / draw.Width, 0.0, 0.99);
                    double fy = Math.Clamp((printed.Y - draw.Y) / draw.Height, 0.0, 0.99);
                    double fw = Math.Clamp(printed.Width / draw.Width, 0.01, 1.0 - fx);
                    double fh = Math.Clamp(printed.Height / draw.Height, 0.01, 1.0 - fy);

                    var baseCrop = effectiveSubCrop.Clamp(0.01);
                    effectiveSubCrop = new CropRect
                    {
                        Left = baseCrop.Left + fx * baseCrop.Width,
                        Top = baseCrop.Top + fy * baseCrop.Height,
                        Width = fw * baseCrop.Width,
                        Height = fh * baseCrop.Height
                    }.Clamp(0.01);
                }

                tileW = Math.Max(1.0, printed.Width);
                tileH = Math.Max(1.0, printed.Height);
                localImageRect = new RectMm(0, 0, tileW, tileH);

                double fitScale = ComputeFitScale(tileW, tileH, printableRect.Width, printableRect.Height, settings.AutoRotate);
                if (fitScale < 0.9999)
                {
                    scaleFactor = fitScale;
                    tileW *= fitScale;
                    tileH *= fitScale;
                    localImageRect = new RectMm(0, 0, tileW, tileH);
                }
            }

            for (int c = 0; c < copies; c++)
            {
                candidates.Add(new PackCandidate(item, tileW, tileH, localImageRect, effectiveSubCrop, scaleFactor));
            }
        }

        // First-fit-decreasing by area gives much tighter packing on A4 sheets.
        candidates.Sort((a, b) => (b.TileW * b.TileH).CompareTo(a.TileW * a.TileH));

        // Try both natural-orientation-first and rotation-allowed packing; keep the one
        // that uses fewer A4 pages (tie-breaking on fewer rotations for cleaner output).
        if (settings.AutoRotate)
        {
            var noRot = PackWithRotateSetting(candidates, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: false);
            var withRot = PackWithRotateSetting(candidates, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: true);
            return noRot.Pages.Count <= withRot.Pages.Count ? noRot : withRot;
        }

        return PackWithRotateSetting(candidates, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: false);
    }

    private static CollageLayoutResult PackWithRotateSetting(
        List<PackCandidate> candidates,
        RectMm sheetRect,
        RectMm printableRect,
        RectMm hwPrintableRect,
        CollageSettings settings,
        MarginSpec pageMargin,
        MarginSpec printerUnprintableMargin,
        bool allowRotate)
    {
        var result = new CollageLayoutResult();
        var bins = new List<(CollagePage Page, MaxRectsBin Bin)>();

        foreach (var cand in candidates)
        {
            bool placed = false;
            foreach (var (page, bin) in bins)
            {
                if (bin.TryPlace(cand.TileW, cand.TileH, out var dest, out bool rot90))
                {
                    page.Placements.Add(CreatePlacement(cand, dest, rot90, settings.SizingSource));
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                var newPage = new CollagePage
                {
                    PageIndex = bins.Count,
                    SheetRectMm = sheetRect,
                    PrintableRectMm = printableRect,
                    HardwarePrintableRectMm = hwPrintableRect,
                    PageMargin = pageMargin.Clone(),
                    PrinterMargin = printerUnprintableMargin.Clone()
                };
                var newBin = new MaxRectsBin(
                    printableRect.X, printableRect.Y,
                    printableRect.Width, printableRect.Height,
                    settings.GapMm, allowRotate);

                if (newBin.TryPlace(cand.TileW, cand.TileH, out var dest, out bool rot90))
                {
                    newPage.Placements.Add(CreatePlacement(cand, dest, rot90, settings.SizingSource));
                }
                else
                {
                    // Last-resort clamp so an item is never silently dropped.
                    double sNormal = ComputeFitScale(cand.TileW, cand.TileH, printableRect.Width, printableRect.Height, false);
                    double sRot = allowRotate ? ComputeFitScale(cand.TileH, cand.TileW, printableRect.Width, printableRect.Height, false) : 0.0;
                    bool forceRot = allowRotate && sRot > sNormal + 0.001;
                    double s = forceRot ? sRot : sNormal;

                    var scaledCand = new PackCandidate(
                        cand.Item,
                        cand.TileW * s,
                        cand.TileH * s,
                        new RectMm(
                            cand.LocalImageRect.X * s,
                            cand.LocalImageRect.Y * s,
                            cand.LocalImageRect.Width * s,
                            cand.LocalImageRect.Height * s),
                        cand.SourceCropSubRect,
                        cand.ScaleFactor * s);

                    var forcedDest = new RectMm(
                        printableRect.X,
                        printableRect.Y,
                        forceRot ? scaledCand.TileH : scaledCand.TileW,
                        forceRot ? scaledCand.TileW : scaledCand.TileH);
                    newPage.Placements.Add(CreatePlacement(scaledCand, forcedDest, forceRot, settings.SizingSource));
                }

                bins.Add((newPage, newBin));
                result.Pages.Add(newPage);
            }
        }

        return result;
    }

    private static CollagePlacement CreatePlacement(
        PackCandidate cand,
        RectMm dest,
        bool rotated90,
        CollageSizingSource sizingSource)
    {
        RectMm imgRect;
        if (!rotated90)
        {
            imgRect = new RectMm(
                dest.X + cand.LocalImageRect.X,
                dest.Y + cand.LocalImageRect.Y,
                cand.LocalImageRect.Width,
                cand.LocalImageRect.Height);
        }
        else
        {
            // When the tile rotates 90° clockwise inside dest (W=tileH, H=tileW),
            // map local (x, y, w, h) -> (dest.X + (tileH - y - h), dest.Y + x, h, w).
            imgRect = new RectMm(
                dest.X + (cand.TileH - cand.LocalImageRect.Y - cand.LocalImageRect.Height),
                dest.Y + cand.LocalImageRect.X,
                cand.LocalImageRect.Height,
                cand.LocalImageRect.Width);
        }

        return new CollagePlacement
        {
            Item = cand.Item,
            DestRectMm = dest,
            ImageRectMm = imgRect,
            SourceCropSubRect = cand.SourceCropSubRect,
            Rotated90 = rotated90,
            ScaleFactor = cand.ScaleFactor,
            SizingSource = sizingSource
        };
    }

    private static double ComputeFitScale(double w, double h, double maxW, double maxH, bool allowRotate)
    {
        if (w <= 0 || h <= 0) return 1.0;
        double sNormal = Math.Min(1.0, Math.Min(maxW / w, maxH / h));
        if (!allowRotate) return sNormal;
        double sRotated = Math.Min(1.0, Math.Min(maxW / h, maxH / w));
        return Math.Max(sNormal, sRotated);
    }
}
