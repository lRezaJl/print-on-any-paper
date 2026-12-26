namespace PrintOnAnyPaper.Core.Models;

public sealed class MarginSpec
{
    public double TopMm { get; set; }
    public double RightMm { get; set; }
    public double BottomMm { get; set; }
    public double LeftMm { get; set; }
    public bool IsUniform { get; set; } = true;

    public static MarginSpec Zero() => Uniform(0.0);

    public static MarginSpec DefaultPrinter() => Uniform(4.0);

    public static MarginSpec Uniform(double mm)
    {
        double v = Math.Max(0.0, mm);
        return new MarginSpec
        {
            TopMm = v,
            RightMm = v,
            BottomMm = v,
            LeftMm = v,
            IsUniform = true
        };
    }

    public void SetAll(double mm)
    {
        double v = Math.Max(0.0, mm);
        TopMm = v;
        RightMm = v;
        BottomMm = v;
        LeftMm = v;
    }

    public MarginSpec Clone() => new()
    {
        TopMm = TopMm,
        RightMm = RightMm,
        BottomMm = BottomMm,
        LeftMm = LeftMm,
        IsUniform = IsUniform
    };

    public double MaxSide => Math.Max(Math.Max(TopMm, RightMm), Math.Max(BottomMm, LeftMm));
    public double MinSide => Math.Min(Math.Min(TopMm, RightMm), Math.Min(BottomMm, LeftMm));
    public bool IsAllZero => TopMm <= 0.001 && RightMm <= 0.001 && BottomMm <= 0.001 && LeftMm <= 0.001;

    public bool IsBelow(MarginSpec minimum, double toleranceMm = 0.05) =>
        TopMm + toleranceMm < minimum.TopMm ||
        RightMm + toleranceMm < minimum.RightMm ||
        BottomMm + toleranceMm < minimum.BottomMm ||
        LeftMm + toleranceMm < minimum.LeftMm;

    public IReadOnlyList<string> GetSidesBelow(MarginSpec minimum, double toleranceMm = 0.05)
    {
        var sides = new List<string>(4);
        if (TopMm + toleranceMm < minimum.TopMm) sides.Add("Top");
        if (RightMm + toleranceMm < minimum.RightMm) sides.Add("Right");
        if (BottomMm + toleranceMm < minimum.BottomMm) sides.Add("Bottom");
        if (LeftMm + toleranceMm < minimum.LeftMm) sides.Add("Left");
        return sides;
    }

    public bool ApproximatelyEquals(MarginSpec other, double toleranceMm = 0.05) =>
        Math.Abs(TopMm - other.TopMm) <= toleranceMm &&
        Math.Abs(RightMm - other.RightMm) <= toleranceMm &&
        Math.Abs(BottomMm - other.BottomMm) <= toleranceMm &&
        Math.Abs(LeftMm - other.LeftMm) <= toleranceMm;

    public override string ToString() =>
        Math.Abs(TopMm - RightMm) < 0.01 && Math.Abs(TopMm - BottomMm) < 0.01 && Math.Abs(TopMm - LeftMm) < 0.01
            ? $"{TopMm:0.##} mm"
            : $"T:{TopMm:0.##} R:{RightMm:0.##} B:{BottomMm:0.##} L:{LeftMm:0.##} mm";
}
