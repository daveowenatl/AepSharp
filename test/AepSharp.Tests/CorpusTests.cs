using System.Collections.Concurrent;

namespace AepSharp.Tests;

/// <summary>
/// Cases from the EffectCraft test corpus (github.com/storytold/effectcraft-corpus, MIT OR
/// Apache-2.0): projects saved by After Effects 2026 with one change per composition. The
/// expected values are After Effects' own scripting read-back, as recorded in EffectCraft's
/// <c>crates/aep/tests/fixtures/CASES.md</c>, not AepSharp output. The files are not committed:
/// fetch them with <c>scripts/fetch-corpus.ps1</c> and point <c>AEPSHARP_CORPUS</c> at the
/// corpus's <c>aep</c> folder. Without it these tests skip.
/// </summary>
public class CorpusTests
{
    private static readonly ConcurrentDictionary<string, AepProject> Projects = new();

    private static AepItem Composition(string file, string name)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, file)), "AEPSHARP_CORPUS not set");
        var project = Projects.GetOrAdd(file, f => AepProject.Open(Path.Combine(folder!, f)));
        return project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == name);
    }

    private static AepLayer LayerL(string file, string composition) =>
        Composition(file, composition).CompositionLayers.Single(l => l.Name == "L");

    private static void AssertValue(double[] expected, IReadOnlyList<double>? actual, double tolerance)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Length, actual!.Count);
        for (var i = 0; i < expected.Length; i++)
            Assert.InRange(actual![i], expected[i] - tolerance, expected[i] + tolerance);
    }

    [SkippableFact]
    public void KeyframeLabelIsReadFromBitsSixToNine()
    {
        // 057: key 2 of Position given keyframe label 9 (Green).
        var keys = LayerL("keyframes.aep", "057-key-position-3key-label9-key2").FindTransformProperty("ADBE Position")!.Keyframes;

        Assert.Equal([0, 9, 0], keys.Select(k => k.Label));
    }

    [SkippableTheory]
    [InlineData("641-stretch-200-keys-position-1s-2s", 1.0, 2.0)]
    [InlineData("642-stretch-50-keys-position-1s-2s", 1.0, 2.0)]
    [InlineData("643-stretch-200-start-1-keys-position-2s-3s", 2.0, 3.0)]
    public void KeysOnAStretchedLayerLandAtTheirCompositionTimes(string composition, double first, double second)
    {
        // Position keys [100,100] and [500,300] added at the given composition times after the stretch.
        var layer = LayerL("keyframes.aep", composition);
        var keys = layer.FindTransformProperty("ADBE Position")!.Keyframes;

        Assert.Equal(first, layer.ToCompositionTime(keys[0].Time), 6);
        Assert.Equal(second, layer.ToCompositionTime(keys[1].Time), 6);
        AssertValue([300, 200, 0], layer.TransformValueAt("ADBE Position", (first + second) / 2), 1e-6);
        AssertValue([500, 300, 0], layer.TransformValueAt("ADBE Position", second), 1e-6);
    }

    [SkippableFact]
    public void AReversedLayerRunsItsKeyframesBackwards()
    {
        // 982: stretch -100, start 5; Opacity keys at comp 0 (100) and comp 4 (20). AE reads 80 at
        // comp 1 s and 40 at comp 3 s (the keys sit 0.00033 s off whole seconds, as in AE).
        var layer = LayerL("keyframes.aep", "982-layer-stretch-minus100-opacity-keys");

        AssertValue([0.80], layer.TransformValueAt("ADBE Opacity", 1), 1e-3);
        AssertValue([0.40], layer.TransformValueAt("ADBE Opacity", 3), 1e-3);
    }

    [SkippableFact]
    public void AnchorPointEaseSpeedsAreScaledToPixels()
    {
        // 597: Anchor Point [960,540] at 0 s (out speed 50 px/s, influence 40) to [1160,640] at 2 s
        // (in speed 30, influence 60). AE read-back at 0.5, 1 and 1.5 s.
        var layer = LayerL("keyframes.aep", "597-key-anchor-ease-out50-40-in30-60");
        var keys = layer.FindTransformProperty("ADBE Anchor Point")!.Keyframes;

        Assert.Equal(50, keys[0].OutEase[0].Speed, 6);
        Assert.Equal(30, keys[1].InEase[0].Speed, 6);
        AssertValue([1004.4121, 562.2061, 0], layer.TransformValueAt("ADBE Anchor Point", 0.5), 0.01);
        AssertValue([1084.8353, 602.4177, 0], layer.TransformValueAt("ADBE Anchor Point", 1.0), 0.01);
        AssertValue([1137.1339, 628.5670, 0], layer.TransformValueAt("ADBE Anchor Point", 1.5), 0.01);
    }

    [SkippableFact]
    public void ColourKeyframesCarryTheirValues()
    {
        // 210: Fill's Color keyed red at 0 s and [0, 0.5, 1] at 1 s (stored ARGB 0-255).
        var color = LayerL("keyframes.aep", "210-key-fill-color-2key-linear").Effects.Single(e => e.MatchName == "ADBE Fill")
            .Properties.Single(p => p.MatchName == "ADBE Fill-0002");

        Assert.False(color.IsSpatial);
        Assert.Equal(new double[] { 255, 255, 0, 0 }, color.Keyframes[0].Value);
        Assert.Equal(new double[] { 255, 0, 127.5, 255 }, color.Keyframes[1].Value);
        Assert.Null(color.Keyframes[0].OutSpatialTangent);
        AssertValue([255, 127.5, 63.75, 127.5], color.ValueAtTime(0.5), 1e-6);
    }

    [SkippableFact]
    public void EllipseMaskPathMatchesAfterEffectsReadBack()
    {
        // 232: an 800x400 ellipse centred on [960,540] in a 1920x1080 layer. AE's read-back of the path.
        var path = LayerL("masks.aep", "232-mask-ellipse").Masks.Single().Path!;
        var b = path.Bounds;
        double X(double x) => (b.Left + x * (b.Right - b.Left)) * 1920;
        double Y(double y) => (b.Top + y * (b.Bottom - b.Top)) * 1080;
        double Dx(double x) => x * (b.Right - b.Left) * 1920;
        double Dy(double y) => y * (b.Bottom - b.Top) * 1080;

        Assert.True(path.Closed);
        double[][] vertices = [[960, 340], [1360, 540], [960, 740], [560, 540]];
        double[][] ins = [[-220.913879394531, 0], [0, -110.456970214844], [220.913940429688, 0], [0, 110.456970214844]];
        double[][] outs = [[220.913940429688, 0], [0, 110.456970214844], [-220.913879394531, 0], [0, -110.456970214844]];
        for (var i = 0; i < 4; i++)
        {
            AssertValue(vertices[i], [X(path.Vertices[i].X), Y(path.Vertices[i].Y)], 0.01);
            AssertValue(ins[i], [Dx(path.InTangents[i].X), Dy(path.InTangents[i].Y)], 0.01);
            AssertValue(outs[i], [Dx(path.OutTangents[i].X), Dy(path.OutTangents[i].Y)], 0.01);
        }
    }

    [SkippableFact]
    public void ConformedClipReportsTheRateItPlaysAt()
    {
        // 645: clip.mp4 (25 fps, 25 frames) conformed to 30 fps in Interpret Footage; AE: duration 1 -> 0.8333 s.
        var layer = Composition("footage-precomp.aep", "645-footage-mp4-conform-30").CompositionLayers.Single(l => l.Name == "clip.mp4");
        var clip = Projects["footage-precomp.aep"].Items[layer.SourceId];

        Assert.Equal(30, clip.Framerate);
        Assert.Equal(25.0 / 30, clip.DurationSeconds, 9);
    }

    [SkippableFact]
    public void EffectSwitchIsReadFromTheValueGroup()
    {
        // fx-switch.aep: two Gaussian Blurs on one layer, the first switched off in Effect Controls.
        var effects = LayerL("fx-switch.aep", "C").Effects;

        Assert.Equal([false, true], effects.Select(e => e.Enabled));
    }
}
