using PrintOnAnyPaper.Core.Models;
using PrintOnAnyPaper.Core.Services;
using Xunit;

namespace PrintOnAnyPaper.Tests;

public class PresetSuggestionServiceTests
{
    [Fact]
    public void BuiltInPresets_IncludeA6AsDefaultFavorite()
    {
        var builtIn = PresetSuggestionService.GetBuiltInPresets();
        var a6 = builtIn.FirstOrDefault(p => p.Name == "A6");
        Assert.NotNull(a6);
        Assert.Equal(105.0, a6!.WidthMm);
        Assert.Equal(148.5, a6.HeightMm);
        Assert.True(a6.IsFavorite);
    }

    [Fact]
    public void FindNearestPreset_MatchesRotatedAndNearbyDimensions()
    {
        var presets = PresetSuggestionService.GetBuiltInPresets();
        // Near rotated A6 (148.5 x 105)
        var sug = PresetSuggestionService.FindNearestPreset(147.0, 104.0, presets);
        Assert.NotNull(sug);
        Assert.Equal("A6", sug!.Preset.Name);
        Assert.True(sug.DistanceMm < 2.0);
    }

    [Fact]
    public void FindNearestPreset_ReturnsNullOnExactMatch()
    {
        var presets = PresetSuggestionService.GetBuiltInPresets();
        Assert.Null(PresetSuggestionService.FindNearestPreset(105.0, 148.5, presets));
    }

    [Fact]
    public void GetCollageSheetPresets_IncludesOnlyDefaultAndCustomPresetsLargerThanA6()
    {
        var settings = new AppSettings();
        settings.CustomPresets.AddRange(new[]
        {
            new PaperSizeSpec { Id = "custom-small", Name = "Small Card", WidthMm = 90, HeightMm = 120 },
            new PaperSizeSpec { Id = "custom-a6", Name = "Exact A6", WidthMm = 105, HeightMm = 148.5 },
            new PaperSizeSpec { Id = "custom-4x6", Name = "4x6 Photo", WidthMm = 101.6, HeightMm = 152.4 },
            new PaperSizeSpec { Id = "custom-b5", Name = "B5", WidthMm = 176, HeightMm = 250 },
            new PaperSizeSpec { Id = "custom-land", Name = "Wide Sheet", WidthMm = 220, HeightMm = 150 },
            new PaperSizeSpec { Id = "custom-sq", Name = "Square 14x14", WidthMm = 140, HeightMm = 140 },
            new PaperSizeSpec { Id = "custom-temp", Name = "Temp Large", WidthMm = 200, HeightMm = 260, IsTemporary = true }
        });

        var collagePresets = PresetSuggestionService.GetCollageSheetPresets(settings);
        var ids = collagePresets.Select(p => p.Id).ToList();

        Assert.Equal("builtin-a4", ids[0]);
        Assert.Contains("builtin-a5", ids);
        Assert.Contains("custom-b5", ids);
        Assert.Contains("custom-land", ids);
        Assert.Contains("custom-sq", ids);

        Assert.DoesNotContain("builtin-a6", ids);
        Assert.DoesNotContain("builtin-a7", ids);
        Assert.DoesNotContain("builtin-photo-10x15", ids);
        Assert.DoesNotContain("custom-small", ids);
        Assert.DoesNotContain("custom-a6", ids);
        Assert.DoesNotContain("custom-4x6", ids);
        Assert.DoesNotContain("custom-temp", ids);
    }

    [Fact]
    public void ResolveCollageSheetPreset_MatchesByIdOrSize_AndFallsBackToA4WhenDeleted()
    {
        var settings = new AppSettings();
        settings.CustomPresets.Add(new PaperSizeSpec
        {
            Id = "custom-b5",
            Name = "B5",
            WidthMm = 176,
            HeightMm = 250
        });
        var eligible = PresetSuggestionService.GetCollageSheetPresets(settings);

        var byId = PresetSuggestionService.ResolveCollageSheetPreset(
            new CollageSettings { SheetPresetId = "custom-b5", SheetName = "B5", SheetWidthMm = 250, SheetHeightMm = 176 },
            eligible);
        Assert.Equal("custom-b5", byId.Id);

        var legacyBySize = PresetSuggestionService.ResolveCollageSheetPreset(
            new CollageSettings { SheetPresetId = null, SheetName = "", SheetWidthMm = 148, SheetHeightMm = 210 },
            eligible);
        Assert.Equal("builtin-a5", legacyBySize.Id);

        var deletedFallback = PresetSuggestionService.ResolveCollageSheetPreset(
            new CollageSettings { SheetPresetId = "custom-removed", SheetName = "Old", SheetWidthMm = 165, SheetHeightMm = 235 },
            eligible);
        Assert.Equal("builtin-a4", deletedFallback.Id);
    }

    [Fact]
    public void SettingsStore_RoundTripsSelectedCollageSheetPreset()
    {
        string tempPath = Path.Combine(Path.GetTempPath(), $"poap_settings_{Guid.NewGuid():N}.json");
        try
        {
            var settings = new AppSettings();
            settings.CustomPresets.Add(new PaperSizeSpec { Id = "custom-b5", Name = "B5", WidthMm = 176, HeightMm = 250 });
            settings.CollageSettings.SheetPresetId = "custom-b5";
            settings.CollageSettings.SheetName = "B5";
            settings.CollageSettings.SheetWidthMm = 250;
            settings.CollageSettings.SheetHeightMm = 176;

            SettingsStore.Save(settings, tempPath);
            var loaded = SettingsStore.Load(tempPath);

            Assert.Equal("custom-b5", loaded.CollageSettings.SheetPresetId);
            Assert.Equal("B5", loaded.CollageSettings.SheetName);
            Assert.Equal(250, loaded.CollageSettings.SheetWidthMm);
            Assert.Equal(176, loaded.CollageSettings.SheetHeightMm);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }
}
