using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class UnitConverterTests
{
    [Fact]
    public void ExactUnitConversions_MatchStandards()
    {
        Assert.Equal(25.4, UnitConverter.InchToMm(1.0), 4);
        Assert.Equal(1.0, UnitConverter.MmToInch(25.4), 4);
        Assert.Equal(10.5, UnitConverter.MmToCm(105.0), 4);
        Assert.Equal(105.0, UnitConverter.CmToMm(10.5), 4);
        Assert.Equal(1050, UnitConverter.MmToTenthsMm(105.0));
        Assert.Equal(1485, UnitConverter.MmToTenthsMm(148.5));
        Assert.Equal(105000, UnitConverter.MmToMicrons(105.0));
        Assert.Equal(148500, UnitConverter.MmToMicrons(148.5));
        Assert.Equal(413, UnitConverter.MmToHundredthsInch(105.0));
    }

    [Fact]
    public void Format_DisplaysCorrectUnitSuffix()
    {
        Assert.Equal("148.5 mm", UnitConverter.Format(148.5, MeasurementUnit.Millimeters));
        Assert.Equal("14.85 cm", UnitConverter.Format(148.5, MeasurementUnit.Centimeters));
        Assert.Equal("in", UnitConverter.UnitSuffix(MeasurementUnit.Inches));
    }
}
