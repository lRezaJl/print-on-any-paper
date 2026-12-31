using System.Text;
using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class PrintPipelineIntegrationTests
{
    private static byte[] CreateColorBlockPng(Rgba32 color, int w = 600, int h = 840)
    {
        using var img = new Image<Rgba32>(w, h, color);
        using var ms = new MemoryStream();
        img.Save(ms, new PngEncoder());
        return ms.ToArray();
    }

    [Fact]
    public void ReadOnlyPrinterDiscovery_QueriesInstalledPrintersWithoutError()
    {
        var printers = PrinterDiscoveryService.GetInstalledPrinterNames();
        Assert.NotEmpty(printers);

        foreach (var name in printers.Take(5))
        {
            var caps = PrinterDiscoveryService.QueryCapabilities(name);
            Assert.NotNull(caps);
            Assert.Equal(name, caps.PrinterName);
        }
    }

    [Fact]
    public void EndToEndPdfPrint_IndividualA6AndA4Collage_ProduceValidPdfFiles()
    {
        // SAFETY: Strictly targets virtual 'Microsoft Print to PDF' with PrintToFilePath.
        // Never sends any job to a physical printer.
        var printers = PrinterDiscoveryExtensions.GetInstalledPrintersOrNull();
        if (printers is null || !printers.Contains("Microsoft Print to PDF", StringComparer.OrdinalIgnoreCase))
        {
            return;
        }

        string tempDir = Path.Combine(Path.GetTempPath(), "PrintOnAnyPaper_PdfTests_" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(tempDir);

        try
        {
            var engine = new PrintEngine();

            // 1) Individual A6 Print to PDF
            var item1 = ImageProcessor.LoadFromBytes(CreateColorBlockPng(new Rgba32(40, 120, 220, 255)), "BlueCard.png", PaperSizeSpec.CreateA6());
            string indivPdf = Path.Combine(tempDir, "individual_a6.pdf");

            var indivLog = engine.Print(new[] { item1 }, new PrintJobOptions
            {
                PrinterName = "Microsoft Print to PDF",
                WorkflowMode = PrintWorkflowMode.Individual,
                PrinterUnprintableMargin = MarginSpec.DefaultPrinter(),
                PrintToFilePath = indivPdf
            });

            Assert.True(indivLog.Succeeded, indivLog.ErrorMessage);
            Assert.Equal(1, indivLog.TotalPagesPrinted);
            Assert.Contains("Live Print DC:", indivLog.FormatFull());
            Assert.True(File.Exists(indivPdf));
            AssertPdfHeader(indivPdf);

            // 2) 4-Image A4 Collage with Cut Lines to PDF
            var items = new[]
            {
                ImageProcessor.LoadFromBytes(CreateColorBlockPng(new Rgba32(220, 60, 60, 255)), "Card1.png", PaperSizeSpec.CreateA6()),
                ImageProcessor.LoadFromBytes(CreateColorBlockPng(new Rgba32(60, 180, 90, 255)), "Card2.png", PaperSizeSpec.CreateA6()),
                ImageProcessor.LoadFromBytes(CreateColorBlockPng(new Rgba32(240, 170, 40, 255)), "Card3.png", PaperSizeSpec.CreateA6()),
                ImageProcessor.LoadFromBytes(CreateColorBlockPng(new Rgba32(120, 70, 200, 255)), "Card4.png", PaperSizeSpec.CreateA6())
            };
            string collagePdf = Path.Combine(tempDir, "collage_a4.pdf");

            var collageLog = engine.Print(items, new PrintJobOptions
            {
                PrinterName = "Microsoft Print to PDF",
                WorkflowMode = PrintWorkflowMode.A4Collage,
                PrinterUnprintableMargin = MarginSpec.DefaultPrinter(),
                CollageSettings = new CollageSettings
                {
                    GapMm = 0.0,
                    ShowCutLines = true,
                    AutoRotate = true
                },
                PrintToFilePath = collagePdf
            });

            Assert.True(collageLog.Succeeded, collageLog.ErrorMessage);
            Assert.Equal(1, collageLog.TotalPagesPrinted); // 4 images at default 50% collage scale fit on 1 A4 sheet!
            Assert.Contains("Live Print DC:", collageLog.FormatFull());
            Assert.True(File.Exists(collagePdf));
            AssertPdfHeader(collagePdf);
            AssertPdfMediaBoxMm(collagePdf, expectedWidthMm: 210.0, expectedHeightMm: 297.0, toleranceMm: 2.0);

            // 3) 2-Image A5 Collage to PDF (non-A4 collage sheet size)
            string a5CollagePdf = Path.Combine(tempDir, "collage_a5.pdf");
            var a5Log = engine.Print(items.Take(2).ToList(), new PrintJobOptions
            {
                PrinterName = "Microsoft Print to PDF",
                WorkflowMode = PrintWorkflowMode.A4Collage,
                PrinterUnprintableMargin = MarginSpec.DefaultPrinter(),
                CollageSettings = new CollageSettings
                {
                    SheetPresetId = "builtin-a5",
                    SheetName = "A5",
                    SheetWidthMm = 148.0,
                    SheetHeightMm = 210.0,
                    GapMm = 0.0,
                    ShowCutLines = true,
                    AutoRotate = true
                },
                PrintToFilePath = a5CollagePdf
            });

            Assert.True(a5Log.Succeeded, a5Log.ErrorMessage);
            Assert.Contains("A5 Collage", a5Log.FormatFull());
            Assert.True(File.Exists(a5CollagePdf));
            AssertPdfHeader(a5CollagePdf);
            AssertPdfMediaBoxMm(a5CollagePdf, expectedWidthMm: 148.0, expectedHeightMm: 210.0, toleranceMm: 2.0);
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    private static void AssertPdfHeader(string pdfPath)
    {
        var bytes = File.ReadAllBytes(pdfPath);
        Assert.True(bytes.Length > 500, $"PDF '{pdfPath}' is unexpectedly small ({bytes.Length} bytes).");
        string header = Encoding.ASCII.GetString(bytes, 0, Math.Min(5, bytes.Length));
        Assert.Equal("%PDF-", header);
    }

    private static void AssertPdfMediaBoxMm(string pdfPath, double expectedWidthMm, double expectedHeightMm, double toleranceMm)
    {
        string raw = Encoding.Latin1.GetString(File.ReadAllBytes(pdfPath));
        var match = System.Text.RegularExpressions.Regex.Match(
            raw,
            @"/MediaBox\s*\[\s*([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s+([\d.\-]+)\s*\]");
        Assert.True(match.Success, "Could not locate /MediaBox in printed PDF.");

        double x1 = double.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        double y1 = double.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        double x2 = double.Parse(match.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        double y2 = double.Parse(match.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);

        // 1 PDF point = 1/72 inch = 25.4/72 mm
        double wMm = Math.Abs(x2 - x1) * 25.4 / 72.0;
        double hMm = Math.Abs(y2 - y1) * 25.4 / 72.0;

        Assert.InRange(wMm, expectedWidthMm - toleranceMm, expectedWidthMm + toleranceMm);
        Assert.InRange(hMm, expectedHeightMm - toleranceMm, expectedHeightMm + toleranceMm);
    }
}

internal static class PrinterDiscoveryExtensions
{
    public static List<string>? GetInstalledPrintersOrNull()
    {
        try { return PrinterDiscoveryService.GetInstalledPrinterNames(); }
        catch { return null; }
    }
}
