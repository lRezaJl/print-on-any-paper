using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public sealed record FormOperationResult(bool Success, string Message, int ErrorCode = 0);

public static class WindowsFormManager
{
    public static List<PrinterFormInfo> GetForms(string printerName)
    {
        var result = new List<PrinterFormInfo>();
        if (string.IsNullOrWhiteSpace(printerName)) return result;

        if (!Win32SpoolerInterop.OpenPrinterW(printerName, out IntPtr hPrinter, IntPtr.Zero))
            return result;

        try
        {
            Win32SpoolerInterop.EnumFormsW(hPrinter, 1, IntPtr.Zero, 0, out uint needed, out _);
            if (needed == 0) return result;

            IntPtr buffer = Marshal.AllocHGlobal((int)needed);
            try
            {
                if (!Win32SpoolerInterop.EnumFormsW(hPrinter, 1, buffer, needed, out _, out uint returned))
                    return result;

                int structSize = Marshal.SizeOf<Win32SpoolerInterop.FORM_INFO_1W>();
                for (uint i = 0; i < returned; i++)
                {
                    IntPtr ptr = IntPtr.Add(buffer, (int)(i * structSize));
                    var fi = Marshal.PtrToStructure<Win32SpoolerInterop.FORM_INFO_1W>(ptr);
                    if (string.IsNullOrWhiteSpace(fi.pName)) continue;
                    result.Add(new PrinterFormInfo
                    {
                        Name = fi.pName,
                        RawKind = 0,
                        WidthMm = UnitConverter.MicronsToMm(fi.Size.cx),
                        HeightMm = UnitConverter.MicronsToMm(fi.Size.cy),
                        IsSpoolerForm = true
                    });
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        finally
        {
            Win32SpoolerInterop.ClosePrinter(hPrinter);
        }

        return result;
    }

    public static FormOperationResult RegisterFormDirect(
        string printerName,
        string formName,
        double widthMm,
        double heightMm,
        MarginSpec? imageableMarginMm = null)
    {
        if (string.IsNullOrWhiteSpace(printerName))
            return new FormOperationResult(false, "Printer name is required.");
        if (string.IsNullOrWhiteSpace(formName))
            return new FormOperationResult(false, "Form name is required.");
        if (widthMm < 10 || heightMm < 10)
            return new FormOperationResult(false, "Form dimensions must be at least 10 mm.");

        // Normalize to portrait orientation (short × long) for Windows Form registration.
        double shortMm = Math.Min(widthMm, heightMm);
        double longMm = Math.Max(widthMm, heightMm);
        int wMicrons = UnitConverter.MmToMicrons(shortMm);
        int hMicrons = UnitConverter.MmToMicrons(longMm);

        var m = imageableMarginMm ?? MarginSpec.Zero();
        int leftMicrons = Math.Clamp(UnitConverter.MmToMicrons(m.LeftMm), 0, wMicrons / 2);
        int topMicrons = Math.Clamp(UnitConverter.MmToMicrons(m.TopMm), 0, hMicrons / 2);
        int rightMicrons = Math.Clamp(wMicrons - UnitConverter.MmToMicrons(m.RightMm), leftMicrons + 1000, wMicrons);
        int bottomMicrons = Math.Clamp(hMicrons - UnitConverter.MmToMicrons(m.BottomMm), topMicrons + 1000, hMicrons);

        var defaults = new Win32SpoolerInterop.PRINTER_DEFAULTSW
        {
            DesiredAccess = Win32SpoolerInterop.PRINTER_ACCESS_ADMINISTER | Win32SpoolerInterop.PRINTER_ACCESS_USE
        };

        if (!Win32SpoolerInterop.OpenPrinterW(printerName, out IntPtr hPrinter, ref defaults))
        {
            int err = Marshal.GetLastWin32Error();
            return new FormOperationResult(
                false,
                $"Cannot open printer '{printerName}' with admin access (Win32 error {err}: {new Win32Exception(err).Message}).",
                err);
        }

        try
        {
            // Remove existing form with the same name so dimensions can be updated cleanly.
            Win32SpoolerInterop.DeleteFormW(hPrinter, formName);

            var formInfo = new Win32SpoolerInterop.FORM_INFO_1W
            {
                Flags = Win32SpoolerInterop.FORM_USER,
                pName = formName,
                Size = new Win32SpoolerInterop.SIZEL { cx = wMicrons, cy = hMicrons },
                ImageableArea = new Win32SpoolerInterop.RECTL
                {
                    left = leftMicrons,
                    top = topMicrons,
                    right = rightMicrons,
                    bottom = bottomMicrons
                }
            };

            if (!Win32SpoolerInterop.AddFormW(hPrinter, 1, ref formInfo))
            {
                int err = Marshal.GetLastWin32Error();
                return new FormOperationResult(
                    false,
                    $"AddFormW failed for '{formName}' (Win32 error {err}: {new Win32Exception(err).Message}).",
                    err);
            }

            return new FormOperationResult(
                true,
                $"Registered Windows Form '{formName}' ({shortMm:0.#} × {longMm:0.#} mm).");
        }
        finally
        {
            Win32SpoolerInterop.ClosePrinter(hPrinter);
        }
    }

    public static FormOperationResult DeleteFormDirect(string printerName, string formName)
    {
        if (string.IsNullOrWhiteSpace(printerName) || string.IsNullOrWhiteSpace(formName))
            return new FormOperationResult(false, "Printer and form name are required.");

        var defaults = new Win32SpoolerInterop.PRINTER_DEFAULTSW
        {
            DesiredAccess = Win32SpoolerInterop.PRINTER_ACCESS_ADMINISTER | Win32SpoolerInterop.PRINTER_ACCESS_USE
        };

        if (!Win32SpoolerInterop.OpenPrinterW(printerName, out IntPtr hPrinter, ref defaults))
        {
            int err = Marshal.GetLastWin32Error();
            return new FormOperationResult(false, $"OpenPrinterW failed: {new Win32Exception(err).Message}", err);
        }

        try
        {
            if (!Win32SpoolerInterop.DeleteFormW(hPrinter, formName))
            {
                int err = Marshal.GetLastWin32Error();
                return new FormOperationResult(false, $"DeleteFormW failed: {new Win32Exception(err).Message}", err);
            }
            return new FormOperationResult(true, $"Deleted Windows Form '{formName}'.");
        }
        finally
        {
            Win32SpoolerInterop.ClosePrinter(hPrinter);
        }
    }

    /// <summary>
    /// Launches the current executable elevated via UAC to register a Windows Form without requiring
    /// the main UI process to run as Administrator (keeping Drag & Drop working normally).
    /// </summary>
    public static FormOperationResult RegisterFormElevated(
        string printerName,
        string formName,
        double widthMm,
        double heightMm)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath))
            return new FormOperationResult(false, "Cannot determine current executable path for UAC elevation.");

        double shortMm = Math.Min(widthMm, heightMm);
        double longMm = Math.Max(widthMm, heightMm);

        string args = string.Format(
            CultureInfo.InvariantCulture,
            "--register-form {0} {1} {2:0.###} {3:0.###}",
            QuoteCommandLineArg(printerName),
            QuoteCommandLineArg(formName),
            shortMm,
            longMm);

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = args,
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            using var proc = Process.Start(psi);
            if (proc is null)
                return new FormOperationResult(false, "Failed to start elevated form registration helper.");

            proc.WaitForExit(20000);
            if (!proc.HasExited)
                return new FormOperationResult(false, "Timed out waiting for Windows Form registration.");

            if (proc.ExitCode == 0)
            {
                return new FormOperationResult(
                    true,
                    $"Windows Form '{formName}' ({shortMm:0.#} × {longMm:0.#} mm) registered successfully. Refreshing printer forms...");
            }

            return new FormOperationResult(
                false,
                $"Form registration failed (exit code {proc.ExitCode}). Some printer drivers restrict custom forms.",
                proc.ExitCode);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new FormOperationResult(false, "Administrator permission (UAC) was cancelled by user.", 1223);
        }
        catch (Exception ex)
        {
            return new FormOperationResult(false, $"Elevated form registration failed: {ex.Message}");
        }
    }

    public static string BuildDefaultFormName(double widthMm, double heightMm)
    {
        double s = Math.Min(widthMm, heightMm);
        double l = Math.Max(widthMm, heightMm);
        return string.Format(CultureInfo.InvariantCulture, "POAP_{0:0.#}x{1:0.#}mm", s, l);
    }

    /// <summary>
    /// Quotes an argument according to Win32 CommandLineToArgvW rules (handles embedded quotes and trailing backslashes).
    /// </summary>
    internal static string QuoteCommandLineArg(string arg)
    {
        if (string.IsNullOrEmpty(arg)) return "\"\"";
        var sb = new System.Text.StringBuilder(arg.Length + 4);
        sb.Append('"');
        int backslashes = 0;
        foreach (char ch in arg)
        {
            if (ch == '\\')
            {
                backslashes++;
            }
            else if (ch == '"')
            {
                sb.Append('\\', backslashes * 2 + 1);
                sb.Append('"');
                backslashes = 0;
            }
            else
            {
                if (backslashes > 0)
                {
                    sb.Append('\\', backslashes);
                    backslashes = 0;
                }
                sb.Append(ch);
            }
        }
        if (backslashes > 0)
        {
            sb.Append('\\', backslashes * 2);
        }
        sb.Append('"');
        return sb.ToString();
    }
}
