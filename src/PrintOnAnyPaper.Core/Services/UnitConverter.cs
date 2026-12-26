using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public static class UnitConverter
{
    public const double MmPerInch = 25.4;
    public const double MmPerHundredthInch = 0.254;
    public const double MmPerCm = 10.0;

    public static double MmToCm(double mm) => mm / MmPerCm;
    public static double CmToMm(double cm) => cm * MmPerCm;

    public static double MmToInch(double mm) => mm / MmPerInch;
    public static double InchToMm(double inch) => inch * MmPerInch;

    public static int MmToHundredthsInch(double mm) => (int)Math.Round(mm / MmPerHundredthInch);
    public static double HundredthsInchToMm(double hundredthsInch) => hundredthsInch * MmPerHundredthInch;

    public static short MmToTenthsMm(double mm) => (short)Math.Clamp(Math.Round(mm * 10.0), short.MinValue, short.MaxValue);
    public static double TenthsMmToMm(int tenthsMm) => tenthsMm / 10.0;

    public static int MmToMicrons(double mm) => (int)Math.Round(mm * 1000.0);
    public static double MicronsToMm(int microns) => microns / 1000.0;

    public static double FromMm(double mm, MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Centimeters => MmToCm(mm),
        MeasurementUnit.Inches => MmToInch(mm),
        _ => mm
    };

    public static double ToMm(double value, MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Centimeters => CmToMm(value),
        MeasurementUnit.Inches => InchToMm(value),
        _ => value
    };

    public static string UnitSuffix(MeasurementUnit unit) => unit switch
    {
        MeasurementUnit.Centimeters => "cm",
        MeasurementUnit.Inches => "in",
        _ => "mm"
    };

    public static string Format(double mm, MeasurementUnit unit, bool includeUnit = true)
    {
        double val = FromMm(mm, unit);
        string num = unit switch
        {
            MeasurementUnit.Inches => val.ToString("0.###"),
            MeasurementUnit.Centimeters => val.ToString("0.##"),
            _ => val.ToString("0.#")
        };
        return includeUnit ? $"{num} {UnitSuffix(unit)}" : num;
    }

    public static double RoundForUnit(double mm, MeasurementUnit unit)
    {
        double val = FromMm(mm, unit);
        return unit switch
        {
            MeasurementUnit.Inches => Math.Round(val, 3),
            MeasurementUnit.Centimeters => Math.Round(val, 2),
            _ => Math.Round(val, 1)
        };
    }
}
