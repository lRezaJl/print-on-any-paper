namespace PrintOnAnyPaper.Core.Models;

public sealed class PrinterFormInfo
{
    public string Name { get; set; } = string.Empty;
    public int RawKind { get; set; }
    public double WidthMm { get; set; }
    public double HeightMm { get; set; }
    public bool IsSpoolerForm { get; set; }

    public string DisplayText => $"{Name} ({WidthMm:0.#} × {HeightMm:0.#} mm)";
    public override string ToString() => DisplayText;
}

public sealed class PrinterSourceInfo
{
    public string Name { get; set; } = string.Empty;
    public int RawKind { get; set; }
    public override string ToString() => Name;
}

public sealed class PrinterResolutionInfo
{
    public string DisplayName { get; set; } = string.Empty;
    public int X { get; set; }
    public int Y { get; set; }
    public int KindValue { get; set; }
    public override string ToString() => DisplayName;
}

public sealed class PrinterCapabilityInfo
{
    public string PrinterName { get; set; } = string.Empty;
    public string DriverName { get; set; } = string.Empty;
    public bool IsValid { get; set; }
    public bool IsDefault { get; set; }
    public List<PrinterFormInfo> PaperSizes { get; set; } = new();
    public List<PrinterSourceInfo> PaperSources { get; set; } = new();
    public List<PrinterResolutionInfo> Resolutions { get; set; } = new();
    public MarginSpec DetectedHardMargin { get; set; } = MarginSpec.DefaultPrinter();
    public bool HardMarginWasFallback { get; set; }
    public string? ErrorMessage { get; set; }
}
