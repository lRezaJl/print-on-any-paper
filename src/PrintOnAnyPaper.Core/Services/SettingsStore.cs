using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using PrintOnAnyPaper.Core.Models;

namespace PrintOnAnyPaper.Core.Services;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string GetDefaultPath()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(localAppData, "PrintOnAnyPaper", "settings.json");
    }

    public static AppSettings Load(string? path = null)
    {
        string target = path ?? GetDefaultPath();
        try
        {
            if (File.Exists(target))
            {
                string json = File.ReadAllText(target);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    loaded.DefaultPaperSize ??= PaperSizeSpec.CreateA6(true);
                    loaded.PrinterUnprintableMargins = loaded.PrinterUnprintableMargins is null
                        ? new Dictionary<string, MarginSpec>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, MarginSpec>(loaded.PrinterUnprintableMargins, StringComparer.OrdinalIgnoreCase);
                    loaded.CustomPresets ??= new();
                    loaded.FavoritePresetIds ??= new() { "builtin-a6" };
                    loaded.CollageSettings ??= new();
                    if (loaded.CollageSettings.SheetWidthMm <= 0 || loaded.CollageSettings.SheetHeightMm <= 0)
                    {
                        loaded.CollageSettings.SheetPresetId = "builtin-a4";
                        loaded.CollageSettings.SheetName = "A4";
                        loaded.CollageSettings.SheetWidthMm = 210.0;
                        loaded.CollageSettings.SheetHeightMm = 297.0;
                    }
                    else if (string.IsNullOrWhiteSpace(loaded.CollageSettings.SheetPresetId) &&
                             PaperSizeSpec.CreateA4().Matches(loaded.CollageSettings.SheetWidthMm, loaded.CollageSettings.SheetHeightMm, toleranceMm: 0.5))
                    {
                        loaded.CollageSettings.SheetPresetId = "builtin-a4";
                        if (string.IsNullOrWhiteSpace(loaded.CollageSettings.SheetName))
                            loaded.CollageSettings.SheetName = "A4";
                    }
                    loaded.LastPaperSourcePerPrinter = loaded.LastPaperSourcePerPrinter is null
                        ? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                        : new Dictionary<string, string>(loaded.LastPaperSourcePerPrinter, StringComparer.OrdinalIgnoreCase);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fall back safely to defaults on corrupted file.
        }
        return new AppSettings();
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        string target = path ?? GetDefaultPath();
        string? dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string tempPath = target + ".tmp";
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, target, overwrite: true);
    }
}
