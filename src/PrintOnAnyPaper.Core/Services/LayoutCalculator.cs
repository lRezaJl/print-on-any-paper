using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public readonly record struct RectMm(double X, double Y, double Width, double Height)
{
    public double Right => X + Width;
    public double Bottom => Y + Height;
    public bool IsEmpty => Width <= 0.0001 || Height <= 0.0001;

    public RectMm Intersect(RectMm other)
    {
        double x1 = Math.Max(X, other.X);
        double y1 = Math.Max(Y, other.Y);
        double x2 = Math.Min(Right, other.Right);
        double y2 = Math.Min(Bottom, other.Bottom);
        return (x2 <= x1 || y2 <= y1)
            ? new RectMm(x1, y1, 0, 0)
            : new RectMm(x1, y1, x2 - x1, y2 - y1);
    }

    public RectMm Inset(MarginSpec m)
    {
        double w = Math.Max(1.0, Width - Math.Max(0, m.LeftMm) - Math.Max(0, m.RightMm));
        double h = Math.Max(1.0, Height - Math.Max(0, m.TopMm) - Math.Max(0, m.BottomMm));
        double x = Math.Clamp(X + Math.Max(0, m.LeftMm), X, Math.Max(X, Right - w));
        double y = Math.Clamp(Y + Math.Max(0, m.TopMm), Y, Math.Max(Y, Bottom - h));
        return new RectMm(x, y, w, h);
    }

    public bool Contains(RectMm inner, double toleranceMm = 0.05) =>
        inner.X >= X - toleranceMm &&
        inner.Y >= Y - toleranceMm &&
        inner.Right <= Right + toleranceMm &&
        inner.Bottom <= Bottom + toleranceMm;
}

public sealed class LayoutResult
{
    public bool IsLandscapePaper { get; init; }
    public RectMm PaperRectMm { get; init; }
    public MarginSpec HardwareUnprintableMargin { get; init; } = MarginSpec.DefaultPrinter();
    public RectMm HardwarePrintableRectMm { get; init; }
    public MarginSpec PageMargin { get; init; } = MarginSpec.DefaultPrinter();
    public RectMm CustomMarginRectMm { get; init; }
    public RectMm ContentTargetRectMm { get; init; }
    public RectMm ImageDrawRectMm { get; init; }
    /// <summary>
    /// Normalized [0..1] sub-rectangle inside the already cropped/rotated image (used by FillCrop).
    /// </summary>
    public CropRect SourceCropSubRect { get; init; } = CropRect.Full();
    /// <summary>
    /// Portion of ImageDrawRectMm that physically prints (intersection with HardwarePrintableRectMm).
    /// </summary>
    public RectMm VisiblePrintedRectMm { get; init; }
    public bool IsClippedByPrinterMargin { get; init; }
    public bool IsOutsidePaperEdge { get; init; }
    /// <summary>
    /// Base 100% Fit-to-Paper (inside Custom Margin) dimensions used for Custom Scale %.
    /// Independent of Printer Unprintable Margin so changing hardware preview guides never rescales custom layouts.
    /// </summary>
    public double FitBaseWidthMm { get; init; }
    public double FitBaseHeightMm { get; init; }
    public double EffectiveScalePercent { get; init; } = 100.0;
}

public static class LayoutCalculator
{
    public static bool ResolveIsLandscape(PaperSizeSpec paper, ItemLayoutSettings layout, double effectiveAspectRatio)
    {
        return layout.OrientationMode switch
        {
            PaperOrientationMode.Landscape => true,
            PaperOrientationMode.Portrait => false,
            PaperOrientationMode.Auto => ResolveAutoLandscape(paper, effectiveAspectRatio),
            _ => false
        };
    }

    private static bool ResolveAutoLandscape(PaperSizeSpec paper, double effectiveAspectRatio)
    {
        double shortSide = Math.Min(paper.WidthMm, paper.HeightMm);
        double longSide = Math.Max(paper.WidthMm, paper.HeightMm);
        if (Math.Abs(longSide - shortSide) < 0.1) return false;
        if (Math.Abs(effectiveAspectRatio - 1.0) <= 0.02)
            return paper.WidthMm > paper.HeightMm;
        return effectiveAspectRatio > 1.02;
    }

    public static LayoutResult Calculate(PrintPageItem item, MarginSpec printerUnprintableMargin)
    {
        return Calculate(item, printerUnprintableMargin, item.UserMargin);
    }

