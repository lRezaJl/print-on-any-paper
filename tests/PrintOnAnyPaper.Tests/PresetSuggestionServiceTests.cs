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
}
