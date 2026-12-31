using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PrintOnAnyPaper.App.ViewModels;
using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;

namespace PrintOnAnyPaper.App.Controls;

/// <summary>
/// High-precision interactive preview canvas rendering millimeter rulers, physical paper sheet,
/// WYSIWYG hardware unprintable dead zone (including accurate clipping for Fit-to-Paper),
/// drag-to-reposition, 8-handle interactive Crop mode, and A4 Collage with dashed Cut Lines.
/// </summary>
public sealed class PrintPreviewCanvas : FrameworkElement
{
    private const double RulerThickness = 24.0;
    private const double SheetPaddingPx = 38.0;

    private enum DragMode
    {
        None,
        PanCanvas,
        MoveOffset,
        MoveCollageTile,
        ResizeCollageNW,
        ResizeCollageNE,
        ResizeCollageSW,
        ResizeCollageSE,
        CropMove,
        CropNW, CropN, CropNE,
        CropW, CropE,
        CropSW, CropS, CropSE
    }

    private DragMode _dragMode = DragMode.None;
    private Point _dragStartMouse;
    private double _dragStartOffsetXMm;
    private double _dragStartOffsetYMm;
    private string? _dragCollageTileKey;
    private bool _collageDragMoved;
    private Rect _dragStartTileRectPx;
    private double _dragStartCollageScalePct = CollageItemLayout.DefaultScalePercent;
    private double _panOffsetX;
    private double _panOffsetY;
    private double _dragStartPanX;
    private double _dragStartPanY;
    private CropRect _dragStartCrop = CropRect.Full();

    public void ResetPan()
    {
        if (Math.Abs(_panOffsetX) > 0.01 || Math.Abs(_panOffsetY) > 0.01)
        {
            _panOffsetX = 0;
            _panOffsetY = 0;
            InvalidateVisual();
        }
    }

    // Cached layout metrics for hit-testing
    private double _cachedPxPerMm = 2.0;
    private Rect _cachedPaperPx;
    private Rect _cachedImagePx;
    private Rect _cachedCropBasePx;
    private readonly List<(CollagePlacement Placement, Rect DestPx)> _cachedCollageTiles = new();