    public static LayoutResult Calculate(PrintPageItem item, MarginSpec printerUnprintableMargin, MarginSpec pageMargin)
    {
        double aspect = item.GetEffectiveAspectRatio();
        return Calculate(
            item.PaperSize,
            printerUnprintableMargin,
            pageMargin,
            item.Layout,
            aspect);
    }

    public static LayoutResult Calculate(
        PaperSizeSpec paperSize,
        MarginSpec printerUnprintableMargin,
        MarginSpec pageMargin,
        ItemLayoutSettings layout,
        double effectiveImageAspectRatio)
    {
        double safeAspect = effectiveImageAspectRatio > 0.001 ? effectiveImageAspectRatio : 1.0;

        bool isLandscape = ResolveIsLandscape(paperSize, layout, safeAspect);
        double shortSide = Math.Max(5.0, Math.Min(paperSize.WidthMm, paperSize.HeightMm));
        double longSide = Math.Max(5.0, Math.Max(paperSize.WidthMm, paperSize.HeightMm));
        double effPaperW = isLandscape ? longSide : shortSide;
        double effPaperH = isLandscape ? shortSide : longSide;

        var paperRect = new RectMm(0, 0, effPaperW, effPaperH);
        var hwMargin = printerUnprintableMargin.Clone();
        var hwPrintableRect = paperRect.Inset(hwMargin);

        // Unified Page Margin measured directly from the physical paper edges (1:1 with ruler).
        var appliedMargin = pageMargin.Clone();
        var customMarginRect = paperRect.Inset(appliedMargin);

        // Base 100% scale reference fits inside the unified Page Margin (independent of hardware dead-zone guides).
        var (fitBaseW, fitBaseH) = AspectFit(customMarginRect.Width, customMarginRect.Height, safeAspect);

        double drawW;
        double drawH;
        var srcSubRect = CropRect.Full();
        RectMm alignContainer = customMarginRect;

        switch (layout.ScalingMode)
        {
            case ImageScalingMode.FitToPaper:
                // Fits to the full physical paper bounds edge-to-edge (ignoring margin).
                alignContainer = paperRect;
                (drawW, drawH) = AspectFit(paperRect.Width, paperRect.Height, safeAspect);
                break;

            case ImageScalingMode.FillCrop:
                // Fills the paper inside the unified Page Margin edge-to-edge and crops overflow cleanly.
                alignContainer = customMarginRect;
                drawW = alignContainer.Width;
                drawH = alignContainer.Height;
                srcSubRect = ComputeFillCropSubRect(alignContainer.Width, alignContainer.Height, safeAspect, layout.Alignment);
                break;

            case ImageScalingMode.Custom:
                alignContainer = customMarginRect;
                double scaleFactor = Math.Max(0.01, layout.ScalePercent / 100.0);
                if (layout.CustomWidthMm.HasValue && layout.CustomHeightMm.HasValue)
                {
                    drawW = Math.Max(1.0, layout.CustomWidthMm.Value);
                    drawH = Math.Max(1.0, layout.CustomHeightMm.Value);
                    if (layout.LockAspectRatio && Math.Abs((drawW / drawH) - safeAspect) > 0.01)
                    {
                        drawH = Math.Max(1.0, drawW / safeAspect);
                    }
                }
                else if (layout.CustomWidthMm.HasValue)
                {
                    drawW = Math.Max(1.0, layout.CustomWidthMm.Value);
                    drawH = layout.LockAspectRatio ? Math.Max(1.0, drawW / safeAspect) : Math.Max(1.0, fitBaseH * scaleFactor);
                }
                else if (layout.CustomHeightMm.HasValue)
                {
                    drawH = Math.Max(1.0, layout.CustomHeightMm.Value);
                    drawW = layout.LockAspectRatio ? Math.Max(1.0, drawH * safeAspect) : Math.Max(1.0, fitBaseW * scaleFactor);
                }
                else
                {
                    drawW = Math.Max(1.0, fitBaseW * scaleFactor);
                    drawH = Math.Max(1.0, fitBaseH * scaleFactor);
                }
                break;

            case ImageScalingMode.FitToPrintable:
            default:
                // Fits cleanly inside the user's unified Page Margin (when PageMargin < printer hard margin,
                // layout honors the user's choice while flagging hardware clipping in preview/warnings).
                alignContainer = customMarginRect;
                drawW = fitBaseW;
                drawH = fitBaseH;
                break;
        }

        var (alignedX, alignedY) = AlignInside(alignContainer, drawW, drawH, layout.Alignment);
        var drawRect = new RectMm(alignedX + layout.OffsetXMm, alignedY + layout.OffsetYMm, drawW, drawH);

        // WYSIWYG clipping preview always compares against the printer's physical dead zone.
        var visibleRect = drawRect.Intersect(hwPrintableRect);
        bool isClipped = !hwPrintableRect.Contains(drawRect, 0.08);
        bool isOutsidePaper = !paperRect.Contains(drawRect, 0.08);
        double effectiveScalePct = fitBaseW > 0.01 ? Math.Round((drawW / fitBaseW) * 100.0, 1) : 100.0;

        return new LayoutResult
        {
            IsLandscapePaper = isLandscape,
            PaperRectMm = paperRect,
            HardwareUnprintableMargin = hwMargin,
            HardwarePrintableRectMm = hwPrintableRect,
            PageMargin = appliedMargin,
            CustomMarginRectMm = customMarginRect,
            ContentTargetRectMm = alignContainer,
            ImageDrawRectMm = drawRect,
            SourceCropSubRect = srcSubRect,
            VisiblePrintedRectMm = visibleRect,
            IsClippedByPrinterMargin = isClipped,
            IsOutsidePaperEdge = isOutsidePaper,
            FitBaseWidthMm = fitBaseW,
            FitBaseHeightMm = fitBaseH,
            EffectiveScalePercent = effectiveScalePct
        };
    }

