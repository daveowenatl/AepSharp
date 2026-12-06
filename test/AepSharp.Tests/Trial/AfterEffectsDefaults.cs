namespace AepSharp.Tests;

/// <summary>
/// After Effects' defaults for properties a file leaves out when they are unchanged, in panel units. A host fills them
/// in; AepSharp reports nothing for them, by design. The whole-file comparison accepts a host's value at a path AepSharp
/// lacks only when it equals the default here, so a stored, non-default value AepSharp failed to read still shows.
/// Properties whose default is not certain (Casts Shadows, Accepts Shadows) are left out on purpose: their
/// mismatches stay in the baseline until the trial measures them.
/// </summary>
internal static class AfterEffectsDefaults
{
    private static readonly Dictionary<string, double[]> Fixed = new()
    {
        ["ADBE Transform Group/ADBE Scale"] = [100, 100, 100],
        ["ADBE Transform Group/ADBE Rotate X"] = [0],
        ["ADBE Transform Group/ADBE Rotate Y"] = [0],
        ["ADBE Transform Group/ADBE Rotate Z"] = [0],
        ["ADBE Transform Group/ADBE Orientation"] = [0, 0, 0],
        ["ADBE Transform Group/ADBE Opacity"] = [100],
        ["ADBE Material Options Group/ADBE Accepts Lights"] = [1],
        ["ADBE Material Options Group/ADBE Light Transmission"] = [0],
        ["ADBE Material Options Group/ADBE Ambient Coefficient"] = [100],
        ["ADBE Material Options Group/ADBE Diffuse Coefficient"] = [50],
        ["ADBE Material Options Group/ADBE Specular Coefficient"] = [50],
        ["ADBE Material Options Group/ADBE Shininess Coefficient"] = [5],
        ["ADBE Material Options Group/ADBE Metal Coefficient"] = [100],
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text Path"] = [1],   // popups count from 1: None
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text Reverse Path"] = [0],
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text Perpendicular To Path"] = [1],
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text Force Align Path"] = [0],
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text First Margin"] = [0],
        ["ADBE Text Properties/ADBE Text Path Options/ADBE Text Last Margin"] = [0],
    };

    // Under a shape layer's contents, by match name (the groups' indexes vary): a group's transform and the items'
    // switches, popups counting from 1.
    private static readonly Dictionary<string, double[]> ShapeFixed = new()
    {
        ["ADBE Vector Anchor"] = [0, 0],
        ["ADBE Vector Position"] = [0, 0],
        ["ADBE Vector Scale"] = [100, 100],
        ["ADBE Vector Skew"] = [0],
        ["ADBE Vector Skew Axis"] = [0],
        ["ADBE Vector Rotation"] = [0],
        ["ADBE Vector Group Opacity"] = [100],
        ["ADBE Vector Blend Mode"] = [1],
        ["ADBE Vector Composite Order"] = [1],
        ["ADBE Vector Fill Rule"] = [1],
        ["ADBE Vector Fill Opacity"] = [100],
        ["ADBE Vector Shape Direction"] = [1],
        ["ADBE Vector Rect Position"] = [0, 0],
        ["ADBE Vector Rect Roundness"] = [0],
        ["ADBE Vector Rect Size"] = [100, 100],
        ["ADBE Vector Ellipse Position"] = [0, 0],
        ["ADBE Vector Ellipse Size"] = [100, 100],
        ["ADBE Vector Stroke Width"] = [2],
        ["ADBE Vector Stroke Opacity"] = [100],
        ["ADBE Vector Stroke Line Cap"] = [1],
        ["ADBE Vector Stroke Line Join"] = [1],
        ["ADBE Vector Stroke Miter Limit"] = [4],
        ["ADBE Vector Trim Start"] = [0],
        ["ADBE Vector Trim End"] = [100],
        ["ADBE Vector Trim Offset"] = [0],
    };

    // Under a text animator's range selector, by match name.
    private static readonly Dictionary<string, double[]> SelectorFixed = new()
    {
        ["ADBE Text Percent Start"] = [0],
        ["ADBE Text Percent End"] = [100],
        ["ADBE Text Percent Offset"] = [0],
    };

    /// <summary>
    /// Whether <paramref name="value"/> is After Effects' default at <paramref name="path"/>. Anchor Point defaults to the
    /// centre of a layer's source (the origin for a layer without one, such as text, and for a null, whose anchor After
    /// Effects puts at its upper-left corner); Position to the composition's centre.
    /// </summary>
    public static bool IsDefault(string path, IReadOnlyList<double> value, AepLayer layer, AepProject project, AepItem comp)
    {
        double[]? expected = path switch
        {
            "ADBE Transform Group/ADBE Anchor Point" => !layer.NullLayer && project.Items.TryGetValue(layer.SourceId, out var source) && source.Width > 0
                ? [source.Width / 2.0, source.Height / 2.0, 0]
                : [0, 0, 0],
            "ADBE Transform Group/ADBE Position" => [comp.Width / 2.0, comp.Height / 2.0, 0],
            _ when path.StartsWith("ADBE Root Vectors Group/", StringComparison.Ordinal) =>
                ShapeFixed.GetValueOrDefault(path[(path.LastIndexOf('/') + 1)..]),
            _ when path.Contains("/ADBE Text Selectors/", StringComparison.Ordinal) =>
                SelectorFixed.GetValueOrDefault(path[(path.LastIndexOf('/') + 1)..]),
            _ => Fixed.GetValueOrDefault(path),
        };
        return expected is not null && TrialComparison.Close(expected, value, 1e-4);
    }
}
