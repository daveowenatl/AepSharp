using System.Text.Json;

namespace AepSharp.Tests;

/// <summary>
/// Which phase 3 changes EffectCraft can make through its object model and export (T2): each op is made on a corpus
/// file, exported with losses allowed, checked against an unedited export's losses (R2, D3; R13, D14), and opened by
/// AepSharp, which must see the change.
/// </summary>
public class Phase3CapabilityTests
{
    /// <param name="Limitation">An EffectCraft 0.26.0 limitation that stops the op: the test skips naming it, and runs
    /// again once EffectCraft lifts it. Phase 3 builds such a change against the corpus's own records instead (D2).</param>
    private sealed record Op(string Name, string File, string Comp, int Layer, Func<AepProject, AepProject, bool> Changed, string? Limitation = null);

    private const string NoSampledKeys = "keys on a popup, checkbox, angle or integer slider are not written";

    private static int LayerCount(AepProject p, string comp) => TrialCatalogue.Comp(p, comp).CompositionLayers.Count;
    private static AepLayer L(AepProject p, string comp, int layer) => TrialCatalogue.Layer(p, comp, layer);
    private static int Comps(AepProject p) => p.Items.Values.Count(i => i.ItemType == ItemType.Composition);

    private static readonly Op[] Ops =
    [
        new("add-marker", "effects.aep", "071-fx-slider-value77", 1,
            (a, b) => L(b, "071-fx-slider-value77", 1).Markers.Count == L(a, "071-fx-slider-value77", 1).Markers.Count + 1),
        new("remove-marker", "markers.aep", "123-marker-layer-1s", 1,
            (a, b) => L(b, "123-marker-layer-1s", 1).Markers.Count == L(a, "123-marker-layer-1s", 1).Markers.Count - 1),
        new("add-hold-key-checkbox", "effects.aep", "217-fx-checkbox-on", 1,
            (_, b) => L(b, "217-fx-checkbox-on", 1).Effects[0].Properties[0].Keyframes is { Count: 2 } k
                && k[0].OutInterpolation == KeyframeInterpolation.Hold, NoSampledKeys),
        new("add-hold-key-popup", "effects.aep", "444-fx-huesat-hue-90", 1,
            (_, b) => L(b, "444-fx-huesat-hue-90", 1).Effects[0].Properties.Single(p => p.MatchName == "ADBE HUE SATURATION-0002").Keyframes is { Count: 2 } k
                && k[0].OutInterpolation == KeyframeInterpolation.Hold, NoSampledKeys),
        new("remove-key", "keyframes.aep", "641-stretch-200-keys-position-1s-2s", 1,
            (_, b) => L(b, "641-stretch-200-keys-position-1s-2s", 1).FindTransformProperty("ADBE Position")!.KeyframeCount == 1),
        new("add-mask", "masks.aep", "090-mask-rect", 1,
            (a, b) => L(b, "090-mask-rect", 1).Masks.Count == L(a, "090-mask-rect", 1).Masks.Count + 1),
        new("remove-mask", "masks.aep", "090-mask-rect", 1,
            (a, b) => L(b, "090-mask-rect", 1).Masks.Count == L(a, "090-mask-rect", 1).Masks.Count - 1),
        new("add-effect", "effects.aep", "071-fx-slider-value77", 1,
            (a, b) => L(b, "071-fx-slider-value77", 1).Effects.Count == L(a, "071-fx-slider-value77", 1).Effects.Count + 1
                && L(b, "071-fx-slider-value77", 1).Effects[^1].MatchName == "ADBE Slider Control"),
        new("add-repeat-effect", "effects.aep", "071-fx-slider-value77", 1,
            (_, b) => L(b, "071-fx-slider-value77", 1).Effects.Count(e => e.MatchName == "ADBE Slider Control") == 2),
        new("remove-effect", "effects.aep", "071-fx-slider-value77", 1,
            (a, b) => L(b, "071-fx-slider-value77", 1).Effects.Count == L(a, "071-fx-slider-value77", 1).Effects.Count - 1),
        new("add-solid-layer", "layers-comps.aep", "000-base", 0, (a, b) => LayerCount(b, "000-base") == LayerCount(a, "000-base") + 1),
        new("add-null-layer", "layers-comps.aep", "000-base", 0,
            (a, b) => LayerCount(b, "000-base") == LayerCount(a, "000-base") + 1 && L(b, "000-base", 1).NullLayer),
        new("add-text-layer", "layers-comps.aep", "000-base", 0,
            (a, b) => LayerCount(b, "000-base") == LayerCount(a, "000-base") + 1 && L(b, "000-base", 1).SourceText == "Added"),
        new("add-footage-layer", "footage-precomp.aep", "", 0, (a, b) => Layers(b).Count() == Layers(a).Count() + 1),
        new("remove-layer", "layers-comps.aep", "000-base", 1, (a, b) => LayerCount(b, "000-base") == LayerCount(a, "000-base") - 1),
        new("add-composition", "layers-comps.aep", "", 0, (a, b) => Comps(b) == Comps(a) + 1),
        new("remove-composition", "layers-comps.aep", "000-base", 0, (a, b) => Comps(b) == Comps(a) - 1),
    ];

