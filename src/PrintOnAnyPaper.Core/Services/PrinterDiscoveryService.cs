using System.Drawing.Printing;
using System.Runtime.InteropServices;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public static class PrinterDiscoveryService
{
    public static List<string> GetInstalledPrinterNames()
    {
        var names = new List<string>();
        foreach (string p in PrinterSettings.InstalledPrinters)
        {
            names.Add(p);
        }
        names.Sort(StringComparer.OrdinalIgnoreCase);
        return names;
    }

    public static string? GetDefaultPrinterName()
    {
        try
        {
            var ps = new PrinterSettings();
            return ps.IsValid ? ps.PrinterName : null;
        }
        catch
        {
            return null;
        }
    }

    public static PrinterCapabilityInfo QueryCapabilities(string printerName)
    {
        var info = new PrinterCapabilityInfo { PrinterName = printerName };
        if (string.IsNullOrWhiteSpace(printerName))
        {
            info.ErrorMessage = "No printer selected.";
            return info;
        }

        try
        {
            var ps = new PrinterSettings { PrinterName = printerName };
            info.IsValid = ps.IsValid;
            info.IsDefault = ps.IsDefaultPrinter;

            if (!ps.IsValid)
            {
                info.ErrorMessage = $"Printer '{printerName}' is not valid or offline.";
                return info;
            }

            foreach (PaperSize size in ps.PaperSizes)
            {
                info.PaperSizes.Add(new PrinterFormInfo
                {
                    Name = size.PaperName,
                    RawKind = size.RawKind,
                    WidthMm = Math.Round(UnitConverter.HundredthsInchToMm(size.Width), 1),
                    HeightMm = Math.Round(UnitConverter.HundredthsInchToMm(size.Height), 1),
                    IsSpoolerForm = false
                });
            }

            foreach (PaperSource src in ps.PaperSources)
            {
                info.PaperSources.Add(new PrinterSourceInfo
                {
                    Name = src.SourceName,
                    RawKind = src.RawKind
                });
            }

            foreach (PrinterResolution res in ps.PrinterResolutions)
            {
                string label = res.Kind == PrinterResolutionKind.Custom
                    ? $"{res.X} × {res.Y} dpi"
                    : (res.X > 0 && res.Y > 0 ? $"{res.Kind} ({res.X}×{res.Y} dpi)" : res.Kind.ToString());

                info.Resolutions.Add(new PrinterResolutionInfo
                {
                    DisplayName = label,
                    X = res.X,
                    Y = res.Y,
                    KindValue = (int)res.Kind
                });
            }

            var (margin, wasFallback) = DetectHardMarginsMm(printerName, ps);
            info.DetectedHardMargin = margin;
            info.HardMarginWasFallback = wasFallback;
        }
        catch (Exception ex)
        {
            info.ErrorMessage = ex.Message;
        }

        return info;
    }

    public static (MarginSpec Margin, bool WasFallback) DetectHardMarginsMm(string printerName, PrinterSettings? existing = null)
    {
        IntPtr hdc = IntPtr.Zero;
        try
        {
            hdc = Win32SpoolerInterop.CreateDCW("WINSPOOL", printerName, null, IntPtr.Zero);
            if (hdc != IntPtr.Zero)
            {
                int dpiX = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.LOGPIXELSX);
                int dpiY = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.LOGPIXELSY);
                int physW = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALWIDTH);
                int physH = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALHEIGHT);
                int offX = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALOFFSETX);
                int offY = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.PHYSICALOFFSETY);
                int horzRes = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.HORZRES);
                int vertRes = Win32SpoolerInterop.GetDeviceCaps(hdc, Win32SpoolerInterop.VERTRES);

                if (dpiX > 0 && dpiY > 0 && physW > 0 && physH > 0)
                {
                    double leftMm = offX * UnitConverter.MmPerInch / dpiX;
                    double topMm = offY * UnitConverter.MmPerInch / dpiY;
                    double rightMm = Math.Max(0, (physW - offX - horzRes) * UnitConverter.MmPerInch / dpiX);
                    double bottomMm = Math.Max(0, (physH - offY - vertRes) * UnitConverter.MmPerInch / dpiY);

                    var detected = new MarginSpec
                    {
                        LeftMm = Math.Round(Math.Max(0, leftMm), 2),
                        TopMm = Math.Round(Math.Max(0, topMm), 2),
                        RightMm = Math.Round(Math.Max(0, rightMm), 2),
                        BottomMm = Math.Round(Math.Max(0, bottomMm), 2),
                        IsUniform = false
                    };

                    if (detected.MaxSide > 0.05)
                    {
                        detected.IsUniform =
                            Math.Abs(detected.LeftMm - detected.RightMm) < 0.1 &&
                            Math.Abs(detected.LeftMm - detected.TopMm) < 0.1 &&
                            Math.Abs(detected.LeftMm - detected.BottomMm) < 0.1;
                        return (detected, false);
                    }
                }
            }
        }
        catch
        {
            // Fall through to managed fallback.
        }
        finally
        {
            if (hdc != IntPtr.Zero)
            {
                Win32SpoolerInterop.DeleteDC(hdc);
            }
        }

        try
        {
            var ps = existing ?? new PrinterSettings { PrinterName = printerName };
            double hx = UnitConverter.HundredthsInchToMm(ps.DefaultPageSettings.HardMarginX);
            double hy = UnitConverter.HundredthsInchToMm(ps.DefaultPageSettings.HardMarginY);
            if (hx > 0.05 || hy > 0.05)
            {
                return (new MarginSpec
                {
                    LeftMm = Math.Round(Math.Max(0, hx), 2),
                    RightMm = Math.Round(Math.Max(0, hx), 2),
                    TopMm = Math.Round(Math.Max(0, hy), 2),
                    BottomMm = Math.Round(Math.Max(0, hy), 2),
                    IsUniform = Math.Abs(hx - hy) < 0.1
                }, false);
            }
        }
        catch
        {
            // Fall through to safe 4mm default.
        }

        return (MarginSpec.DefaultPrinter(), true);
    }

    public static byte[]? ShowDriverPropertiesDialog(IntPtr ownerHwnd, string printerName, byte[]? existingDevMode = null)
    {
        if (string.IsNullOrWhiteSpace(printerName)) return null;

        if (!Win32SpoolerInterop.OpenPrinterW(printerName, out IntPtr hPrinter, IntPtr.Zero))
            return null;

        try
        {
            int size = Win32SpoolerInterop.DocumentPropertiesW(ownerHwnd, hPrinter, printerName, IntPtr.Zero, IntPtr.Zero, 0);
            if (size <= 0) return null;

            IntPtr devModeIn = Marshal.AllocHGlobal(size);
            IntPtr devModeOut = Marshal.AllocHGlobal(size);
            try
            {
                if (existingDevMode is not null && existingDevMode.Length == size)
                {
                    Marshal.Copy(existingDevMode, 0, devModeIn, size);
                }
                else
                {
                    int rc = Win32SpoolerInterop.DocumentPropertiesW(
                        ownerHwnd, hPrinter, printerName, devModeIn, IntPtr.Zero, Win32SpoolerInterop.DM_OUT_BUFFER);
                    if (rc < 0) return null;
                }

                int promptRc = Win32SpoolerInterop.DocumentPropertiesW(
                    ownerHwnd,
                    hPrinter,
                    printerName,
                    devModeOut,
                    devModeIn,
                    Win32SpoolerInterop.DM_IN_BUFFER | Win32SpoolerInterop.DM_IN_PROMPT | Win32SpoolerInterop.DM_OUT_BUFFER);

                if (promptRc != 1) return null; // Not IDOK

                var result = new byte[size];
                Marshal.Copy(devModeOut, result, 0, size);
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(devModeIn);
                Marshal.FreeHGlobal(devModeOut);
            }
        }
        finally
        {
            Win32SpoolerInterop.ClosePrinter(hPrinter);
        }
    }
}