    public static (double Width, double Height) AspectFit(double boxW, double boxH, double aspect)
    {
        if (boxW <= 0 || boxH <= 0 || aspect <= 0) return (Math.Max(1, boxW), Math.Max(1, boxH));
        double boxAspect = boxW / boxH;
        if (aspect >= boxAspect)
        {
            return (boxW, boxW / aspect);
        }
        return (boxH * aspect, boxH);
    }

    private static CropRect ComputeFillCropSubRect(double targetW, double targetH, double srcAspect, ContentAlignment9 align)
    {
        if (targetW <= 0 || targetH <= 0 || srcAspect <= 0) return CropRect.Full();
        double targetAspect = targetW / targetH;
        if (Math.Abs(srcAspect - targetAspect) < 0.001) return CropRect.Full();

        double fx = align switch
        {
            ContentAlignment9.TopLeft or ContentAlignment9.MiddleLeft or ContentAlignment9.BottomLeft => 0.0,
            ContentAlignment9.TopRight or ContentAlignment9.MiddleRight or ContentAlignment9.BottomRight => 1.0,
            _ => 0.5
        };
        double fy = align switch
        {
            ContentAlignment9.TopLeft or ContentAlignment9.TopCenter or ContentAlignment9.TopRight => 0.0,
            ContentAlignment9.BottomLeft or ContentAlignment9.BottomCenter or ContentAlignment9.BottomRight => 1.0,
            _ => 0.5
        };

        if (srcAspect > targetAspect)
        {
            // Source is wider than target -> crop horizontally
            double visibleFraction = targetAspect / srcAspect;
            double left = (1.0 - visibleFraction) * fx;
            return new CropRect { Left = left, Top = 0.0, Width = visibleFraction, Height = 1.0 }.Clamp(0.01);
        }
        else
        {
            // Source is taller than target -> crop vertically
            double visibleFraction = srcAspect / targetAspect;
            double top = (1.0 - visibleFraction) * fy;
            return new CropRect { Left = 0.0, Top = top, Width = 1.0, Height = visibleFraction }.Clamp(0.01);
        }
    }

    private static (double X, double Y) AlignInside(RectMm container, double w, double h, ContentAlignment9 alignment)
    {
        double x = alignment switch
        {
            ContentAlignment9.TopLeft or ContentAlignment9.MiddleLeft or ContentAlignment9.BottomLeft => container.X,
            ContentAlignment9.TopRight or ContentAlignment9.MiddleRight or ContentAlignment9.BottomRight => container.Right - w,
            _ => container.X + (container.Width - w) / 2.0
        };

        double y = alignment switch
        {
            ContentAlignment9.TopLeft or ContentAlignment9.TopCenter or ContentAlignment9.TopRight => container.Y,
            ContentAlignment9.BottomLeft or ContentAlignment9.BottomCenter or ContentAlignment9.BottomRight => container.Bottom - h,
            _ => container.Y + (container.Height - h) / 2.0
        };

        return (x, y);
    }
}
