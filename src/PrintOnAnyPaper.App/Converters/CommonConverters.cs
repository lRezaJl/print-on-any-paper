using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Data;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool flag && flag;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility v && (Invert ? v != Visibility.Visible : v == Visibility.Visible);
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool hasVal = value is not null && !(value is string s && string.IsNullOrWhiteSpace(s));
        if (Invert) hasVal = !hasVal;
        return hasVal ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is bool b && b && parameter is not null)
        {
            return Enum.Parse(targetType, parameter.ToString()!, true);
        }
        return Binding.DoNothing;
    }
}

public sealed class EnumDisplayConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return string.Empty;

        string? param = parameter?.ToString();
        return value switch
        {
            PrintScopeMode.CurrentItem => "Current Item",
            PrintScopeMode.SelectedItems => "Selected Items",
            PrintScopeMode.AllItems => "All Items",

            ImageScalingMode.FitToPrintable => "Fit to Printable",
            ImageScalingMode.FitToPaper => "Fit to Paper",
            ImageScalingMode.FillCrop => "Fill & Crop",
            ImageScalingMode.Custom => "Custom Size",

            ColorRenderMode.Auto => "Auto",
            ColorRenderMode.Color => "Color",
            ColorRenderMode.Grayscale => "Grayscale",
            ColorRenderMode.HighContrastBW => "High-Contrast B&W",

            TrayFeedAlignment.TopCenter => "Top Center",
            TrayFeedAlignment.TopLeft => "Top Left",
            TrayFeedAlignment.TopRight => "Top Right",

            MeasurementUnit.Millimeters => string.Equals(param, "Short", StringComparison.OrdinalIgnoreCase) ? "mm" : "Millimeters (mm)",
            MeasurementUnit.Centimeters => string.Equals(param, "Short", StringComparison.OrdinalIgnoreCase) ? "cm" : "Centimeters (cm)",
            MeasurementUnit.Inches => string.Equals(param, "Short", StringComparison.OrdinalIgnoreCase) ? "in" : "Inches (in)",

            PaperOrientationMode.Auto => "Auto",
            PaperOrientationMode.Portrait => "Portrait",
            PaperOrientationMode.Landscape => "Landscape",

            _ => SplitPascalCase(value.ToString() ?? string.Empty)
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();

    private static string SplitPascalCase(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        return Regex.Replace(input, "(?<=[a-z])([A-Z])|(?<=[A-Z])([A-Z][a-z])", " $1$2").Trim();
    }
}