    public static readonly DependencyProperty WorkflowModeProperty =
        DependencyProperty.Register(nameof(WorkflowMode), typeof(PrintWorkflowMode), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(PrintWorkflowMode.Individual, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty UnitProperty =
        DependencyProperty.Register(nameof(Unit), typeof(MeasurementUnit), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(MeasurementUnit.Millimeters, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ZoomFactorProperty =
        DependencyProperty.Register(nameof(ZoomFactor), typeof(double), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(1.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsCropModeProperty =
        DependencyProperty.Register(nameof(IsCropMode), typeof(bool), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ShowCutLinesProperty =
        DependencyProperty.Register(nameof(ShowCutLines), typeof(bool), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty RenderVersionProperty =
        DependencyProperty.Register(nameof(RenderVersion), typeof(int), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveItemProperty =
        DependencyProperty.Register(nameof(ActiveItem), typeof(QueueItemViewModel), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveLayoutProperty =
        DependencyProperty.Register(nameof(ActiveLayout), typeof(LayoutResult), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveImageProperty =
        DependencyProperty.Register(nameof(ActiveImage), typeof(ImageSource), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ActiveCollagePageProperty =
        DependencyProperty.Register(nameof(ActiveCollagePage), typeof(CollagePage), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CollageImageLookupProperty =
        DependencyProperty.Register(nameof(CollageImageLookup), typeof(Func<PrintPageItem, ImageSource?>), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsCollageMoveUnlockedProperty =
        DependencyProperty.Register(nameof(IsCollageMoveUnlocked), typeof(bool), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty SelectedCollageTileKeyProperty =
        DependencyProperty.Register(nameof(SelectedCollageTileKey), typeof(string), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty CollageOffsetLookupProperty =
        DependencyProperty.Register(nameof(CollageOffsetLookup), typeof(Func<string, (double X, double Y)>), typeof(PrintPreviewCanvas),
            new FrameworkPropertyMetadata(null));

    public PrintWorkflowMode WorkflowMode
    {
        get => (PrintWorkflowMode)GetValue(WorkflowModeProperty);
        set => SetValue(WorkflowModeProperty, value);
    }

    public MeasurementUnit Unit
    {
        get => (MeasurementUnit)GetValue(UnitProperty);
        set => SetValue(UnitProperty, value);
    }

    public double ZoomFactor
    {
        get => (double)GetValue(ZoomFactorProperty);
        set => SetValue(ZoomFactorProperty, value);
    }

    public bool IsCropMode
    {
        get => (bool)GetValue(IsCropModeProperty);
        set => SetValue(IsCropModeProperty, value);
    }

    public bool ShowCutLines
    {
        get => (bool)GetValue(ShowCutLinesProperty);
        set => SetValue(ShowCutLinesProperty, value);
    }

    public int RenderVersion
    {
        get => (int)GetValue(RenderVersionProperty);
        set => SetValue(RenderVersionProperty, value);
    }

    public QueueItemViewModel? ActiveItem
    {
        get => (QueueItemViewModel?)GetValue(ActiveItemProperty);
        set => SetValue(ActiveItemProperty, value);
    }

    public LayoutResult? ActiveLayout
    {
        get => (LayoutResult?)GetValue(ActiveLayoutProperty);
        set => SetValue(ActiveLayoutProperty, value);
    }

    public ImageSource? ActiveImage
    {
        get => (ImageSource?)GetValue(ActiveImageProperty);
        set => SetValue(ActiveImageProperty, value);
    }

    public CollagePage? ActiveCollagePage
    {
        get => (CollagePage?)GetValue(ActiveCollagePageProperty);
        set => SetValue(ActiveCollagePageProperty, value);
    }

    public Func<PrintPageItem, ImageSource?>? CollageImageLookup
    {
        get => (Func<PrintPageItem, ImageSource?>?)GetValue(CollageImageLookupProperty);
        set => SetValue(CollageImageLookupProperty, value);
    }

    public bool IsCollageMoveUnlocked
    {
        get => (bool)GetValue(IsCollageMoveUnlockedProperty);
        set => SetValue(IsCollageMoveUnlockedProperty, value);
    }

    public string? SelectedCollageTileKey
    {
        get => (string?)GetValue(SelectedCollageTileKeyProperty);
        set => SetValue(SelectedCollageTileKeyProperty, value);
    }

    public Func<string, (double X, double Y)>? CollageOffsetLookup
    {
        get => (Func<string, (double X, double Y)>?)GetValue(CollageOffsetLookupProperty);
        set => SetValue(CollageOffsetLookupProperty, value);
    }

    public event Action<double, double>? OffsetDragged;
    public event Action<CropRect>? CropChanged;
    public event Action<string, double, double>? CollageTileDragged;
    public event Action<string, CollageResizeHandle>? CollageTileResizeStarted;
    public event Action<string, double>? CollageTileResized;
    public event Action<string>? CollageTileResizeEnded;
    public event Action<string, PrintPageItem>? CollageTileSelected;
    public event Action<PrintPageItem>? CollageTileDoubleClicked;

    public PrintPreviewCanvas()
    {
        ClipToBounds = true;
        Focusable = true;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 40 || h <= 40) return;

        var bgBrush = TryFindBrush("CanvasBgBrush", new SolidColorBrush(Color.FromRgb(229, 231, 235)));
        dc.DrawRectangle(bgBrush, null, new Rect(0, 0, w, h));

        if (WorkflowMode == PrintWorkflowMode.A4Collage)
        {
            RenderCollageView(dc, w, h);
        }
        else
        {
            RenderIndividualView(dc, w, h);
        }
    }

    private void RenderIndividualView(DrawingContext dc, double canvasW, double canvasH)
    {
        var layout = ActiveLayout;
        if (layout is null)
        {
            DrawEmptyState(dc, canvasW, canvasH, "Drop images here, click '+ Add Images', or press Ctrl+V to paste.");
            return;
        }

        double paperW = layout.PaperRectMm.Width;
        double paperH = layout.PaperRectMm.Height;

        ComputeSheetTransform(canvasW, canvasH, paperW, paperH, out double pxPerMm, out Rect paperPx);
        _cachedPxPerMm = pxPerMm;
        _cachedPaperPx = paperPx;

        if (IsCropMode && ActiveItem is not null && ActiveImage is not null)
        {
            DrawRulers(dc, canvasW, canvasH, paperPx, paperW, paperH, pxPerMm);
            RenderCropOverlay(dc, paperPx, ActiveItem.Model.Edits.Crop, ActiveImage);
            return;
        }

        // Paper shadow + white sheet
        DrawPaperSheet(dc, paperPx);

        // Clip image drawing strictly to paper edges (and dim any portion entering printer's dead zone).
        var imgDrawRect = MmToPx(layout.ImageDrawRectMm, paperPx, pxPerMm);
        _cachedImagePx = imgDrawRect;

        var hwPrintablePx = MmToPx(layout.HardwarePrintableRectMm, paperPx, pxPerMm);
        var customMarginPx = MmToPx(layout.CustomMarginRectMm, paperPx, pxPerMm);

        if (ActiveImage is not null)
        {
            // Draw image strictly clipped to physical paper bounds with ZERO double-draw overlap:
            //   1) Full vividness inside Hardware Printable Area
            //   2) Dimmed strictly inside the Hardware Unprintable Ring (WYSIWYG preview!)
            dc.PushClip(new RectangleGeometry(paperPx));
            if (layout.IsClippedByPrinterMargin && !layout.HardwareUnprintableMargin.IsAllZero)
            {
                var deadZoneRing = new CombinedGeometry(
                    GeometryCombineMode.Exclude,
                    new RectangleGeometry(paperPx),
                    new RectangleGeometry(hwPrintablePx));
                dc.PushClip(deadZoneRing);
                dc.PushOpacity(0.30);
                DrawImageWithSubCrop(dc, ActiveImage, imgDrawRect, layout.SourceCropSubRect);
                dc.Pop();
                dc.Pop();
            }

            dc.PushClip(new RectangleGeometry(hwPrintablePx));
            DrawImageWithSubCrop(dc, ActiveImage, imgDrawRect, layout.SourceCropSubRect);
            dc.Pop();
            dc.Pop();
        }

        // Diagonal hatched overlay over Hardware Unprintable Margin (preview-only dead-zone guide)
        DrawUnprintableBorderOverlay(dc, paperPx, hwPrintablePx, layout.HardwareUnprintableMargin);

        // Dashed printable area boundary (red/rose subtle)
        if (!layout.HardwareUnprintableMargin.IsAllZero)
        {
            var printerBorderPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 220, 38, 38)), 1.0)
            {
                DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0)
            };
            printerBorderPen.Freeze();
            dc.DrawRectangle(null, printerBorderPen, hwPrintablePx);
        }

        // Unified Page Margin boundary (blue dashed, shown when different from hardware dead-zone guide)
        bool showPageMarginGuide = !layout.PageMargin.IsAllZero &&
                                   !layout.PageMargin.ApproximatelyEquals(layout.HardwareUnprintableMargin);
        if (showPageMarginGuide)
        {
            var userPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 37, 99, 235)), 1.0)
            {
                DashStyle = new DashStyle(new[] { 3.0, 2.0 }, 0)
            };
            userPen.Freeze();
            dc.DrawRectangle(null, userPen, customMarginPx);
        }

        // Subtle frame around image bounds if image extends outside paper edge
        if (layout.IsOutsidePaperEdge)
        {
            var outPen = new Pen(new SolidColorBrush(Color.FromArgb(180, 234, 88, 12)), 1.0)
            {
                DashStyle = DashStyles.Dot
            };
            outPen.Freeze();
            dc.DrawRectangle(null, outPen, imgDrawRect);
        }

        DrawSheetDimensionCallouts(dc, paperPx, paperW, paperH);
        DrawRulers(dc, canvasW, canvasH, paperPx, paperW, paperH, pxPerMm, layout.ImageDrawRectMm);
    }

    private void RenderCropOverlay(DrawingContext dc, Rect paperPx, CropRect crop, ImageSource uncroppedImage)
    {
        double imgAspect = uncroppedImage.Height > 0 ? uncroppedImage.Width / uncroppedImage.Height : 1.0;
        double pad = 16;
        double availW = Math.Max(40, paperPx.Width - pad * 2);
        double availH = Math.Max(40, paperPx.Height - pad * 2);
        var (dw, dh) = LayoutCalculator.AspectFit(availW, availH, imgAspect);

        var imgRect = new Rect(
            paperPx.Left + (paperPx.Width - dw) / 2.0,
            paperPx.Top + (paperPx.Height - dh) / 2.0,
            dw, dh);
        _cachedCropBasePx = imgRect;

        DrawPaperSheet(dc, paperPx);
        dc.DrawImage(uncroppedImage, imgRect);

        var c = crop.Clamp();
        var cropPx = new Rect(
            imgRect.Left + c.Left * imgRect.Width,
            imgRect.Top + c.Top * imgRect.Height,
            c.Width * imgRect.Width,
            c.Height * imgRect.Height);

        // Darken outside crop rect using EvenOdd combined geometry
        var outer = new RectangleGeometry(imgRect);
        var inner = new RectangleGeometry(cropPx);
        var mask = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(145, 0, 0, 0)), null, mask);

        // Rule of thirds + border
        var cropPen = new Pen(Brushes.White, 1.5);
        cropPen.Freeze();
        dc.DrawRectangle(null, cropPen, cropPx);

        var gridPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)), 0.8);
        gridPen.Freeze();
        dc.DrawLine(gridPen, new Point(cropPx.Left + cropPx.Width / 3, cropPx.Top), new Point(cropPx.Left + cropPx.Width / 3, cropPx.Bottom));
        dc.DrawLine(gridPen, new Point(cropPx.Left + cropPx.Width * 2 / 3, cropPx.Top), new Point(cropPx.Left + cropPx.Width * 2 / 3, cropPx.Bottom));
        dc.DrawLine(gridPen, new Point(cropPx.Left, cropPx.Top + cropPx.Height / 3), new Point(cropPx.Right, cropPx.Top + cropPx.Height / 3));
        dc.DrawLine(gridPen, new Point(cropPx.Left, cropPx.Top + cropPx.Height * 2 / 3), new Point(cropPx.Right, cropPx.Top + cropPx.Height * 2 / 3));

        // 8 draggable rounded handles
        var handleStroke = new Pen(new SolidColorBrush(Color.FromRgb(37, 99, 235)), 1.8);
        handleStroke.Freeze();
        foreach (var pt in GetCropHandlePoints(cropPx))
        {
            dc.DrawEllipse(Brushes.White, handleStroke, pt, 5.5, 5.5);
        }
    }

    private void RenderCollageView(DrawingContext dc, double canvasW, double canvasH)
    {
        _cachedCollageTiles.Clear();
        var page = ActiveCollagePage;
        if (page is null || page.Placements.Count == 0)
        {
            return;
        }

        double sheetW = page.SheetRectMm.Width;
        double sheetH = page.SheetRectMm.Height;
        ComputeSheetTransform(canvasW, canvasH, sheetW, sheetH, out double pxPerMm, out Rect sheetPx);
        _cachedPxPerMm = pxPerMm;
        _cachedPaperPx = sheetPx;

        DrawPaperSheet(dc, sheetPx);

        var hwPrintablePx = MmToPx(page.HardwarePrintableRectMm, sheetPx, pxPerMm);
        var pageMarginPx = MmToPx(page.PrintableRectMm, sheetPx, pxPerMm);

        var cutPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 71, 85, 105)), 1.0)
        {
            DashStyle = new DashStyle(new[] { 5.0, 3.0 }, 0)
        };
        cutPen.Freeze();

        // Draw collage tiles clipped cleanly to sheet bounds: vivid inside hardware printable area,
        // dimmed inside the printer's physical dead zone if user margin enters it.
        dc.PushClip(new RectangleGeometry(sheetPx));
        if (page.IsClippedByPrinterMargin && !page.PrinterMargin.IsAllZero)
        {
            var deadZoneRing = new CombinedGeometry(
                GeometryCombineMode.Exclude,
                new RectangleGeometry(sheetPx),
                new RectangleGeometry(hwPrintablePx));
            dc.PushClip(deadZoneRing);
            dc.PushOpacity(0.30);
            DrawCollageTileImages(dc, page, sheetPx, pxPerMm);
            dc.Pop();
            dc.Pop();
        }

        dc.PushClip(new RectangleGeometry(hwPrintablePx));
        DrawCollageTileImages(dc, page, sheetPx, pxPerMm);
        dc.Pop();
        dc.Pop();

        // Printer hardware dead-zone hatch & red dashed border
        DrawUnprintableBorderOverlay(dc, sheetPx, hwPrintablePx, page.PrinterMargin);
        if (!page.PrinterMargin.IsAllZero)
        {
            var printerPen = new Pen(new SolidColorBrush(Color.FromArgb(190, 220, 38, 38)), 1.0)
            {
                DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0)
            };
            printerPen.Freeze();
            dc.DrawRectangle(null, printerPen, hwPrintablePx);
        }

