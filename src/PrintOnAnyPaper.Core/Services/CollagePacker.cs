using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public enum CollageResizeHandle
{
    TopLeft,
    TopRight,
    BottomLeft,
    BottomRight
}

public sealed class CollagePlacement
{
    public string TileKey { get; init; } = string.Empty;
    public PrintPageItem Item { get; init; } = null!;
    public RectMm AutoDestRectMm { get; init; }
    public RectMm DestRectMm { get; init; }
    public RectMm ImageRectMm { get; init; }
    public CropRect SourceCropSubRect { get; init; } = CropRect.Full();
    public bool Rotated90 { get; init; }
    public double ScaleFactor { get; init; } = 1.0;
    public double ScalePercent { get; init; } = CollageItemLayout.DefaultScalePercent;
    public double FitBaseWidthMm { get; init; }
    public double FitBaseHeightMm { get; init; }
    public bool HasManualOffset { get; init; }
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
        string TileKey,
        PrintPageItem Item,
        double TileW,
        double TileH,
        RectMm LocalImageRect,
        CropRect SourceCropSubRect,
        double ScaleFactor,
        double ScalePercent,
        double FitBaseWidthMm,
        double FitBaseHeightMm);

    /// <summary>
    /// Computes the 100% base size (in mm) for an item's cropped image fitted inside the collage
    /// sheet's printable container. Completely independent of item.PaperSize and item.Layout.
    /// </summary>
    public static (double BaseWidthMm, double BaseHeightMm) GetContainerFitBase(
        PrintPageItem item,
        CollageSettings settings,
        MarginSpec pageMargin)
    {
        double sheetW = Math.Max(20.0, settings.SheetWidthMm);
        double sheetH = Math.Max(20.0, settings.SheetHeightMm);
        var printableRect = new RectMm(0, 0, sheetW, sheetH).Inset(pageMargin);
        double croppedAspect = item.GetEffectiveAspectRatio();
        return LayoutCalculator.AspectFit(printableRect.Width, printableRect.Height, croppedAspect);
    }

    /// <summary>
    /// Finds the largest uniform Collage Scale % (within [MinScalePercent, MaxScalePercent])
    /// that packs all given items (and their copies) onto a single collage sheet page.
    /// </summary>
    public static double ComputeFitAllOnOnePageScalePercent(
        IReadOnlyList<PrintPageItem> items,
        CollageSettings settings,
        MarginSpec pageMargin)
    {
        if (items.Count == 0) return CollageItemLayout.DefaultScalePercent;

        double sheetW = Math.Max(20.0, settings.SheetWidthMm);
        double sheetH = Math.Max(20.0, settings.SheetHeightMm);
        var printableRect = new RectMm(0, 0, sheetW, sheetH).Inset(pageMargin);

        var bases = new List<(double BaseW, double BaseH, int Copies)>(items.Count);
        foreach (var item in items)
        {
            var (bw, bh) = LayoutCalculator.AspectFit(printableRect.Width, printableRect.Height, item.GetEffectiveAspectRatio());
            bases.Add((bw, bh, Math.Max(1, item.Copies)));
        }

        double lo = CollageItemLayout.MinScalePercent;
        double hi = CollageItemLayout.MaxScalePercent;
        if (!CanPackAllOnOnePage(bases, lo, printableRect, settings.GapMm, settings.AutoRotate))
        {
            return lo;
        }
        if (CanPackAllOnOnePage(bases, hi, printableRect, settings.GapMm, settings.AutoRotate))
        {
            return hi;
        }

        double best = lo;
        for (int iter = 0; iter < 18; iter++)
        {
            double mid = (lo + hi) * 0.5;
            if (CanPackAllOnOnePage(bases, mid, printableRect, settings.GapMm, settings.AutoRotate))
            {
                best = mid;
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        double floored = Math.Floor(best * 10.0) / 10.0;
        return Math.Clamp(floored, CollageItemLayout.MinScalePercent, CollageItemLayout.MaxScalePercent);
    }

    private static bool CanPackAllOnOnePage(
        List<(double BaseW, double BaseH, int Copies)> bases,
        double scalePct,
        RectMm printableRect,
        double gapMm,
        bool autoRotate)
    {
        double factor = scalePct / 100.0;
        var rects = new List<(double W, double H)>();
        foreach (var (bw, bh, copies) in bases)
        {
            double w = Math.Max(1.0, bw * factor);
            double h = Math.Max(1.0, bh * factor);
            for (int c = 0; c < copies; c++)
            {
                rects.Add((w, h));
            }
        }
        rects.Sort((a, b) => (b.W * b.H).CompareTo(a.W * a.H));

        if (TryPackSingleBin(rects, printableRect, gapMm, allowRotate: false))
        {
            return true;
        }
        return autoRotate && TryPackSingleBin(rects, printableRect, gapMm, allowRotate: true);
    }

    private static bool TryPackSingleBin(
        List<(double W, double H)> rects,
        RectMm printableRect,
        double gapMm,
        bool allowRotate)
    {
        var bin = new MaxRectsBin(printableRect.X, printableRect.Y, printableRect.Width, printableRect.Height, gapMm, allowRotate);
        foreach (var (w, h) in rects)
        {
            if (!bin.TryPlace(w, h, out _, out _))
            {
                return false;
            }
        }
        return true;
    }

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

            // In Collage mode, sizing is derived strictly from the cropped/rotated image aspect ratio
            // scaled inside the collage sheet container — completely independent of Individual mode's
            // PaperSize preset and ItemLayoutSettings (scale, custom size, alignment, offset).
            double croppedAspect = item.GetEffectiveAspectRatio();
            var (fitBaseW, fitBaseH) = LayoutCalculator.AspectFit(printableRect.Width, printableRect.Height, croppedAspect);
            double scalePct = Math.Clamp(
                item.CollageLayout?.ScalePercent ?? CollageItemLayout.DefaultScalePercent,
                CollageItemLayout.MinScalePercent,
                CollageItemLayout.MaxScalePercent);

            double tileW = Math.Max(1.0, fitBaseW * (scalePct / 100.0));
            double tileH = Math.Max(1.0, fitBaseH * (scalePct / 100.0));
            double scaleFactor = 1.0;

            double fitScale = ComputeFitScale(tileW, tileH, printableRect.Width, printableRect.Height, settings.AutoRotate);
            if (fitScale < 0.9999)
            {
                scaleFactor = fitScale;
                tileW *= fitScale;
                tileH *= fitScale;
            }

            var localImageRect = new RectMm(0, 0, tileW, tileH);
            var effectiveSubCrop = CropRect.Full();

            for (int c = 0; c < copies; c++)
            {
                string tileKey = $"{item.Id}#{c}";
                candidates.Add(new PackCandidate(
                    tileKey,
                    item,
                    tileW,
                    tileH,
                    localImageRect,
                    effectiveSubCrop,
                    scaleFactor,
                    scalePct,
                    fitBaseW,
                    fitBaseH));
            }
        }

        // Preserve queue order by default so resizing one tile doesn't randomly swap slots with siblings;
        // only switch to AutoRotate or area-sorted First-Fit-Decreasing if doing so strictly saves pages.
        var best = PackWithRotateSetting(
            candidates, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: false);

        if (best.Pages.Count > 1)
        {
            if (settings.AutoRotate)
            {
                var queueRot = PackWithRotateSetting(
                    candidates, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: true);
                if (queueRot.Pages.Count < best.Pages.Count)
                {
                    best = queueRot;
                }
            }

            if (best.Pages.Count > 1)
            {
                var areaSorted = new List<PackCandidate>(candidates);
                areaSorted.Sort((a, b) => (b.TileW * b.TileH).CompareTo(a.TileW * a.TileH));

                var areaNoRot = PackWithRotateSetting(
                    areaSorted, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: false);
                if (areaNoRot.Pages.Count < best.Pages.Count)
                {
                    best = areaNoRot;
                }

                if (settings.AutoRotate && best.Pages.Count > 1)
                {
                    var areaRot = PackWithRotateSetting(
                        areaSorted, sheetRect, printableRect, hwPrintableRect, settings, activeMargin, hwMargin, allowRotate: true);
                    if (areaRot.Pages.Count < best.Pages.Count)
                    {
                        best = areaRot;
                    }
                }
            }
        }

        return best;
    }

    /// <summary>
    /// Computes the sheet-space top-left coordinates (mm) and effective rotation for an interactive
    /// corner resize so the opposite corner stays anchored on the sheet (clamped to sheet bounds).
    /// </summary>
    public static (double XMm, double YMm, bool Rotated90) ComputeAnchoredResizePosition(
        RectMm startDestRectMm,
        bool startRotated90,
        double newUnrotatedWidthMm,
        double newUnrotatedHeightMm,
        RectMm sheetRectMm,
        CollageResizeHandle handle)
    {
        bool effectiveRot90 = startRotated90 &&
                              newUnrotatedHeightMm <= sheetRectMm.Width + 0.05 &&
                              newUnrotatedWidthMm <= sheetRectMm.Height + 0.05;

        double newW = effectiveRot90 ? newUnrotatedHeightMm : newUnrotatedWidthMm;
        double newH = effectiveRot90 ? newUnrotatedWidthMm : newUnrotatedHeightMm;

        double x;
        double y;
        switch (handle)
        {
            case CollageResizeHandle.TopLeft: // NW dragged -> SE anchored
                x = startDestRectMm.Right - newW;
                y = startDestRectMm.Bottom - newH;
                break;
            case CollageResizeHandle.TopRight: // NE dragged -> SW anchored
                x = startDestRectMm.X;
                y = startDestRectMm.Bottom - newH;
                break;
            case CollageResizeHandle.BottomLeft: // SW dragged -> NE anchored
                x = startDestRectMm.Right - newW;
                y = startDestRectMm.Y;
                break;
            default: // BottomRight (SE dragged -> NW anchored)
                x = startDestRectMm.X;
                y = startDestRectMm.Y;
                break;
        }

        double maxX = Math.Max(0.0, sheetRectMm.Width - newW);
        double maxY = Math.Max(0.0, sheetRectMm.Height - newH);
        x = Math.Clamp(x, 0.0, maxX);
        y = Math.Clamp(y, 0.0, maxY);
        return (Math.Round(x, 2), Math.Round(y, 2), effectiveRot90);
    }

    /// <summary>
    /// Computes the effective print DPI for a placed collage tile, accounting for cropped source pixels,
    /// any sub-crop, and 90° auto-rotation.
    /// </summary>
    public static int ComputePlacementEffectiveDpi(CollagePlacement placement)
    {
        if (placement.ImageRectMm.Width <= 0.5 || placement.ImageRectMm.Height <= 0.5) return 0;
        var (effPxW, effPxH) = placement.Item.GetEffectiveSourcePixels();
        var sub = placement.SourceCropSubRect.Clamp(0.01);
        double srcW = effPxW * sub.Width;
        double srcH = effPxH * sub.Height;
        double placedPxW = placement.Rotated90 ? srcH : srcW;
        double placedPxH = placement.Rotated90 ? srcW : srcH;
        double dpiX = placedPxW * UnitConverter.MmPerInch / placement.ImageRectMm.Width;
        double dpiY = placedPxH * UnitConverter.MmPerInch / placement.ImageRectMm.Height;
        return (int)Math.Round(Math.Min(dpiX, dpiY));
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
        var bins = new List<MaxRectsBin>();
        var pageBuckets = new SortedDictionary<int, List<CollagePlacement>>();

        void AddToBucket(int pageIdx, CollagePlacement placement)
        {
            int safeIdx = Math.Max(0, pageIdx);
            if (!pageBuckets.TryGetValue(safeIdx, out var list))
            {
                list = new List<CollagePlacement>();
                pageBuckets[safeIdx] = list;
            }
            list.Add(placement);
        }

        foreach (var cand in candidates)
        {
            bool placed = false;
            for (int pageIdx = 0; pageIdx < bins.Count; pageIdx++)
            {
                if (bins[pageIdx].TryPlace(cand.TileW, cand.TileH, out var dest, out bool rot90))
                {
                    var placement = CreatePlacement(
                        cand, dest, rot90, sheetRect, settings.AutoRotate, settings.ManualOffsets,
                        pageIdx, out int targetPageIdx);
                    AddToBucket(targetPageIdx, placement);
                    placed = true;
                    break;
                }
            }

            if (!placed)
            {
                int newPageIdx = bins.Count;
                var newBin = new MaxRectsBin(
                    printableRect.X, printableRect.Y,
                    printableRect.Width, printableRect.Height,
                    settings.GapMm, allowRotate);

                if (newBin.TryPlace(cand.TileW, cand.TileH, out var dest, out bool rot90))
                {
                    var placement = CreatePlacement(
                        cand, dest, rot90, sheetRect, settings.AutoRotate, settings.ManualOffsets,
                        newPageIdx, out int targetPageIdx);
                    AddToBucket(targetPageIdx, placement);
                }
                else
                {
                    // Last-resort clamp so an item is never silently dropped.
                    double sNormal = ComputeFitScale(cand.TileW, cand.TileH, printableRect.Width, printableRect.Height, false);
                    double sRot = allowRotate ? ComputeFitScale(cand.TileH, cand.TileW, printableRect.Width, printableRect.Height, false) : 0.0;
                    bool forceRot = allowRotate && sRot > sNormal + 0.001;
                    double s = forceRot ? sRot : sNormal;

                    var scaledCand = new PackCandidate(
                        cand.TileKey,
                        cand.Item,
                        cand.TileW * s,
                        cand.TileH * s,
                        new RectMm(
                            cand.LocalImageRect.X * s,
                            cand.LocalImageRect.Y * s,
                            cand.LocalImageRect.Width * s,
                            cand.LocalImageRect.Height * s),
                        cand.SourceCropSubRect,
                        cand.ScaleFactor * s,
                        cand.ScalePercent,
                        cand.FitBaseWidthMm,
                        cand.FitBaseHeightMm);

                    var forcedDest = new RectMm(
                        printableRect.X,
                        printableRect.Y,
                        forceRot ? scaledCand.TileH : scaledCand.TileW,
                        forceRot ? scaledCand.TileW : scaledCand.TileH);
                    var placement = CreatePlacement(
                        scaledCand, forcedDest, forceRot, sheetRect, settings.AutoRotate, settings.ManualOffsets,
                        newPageIdx, out int targetPageIdx);
                    AddToBucket(targetPageIdx, placement);
                }

                bins.Add(newBin);
            }
        }

        var result = new CollageLayoutResult();
        int sequentialIdx = 0;
        foreach (var kv in pageBuckets)
        {
            if (kv.Value.Count == 0) continue;
            var page = new CollagePage
            {
                PageIndex = sequentialIdx++,
                SheetRectMm = sheetRect,
                PrintableRectMm = printableRect,
                HardwarePrintableRectMm = hwPrintableRect,
                PageMargin = pageMargin.Clone(),
                PrinterMargin = printerUnprintableMargin.Clone()
            };
            page.Placements.AddRange(kv.Value);
            result.Pages.Add(page);
        }

        return result;
    }

    private static CollagePlacement CreatePlacement(
        PackCandidate cand,
        RectMm dest,
        bool rotated90,
        RectMm sheetRect,
        bool allowAutoRotate,
        Dictionary<string, CollageTileOffset>? manualOffsets,
        int autoPageIndex,
        out int targetPageIndex)
    {
        var autoDest = dest;
        bool effectiveRot90 = rotated90;
        bool hasManualOffset = false;
        targetPageIndex = autoPageIndex;

        if (manualOffsets is not null && manualOffsets.TryGetValue(cand.TileKey, out var manual))
        {
            if (manual.HasExplicitPosition)
            {
                if (manual.Rotated90.HasValue)
                {
                    bool wantRot = allowAutoRotate && manual.Rotated90.Value;
                    effectiveRot90 = wantRot &&
                                     cand.TileH <= sheetRect.Width + 0.05 &&
                                     cand.TileW <= sheetRect.Height + 0.05;
                }

                double effW = effectiveRot90 ? cand.TileH : cand.TileW;
                double effH = effectiveRot90 ? cand.TileW : cand.TileH;
                double maxX = Math.Max(0.0, sheetRect.Width - effW);
                double maxY = Math.Max(0.0, sheetRect.Height - effH);
                double clampedX = Math.Clamp(manual.PositionXMm!.Value, 0.0, maxX);
                double clampedY = Math.Clamp(manual.PositionYMm!.Value, 0.0, maxY);
                dest = new RectMm(clampedX, clampedY, effW, effH);
                if (manual.PageIndex.HasValue && manual.PageIndex.Value >= 0)
                {
                    targetPageIndex = manual.PageIndex.Value;
                }
                hasManualOffset = true;
            }
            else if (Math.Abs(manual.OffsetXMm) > 0.001 || Math.Abs(manual.OffsetYMm) > 0.001)
            {
                double maxX = Math.Max(0.0, sheetRect.Width - dest.Width);
                double maxY = Math.Max(0.0, sheetRect.Height - dest.Height);
                double clampedX = Math.Clamp(dest.X + manual.OffsetXMm, 0.0, maxX);
                double clampedY = Math.Clamp(dest.Y + manual.OffsetYMm, 0.0, maxY);
                double dx = clampedX - dest.X;
                double dy = clampedY - dest.Y;
                dest = new RectMm(clampedX, clampedY, dest.Width, dest.Height);
                hasManualOffset = Math.Abs(dx) > 0.001 || Math.Abs(dy) > 0.001;
            }
        }

        RectMm imgRect;
        if (!effectiveRot90)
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
            TileKey = cand.TileKey,
            Item = cand.Item,
            AutoDestRectMm = autoDest,
            DestRectMm = dest,
            ImageRectMm = imgRect,
            SourceCropSubRect = cand.SourceCropSubRect,
            Rotated90 = effectiveRot90,
            ScaleFactor = cand.ScaleFactor,
            ScalePercent = cand.ScalePercent,
            FitBaseWidthMm = cand.FitBaseWidthMm,
            FitBaseHeightMm = cand.FitBaseHeightMm,
            HasManualOffset = hasManualOffset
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
