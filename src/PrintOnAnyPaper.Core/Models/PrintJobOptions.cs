namespace PrintOnAnyPaper.Core.Models;

public sealed class PrintJobOptions
{
    public string PrinterName { get; set; } = string.Empty;
    public PrintWorkflowMode WorkflowMode { get; set; } = PrintWorkflowMode.Individual;
    public PrintScopeMode Scope { get; set; } = PrintScopeMode.CurrentItem;
    public string? PaperSourceName { get; set; }
    public string? ResolutionName { get; set; }
    public int GlobalCopies { get; set; } = 1;
    public ColorRenderMode? GlobalColorOverride { get; set; }
    public MarginSpec PrinterUnprintableMargin { get; set; } = MarginSpec.DefaultPrinter();
    public MarginSpec? PageMargin { get; set; }
    public bool EnableA4CompatibilityFallback { get; set; }
    public TrayFeedAlignment CompatibilityTrayAlignment { get; set; } = TrayFeedAlignment.TopCenter;
    public CollageSettings CollageSettings { get; set; } = new();

    /// <summary>
    /// Optional driver DEVMODE blob returned from the native Driver Properties dialog.
    /// </summary>
    public byte[]? BaseDriverDevMode { get; set; }

    /// <summary>
    /// Optional output path for PrintToFile (used for safe headless PDF verification).
    /// </summary>
    public string? PrintToFilePath { get; set; }
}

public sealed class PrintDiagnosticLog
{
    public List<string> Entries { get; } = new();
    public string AppliedStrategy { get; set; } = "None";
    public string? MatchedFormName { get; set; }
    public MarginSpec? DriverReportedHardMargin { get; set; }
    public string? SentPaperMm { get; set; }
    public string? AcceptedPaperMm { get; set; }
    public bool Succeeded { get; set; }
    public string? ErrorMessage { get; set; }
    public int TotalPagesPrinted { get; set; }

    public void Add(string message)
    {
        Entries.Add($"[{DateTime.Now:HH:mm:ss.fff}] {message}");
    }

    public string Summary =>
        $"Strategy: {AppliedStrategy} | Pages: {TotalPagesPrinted} | Sent: {SentPaperMm ?? "-"} | Accepted: {AcceptedPaperMm ?? "-"}";

    public string FormatFull() => string.Join(Environment.NewLine, Entries);
}
