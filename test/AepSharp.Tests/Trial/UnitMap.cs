namespace AepSharp.Tests;

/// <summary>
/// Converts the values AepSharp reports (the units the file stores, <c>docs/editing.md</c>) to the units the After
/// Effects scripting model reports, which EffectCraft copies: percent for Opacity, Scale and Mask Opacity, RGBA 0–1 for
/// an effect, shape or text animator colour (stored ARGB 0–255), percent for the effect parameters listed below, and pixels
/// of the layer for an effect point (stored as a fraction of the layer).
/// A path no rule covers passes through unchanged.
/// </summary>
internal static class UnitMap
{
    // Colours outside effects that are stored ARGB 0-255 as effect colours are (typed Custom, so matched by name).
    private static readonly HashSet<string> ArgbColours =
        ["ADBE Vector Fill Color", "ADBE Vector Stroke Color", "ADBE Text Fill Color", "ADBE Text Stroke Color"];

    // Effect parameters the panel shows as a percent: stored as a fraction (Blend With Original, Laser's Length, Time and
    // Softness, Matte Choker's Gray Level Softness, Fill's Opacity) or 0-255 (Drop Shadow's Opacity, Glow's Threshold).
    private static readonly HashSet<string> FractionPercent =
    [
        "ADBE Ramp-0007", "ADBE Laser-0003", "ADBE Laser-0004", "ADBE Laser-0007",
        "ADBE Matte Choker-0003", "ADBE Matte Choker-0006", "ADBE Fill-0005",
    ];
    private static readonly HashSet<string> BytePercent = ["ADBE Drop Shadow-0002", "ADBE Glo2-0002"];

    /// <summary>The value as the script model reports it, or null when AepSharp has none.</summary>
    public static IReadOnlyList<double>? ToPanel(AepProperty property, string path, AepLayer layer, AepProject project, AepItem composition)
    {
        if (property.Value is not { } stored) return null;
        var (width, height) = LayerSize(layer, project, composition);
        return ToPanel(path, property.PropertyType, stored, width, height);
    }

    internal static IReadOnlyList<double> ToPanel(string path, PropertyType type, IReadOnlyList<double> stored, double layerWidth, double layerHeight)
    {
        var name = path[(path.LastIndexOf('/') + 1)..];
        var underEffect = path.StartsWith("ADBE Effect Parade/", StringComparison.Ordinal);
        if (name is "ADBE Opacity" or "ADBE Scale" or "ADBE Mask Opacity")
            return stored.Select(v => v * 100).ToList();
        if (underEffect && FractionPercent.Contains(name))
            return stored.Select(v => v * 100).ToList();
        if (underEffect && BytePercent.Contains(name))
            return stored.Select(v => v / 255 * 100).ToList();
        if (((underEffect && type == PropertyType.Color) || ArgbColours.Contains(name)) && stored.Count == 4)
            return [stored[1] / 255, stored[2] / 255, stored[3] / 255, stored[0] / 255];
        if (underEffect && type == PropertyType.TwoD && stored.Count == 2)
            return [stored[0] * layerWidth, stored[1] * layerHeight];
        return stored;
    }

    /// <summary>The layer's own size: its source's, or the composition's for a layer without one.</summary>
    internal static (double Width, double Height) LayerSize(AepLayer layer, AepProject project, AepItem composition) =>
        project.Items.TryGetValue(layer.SourceId, out var source) && source.Width > 0
            ? (source.Width, source.Height)
            : (composition.Width, composition.Height);
}
