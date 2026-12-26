using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public sealed record PresetSuggestion(PaperSizeSpec Preset, double DistanceMm, string Reason);

public static class PresetSuggestionService
{
    public static IReadOnlyList<PaperSizeSpec> GetBuiltInPresets(IEnumerable<string>? favoriteIds = null)
    {
        var favSet = favoriteIds is null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "builtin-a6" }
            : new HashSet<string>(favoriteIds, StringComparer.OrdinalIgnoreCase);

        return new List<PaperSizeSpec>
        {
            new()
            {
                Id = "builtin-a6",
                Name = "A6",
                WidthMm = 105.0,
                HeightMm = 148.5,
                IsBuiltIn = true,
                IsFavorite = favSet.Contains("builtin-a6")
            },
            new()
            {
                Id = "builtin-a5",
                Name = "A5",
                WidthMm = 148.0,
                HeightMm = 210.0,
                IsBuiltIn = true,
                IsFavorite = favSet.Contains("builtin-a5")
            },
            new()
            {
                Id = "builtin-a7",
                Name = "A7",
                WidthMm = 74.0,
                HeightMm = 105.0,
                IsBuiltIn = true,
                IsFavorite = favSet.Contains("builtin-a7")
            },
            new()
            {
                Id = "builtin-photo-10x15",
                Name = "Photo 10×15",
                WidthMm = 100.0,
                HeightMm = 150.0,
                IsBuiltIn = true,
                IsFavorite = favSet.Contains("builtin-photo-10x15")
            },
            new()
            {
                Id = "builtin-a4",
                Name = "A4",
                WidthMm = 210.0,
                HeightMm = 297.0,
                IsBuiltIn = true,
                IsFavorite = favSet.Contains("builtin-a4")
            }
        };
    }

    public static List<PaperSizeSpec> GetAllPresets(AppSettings settings)
    {
        var all = new List<PaperSizeSpec>(GetBuiltInPresets(settings.FavoritePresetIds));
        foreach (var custom in settings.CustomPresets)
        {
            var clone = custom.Clone();
            clone.IsBuiltIn = false;
            clone.IsFavorite = settings.FavoritePresetIds.Contains(clone.Id, StringComparer.OrdinalIgnoreCase);
            all.Add(clone);
        }
        return all;
    }

    public static PresetSuggestion? FindNearestPreset(
        double widthMm,
        double heightMm,
        IEnumerable<PaperSizeSpec> presets,
        double exactThresholdMm = 0.25,
        double maxSuggestionDistanceMm = 25.0)
    {
        double reqShort = Math.Min(widthMm, heightMm);
        double reqLong = Math.Max(widthMm, heightMm);

        PaperSizeSpec? best = null;
        double bestDist = double.MaxValue;

        foreach (var p in presets)
        {
            double pShort = Math.Min(p.WidthMm, p.HeightMm);
            double pLong = Math.Max(p.WidthMm, p.HeightMm);
            double dist = Math.Sqrt(Math.Pow(reqShort - pShort, 2) + Math.Pow(reqLong - pLong, 2));

            if (dist < bestDist)
            {
                bestDist = dist;
                best = p;
            }
        }

        if (best is null || bestDist <= exactThresholdMm || bestDist > maxSuggestionDistanceMm)
            return null;

        return new PresetSuggestion(
            best,
            Math.Round(bestDist, 1),
            $"Nearest preset: {best.Name} ({best.WidthMm:0.#} × {best.HeightMm:0.#} mm, Δ {bestDist:0.#} mm)");
    }

    public static PresetSuggestion? FindNearestPrinterForm(
        double widthMm,
        double heightMm,
        IEnumerable<PrinterFormInfo> forms,
        double maxDistanceMm = 8.0)
    {
        double reqShort = Math.Min(widthMm, heightMm);
        double reqLong = Math.Max(widthMm, heightMm);

        PrinterFormInfo? best = null;
        double bestDist = double.MaxValue;

        foreach (var f in forms)
        {
            if (f.WidthMm <= 5 || f.HeightMm <= 5) continue;
            double fShort = Math.Min(f.WidthMm, f.HeightMm);
            double fLong = Math.Max(f.WidthMm, f.HeightMm);
            double dist = Math.Sqrt(Math.Pow(reqShort - fShort, 2) + Math.Pow(reqLong - fLong, 2));

            if (dist < bestDist)
            {
                bestDist = dist;
                best = f;
            }
        }

        if (best is null || bestDist > maxDistanceMm)
            return null;

        var spec = new PaperSizeSpec
        {
            Id = $"driver-form-{best.RawKind}-{best.Name}",
            Name = best.Name,
            WidthMm = Math.Round(best.WidthMm, 1),
            HeightMm = Math.Round(best.HeightMm, 1),
            IsBuiltIn = false,
            IsTemporary = true
        };

        string label = bestDist <= 1.0
            ? $"Matches printer form: {best.Name} ({best.WidthMm:0.#} × {best.HeightMm:0.#} mm)"
            : $"Nearest printer form: {best.Name} ({best.WidthMm:0.#} × {best.HeightMm:0.#} mm, Δ {bestDist:0.#} mm)";

        return new PresetSuggestion(spec, Math.Round(bestDist, 1), label);
    }
}
