namespace PrintOnAnyPaper.Core.Models;

public sealed class AppSettings
{
    public string? LastPrinterName { get; set; }
    public MeasurementUnit Unit { get; set; } = MeasurementUnit.Millimeters;
    public bool IsDarkTheme { get; set; }
    public PaperSizeSpec DefaultPaperSize { get; set; } = PaperSizeSpec.CreateA6(true);
    public MarginSpec? PageMargin { get; set; }
    public Dictionary<string, MarginSpec> PrinterUnprintableMargins { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<PaperSizeSpec> CustomPresets { get; set; } = new();
    public List<string> FavoritePresetIds { get; set; } = new() { "builtin-a6" };
    public CollageSettings CollageSettings { get; set; } = new();
    public Dictionary<string, string> LastPaperSourcePerPrinter { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public MarginSpec GetPrinterMargin(string? printerName)
    {
        if (!string.IsNullOrWhiteSpace(printerName) &&
            PrinterUnprintableMargins.TryGetValue(printerName, out var margin))
        {
            return margin.Clone();
        }
        return MarginSpec.DefaultPrinter();
    }

    public void SetPrinterMargin(string printerName, MarginSpec margin)
    {
        if (!string.IsNullOrWhiteSpace(printerName))
        {
            PrinterUnprintableMargins[printerName] = margin.Clone();
        }
    }
}