    public static TheoryData<string> OpNames() => new(Ops.Select(o => o.Name));

    // A known limitation excuses only its own losses: an unrelated loss beside it still fails.
    [Fact]
    public void ALimitationExcusesOnlyItsOwnLosses()
    {
        static CapabilityResult Added(params string[] losses) => new("op", false, "the change added losses: " + string.Join(" | ", losses), [], [], losses);
        Assert.True(Phase3Capability.OnlyLimitation(Added("C: 'L' has keys on a popup, checkbox, angle or integer slider are not written"), NoSampledKeys));
        Assert.False(Phase3Capability.OnlyLimitation(Added("keys on a popup, checkbox, angle or integer slider are not written", "C: 'L' was lost"), NoSampledKeys));
        Assert.False(Phase3Capability.OnlyLimitation(new("op", false, "boom: " + NoSampledKeys, [], [], []), NoSampledKeys));
    }

    // A loss of another shape in the exports (no details) must not fail the op.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void ALossWithoutDetailsDoesNotFailTheOp()
    {
        const string odd = "(function (run) { app.run = function (id) { var r = run.apply(app, arguments);"
            + " if (id === 'file.exportAep' && r && r.report && r.report.losses) r.report.losses.push({ kind: 'odd' }); return r; }; })(app.run);\n";
        var output = Path.Combine(Path.GetTempPath(), $"trial-cap-{Guid.NewGuid():N}.aep");
        var baseline = Path.Combine(Path.GetTempPath(), $"trial-cap-base-{Guid.NewGuid():N}.aep");
        try { Assert.True(Phase3Capability.Run(CorpusFile("layers-comps.aep"), output, baseline, "add-composition", "", 0, odd).Ok); }
        finally { File.Delete(output); File.Delete(baseline); }
    }

    [SkippableTheory, MemberData(nameof(OpNames)), Trait("Category", "EffectCraft")]
    public void EffectCraftMakesAndExportsTheChange(string name)
    {
        var op = Ops.Single(o => o.Name == name);
        var input = CorpusFile(op.File);
        var output = Path.Combine(Path.GetTempPath(), $"trial-cap-{Guid.NewGuid():N}.aep");
        var baseline = Path.Combine(Path.GetTempPath(), $"trial-cap-base-{Guid.NewGuid():N}.aep");
        try
        {
            var result = Phase3Capability.Run(input, output, baseline, op.Name, op.Comp, op.Layer);
            Skip.If(op.Limitation is not null && Phase3Capability.OnlyLimitation(result, op.Limitation),
                $"EffectCraft can't export {op.Name}: {op.Limitation}; phase 3 builds it against the corpus's own records (D2)");
            Assert.True(result.Ok, $"{op.Name}: {result.Error}");
            // Against the unedited export, so what import and export alone change can't pass for (or hide) the op's change.
            Assert.True(op.Changed(AepProject.Open(baseline), AepProject.Open(output)), $"{op.Name}: AepSharp does not see the change in the export");
        }
        finally
        {
            File.Delete(output);
            File.Delete(baseline);
        }
    }
}
