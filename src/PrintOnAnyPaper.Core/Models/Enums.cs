namespace PrintOnAnyPaper.Core.Models;

public enum MeasurementUnit
{
    Millimeters,
    Centimeters,
    Inches
}

public enum PaperOrientationMode
{
    Portrait,
    Landscape,
    Auto
}

public enum ImageScalingMode
{
    FitToPrintable,
    FitToPaper,
    FillCrop,
    Custom
}

public enum ContentAlignment9
{
    TopLeft,
    TopCenter,
    TopRight,
    MiddleLeft,
    Center,
    MiddleRight,
    BottomLeft,
    BottomCenter,
    BottomRight
}

public enum ColorRenderMode
{
    Auto,
    Color,
    Grayscale,
    HighContrastBW
}

public enum PrintWorkflowMode
{
    Individual,
    A4Collage
}

public enum PrintScopeMode
{
    CurrentItem,
    SelectedItems,
    AllItems
}

public enum CollageSizingSource
{
    ActualPrintedImage,
    ItemPaperFrame
}

public enum TrayFeedAlignment
{
    TopCenter,
    TopLeft,
    TopRight
}
