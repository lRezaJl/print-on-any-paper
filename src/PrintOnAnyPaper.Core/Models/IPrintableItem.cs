namespace PrintOnAnyPaper.Core.Models;

/// <summary>
/// Extensible printable item contract designed so Phase 2 PDF pages can plug in seamlessly.
/// </summary>
public interface IPrintableItem
{
    string Id { get; }
    string DisplayName { get; }
    bool IsSelected { get; set; }
    int SourcePixelWidth { get; }
    int SourcePixelHeight { get; }
    PaperSizeSpec PaperSize { get; set; }
    MarginSpec UserMargin { get; set; }
    ItemLayoutSettings Layout { get; set; }
    ImageEditSettings Edits { get; set; }
    int Copies { get; set; }
}
