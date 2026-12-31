using System.Text.Json.Serialization;

namespace PrintOnAnyPaper.Core.Models;

public sealed class CollageItemLayout
{
    public const double DefaultScalePercent = 50.0;
    public const double MinScalePercent = 5.0;
    public const double MaxScalePercent = 100.0;

    /// <summary>
    /// Independent collage-mode scale percentage (5..100%) relative to the cropped image fitted
    /// inside the collage sheet's printable container. Completely separate from Individual mode's
    /// ItemLayoutSettings and PaperSize preset.
    /// </summary>
    public double ScalePercent { get; set; } = DefaultScalePercent;

    public CollageItemLayout Clone() => new()
    {
        ScalePercent = ScalePercent
    };
}

public sealed class CollageTileOffset
{
    public double OffsetXMm { get; set; }
    public double OffsetYMm { get; set; }

    /// <summary>
    /// Optional explicit sheet-space top-left coordinates (mm). When set, the tile remains pinned
    /// at these sheet coordinates (clamped to sheet bounds) even if sibling tiles resize and shift
    /// AutoDestRectMm.
    /// </summary>
    public double? PositionXMm { get; set; }
    public double? PositionYMm { get; set; }

    /// <summary>
    /// Optional pinned 0-based collage page index so a manually positioned tile does not jump pages
    /// when sibling tiles resize.
    /// </summary>
    public int? PageIndex { get; set; }

    /// <summary>
    /// Optional pinned 90° rotation state for manually positioned tiles so AutoRotate tie-breaks
    /// do not unexpectedly rotate a manually positioned tile.
    /// </summary>
    public bool? Rotated90 { get; set; }

    [JsonIgnore]
    public bool HasExplicitPosition => PositionXMm.HasValue && PositionYMm.HasValue;

    [JsonIgnore]
    public bool IsNonZero =>
        HasExplicitPosition ||
        Math.Abs(OffsetXMm) > 0.001 ||
        Math.Abs(OffsetYMm) > 0.001;

    public CollageTileOffset Clone() => new()
    {
        OffsetXMm = OffsetXMm,
        OffsetYMm = OffsetYMm,
        PositionXMm = PositionXMm,
        PositionYMm = PositionYMm,
        PageIndex = PageIndex,
        Rotated90 = Rotated90
    };
}

public sealed class CollageSettings
{
    public string? SheetPresetId { get; set; } = "builtin-a4";
    public string SheetName { get; set; } = "A4";
    public double SheetWidthMm { get; set; } = 210.0;
    public double SheetHeightMm { get; set; } = 297.0;
    public double GapMm { get; set; } = 0.0;
    public bool ShowCutLines { get; set; } = true;
    public bool AutoRotate { get; set; } = true;

    [JsonIgnore]
    public string DisplaySheetName => string.IsNullOrWhiteSpace(SheetName)
        ? $"{SheetWidthMm:0.#} × {SheetHeightMm:0.#} mm"
        : SheetName;

    /// <summary>
    /// Session-scoped manual position deltas (in mm) applied on top of auto-packed tile positions
    /// when the user unlocks Auto-Fit and drags tiles on the collage sheet.
    /// Keyed by CollagePlacement.TileKey ("{Item.Id}#{CopyIndex}").
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, CollageTileOffset> ManualOffsets { get; set; } = new(StringComparer.Ordinal);

    public CollageSettings Clone()
    {
        var clone = new CollageSettings
        {
            SheetPresetId = SheetPresetId,
            SheetName = SheetName,
            SheetWidthMm = SheetWidthMm,
            SheetHeightMm = SheetHeightMm,
            GapMm = GapMm,
            ShowCutLines = ShowCutLines,
            AutoRotate = AutoRotate
        };
        foreach (var kv in ManualOffsets)
        {
            clone.ManualOffsets[kv.Key] = kv.Value.Clone();
        }
        return clone;
    }
}