        // Unified Page Margin boundary (blue dashed) when it differs from printer's hardware margin
        if (!page.PageMargin.IsAllZero && !page.PageMargin.ApproximatelyEquals(page.PrinterMargin))
        {
            var marginPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 37, 99, 235)), 1.0)
            {
                DashStyle = new DashStyle(new[] { 3.0, 2.0 }, 0)
            };
            marginPen.Freeze();
            dc.DrawRectangle(null, marginPen, pageMarginPx);
        }

        // Crisp cut lines, selection highlight & preview-only dimension badges on top
        var unlockedPen = new Pen(new SolidColorBrush(Color.FromArgb(145, 59, 130, 246)), 1.0)
        {
            DashStyle = new DashStyle(new[] { 4.0, 3.0 }, 0)
        };
        unlockedPen.Freeze();
        var selectedPen = new Pen(new SolidColorBrush(Color.FromRgb(37, 99, 235)), 2.0);
        selectedPen.Freeze();
        var handlePen = new Pen(new SolidColorBrush(Color.FromRgb(37, 99, 235)), 1.6);
        handlePen.Freeze();

        Rect? selectedDestPx = null;

        foreach (var placement in page.Placements)
        {
            var destPx = MmToPx(placement.DestRectMm, sheetPx, pxPerMm);
            _cachedCollageTiles.Add((placement, destPx));

            if (ShowCutLines)
            {
                dc.DrawRectangle(null, cutPen, destPx);
            }

            bool isTileSelected = !string.IsNullOrEmpty(SelectedCollageTileKey) &&
                                  string.Equals(placement.TileKey, SelectedCollageTileKey, StringComparison.Ordinal);
            if (isTileSelected)
            {
                dc.DrawRectangle(null, selectedPen, destPx);
                selectedDestPx = destPx;
            }
            else if (IsCollageMoveUnlocked)
            {
                dc.DrawRectangle(null, unlockedPen, destPx);
            }

            if (destPx.Width >= 56 && destPx.Height >= 26)
            {
                string dimText = $"{UnitConverter.Format(placement.DestRectMm.Width, Unit, false)}×{UnitConverter.Format(placement.DestRectMm.Height, Unit, false)} {UnitConverter.UnitSuffix(Unit)}" +
                                 (placement.Rotated90 ? " ↻" : string.Empty);
                var ft = CreateText(dimText, 9.0, Brushes.White);
                double pw = ft.Width + 8;
                double ph = ft.Height + 3;
                if (pw + 6 <= destPx.Width && ph + 6 <= destPx.Height)
                {
                    var badgeRect = new Rect(destPx.Left + 3, destPx.Top + 3, pw, ph);
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(165, 15, 23, 42)), null, badgeRect, 3, 3);
                    dc.DrawText(ft, new Point(badgeRect.Left + 4, badgeRect.Top + 1.5));
                }
            }
        }

        // Draw corner resize handles on top of all tiles for the currently selected collage tile
        if (selectedDestPx is Rect sRect && sRect.Width >= 8 && sRect.Height >= 8)
        {
            const double hs = 8.0;
            foreach (var corner in GetCollageCornerPoints(sRect))
            {
                dc.DrawRectangle(Brushes.White, handlePen, new Rect(corner.X - hs / 2, corner.Y - hs / 2, hs, hs));
            }
        }

        DrawSheetDimensionCallouts(dc, sheetPx, sheetW, sheetH);
        DrawRulers(dc, canvasW, canvasH, sheetPx, sheetW, sheetH, pxPerMm);
    }

    private static Point[] GetCollageCornerPoints(Rect r) => new[]
    {
        new Point(r.Left, r.Top),
        new Point(r.Right, r.Top),
        new Point(r.Left, r.Bottom),
        new Point(r.Right, r.Bottom)
    };

    private void DrawCollageTileImages(DrawingContext dc, CollagePage page, Rect sheetPx, double pxPerMm)
    {
        foreach (var placement in page.Placements)
        {
            var destPx = MmToPx(placement.DestRectMm, sheetPx, pxPerMm);
            var imgPx = MmToPx(placement.ImageRectMm, sheetPx, pxPerMm);

            var src = CollageImageLookup?.Invoke(placement.Item);
            if (src is not null)
            {
                dc.PushClip(new RectangleGeometry(destPx));
                if (placement.Rotated90)
                {
                    double cx = imgPx.Left + imgPx.Width / 2.0;
                    double cy = imgPx.Top + imgPx.Height / 2.0;
                    dc.PushTransform(new RotateTransform(90, cx, cy));
                    var preRotRect = new Rect(cx - imgPx.Height / 2.0, cy - imgPx.Width / 2.0, imgPx.Height, imgPx.Width);
                    DrawImageWithSubCrop(dc, src, preRotRect, placement.SourceCropSubRect);
                    dc.Pop();
                }
                else
                {
                    DrawImageWithSubCrop(dc, src, imgPx, placement.SourceCropSubRect);
                }
                dc.Pop();
            }
        }
    }

    private void DrawImageWithSubCrop(DrawingContext dc, ImageSource source, Rect destRect, CropRect subCrop)
    {
        if (subCrop.IsDefault)
        {
            dc.DrawImage(source, destRect);
            return;
        }

        // For FillCrop preview, scale source image larger and clip strictly to destRect so it matches PrintEngine identically.
        var sc = subCrop.Clamp(0.01);
        double fullW = destRect.Width / sc.Width;
        double fullH = destRect.Height / sc.Height;
        var fullRect = new Rect(
            destRect.Left - sc.Left * fullW,
            destRect.Top - sc.Top * fullH,
            fullW,
            fullH);

        dc.PushClip(new RectangleGeometry(destRect));
        dc.DrawImage(source, fullRect);
        dc.Pop();
    }

    private void DrawUnprintableBorderOverlay(DrawingContext dc, Rect paperPx, Rect printablePx, MarginSpec margin)
    {
        if (margin.IsAllZero) return;

        var outer = new RectangleGeometry(paperPx);
        var inner = new RectangleGeometry(printablePx);
        var ring = new CombinedGeometry(GeometryCombineMode.Exclude, outer, inner);

        var hatchBrush = CreateHatchBrush();
        dc.DrawGeometry(hatchBrush, null, ring);
    }

    private static DrawingBrush CreateHatchBrush()
    {
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(
            new SolidColorBrush(Color.FromArgb(30, 220, 38, 38)),
            null,
            new RectangleGeometry(new Rect(0, 0, 8, 8))));
        var linePen = new Pen(new SolidColorBrush(Color.FromArgb(75, 220, 38, 38)), 1.0);
        group.Children.Add(new GeometryDrawing(null, linePen, new LineGeometry(new Point(0, 8), new Point(8, 0))));

        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewport = new Rect(0, 0, 8, 8),
            ViewportUnits = BrushMappingMode.Absolute
        };
        brush.Freeze();
        return brush;
    }

    private static void DrawPaperSheet(DrawingContext dc, Rect paperPx)
    {
        // Soft multi-layer elevation shadow
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(14, 0, 0, 0)),
            null,
            new Rect(paperPx.Left - 1, paperPx.Top + 2, paperPx.Width + 4, paperPx.Height + 10), 4, 4);
        dc.DrawRoundedRectangle(
            new SolidColorBrush(Color.FromArgb(24, 0, 0, 0)),
            null,
            new Rect(paperPx.Left + 2, paperPx.Top + 4, paperPx.Width, paperPx.Height + 2), 2, 2);
        dc.DrawRectangle(
            new SolidColorBrush(Color.FromArgb(32, 0, 0, 0)),
            null,
            new Rect(paperPx.Left + 1, paperPx.Top + 2, paperPx.Width, paperPx.Height));

        var borderPen = new Pen(new SolidColorBrush(Color.FromArgb(120, 100, 116, 139)), 1.0);
        borderPen.Freeze();
        dc.DrawRectangle(Brushes.White, borderPen, paperPx);
    }

    private void DrawSheetDimensionCallouts(DrawingContext dc, Rect paperPx, double paperW, double paperH)
    {
        var lineBrush = TryFindBrush("RulerTickBrush", new SolidColorBrush(Color.FromRgb(148, 163, 184)));
        var textBrush = TryFindBrush("RulerTextBrush", new SolidColorBrush(Color.FromRgb(71, 85, 105)));
        var dimPen = new Pen(lineBrush, 0.9);
        dimPen.Freeze();

        // Bottom horizontal paper width callout (sits cleanly outside sheet in workspace padding)
        double by = paperPx.Bottom + 14;
        string wLabel = UnitConverter.Format(paperW, Unit, includeUnit: true);
        var wFt = CreateText(wLabel, 9.5, textBrush);
        double wCenter = paperPx.Left + paperPx.Width / 2.0;
        double wHalfGap = wFt.Width / 2.0 + 5;
        dc.DrawLine(dimPen, new Point(paperPx.Left, by - 4), new Point(paperPx.Left, by + 4));
        dc.DrawLine(dimPen, new Point(paperPx.Right, by - 4), new Point(paperPx.Right, by + 4));
        if (paperPx.Width > wFt.Width + 18)
        {
            dc.DrawLine(dimPen, new Point(paperPx.Left, by), new Point(wCenter - wHalfGap, by));
            dc.DrawLine(dimPen, new Point(wCenter + wHalfGap, by), new Point(paperPx.Right, by));
        }
        dc.DrawText(wFt, new Point(wCenter - wFt.Width / 2.0, by - wFt.Height / 2.0));

        // Right vertical paper height callout
        double rx = paperPx.Right + 14;
        string hLabel = UnitConverter.Format(paperH, Unit, includeUnit: true);
        var hFt = CreateText(hLabel, 9.5, textBrush);
        double hCenter = paperPx.Top + paperPx.Height / 2.0;
        double hHalfGap = hFt.Width / 2.0 + 5;
        dc.DrawLine(dimPen, new Point(rx - 4, paperPx.Top), new Point(rx + 4, paperPx.Top));
        dc.DrawLine(dimPen, new Point(rx - 4, paperPx.Bottom), new Point(rx + 4, paperPx.Bottom));
        if (paperPx.Height > hFt.Width + 18)
        {
            dc.DrawLine(dimPen, new Point(rx, paperPx.Top), new Point(rx, hCenter - hHalfGap));
            dc.DrawLine(dimPen, new Point(rx, hCenter + hHalfGap), new Point(rx, paperPx.Bottom));
        }
        dc.PushTransform(new RotateTransform(-90, rx, hCenter));
        dc.DrawText(hFt, new Point(rx - hFt.Width / 2.0, hCenter - hFt.Height / 2.0));
        dc.Pop();
    }

    private void DrawRulers(
        DrawingContext dc,
        double canvasW,
        double canvasH,
        Rect paperPx,
        double paperW,
        double paperH,
        double pxPerMm,
        RectMm? imageHighlightMm = null)
    {
        var rulerBg = TryFindBrush("RulerBgBrush", new SolidColorBrush(Color.FromRgb(248, 250, 252)));
        var tickBrush = TryFindBrush("RulerTickBrush", new SolidColorBrush(Color.FromRgb(148, 163, 184)));
        var textBrush = TryFindBrush("RulerTextBrush", new SolidColorBrush(Color.FromRgb(71, 85, 105)));
        var borderBrush = TryFindBrush("BorderBrush", new SolidColorBrush(Color.FromRgb(226, 232, 240)));
        var accentBrush = TryFindBrush("AccentBrush", new SolidColorBrush(Color.FromRgb(37, 99, 235)));

        var tickPen = new Pen(tickBrush, 0.8);
        tickPen.Freeze();
        var endTickPen = new Pen(accentBrush, 1.1);
        endTickPen.Freeze();
        var borderPen = new Pen(borderBrush, 1.0);
        borderPen.Freeze();

        // Backgrounds
        dc.DrawRectangle(rulerBg, null, new Rect(0, 0, canvasW, RulerThickness));
        dc.DrawRectangle(rulerBg, null, new Rect(0, 0, RulerThickness, canvasH));
        dc.DrawLine(borderPen, new Point(0, RulerThickness), new Point(canvasW, RulerThickness));
        dc.DrawLine(borderPen, new Point(RulerThickness, 0), new Point(RulerThickness, canvasH));

        // Unit label in corner
        var unitText = CreateText(UnitConverter.UnitSuffix(Unit), 9.5, textBrush);
        dc.DrawText(unitText, new Point((RulerThickness - unitText.Width) / 2, (RulerThickness - unitText.Height) / 2));

        // Subtle accent highlight showing exact image span along both rulers
        if (imageHighlightMm is RectMm imgMm && !imgMm.IsEmpty)
        {
            var spanBrush = new SolidColorBrush(Color.FromArgb(95, 37, 99, 235));
            spanBrush.Freeze();

            double ix1 = Math.Clamp(paperPx.Left + imgMm.X * pxPerMm, paperPx.Left, paperPx.Right);
            double ix2 = Math.Clamp(paperPx.Left + imgMm.Right * pxPerMm, paperPx.Left, paperPx.Right);
            if (ix2 > ix1 + 0.5)
            {
                dc.PushClip(new RectangleGeometry(new Rect(RulerThickness, 0, canvasW - RulerThickness, RulerThickness)));
                dc.DrawRectangle(spanBrush, null, new Rect(ix1, RulerThickness - 3, ix2 - ix1, 3));
                dc.Pop();
            }

            double iy1 = Math.Clamp(paperPx.Top + imgMm.Y * pxPerMm, paperPx.Top, paperPx.Bottom);
            double iy2 = Math.Clamp(paperPx.Top + imgMm.Bottom * pxPerMm, paperPx.Top, paperPx.Bottom);
            if (iy2 > iy1 + 0.5)
            {
                dc.PushClip(new RectangleGeometry(new Rect(0, RulerThickness, RulerThickness, canvasH - RulerThickness)));
                dc.DrawRectangle(spanBrush, null, new Rect(RulerThickness - 3, iy1, 3, iy2 - iy1));
                dc.Pop();
            }
        }

        // Determine clean major & minor tick steps in mm for the selected measurement unit
        double majorMm;
        double minorMm;
        if (Unit == MeasurementUnit.Inches)
        {
            majorMm = pxPerMm < 1.6 ? 50.8 : 25.4;
            minorMm = majorMm >= 50.0 ? 12.7 : 6.35;
        }
        else if (Unit == MeasurementUnit.Centimeters)
        {
            majorMm = pxPerMm < 1.6 ? 50.0 : pxPerMm < 3.2 ? 20.0 : 10.0;
            minorMm = majorMm >= 50.0 ? 10.0 : majorMm >= 20.0 ? 5.0 : 2.0;
        }
        else
        {
            majorMm = pxPerMm < 1.6 ? 50.0 : pxPerMm < 3.2 ? 20.0 : 10.0;
            minorMm = majorMm >= 50.0 ? 10.0 : majorMm >= 20.0 ? 5.0 : 2.0;
        }

        // Top horizontal ruler
        dc.PushClip(new RectangleGeometry(new Rect(RulerThickness, 0, canvasW - RulerThickness, RulerThickness)));
        double lastMajorX = double.NegativeInfinity;
        for (double mm = 0; mm <= paperW + 0.001; mm += minorMm)
        {
            double x = paperPx.Left + mm * pxPerMm;
            bool isMajor = Math.Abs((mm / majorMm) - Math.Round(mm / majorMm)) < 0.02;
            double tickLen = isMajor ? 10 : 5;
            dc.DrawLine(tickPen, new Point(x, RulerThickness - tickLen), new Point(x, RulerThickness));
            if (isMajor)
            {
                string label = UnitConverter.Format(mm, Unit, includeUnit: false);
                var ft = CreateText(label, 8.8, textBrush);
                // Avoid crowding the exact paper-end label if very close
                if (paperPx.Right - x > ft.Width + 14 || Math.Abs(mm - paperW) < 0.05)
                {
                    dc.DrawText(ft, new Point(x + 2, 2));
                    lastMajorX = x + ft.Width + 4;
                }
            }
        }
        // Always draw exact end-of-paper tick & label (e.g. 105 mm)
        dc.DrawLine(endTickPen, new Point(paperPx.Right, RulerThickness - 11), new Point(paperPx.Right, RulerThickness));
        var endXFt = CreateText(UnitConverter.Format(paperW, Unit, includeUnit: false), 8.8, accentBrush);
        double endLabelX = Math.Max(lastMajorX + 2, paperPx.Right - endXFt.Width - 2);
        dc.DrawText(endXFt, new Point(endLabelX, 2));
        dc.Pop();

        // Left vertical ruler
        dc.PushClip(new RectangleGeometry(new Rect(0, RulerThickness, RulerThickness, canvasH - RulerThickness)));
        double lastMajorY = double.NegativeInfinity;
        for (double mm = 0; mm <= paperH + 0.001; mm += minorMm)
        {
            double y = paperPx.Top + mm * pxPerMm;
            bool isMajor = Math.Abs((mm / majorMm) - Math.Round(mm / majorMm)) < 0.02;
            double tickLen = isMajor ? 10 : 5;
            dc.DrawLine(tickPen, new Point(RulerThickness - tickLen, y), new Point(RulerThickness, y));
            if (isMajor)
            {
                string label = UnitConverter.Format(mm, Unit, includeUnit: false);
                var ft = CreateText(label, 8.8, textBrush);
                if (paperPx.Bottom - y > ft.Width + 14 || Math.Abs(mm - paperH) < 0.05)
                {
                    // Rotate -90° so text reads upward and sits cleanly aligned next to the tick
                    double drawY = y + ft.Width + 1;
                    dc.PushTransform(new RotateTransform(-90, 2, drawY));
                    dc.DrawText(ft, new Point(2, drawY));
                    dc.Pop();
                    lastMajorY = y + ft.Width + 4;
                }
            }
        }
        // Always draw exact end-of-paper vertical tick & label (e.g. 148.5 mm)
        dc.DrawLine(endTickPen, new Point(RulerThickness - 11, paperPx.Bottom), new Point(RulerThickness, paperPx.Bottom));
        var endYFt = CreateText(UnitConverter.Format(paperH, Unit, includeUnit: false), 8.8, accentBrush);
        double endLabelY = Math.Max(lastMajorY + endYFt.Width + 2, paperPx.Bottom - 2);
        dc.PushTransform(new RotateTransform(-90, 2, endLabelY));
        dc.DrawText(endYFt, new Point(2, endLabelY));
        dc.Pop();
        dc.Pop();
    }

    private void ComputeSheetTransform(double canvasW, double canvasH, double paperW, double paperH, out double pxPerMm, out Rect paperPx)
    {
        double clampedZoom = Math.Clamp(ZoomFactor, 0.25, 5.0);
        if (clampedZoom <= 1.01)
        {
            _panOffsetX = 0;
            _panOffsetY = 0;
        }

        double availW = Math.Max(40, canvasW - RulerThickness - SheetPaddingPx * 2);
        double availH = Math.Max(40, canvasH - RulerThickness - SheetPaddingPx * 2);
        double fitScale = Math.Min(availW / paperW, availH / paperH);
        pxPerMm = Math.Max(0.2, fitScale * clampedZoom);

        double pw = paperW * pxPerMm;
        double ph = paperH * pxPerMm;
        double left = RulerThickness + (canvasW - RulerThickness - pw) / 2.0 + _panOffsetX;
        double top = RulerThickness + (canvasH - RulerThickness - ph) / 2.0 + _panOffsetY;
        paperPx = new Rect(left, top, pw, ph);
    }

    private static Rect MmToPx(RectMm r, Rect paperPx, double pxPerMm) =>
        new(paperPx.Left + r.X * pxPerMm, paperPx.Top + r.Y * pxPerMm, r.Width * pxPerMm, r.Height * pxPerMm);

    private void DrawEmptyState(DrawingContext dc, double w, double h, string message, double ox = 0, double oy = 0)
    {
        var brush = TryFindBrush("TextMutedBrush", Brushes.Gray);
        var ft = CreateText(message, 13, brush);
        dc.DrawText(ft, new Point(ox + (w - ft.Width) / 2.0, oy + (h - ft.Height) / 2.0));
    }

    private FormattedText CreateText(string text, double size, Brush brush) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private Brush TryFindBrush(string key, Brush fallback)
        => TryFindResource(key) as Brush ?? fallback;

    private static Point[] GetCropHandlePoints(Rect r) => new[]
    {
        new Point(r.Left, r.Top),
        new Point(r.Left + r.Width / 2, r.Top),
        new Point(r.Right, r.Top),
        new Point(r.Left, r.Top + r.Height / 2),
        new Point(r.Right, r.Top + r.Height / 2),
        new Point(r.Left, r.Bottom),
        new Point(r.Left + r.Width / 2, r.Bottom),
        new Point(r.Right, r.Bottom)
    };

    private DragMode HitTestCrop(Point pt, CropRect crop, out Cursor cursor)
    {
        var c = crop.Clamp();
        var r = new Rect(
            _cachedCropBasePx.Left + c.Left * _cachedCropBasePx.Width,
            _cachedCropBasePx.Top + c.Top * _cachedCropBasePx.Height,
            c.Width * _cachedCropBasePx.Width,
            c.Height * _cachedCropBasePx.Height);

        const double hit = 9.0;
        if ((pt - new Point(r.Left, r.Top)).Length <= hit) { cursor = Cursors.SizeNWSE; return DragMode.CropNW; }
        if ((pt - new Point(r.Right, r.Bottom)).Length <= hit) { cursor = Cursors.SizeNWSE; return DragMode.CropSE; }
        if ((pt - new Point(r.Right, r.Top)).Length <= hit) { cursor = Cursors.SizeNESW; return DragMode.CropNE; }
        if ((pt - new Point(r.Left, r.Bottom)).Length <= hit) { cursor = Cursors.SizeNESW; return DragMode.CropSW; }
        if (Math.Abs(pt.Y - r.Top) <= hit && pt.X >= r.Left && pt.X <= r.Right) { cursor = Cursors.SizeNS; return DragMode.CropN; }
        if (Math.Abs(pt.Y - r.Bottom) <= hit && pt.X >= r.Left && pt.X <= r.Right) { cursor = Cursors.SizeNS; return DragMode.CropS; }
        if (Math.Abs(pt.X - r.Left) <= hit && pt.Y >= r.Top && pt.Y <= r.Bottom) { cursor = Cursors.SizeWE; return DragMode.CropW; }
        if (Math.Abs(pt.X - r.Right) <= hit && pt.Y >= r.Top && pt.Y <= r.Bottom) { cursor = Cursors.SizeWE; return DragMode.CropE; }
        if (r.Contains(pt)) { cursor = Cursors.SizeAll; return DragMode.CropMove; }

        cursor = Cursors.Arrow;
        return DragMode.None;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton == MouseButton.Middle)
        {
            _dragMode = DragMode.PanCanvas;
            _dragStartMouse = e.GetPosition(this);
            _dragStartPanX = _panOffsetX;
            _dragStartPanY = _panOffsetY;
            CaptureMouse();
            Cursor = Cursors.ScrollAll;
            e.Handled = true;
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Middle && _dragMode == DragMode.PanCanvas)
        {
            _dragMode = DragMode.None;
            ReleaseMouseCapture();
            Cursor = Cursors.Arrow;
            e.Handled = true;
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        var pt = e.GetPosition(this);

        if (Keyboard.IsKeyDown(Key.Space))
        {
            _dragMode = DragMode.PanCanvas;
            _dragStartMouse = pt;
            _dragStartPanX = _panOffsetX;
            _dragStartPanY = _panOffsetY;
            CaptureMouse();
            Cursor = Cursors.ScrollAll;
            e.Handled = true;
            return;
        }

        if (WorkflowMode == PrintWorkflowMode.A4Collage)
        {
            if (e.ClickCount == 1)
            {
                var handleHit = HitTestCollageResizeHandle(pt);
                if (handleHit is not null)
                {
                    _dragMode = handleHit.Value.Mode;
                    _dragCollageTileKey = handleHit.Value.Placement.TileKey;
                    _dragStartMouse = pt;
                    _dragStartTileRectPx = handleHit.Value.DestPx;
                    _dragStartCollageScalePct = handleHit.Value.Placement.ScalePercent;
                    CaptureMouse();
                    Cursor = handleHit.Value.Cursor;
                    CollageTileResizeStarted?.Invoke(_dragCollageTileKey, MapResizeHandle(_dragMode));
                    e.Handled = true;
                    return;
                }
            }

            var hit = HitTestCollageTile(pt);
            if (hit is not null)
            {
                if (e.ClickCount == 2)
                {
                    if (_dragMode != DragMode.None)
                    {
                        EndActiveDrag(releaseCapture: true);
                    }
                    CollageTileDoubleClicked?.Invoke(hit.Value.Placement.Item);
                    e.Handled = true;
                    return;
                }

                CollageTileSelected?.Invoke(hit.Value.Placement.TileKey, hit.Value.Placement.Item);
                if (IsCollageMoveUnlocked)
                {
                    _dragMode = DragMode.MoveCollageTile;
                    _dragCollageTileKey = hit.Value.Placement.TileKey;
                    _collageDragMoved = false;
                    _dragStartMouse = pt;
                    _dragStartOffsetXMm = hit.Value.Placement.DestRectMm.X;
                    _dragStartOffsetYMm = hit.Value.Placement.DestRectMm.Y;
                    CaptureMouse();
                    Cursor = Cursors.SizeAll;
                }
                e.Handled = true;
            }
            return;
        }

        if (WorkflowMode != PrintWorkflowMode.Individual || ActiveItem is null) return;
        if (IsCropMode)
        {
            var mode = HitTestCrop(pt, ActiveItem.Model.Edits.Crop, out _);
            if (mode != DragMode.None)
            {
                _dragMode = mode;
                _dragStartMouse = pt;
                _dragStartCrop = ActiveItem.Model.Edits.Crop.Clone();
                CaptureMouse();
                e.Handled = true;
            }
            return;
        }

        if (_cachedImagePx.Contains(pt) || _cachedPaperPx.Contains(pt))
        {
            _dragMode = DragMode.MoveOffset;
            _dragStartMouse = pt;
            _dragStartOffsetXMm = ActiveItem.Model.Layout.OffsetXMm;
            _dragStartOffsetYMm = ActiveItem.Model.Layout.OffsetYMm;
            CaptureMouse();
            Cursor = Cursors.SizeAll;
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pt = e.GetPosition(this);

        if (_dragMode == DragMode.None)
        {
            if (Keyboard.IsKeyDown(Key.Space))
            {
                Cursor = Cursors.Hand;
            }
            else if (IsCropMode && ActiveItem is not null && WorkflowMode == PrintWorkflowMode.Individual)
            {
                HitTestCrop(pt, ActiveItem.Model.Edits.Crop, out var c);
                Cursor = c;
            }
            else if (WorkflowMode == PrintWorkflowMode.A4Collage)
            {
                var handleHit = HitTestCollageResizeHandle(pt);
                if (handleHit is not null)
                {
                    Cursor = handleHit.Value.Cursor;
                }
                else
                {
                    bool overTile = HitTestCollageTile(pt) is not null;
                    Cursor = overTile
                        ? (IsCollageMoveUnlocked ? Cursors.SizeAll : Cursors.Hand)
                        : Cursors.Arrow;
                }
            }
            else if (WorkflowMode == PrintWorkflowMode.Individual && ActiveItem is not null && _cachedImagePx.Contains(pt))
            {
                Cursor = Cursors.SizeAll;
            }
            else
            {
                Cursor = Cursors.Arrow;
            }
            return;
        }

        if (_dragMode == DragMode.PanCanvas)
        {
            _panOffsetX = _dragStartPanX + (pt.X - _dragStartMouse.X);
            _panOffsetY = _dragStartPanY + (pt.Y - _dragStartMouse.Y);
            InvalidateVisual();
            return;
        }

        if (_dragMode is DragMode.ResizeCollageNW or DragMode.ResizeCollageNE or DragMode.ResizeCollageSW or DragMode.ResizeCollageSE &&
            !string.IsNullOrEmpty(_dragCollageTileKey))
        {
            var startRect = _dragStartTileRectPx;
            Point anchor;
            Vector diag;
            switch (_dragMode)
            {
                case DragMode.ResizeCollageNW:
                    anchor = new Point(startRect.Right, startRect.Bottom);
                    diag = new Vector(-startRect.Width, -startRect.Height);
                    break;
                case DragMode.ResizeCollageNE:
                    anchor = new Point(startRect.Left, startRect.Bottom);
                    diag = new Vector(startRect.Width, -startRect.Height);
                    break;
                case DragMode.ResizeCollageSW:
                    anchor = new Point(startRect.Right, startRect.Top);
                    diag = new Vector(-startRect.Width, startRect.Height);
                    break;
                default: // SE
                    anchor = new Point(startRect.Left, startRect.Top);
                    diag = new Vector(startRect.Width, startRect.Height);
                    break;
            }

            double denom = diag.X * diag.X + diag.Y * diag.Y;
            double ratio = denom > 1e-3
                ? ((pt.X - anchor.X) * diag.X + (pt.Y - anchor.Y) * diag.Y) / denom
                : 1.0;
            double newScale = Math.Clamp(
                Math.Round(_dragStartCollageScalePct * Math.Max(0.05, ratio), 1),
                CollageItemLayout.MinScalePercent,
                CollageItemLayout.MaxScalePercent);
            CollageTileResized?.Invoke(_dragCollageTileKey, newScale);
            return;
        }

        if (_dragMode == DragMode.MoveCollageTile && !string.IsNullOrEmpty(_dragCollageTileKey))
        {
            if (!_collageDragMoved && (pt - _dragStartMouse).Length < 3.0)
            {
                return;
            }
            _collageDragMoved = true;
            double dxMm = (pt.X - _dragStartMouse.X) / Math.Max(0.1, _cachedPxPerMm);
            double dyMm = (pt.Y - _dragStartMouse.Y) / Math.Max(0.1, _cachedPxPerMm);
            CollageTileDragged?.Invoke(
                _dragCollageTileKey,
                Math.Round(_dragStartOffsetXMm + dxMm, 1),
                Math.Round(_dragStartOffsetYMm + dyMm, 1));
            return;
        }

        if (ActiveItem is null) return;

        if (_dragMode == DragMode.MoveOffset)
        {
            double dxMm = (pt.X - _dragStartMouse.X) / Math.Max(0.1, _cachedPxPerMm);
            double dyMm = (pt.Y - _dragStartMouse.Y) / Math.Max(0.1, _cachedPxPerMm);
            OffsetDragged?.Invoke(
                Math.Round(_dragStartOffsetXMm + dxMm, 1),
                Math.Round(_dragStartOffsetYMm + dyMm, 1));
            return;
        }

        if (_cachedCropBasePx.Width <= 1 || _cachedCropBasePx.Height <= 1) return;

        double dx = (pt.X - _dragStartMouse.X) / _cachedCropBasePx.Width;
        double dy = (pt.Y - _dragStartMouse.Y) / _cachedCropBasePx.Height;
        double l = _dragStartCrop.Left;
        double t = _dragStartCrop.Top;
        double r = _dragStartCrop.Right;
        double b = _dragStartCrop.Bottom;
        const double min = 0.05;

        switch (_dragMode)
        {
            case DragMode.CropMove:
                double w = r - l;
                double h = b - t;
                l = Math.Clamp(l + dx, 0, 1 - w);
                t = Math.Clamp(t + dy, 0, 1 - h);
                r = l + w;
                b = t + h;
                break;
            case DragMode.CropNW:
                l = Math.Clamp(l + dx, 0, r - min);
                t = Math.Clamp(t + dy, 0, b - min);
                break;
            case DragMode.CropN:
                t = Math.Clamp(t + dy, 0, b - min);
                break;
            case DragMode.CropNE:
                r = Math.Clamp(r + dx, l + min, 1);
                t = Math.Clamp(t + dy, 0, b - min);
                break;
            case DragMode.CropW:
                l = Math.Clamp(l + dx, 0, r - min);
                break;
            case DragMode.CropE:
                r = Math.Clamp(r + dx, l + min, 1);
                break;
            case DragMode.CropSW:
                l = Math.Clamp(l + dx, 0, r - min);
                b = Math.Clamp(b + dy, t + min, 1);
                break;
            case DragMode.CropS:
                b = Math.Clamp(b + dy, t + min, 1);
                break;
            case DragMode.CropSE:
                r = Math.Clamp(r + dx, l + min, 1);
                b = Math.Clamp(b + dy, t + min, 1);
                break;
        }

        CropChanged?.Invoke(new CropRect { Left = l, Top = t, Width = r - l, Height = b - t }.Clamp(min));
        InvalidateVisual();
    }

    private (DragMode Mode, Cursor Cursor, CollagePlacement Placement, Rect DestPx)? HitTestCollageResizeHandle(Point pt)
    {
        if (string.IsNullOrEmpty(SelectedCollageTileKey)) return null;
        for (int i = _cachedCollageTiles.Count - 1; i >= 0; i--)
        {
            var (placement, destPx) = _cachedCollageTiles[i];
            if (!string.Equals(placement.TileKey, SelectedCollageTileKey, StringComparison.Ordinal))
                continue;

            const double tol = 9.0;
            var corners = GetCollageCornerPoints(destPx);
            DragMode[] modes = { DragMode.ResizeCollageNW, DragMode.ResizeCollageNE, DragMode.ResizeCollageSW, DragMode.ResizeCollageSE };
            Cursor[] cursors = { Cursors.SizeNWSE, Cursors.SizeNESW, Cursors.SizeNESW, Cursors.SizeNWSE };
            for (int c = 0; c < corners.Length; c++)
            {
                if (Math.Abs(pt.X - corners[c].X) <= tol && Math.Abs(pt.Y - corners[c].Y) <= tol)
                {
                    return (modes[c], cursors[c], placement, destPx);
                }
            }
            break;
        }
        return null;
    }

    private (CollagePlacement Placement, Rect DestPx)? HitTestCollageTile(Point pt)
    {
        for (int i = _cachedCollageTiles.Count - 1; i >= 0; i--)
        {
            if (_cachedCollageTiles[i].DestPx.Contains(pt))
            {
                return _cachedCollageTiles[i];
            }
        }
        return null;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_dragMode != DragMode.None)
        {
            EndActiveDrag(releaseCapture: true);
            e.Handled = true;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragMode != DragMode.None)
        {
            EndActiveDrag(releaseCapture: false);
        }
    }

    private void EndActiveDrag(bool releaseCapture)
    {
        bool wasCollageResize = IsCollageResizeMode(_dragMode);
        string? endedTileKey = _dragCollageTileKey;

        _dragMode = DragMode.None;
        _dragCollageTileKey = null;
        _collageDragMoved = false;
        if (releaseCapture && IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }
        Cursor = Cursors.Arrow;

        if (wasCollageResize && !string.IsNullOrEmpty(endedTileKey))
        {
            CollageTileResizeEnded?.Invoke(endedTileKey);
        }
    }

    private static bool IsCollageResizeMode(DragMode mode) =>
        mode is DragMode.ResizeCollageNW or DragMode.ResizeCollageNE or DragMode.ResizeCollageSW or DragMode.ResizeCollageSE;

    private static CollageResizeHandle MapResizeHandle(DragMode mode) => mode switch
    {
        DragMode.ResizeCollageNW => CollageResizeHandle.TopLeft,
        DragMode.ResizeCollageNE => CollageResizeHandle.TopRight,
        DragMode.ResizeCollageSW => CollageResizeHandle.BottomLeft,
        _ => CollageResizeHandle.BottomRight
    };
}
