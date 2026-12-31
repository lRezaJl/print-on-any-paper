using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.IO;
using System.Runtime.InteropServices;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public sealed class PrintEngine
{
    public PrintDiagnosticLog Print(
        IReadOnlyList<PrintPageItem> items,
        PrintJobOptions options)
    {
        var log = new PrintDiagnosticLog();
        log.Add($"Starting print job | Mode={options.WorkflowMode} | Printer='{options.PrinterName}' | Items={items.Count}");

        if (items.Count == 0)
        {
            log.ErrorMessage = "No items selected to print.";
            log.Add("ERROR: " + log.ErrorMessage);
            return log;
        }

        if (string.IsNullOrWhiteSpace(options.PrinterName))
        {
            log.ErrorMessage = "No printer selected.";
            log.Add("ERROR: " + log.ErrorMessage);
            return log;
        }

        try
        {
            if (options.WorkflowMode == PrintWorkflowMode.A4Collage)
            {
                PrintA4Collage(items, options, log);
            }
            else
            {
                PrintIndividual(items, options, log);
            }

            log.Succeeded = true;
            log.Add($"Completed successfully. Total pages printed: {log.TotalPagesPrinted}");
        }
        catch (Exception ex)
        {
            log.Succeeded = false;
            log.ErrorMessage = ex.Message;
            log.Add($"ERROR: {ex.GetType().Name}: {ex.Message}");
        }

        return log;
    }

    private void PrintIndividual(
        IReadOnlyList<PrintPageItem> items,
        PrintJobOptions options,
        PrintDiagnosticLog log)
    {
        int totalPages = 0;

        var activePageMargin = options.PageMargin ?? options.PrinterUnprintableMargin;

        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            var layout = LayoutCalculator.Calculate(item, options.PrinterUnprintableMargin, activePageMargin);
            int copies = Math.Max(1, item.Copies) * Math.Max(1, options.GlobalCopies);

            using var doc = CreateBaseDocument(options, $"PrintOnAnyPaper - {item.DisplayName}", i, items.Count);
            if (options.BaseDriverDevMode is { Length: > 0 })
                ApplyBaseDriverDevMode(doc, options.BaseDriverDevMode, log);
            else
                ApplyCleanPrinterDefaultDevMode(doc, log);
            ApplySourceAndResolution(doc, options, log);
            ApplyColorMode(doc, options.GlobalColorOverride ?? item.Edits.ColorMode, log);

            var (offsetX, offsetY) = ConfigurePaperOnSettings(
                doc,
                layout.PaperRectMm.Width,
                layout.PaperRectMm.Height,
                options.EnableA4CompatibilityFallback,
                options.CompatibilityTrayAlignment,
                log);

            var srcSub = !layout.SourceCropSubRect.IsDefault ? layout.SourceCropSubRect : null;
            using var renderedBmp = ImageProcessor.RenderEditedDrawingBitmap(
                item,
                maxDimensionPx: 4200,
                colorOverride: options.GlobalColorOverride,
                extraSubCrop: srcSub);

            int remainingCopies = copies;
            doc.PrintPage += (_, e) =>
            {
                if (e.Graphics is null) return;
                SetupPhysicalMillimeterGraphics(e, offsetX, offsetY, log, isFirstPage: totalPages == 0);

                // Strictly clip to physical paper bounds (prevents negative offsets / oversized scale
                // from bleeding outside the paper or onto the surrounding A4 sheet in Stage 3 fallback).
                var gState = e.Graphics.Save();
                try
                {
                    e.Graphics.SetClip(new RectangleF(
                        (float)layout.PaperRectMm.X,
                        (float)layout.PaperRectMm.Y,
                        (float)layout.PaperRectMm.Width,
                        (float)layout.PaperRectMm.Height));

                    var drawRect = layout.ImageDrawRectMm;
                    DrawImagePrecise(e.Graphics, renderedBmp, drawRect);
                }
                finally
                {
                    e.Graphics.Restore(gState);
                }

                totalPages++;
                remainingCopies--;
                e.HasMorePages = remainingCopies > 0;
            };

            doc.Print();
            log.Add($"Sent item '{item.DisplayName}' ({copies} page(s), {layout.PaperRectMm.Width:0.#}×{layout.PaperRectMm.Height:0.#} mm).");
        }

        log.TotalPagesPrinted = totalPages;
    }

    private void PrintA4Collage(
        IReadOnlyList<PrintPageItem> items,
        PrintJobOptions options,
        PrintDiagnosticLog log)
    {
        var activePageMargin = options.PageMargin ?? options.PrinterUnprintableMargin;
        var collage = CollagePacker.Pack(items, options.CollageSettings, activePageMargin, options.PrinterUnprintableMargin);
        string sheetLabel = options.CollageSettings.DisplaySheetName;
        if (collage.Pages.Count == 0)
        {
            log.Add($"Nothing to place on {sheetLabel} collage sheet.");
            return;
        }

        log.Add($"{sheetLabel} Collage ({options.CollageSettings.SheetWidthMm:0.#}×{options.CollageSettings.SheetHeightMm:0.#} mm) " +
                $"packed {collage.TotalItemsPlaced} item(s) onto {collage.Pages.Count} page(s) " +
                $"(Margin={activePageMargin}, Gap={options.CollageSettings.GapMm:0.#} mm, " +
                $"CutLines={options.CollageSettings.ShowCutLines}, AutoRotate={options.CollageSettings.AutoRotate}).");

        using var doc = CreateBaseDocument(options, $"PrintOnAnyPaper - {sheetLabel} Collage", 0, 1);
        if (options.BaseDriverDevMode is { Length: > 0 })
            ApplyBaseDriverDevMode(doc, options.BaseDriverDevMode, log);
        else
            ApplyCleanPrinterDefaultDevMode(doc, log);
        ApplySourceAndResolution(doc, options, log);
        ApplyColorMode(doc, options.GlobalColorOverride ?? ColorRenderMode.Auto, log);

        double sheetShortMm = Math.Min(options.CollageSettings.SheetWidthMm, options.CollageSettings.SheetHeightMm);
        double sheetLongMm = Math.Max(options.CollageSettings.SheetWidthMm, options.CollageSettings.SheetHeightMm);
        bool isA4Sheet = Math.Abs(sheetShortMm - 210.0) <= 1.0 && Math.Abs(sheetLongMm - 297.0) <= 1.0;
        bool enableA4Fallback = options.EnableA4CompatibilityFallback &&
                                !isA4Sheet &&
                                sheetShortMm <= 210.5 &&
                                sheetLongMm <= 297.5;

        var (offsetX, offsetY) = ConfigurePaperOnSettings(
            doc,
            options.CollageSettings.SheetWidthMm,
            options.CollageSettings.SheetHeightMm,
            enableA4Fallback: enableA4Fallback,
            options.CompatibilityTrayAlignment,
            log);

        int copies = Math.Max(1, options.GlobalCopies);
        int pageIdx = 0;
        int copyIdx = 0;
        int totalPrinted = 0;

        doc.PrintPage += (_, e) =>
        {
            if (e.Graphics is null) return;
            var page = collage.Pages[pageIdx];
            SetupPhysicalMillimeterGraphics(e, offsetX, offsetY, log, isFirstPage: totalPrinted == 0);

            foreach (var placement in page.Placements)
            {
                var srcSub = !placement.SourceCropSubRect.IsDefault
                    ? placement.SourceCropSubRect
                    : null;

                using var bmp = ImageProcessor.RenderEditedDrawingBitmap(
                    placement.Item,
                    maxDimensionPx: 3200,
                    colorOverride: options.GlobalColorOverride,
                    extraSubCrop: srcSub,
                    rotateExtra90Cw: placement.Rotated90);

                // Clip image drawing strictly to placement.DestRectMm so offset/oversized ItemPaperFrame tiles
                // never overwrite adjacent collage tiles or cut lines.
                var gState = e.Graphics.Save();
                try
                {
                    e.Graphics.SetClip(new RectangleF(
                        (float)placement.DestRectMm.X,
                        (float)placement.DestRectMm.Y,
                        (float)placement.DestRectMm.Width,
                        (float)placement.DestRectMm.Height));

                    var ir = placement.ImageRectMm;
                    DrawImagePrecise(e.Graphics, bmp, ir);
                }
                finally
                {
                    e.Graphics.Restore(gState);
                }

                if (options.CollageSettings.ShowCutLines)
                {
                    DrawCutLine(e.Graphics, placement.DestRectMm);
                }
            }

            totalPrinted++;
            pageIdx++;
            if (pageIdx >= collage.Pages.Count)
            {
                copyIdx++;
                if (copyIdx < copies)
                {
                    pageIdx = 0;
                    e.HasMorePages = true;
                }
                else
                {
                    e.HasMorePages = false;
                }
            }
            else
            {
                e.HasMorePages = true;
            }
        };

        doc.Print();
        log.TotalPagesPrinted = totalPrinted;
    }

    private static void DrawImagePrecise(Graphics g, Bitmap bmp, RectMm destMm)
    {
        if (destMm.IsEmpty || bmp.Width <= 0 || bmp.Height <= 0) return;

        // Explicit 3-point millimeter destination + explicit source pixel bounds + TileFlipXY wrap mode
        // guarantees exact physical dimensions with zero DPI drift and zero border resampling halos.
        float x = (float)destMm.X;
        float y = (float)destMm.Y;
        float w = (float)destMm.Width;
        float h = (float)destMm.Height;

        var destPoints = new[]
        {
            new PointF(x, y),
            new PointF(x + w, y),
            new PointF(x, y + h)
        };
        var srcPixels = new RectangleF(0f, 0f, bmp.Width, bmp.Height);

        using var attrs = new ImageAttributes();
        attrs.SetWrapMode(WrapMode.TileFlipXY);
        g.DrawImage(bmp, destPoints, srcPixels, GraphicsUnit.Pixel, attrs);
    }

    private static void DrawCutLine(Graphics g, RectMm rect)
    {
        using var pen = new Pen(Color.FromArgb(145, 90, 90, 90), 0.2f)
        {
            DashStyle = DashStyle.Dash,
            DashPattern = new[] { 4f, 3f }
        };
        g.DrawRectangle(pen, (float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
    }

    private static PrintDocument CreateBaseDocument(PrintJobOptions options, string docName, int itemIndex, int itemCount)
    {
        var doc = new PrintDocument
        {
            DocumentName = docName,
            PrintController = new StandardPrintController()
        };
        doc.PrinterSettings.PrinterName = options.PrinterName;

        if (!string.IsNullOrWhiteSpace(options.PrintToFilePath))
        {
            string outPath = options.PrintToFilePath;
            if (itemCount > 1 && options.WorkflowMode == PrintWorkflowMode.Individual)
            {
                string dir = Path.GetDirectoryName(outPath) ?? string.Empty;
                string stem = Path.GetFileNameWithoutExtension(outPath);
                string ext = Path.GetExtension(outPath);
                outPath = Path.Combine(dir, $"{stem}_{itemIndex + 1}{ext}");
            }

            string? outDir = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(outDir)) Directory.CreateDirectory(outDir);

            doc.PrinterSettings.PrintToFile = true;
            doc.PrinterSettings.PrintFileName = outPath;
        }

        return doc;
    }

    private static void ApplySourceAndResolution(PrintDocument doc, PrintJobOptions options, PrintDiagnosticLog log)
    {
        if (!string.IsNullOrWhiteSpace(options.PaperSourceName))
        {
            foreach (PaperSource src in doc.PrinterSettings.PaperSources)
            {
                if (string.Equals(src.SourceName, options.PaperSourceName, StringComparison.OrdinalIgnoreCase))
                {
                    doc.DefaultPageSettings.PaperSource = src;
                    log.Add($"Tray selected: '{src.SourceName}' (RawKind={src.RawKind})");
                    break;
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(options.ResolutionName))
        {
            foreach (PrinterResolution res in doc.PrinterSettings.PrinterResolutions)
            {
                string label = res.Kind == PrinterResolutionKind.Custom
                    ? $"{res.X} × {res.Y} dpi"
                    : (res.X > 0 && res.Y > 0 ? $"{res.Kind} ({res.X}×{res.Y} dpi)" : res.Kind.ToString());
                if (string.Equals(label, options.ResolutionName, StringComparison.OrdinalIgnoreCase))
                {
                    doc.DefaultPageSettings.PrinterResolution = res;
                    log.Add($"Resolution selected: '{label}'");
                    break;
                }
            }
        }
    }

    private static void ApplyColorMode(PrintDocument doc, ColorRenderMode mode, PrintDiagnosticLog log)
    {
        if (mode is ColorRenderMode.Grayscale or ColorRenderMode.HighContrastBW)
        {
            doc.DefaultPageSettings.Color = false;
            log.Add($"Color mode: Monochrome ({mode})");
        }
        else if (mode == ColorRenderMode.Color && doc.PrinterSettings.SupportsColor)
        {
            doc.DefaultPageSettings.Color = true;
            log.Add("Color mode: Color");
        }
    }

    private static void SetupPhysicalMillimeterGraphics(
        PrintPageEventArgs e,
        double virtualOffsetXMm,
        double virtualOffsetYMm,
        PrintDiagnosticLog log,
        bool isFirstPage)
    {
        var g = e.Graphics!;

        // Read exact sub-0.01 mm hardware metrics directly from the live print DC BEFORE configuring
        // Graphics transforms. Falls back to PageSettings.HardMargin only if the DC reports zero DPI.
        double hardLeftMm = UnitConverter.HundredthsInchToMm(e.PageSettings.HardMarginX);
        double hardTopMm = UnitConverter.HundredthsInchToMm(e.PageSettings.HardMarginY);
        double hardRightMm = hardLeftMm;
        double hardBottomMm = hardTopMm;
        double physWMm = UnitConverter.HundredthsInchToMm(e.PageBounds.Width);
        double physHMm = UnitConverter.HundredthsInchToMm(e.PageBounds.Height);
        double printableWMm = 0;
        double printableHMm = 0;
        int dcDpiX = 0;
        int dcDpiY = 0;

        IntPtr hdc = IntPtr.Zero;
        try
        {
            hdc = g.GetHdc();
            dcDpiX = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.LOGPIXELSX);
            dcDpiY = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.LOGPIXELSY);
            int physW = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALWIDTH);
            int physH = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALHEIGHT);
            int offX = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALOFFSETX);
            int offY = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALOFFSETY);
            int horzRes = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.HORZRES);
            int vertRes = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.VERTRES);

            if (dcDpiX > 0 && dcDpiY > 0 && physW > 0 && physH > 0)
            {
                hardLeftMm = offX * UnitConverter.MmPerInch / dcDpiX;
                hardTopMm = offY * UnitConverter.MmPerInch / dcDpiY;
                physWMm = physW * UnitConverter.MmPerInch / dcDpiX;
                physHMm = physH * UnitConverter.MmPerInch / dcDpiY;
                printableWMm = horzRes * UnitConverter.MmPerInch / dcDpiX;
                printableHMm = vertRes * UnitConverter.MmPerInch / dcDpiY;
                hardRightMm = Math.Max(0.0, (physW - offX - horzRes) * UnitConverter.MmPerInch / dcDpiX);
                hardBottomMm = Math.Max(0.0, (physH - offY - vertRes) * UnitConverter.MmPerInch / dcDpiY);
            }
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                g.ReleaseHdc(hdc);
            }
        }

        g.PageUnit = GraphicsUnit.Millimeter;
        g.PageScale = 1.0f;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.CompositingQuality = CompositingQuality.HighQuality;

        // Compensate for the live DC's PHYSICALOFFSET so (0, 0) maps to the exact physical top-left
        // corner of the sheet with zero double-margin shift.
        g.TranslateTransform((float)(-hardLeftMm + virtualOffsetXMm), (float)(-hardTopMm + virtualOffsetYMm));

        if (isFirstPage)
        {
            log.DriverReportedHardMargin = new MarginSpec
            {
                LeftMm = Math.Round(hardLeftMm, 2),
                TopMm = Math.Round(hardTopMm, 2),
                RightMm = Math.Round(hardRightMm, 2),
                BottomMm = Math.Round(hardBottomMm, 2),
                IsUniform = Math.Abs(hardLeftMm - hardTopMm) < 0.1 &&
                            Math.Abs(hardLeftMm - hardRightMm) < 0.1 &&
                            Math.Abs(hardLeftMm - hardBottomMm) < 0.1
            };
            log.Add(
                $"Live Print DC: {dcDpiX}×{dcDpiY} DPI | Physical={physWMm:0.##}×{physHMm:0.##} mm | " +
                $"Printable={printableWMm:0.##}×{printableHMm:0.##} mm | " +
                $"HardMargin(L={hardLeftMm:0.##}, T={hardTopMm:0.##}, R={hardRightMm:0.##}, B={hardBottomMm:0.##}) mm | " +
                $"VirtualOffset=({virtualOffsetXMm:0.##}, {virtualOffsetYMm:0.##}) mm");
        }
    }

    /// <summary>
    /// 3-Stage Custom Paper Resolution:
    ///   Stage 1: Match an existing printer form within <= 1.0 mm tolerance.
    ///   Stage 2: Send custom DMPAPER_USER dimensions via DEVMODE & validate with DocumentPropertiesW.
    ///   Stage 3: If rejected (or user explicitly enables it), fall back to A4 virtual sheet alignment.
    /// </summary>
    private static (double VirtualOffsetXMm, double VirtualOffsetYMm) ConfigurePaperOnSettings(
        PrintDocument doc,
        double effectiveWidthMm,
        double effectiveHeightMm,
        bool enableA4Fallback,
        TrayFeedAlignment trayAlignment,
        PrintDiagnosticLog log)
    {
        bool isLandscape = effectiveWidthMm > effectiveHeightMm;
        double shortMm = Math.Min(effectiveWidthMm, effectiveHeightMm);
        double longMm = Math.Max(effectiveWidthMm, effectiveHeightMm);

        log.SentPaperMm = $"{effectiveWidthMm:0.#} × {effectiveHeightMm:0.#} mm ({(isLandscape ? "Landscape" : "Portrait")})";
        doc.DefaultPageSettings.Landscape = isLandscape;
        doc.DefaultPageSettings.Margins = new Margins(0, 0, 0, 0);

        // Stage 1: Pick the CLOSEST existing fixed driver paper size within <= 1.0 mm tolerance.
        // Skip DMPAPER_USER (256) generic "Custom" slots so they never shadow real standard/registered forms.
        PaperSize? matchedForm = null;
        double bestErr = double.MaxValue;
        bool bestIsStandard = false;
        foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
        {
            if (ps.RawKind == Win32SpoolerInterop.DMPAPER_USER) continue;
            double wMm = UnitConverter.HundredthsInchToMm(ps.Width);
            double hMm = UnitConverter.HundredthsInchToMm(ps.Height);
            double pShort = Math.Min(wMm, hMm);
            double pLong = Math.Max(wMm, hMm);
            double errS = Math.Abs(pShort - shortMm);
            double errL = Math.Abs(pLong - longMm);
            if (errS <= 1.0 && errL <= 1.0)
            {
                double totalErr = errS + errL;
                bool isStandard = ps.Kind != PaperKind.Custom;
                if (matchedForm is null ||
                    totalErr < bestErr - 0.05 ||
                    (Math.Abs(totalErr - bestErr) <= 0.05 && isStandard && !bestIsStandard))
                {
                    bestErr = totalErr;
                    bestIsStandard = isStandard;
                    matchedForm = ps;
                }
            }
        }

        if (matchedForm is not null)
        {
            doc.DefaultPageSettings.PaperSize = matchedForm;
            bool formIsLandscape = matchedForm.Width > matchedForm.Height;
            bool effectiveLandscape = isLandscape ^ formIsLandscape;
            doc.DefaultPageSettings.Landscape = effectiveLandscape;
            // Synchronize driver-private DEVMODE (e.g. Canon UFR II / MF210 Output Size) with the selected form.
            TryApplyMatchedFormDevMode(doc, matchedForm, effectiveLandscape, log);
            double mw = UnitConverter.HundredthsInchToMm(matchedForm.Width);
            double mh = UnitConverter.HundredthsInchToMm(matchedForm.Height);
            log.AppliedStrategy = "Stage 1: Existing Form";
            log.MatchedFormName = matchedForm.PaperName;
            log.AcceptedPaperMm = $"{mw:0.#} × {mh:0.#} mm";
            log.Add($"Stage 1: Matched existing form '{matchedForm.PaperName}' ({mw:0.#}×{mh:0.#} mm, RawKind={matchedForm.RawKind}, Landscape={doc.DefaultPageSettings.Landscape}).");
            return (0.0, 0.0);
        }

        // Stage 2: Direct custom DEVMODE (DMPAPER_USER) + DocumentPropertiesW validation
        bool devModeAccepted = TryApplyCustomDevMode(doc, shortMm, longMm, isLandscape, log, out double acceptedShort, out double acceptedLong);
        if (devModeAccepted)
        {
            // Do NOT reassign PaperSize = new PaperSize("Custom", ...) here, as that clobbers
            // the driver-validated DEVMODE (resetting RawKind=0 and rounding 0.1mm to 1/100in).
            log.AppliedStrategy = "Stage 2: Custom DEVMODE";
            log.AcceptedPaperMm = $"{acceptedShort:0.#} × {acceptedLong:0.#} mm";
            return (0.0, 0.0);
        }

        // Stage 3: Optional A4 Compatibility Fallback
        if (enableA4Fallback)
        {
            bool useLandscapeA4 = effectiveWidthMm > 210.0 && effectiveHeightMm <= 210.0;
            SelectA4Paper(doc, useLandscapeA4, log);
            double a4Width = useLandscapeA4 ? 297.0 : 210.0;
            double offsetX = trayAlignment switch
            {
                TrayFeedAlignment.TopLeft => 0.0,
                TrayFeedAlignment.TopRight => Math.Max(0.0, a4Width - effectiveWidthMm),
                _ => Math.Max(0.0, (a4Width - effectiveWidthMm) / 2.0)
            };
            log.AppliedStrategy = $"Stage 3: A4 Compatibility ({trayAlignment}{(useLandscapeA4 ? ", Landscape" : "")})";
            log.AcceptedPaperMm = useLandscapeA4 ? "297 × 210 mm (virtual offset)" : "210 × 297 mm (virtual offset)";
            log.Add($"Stage 3: Driver rejected custom size; using A4 {(useLandscapeA4 ? "Landscape" : "Portrait")} virtual sheet with offset X={offsetX:0.#} mm, Y=0 mm ({trayAlignment}).");
            return (offsetX, 0.0);
        }

        // Best-effort custom PaperSize even when driver did not echo exact DEVMODE dimensions.
        doc.DefaultPageSettings.PaperSize = new PaperSize(
            "Custom",
            UnitConverter.MmToHundredthsInch(shortMm),
            UnitConverter.MmToHundredthsInch(longMm));
        log.AppliedStrategy = "Stage 2b: Best-effort Custom PaperSize";
        log.AcceptedPaperMm = acceptedShort > 0 ? $"{acceptedShort:0.#} × {acceptedLong:0.#} mm" : "Unconfirmed";
        log.Add("Notice: Driver did not confirm exact custom DEVMODE dimensions. Tip: try 'Register Windows Form' or enable A4 Compatibility Mode.");
        return (0.0, 0.0);
    }

    private static void SelectA4Paper(PrintDocument doc, bool landscape = false, PrintDiagnosticLog? log = null)
    {
        foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
        {
            if (ps.Kind == PaperKind.A4)
            {
                doc.DefaultPageSettings.PaperSize = ps;
                bool effectiveLandscape = landscape ^ (ps.Width > ps.Height);
                doc.DefaultPageSettings.Landscape = effectiveLandscape;
                if (log is not null)
                {
                    TryApplyMatchedFormDevMode(doc, ps, effectiveLandscape, log);
                }
                return;
            }
        }
        doc.DefaultPageSettings.PaperSize = new PaperSize("A4", 827, 1169);
        doc.DefaultPageSettings.Landscape = landscape;
    }

    /// <summary>
    /// Seeds PrintDocument with the printer's clean global default DEVMODE (PRINTER_INFO_8) so stale
    /// per-user driver-private settings (such as Canon MF210's pinned Output Paper Size or scaling)
    /// do not override the requested sheet size when printing A4 Collage or custom paper sizes.
    /// </summary>
    private static void ApplyCleanPrinterDefaultDevMode(PrintDocument doc, PrintDiagnosticLog log)
    {
        string printerName = doc.PrinterSettings.PrinterName;
        if (string.IsNullOrWhiteSpace(printerName)) return;

        IntPtr hPrinter = IntPtr.Zero;
        IntPtr pInfoBuf = IntPtr.Zero;
        IntPtr hGlobal = IntPtr.Zero;
        try
        {
            if (!Win32SpoolerInterop.OpenPrinterW(printerName, out hPrinter, IntPtr.Zero))
                return;

            Win32SpoolerInterop.GetPrinterW(hPrinter, 8, IntPtr.Zero, 0, out uint needed);
            if (needed == 0) return;

            pInfoBuf = Marshal.AllocHGlobal((int)needed);
            if (!Win32SpoolerInterop.GetPrinterW(hPrinter, 8, pInfoBuf, needed, out _))
                return;

            var pi8 = Marshal.PtrToStructure<Win32SpoolerInterop.PRINTER_INFO_8>(pInfoBuf);
            if (pi8.pDevMode == IntPtr.Zero) return;

            var dm = Marshal.PtrToStructure<Win32SpoolerInterop.DEVMODEW>(pi8.pDevMode);
            int totalLen = dm.dmSize + dm.dmDriverExtra;
            if (dm.dmSize <= 0 || totalLen <= 0 || totalLen > 1024 * 1024) return;

            hGlobal = Win32SpoolerInterop.GlobalAlloc(Win32SpoolerInterop.GMEM_MOVEABLE, (UIntPtr)totalLen);
            if (hGlobal == IntPtr.Zero) return;

            IntPtr pDest = Win32SpoolerInterop.GlobalLock(hGlobal);
            if (pDest == IntPtr.Zero) return;
            try
            {
                byte[] bytes = new byte[totalLen];
                Marshal.Copy(pi8.pDevMode, bytes, 0, totalLen);
                Marshal.Copy(bytes, 0, pDest, totalLen);
            }
            finally
            {
                Win32SpoolerInterop.GlobalUnlock(hGlobal);
            }

            doc.PrinterSettings.SetHdevmode(hGlobal);
            doc.DefaultPageSettings.SetHdevmode(hGlobal);
            log.Add($"Seeded clean global printer default DEVMODE (PRINTER_INFO_8, {totalLen} bytes, default dmPaperSize={dm.dmPaperSize}).");
        }
        catch (Exception ex)
        {
            log.Add($"Notice: Could not read global printer default DEVMODE (PRINTER_INFO_8): {ex.Message}");
        }
        finally
        {
            if (hGlobal != IntPtr.Zero) Win32SpoolerInterop.GlobalFree(hGlobal);
            if (pInfoBuf != IntPtr.Zero) Marshal.FreeHGlobal(pInfoBuf);
            if (hPrinter != IntPtr.Zero) Win32SpoolerInterop.ClosePrinter(hPrinter);
        }
    }

    /// <summary>
    /// Runs DocumentPropertiesW(DM_IN_BUFFER | DM_OUT_BUFFER) for a Stage 1 matched form so drivers
    /// that track separate Page Size and Output Size inside dmDriverExtra (e.g. Canon MF210 / UFR II)
    /// synchronize both to the exact requested form at 100% scale.
    /// </summary>
    private static bool TryApplyMatchedFormDevMode(
        PrintDocument doc,
        PaperSize matchedForm,
        bool isLandscape,
        PrintDiagnosticLog log)
    {
        if (matchedForm.RawKind <= 0 || matchedForm.RawKind == Win32SpoolerInterop.DMPAPER_USER)
            return false;

        string printerName = doc.PrinterSettings.PrinterName;
        IntPtr hDevMode = IntPtr.Zero;
        IntPtr hPrinter = IntPtr.Zero;
        IntPtr pDevOut = IntPtr.Zero;

        try
        {
            hDevMode = doc.PrinterSettings.GetHdevmode(doc.DefaultPageSettings);
            if (hDevMode == IntPtr.Zero) return false;

            IntPtr pDevIn = Win32SpoolerInterop.GlobalLock(hDevMode);
            if (pDevIn == IntPtr.Zero) return false;
            bool isLocked = true;

            try
            {
                var dm = Marshal.PtrToStructure<Win32SpoolerInterop.DEVMODEW>(pDevIn);
                dm.dmFields &= ~(Win32SpoolerInterop.DM_PAPERWIDTH | Win32SpoolerInterop.DM_PAPERLENGTH);
                dm.dmFields |= Win32SpoolerInterop.DM_PAPERSIZE |
                               Win32SpoolerInterop.DM_ORIENTATION |
                               Win32SpoolerInterop.DM_SCALE;
                dm.dmPaperSize = (short)matchedForm.RawKind;
                dm.dmOrientation = isLandscape
                    ? Win32SpoolerInterop.DMORIENT_LANDSCAPE
                    : Win32SpoolerInterop.DMORIENT_PORTRAIT;
                dm.dmScale = 100;

                if (!string.IsNullOrWhiteSpace(matchedForm.PaperName))
                {
                    string formName = matchedForm.PaperName.Length > 31
                        ? matchedForm.PaperName[..31]
                        : matchedForm.PaperName;
                    dm.dmFields |= Win32SpoolerInterop.DM_FORMNAME;
                    dm.dmFormName = formName;
                }

                Marshal.StructureToPtr(dm, pDevIn, false);

                if (!Win32SpoolerInterop.OpenPrinterW(printerName, out hPrinter, IntPtr.Zero))
                    return false;

                int requiredOutSize = Win32SpoolerInterop.DocumentPropertiesW(
                    IntPtr.Zero, hPrinter, printerName, IntPtr.Zero, IntPtr.Zero, 0);
                int hGlobalSize = (int)Win32SpoolerInterop.GlobalSize(hDevMode);
                int structTotal = dm.dmSize + dm.dmDriverExtra;
                int bufSize = Math.Max(requiredOutSize, Math.Max(hGlobalSize, structTotal));
                if (bufSize <= 0) return false;

                pDevOut = Marshal.AllocHGlobal(bufSize);
                int rc = Win32SpoolerInterop.DocumentPropertiesW(
                    IntPtr.Zero,
                    hPrinter,
                    printerName,
                    pDevOut,
                    pDevIn,
                    Win32SpoolerInterop.DM_IN_BUFFER | Win32SpoolerInterop.DM_OUT_BUFFER);
                if (rc < 0) return false;

                var validated = Marshal.PtrToStructure<Win32SpoolerInterop.DEVMODEW>(pDevOut);
                int fullValidatedLen = Math.Min(bufSize, Math.Max(0, validated.dmSize + validated.dmDriverExtra));
                if (fullValidatedLen <= 0) return false;

                IntPtr hNewDevMode = Win32SpoolerInterop.GlobalAlloc(
                    Win32SpoolerInterop.GMEM_MOVEABLE,
                    (UIntPtr)fullValidatedLen);
                if (hNewDevMode == IntPtr.Zero) return false;

                try
                {
                    IntPtr pNew = Win32SpoolerInterop.GlobalLock(hNewDevMode);
                    if (pNew == IntPtr.Zero) return false;
                    try
                    {
                        byte[] fullBytes = new byte[fullValidatedLen];
                        Marshal.Copy(pDevOut, fullBytes, 0, fullValidatedLen);
                        Marshal.Copy(fullBytes, 0, pNew, fullValidatedLen);
                    }
                    finally
                    {
                        Win32SpoolerInterop.GlobalUnlock(hNewDevMode);
                    }

                    Win32SpoolerInterop.GlobalUnlock(hDevMode);
                    isLocked = false;
                    doc.PrinterSettings.SetHdevmode(hNewDevMode);
                    doc.DefaultPageSettings.SetHdevmode(hNewDevMode);
                    log.Add($"Stage 1 DEVMODE sync: dmPaperSize={validated.dmPaperSize}, dmScale={validated.dmScale}%, form='{validated.dmFormName}'.");
                    return true;
                }
                finally
                {
                    Win32SpoolerInterop.GlobalFree(hNewDevMode);
                }
            }
            finally
            {
                if (isLocked) Win32SpoolerInterop.GlobalUnlock(hDevMode);
            }
        }
        catch (Exception ex)
        {
            log.Add($"Stage 1 DEVMODE sync notice: {ex.Message}");
            return false;
        }
        finally
        {
            if (pDevOut != IntPtr.Zero) Marshal.FreeHGlobal(pDevOut);
            if (hPrinter != IntPtr.Zero) Win32SpoolerInterop.ClosePrinter(hPrinter);
            if (hDevMode != IntPtr.Zero) Win32SpoolerInterop.GlobalFree(hDevMode);
        }
    }

    private static void ApplyBaseDriverDevMode(PrintDocument doc, byte[]? devModeBytes, PrintDiagnosticLog log)
    {
        if (devModeBytes is null || devModeBytes.Length == 0) return;

        IntPtr hMem = IntPtr.Zero;
        try
        {
            hMem = Marshal.AllocHGlobal(devModeBytes.Length);
            Marshal.Copy(devModeBytes, 0, hMem, devModeBytes.Length);
            doc.PrinterSettings.SetHdevmode(hMem);
            doc.DefaultPageSettings.SetHdevmode(hMem);
            log.Add($"Applied user Driver Properties DEVMODE ({devModeBytes.Length} bytes).");
        }
        catch (Exception ex)
        {
            log.Add($"Notice: Could not apply saved Driver Properties DEVMODE: {ex.Message}");
        }
        finally
        {
            if (hMem != IntPtr.Zero) Marshal.FreeHGlobal(hMem);
        }
    }

    private static bool TryApplyCustomDevMode(
        PrintDocument doc,
        double shortMm,
        double longMm,
        bool isLandscape,
        PrintDiagnosticLog log,
        out double acceptedShortMm,
        out double acceptedLongMm)
    {
        acceptedShortMm = 0;
        acceptedLongMm = 0;
        string printerName = doc.PrinterSettings.PrinterName;

        IntPtr hDevMode = IntPtr.Zero;
        IntPtr hPrinter = IntPtr.Zero;
        IntPtr pDevOut = IntPtr.Zero;

        try
        {
            hDevMode = doc.PrinterSettings.GetHdevmode(doc.DefaultPageSettings);
            if (hDevMode == IntPtr.Zero) return false;

            IntPtr pDevIn = Win32SpoolerInterop.GlobalLock(hDevMode);
            if (pDevIn == IntPtr.Zero) return false;
            bool isLocked = true;

            try
            {
                var dm = Marshal.PtrToStructure<Win32SpoolerInterop.DEVMODEW>(pDevIn);
                short reqW = UnitConverter.MmToTenthsMm(shortMm);
                short reqL = UnitConverter.MmToTenthsMm(longMm);

                // Clear DM_FORMNAME so drivers like Canon UFR II / MF210 do not ignore
                // DMPAPER_USER in favor of an inherited "A4"/"Letter" dmFormName.
                dm.dmFields &= ~Win32SpoolerInterop.DM_FORMNAME;
                dm.dmFormName = string.Empty;
                dm.dmFields |= Win32SpoolerInterop.DM_PAPERSIZE |
                               Win32SpoolerInterop.DM_PAPERWIDTH |
                               Win32SpoolerInterop.DM_PAPERLENGTH |
                               Win32SpoolerInterop.DM_ORIENTATION |
                               Win32SpoolerInterop.DM_SCALE;
                dm.dmPaperSize = Win32SpoolerInterop.DMPAPER_USER;
                dm.dmPaperWidth = reqW;
                dm.dmPaperLength = reqL;
                dm.dmScale = 100;
                dm.dmOrientation = isLandscape
                    ? Win32SpoolerInterop.DMORIENT_LANDSCAPE
                    : Win32SpoolerInterop.DMORIENT_PORTRAIT;

                Marshal.StructureToPtr(dm, pDevIn, false);
                log.Add($"Stage 2: Sending DEVMODE DMPAPER_USER w={reqW} (0.1mm), l={reqL} (0.1mm), orient={dm.dmOrientation}.");

                if (!Win32SpoolerInterop.OpenPrinterW(printerName, out hPrinter, IntPtr.Zero))
                    return false;

                int requiredOutSize = Win32SpoolerInterop.DocumentPropertiesW(
                    IntPtr.Zero, hPrinter, printerName, IntPtr.Zero, IntPtr.Zero, 0);
                int hGlobalSize = (int)Win32SpoolerInterop.GlobalSize(hDevMode);
                int structTotal = dm.dmSize + dm.dmDriverExtra;
                int bufSize = Math.Max(requiredOutSize, Math.Max(hGlobalSize, structTotal));
                if (bufSize <= 0) return false;

                pDevOut = Marshal.AllocHGlobal(bufSize);

                int rc = Win32SpoolerInterop.DocumentPropertiesW(
                    IntPtr.Zero,
                    hPrinter,
                    printerName,
                    pDevOut,
                    pDevIn,
                    Win32SpoolerInterop.DM_IN_BUFFER | Win32SpoolerInterop.DM_OUT_BUFFER);

                if (rc < 0)
                {
                    log.Add($"Stage 2: DocumentPropertiesW returned error {rc}.");
                    return false;
                }

                var validated = Marshal.PtrToStructure<Win32SpoolerInterop.DEVMODEW>(pDevOut);
                double retW = UnitConverter.TenthsMmToMm(validated.dmPaperWidth);
                double retL = UnitConverter.TenthsMmToMm(validated.dmPaperLength);
                acceptedShortMm = Math.Min(retW, retL);
                acceptedLongMm = Math.Max(retW, retL);

                bool hasWidthLenFields =
                    (validated.dmFields & (Win32SpoolerInterop.DM_PAPERWIDTH | Win32SpoolerInterop.DM_PAPERLENGTH)) ==
                    (Win32SpoolerInterop.DM_PAPERWIDTH | Win32SpoolerInterop.DM_PAPERLENGTH);
                bool customAccepted = hasWidthLenFields &&
                    (validated.dmPaperSize == Win32SpoolerInterop.DMPAPER_USER || validated.dmPaperSize == 0 ||
                     (validated.dmFields & Win32SpoolerInterop.DM_PAPERSIZE) == 0);

                log.Add($"Stage 2: Driver returned dmPaperSize={validated.dmPaperSize}, dmFields=0x{validated.dmFields:X}, w={retW:0.#} mm, l={retL:0.#} mm, form='{validated.dmFormName}'.");

                bool sizeMatches = customAccepted &&
                    Math.Abs(acceptedShortMm - shortMm) <= 2.0 &&
                    Math.Abs(acceptedLongMm - longMm) <= 2.0;

                if (!sizeMatches)
                {
                    return false;
                }

                // Copy the complete validated DEVMODE into a properly sized HGLOBAL so dmDriverExtra is never truncated.
                int fullValidatedLen = Math.Min(bufSize, Math.Max(0, validated.dmSize + validated.dmDriverExtra));
                if (fullValidatedLen <= 0)
                {
                    return false;
                }

                IntPtr hNewDevMode = Win32SpoolerInterop.GlobalAlloc(
                    Win32SpoolerInterop.GMEM_MOVEABLE,
                    (UIntPtr)fullValidatedLen);
                if (hNewDevMode == IntPtr.Zero)
                {
                    return false;
                }

                try
                {
                    IntPtr pNew = Win32SpoolerInterop.GlobalLock(hNewDevMode);
                    if (pNew == IntPtr.Zero) return false;
                    try
                    {
                        byte[] fullBytes = new byte[fullValidatedLen];
                        Marshal.Copy(pDevOut, fullBytes, 0, fullValidatedLen);
                        Marshal.Copy(fullBytes, 0, pNew, fullValidatedLen);
                    }
                    finally
                    {
                        Win32SpoolerInterop.GlobalUnlock(hNewDevMode);
                    }

                    Win32SpoolerInterop.GlobalUnlock(hDevMode);
                    isLocked = false;
                    doc.PrinterSettings.SetHdevmode(hNewDevMode);
                    doc.DefaultPageSettings.SetHdevmode(hNewDevMode);
                    return true;
                }
                finally
                {
                    Win32SpoolerInterop.GlobalFree(hNewDevMode);
                }
            }
            finally
            {
                if (isLocked)
                {
                    Win32SpoolerInterop.GlobalUnlock(hDevMode);
                }
            }
        }
        catch (Exception ex)
        {
            log.Add($"Stage 2: DEVMODE exception: {ex.Message}");
            return false;
        }
        finally
        {
            if (pDevOut != IntPtr.Zero) Marshal.FreeHGlobal(pDevOut);
            if (hPrinter != IntPtr.Zero) Win32SpoolerInterop.ClosePrinter(hPrinter);
            if (hDevMode != IntPtr.Zero) Win32SpoolerInterop.GlobalFree(hDevMode);
        }
    }
}
