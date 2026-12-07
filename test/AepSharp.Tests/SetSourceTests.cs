using System.Buffers.Binary;

namespace AepSharp.Tests;

/// <summary>
/// <c>AepLayer.SetSource</c> and the layers that show a replaced item (D3, D6, D11, D12, D14). The stored anchor stays a
/// fraction of the source; in memory the anchor follows the source's new size. The layer's aspect, its effects' point
/// records, the clamp to its source's duration and an unnamed layer's name follow too.
/// </summary>
public class SetSourceTests
{
    private static string CorpusFile(string name)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");
        return Path.Combine(folder!, name);
    }

    private static AepItem Comp(AepProject project, string prefix) =>
        project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name.StartsWith(prefix, StringComparison.Ordinal));

    private static AepProject Reopen(AepProject project)
    {
        var saved = new MemoryStream();
        project.Save(saved);
        saved.Position = 0;
        return AepProject.FromStream(saved);
    }

    private static AepLayer Same(AepProject project, AepLayer layer) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers).Single(l => l.Id == layer.Id);

    private static void Near(IReadOnlyList<double> expected, IReadOnlyList<double>? actual)
    {
        Assert.NotNull(actual);
        for (var i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual![i], 6);
    }

    // ---- anchor (D3) ----

    [SkippableFact]
    public void AnotherSizeKeepsTheStoredAnchorFraction()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var layer = Comp(project, "212-anchor-400x300").CompositionLayers.Single(l => l.SourceId == 396); // 400x300
        Near([100, 50, 0], layer.AnchorPoint);

        layer.SetSource(project.Items[381]); // 100x100

        Assert.Equal(381u, layer.SourceId);
        Near([25, 100 / 6.0, 0], layer.AnchorPoint); // the same fractions of the new size
        var reread = Same(Reopen(project), layer);
        Assert.Equal(381u, reread.SourceId);
        Near([25, 100 / 6.0, 0], reread.AnchorPoint);

        // A later edit is stored as a fraction of the new size.
        layer.FindTransformProperty("ADBE Anchor Point")!.SetValue(40, 60, 0);
        Near([40, 60, 0], Same(Reopen(project), layer).AnchorPoint);
    }

    [SkippableFact]
    public void AnAnimatedAnchorsKeysTangentsAndEasesFollowTheSize()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var layer = Comp(project, "730-key-anchor-ease").CompositionLayers.Single(l => l.SourceId == 366); // 400x800
        var keys = layer.FindTransformProperty("ADBE Anchor Point")!.Keyframes;
        var before = keys.Select(k => (Value: k.Value!.ToArray(), In: k.InEase.Select(e => e.Speed).ToArray(), Out: k.OutEase.Select(e => e.Speed).ToArray())).ToList();
        var target = project.Items.Values.First(i => i.ItemType == ItemType.Footage && i.Width == 1920 && i.Height == 1080);

        layer.SetSource(target);

        double sx = 1920 / 400.0, sy = 1080 / 800.0;
        void Check(IReadOnlyList<AepKeyframe> actual)
        {
            for (var i = 0; i < before.Count; i++)
            {
                Near([before[i].Value[0] * sx, before[i].Value[1] * sy], actual[i].Value);
                Near(before[i].In.Select(v => v * sy).ToArray(), actual[i].InEase.Select(e => e.Speed).ToArray());
                Near(before[i].Out.Select(v => v * sy).ToArray(), actual[i].OutEase.Select(e => e.Speed).ToArray());
            }
        }
        Check(keys);
        Check(Same(Reopen(project), layer).FindTransformProperty("ADBE Anchor Point")!.Keyframes);
    }

    [SkippableFact]
    public void ANullTakesAnotherSourceAndStaysANull()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var layer = Comp(project, "220-fx-layercontrol").CompositionLayers.Single(l => l.SourceId == 186);
        Assert.True(layer.NullLayer);
        layer.SetSource(project.Items[41]);
        var reread = Same(Reopen(project), layer);
        Assert.Equal(41u, reread.SourceId);
        Assert.True(reread.NullLayer);
    }

    [SkippableFact]
    public void ReplacingAnItemRefreshesItsLayers()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var clip = project.Items[32]; // a movie, 64x48
        var layer = Comp(project, "645-footage-mp4").CompositionLayers.Single(l => l.SourceId == 32);
        Assert.NotNull(layer.ClampSourceDuration);
        var png = Path.Combine(Path.GetTempPath(), $"aepsharp-layer-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(png, MediaProbeTests.Png(128, 24, 8, 2));
        try
        {
            clip.ReplaceSource(png);
        }
        finally
        {
            File.Delete(png);
        }

        Assert.Null(layer.ClampSourceDuration); // a still has no duration to clamp to
        Assert.Equal(Path.GetFileName(png), layer.Name);
        Assert.Equal(Path.GetFileName(png), Same(Reopen(project), layer).Name);
    }

    // No layer of the corpus that shows file footage stores its anchor, so the 400x300 layer is moved onto the PNG first.
    [SkippableFact]
    public void ReplacingAnItemRescalesItsLayersStoredAnchor()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var layer = Comp(project, "212-anchor-400x300").CompositionLayers.Single(l => l.SourceId == 396); // anchor 1/4, 1/6
        layer.SetSource(project.Items[726]); // steps.png, 1920x1080
        project = Reopen(project);
        layer = Same(project, layer);
        Near([480, 180, 0], layer.AnchorPoint);

        var png = Path.Combine(Path.GetTempPath(), $"aepsharp-anchor-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(png, MediaProbeTests.Png(200, 120, 8, 2));
        try
        {
            project.Items[726].ReplaceSource(png);
        }
        finally
        {
            File.Delete(png);
        }

        Near([50, 20, 0], layer.AnchorPoint);
        Near([50, 20, 0], Same(Reopen(project), layer).AnchorPoint);
    }

    [SkippableFact]
    public void ALayerWhoseHeaderCannotHoldASourceIsRefused()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var layer = Comp(project, "212-anchor-400x300").CompositionLayers.Single(l => l.SourceId == 396);
        layer.HeaderBlock!.SetBytes(layer.HeaderBlock.GetBytes()[..40]);
        var e = Assert.Throws<InvalidOperationException>(() => layer.SetSource(project.Items[381]));
        Assert.Contains("header", e.Message);
        Assert.Equal(396u, layer.SourceId);
    }

    // ---- aspect records (D12) ----

    [SkippableFact]
    public void AChangeOfAspectRewritesTheLayersEffectPointRecords()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var layer = Comp(project, "218-fx-point").CompositionLayers.Single(l => l.SourceId == 26); // 1920x1080
        var points = layer.Effects.SelectMany(e => e.Properties).Where(p => PointRecord(p) is not null).ToList();
        Assert.NotEmpty(points);
        Assert.All(points, p => Assert.Equal(1920.0 / 1080, Aspect(p), 9));

        layer.SetSource(project.Items[186]); // 100x100

        Assert.All(points, p => Assert.Equal(1.0, Aspect(p), 9));
        Assert.All(points, p => Assert.Equal(1.0, p.LayerAspect, 9));
        var reread = Same(Reopen(project), layer);
        Assert.All(reread.Effects.SelectMany(e => e.Properties).Where(p => PointRecord(p) is not null), p => Assert.Equal(1.0, Aspect(p), 9));
    }

    // A point inside an effect's group holds the layer's aspect as a direct one does: read with it, and rewritten.
    [SkippableFact]
    public void APointInsideAnEffectGroupFollowsTheLayersAspect()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var layer = Comp(project, "218-fx-point").CompositionLayers.Single(l => l.SourceId == 26); // 1920x1080
        var effect = layer.Effects.First(e => e.Properties.Any(p => PointRecord(p) is not null));
        var point = effect.Properties.First(p => PointRecord(p) is not null);
        var group = new AepProperty { MatchName = "ADBE Group", PropertyType = PropertyType.Group };
        effect.PropertyList.Remove(point);
        group.PropertyList.Add(point);
        effect.PropertyList.Add(group);
        point.LayerAspect = 1;
        point.OverbrightColors = false;

        layer.SetEffectContext(1920.0 / 1080, overbrightColors: true);
        Assert.Equal((1920.0 / 1080, true), (point.LayerAspect, point.OverbrightColors));

        layer.SetSource(project.Items[186]); // 100x100
        Assert.Equal(1.0, Aspect(point), 9);
    }

    private static byte[]? PointRecord(AepProperty p) =>
        p.ValueList?.FindByType("tdb4")?.GetBytes() is { Length: >= 32 } tdb4 && tdb4[7] == 3 ? tdb4 : null;

    private static double Aspect(AepProperty p) => BinaryPrimitives.ReadDoubleBigEndian(PointRecord(p)!.AsSpan(24));

    // ---- layer state (D14) ----

    [SkippableFact]
    public void ACompositionSourceBecomingFootageClearsCollapseTransformations()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var layer = Comp(project, "124-precomp").CompositionLayers.Single(l => l.SourceId == 78);
        layer.HeaderBlock!.GetBytes()[39] |= 0x80;
        layer.CollapseTransformEnabled = true;

        layer.SetSource(project.Items[26]); // a solid

        Assert.False(layer.CollapseTransformEnabled);
        Assert.Equal(0, layer.HeaderBlock.GetBytes()[39] & 0x80);
        Assert.False(Same(Reopen(project), layer).CollapseTransformEnabled);
    }

    [SkippableFact]
    public void TimeRemapAndTheOutPointStay()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var layer = Comp(project, "319-precomp-timeremap").CompositionLayers.Single(l => l.SourceId == 119);
        Assert.True(layer.TimeRemapEnabled);
        var (outPoint, compositionOut) = (layer.OutPoint, layer.CompositionOutPoint);

        layer.SetSource(project.Items[78]);

        Assert.True(layer.TimeRemapEnabled);
        Assert.Equal((outPoint, compositionOut), (layer.OutPoint, layer.CompositionOutPoint));
    }

    [SkippableFact]
    public void TheClampAndAnUnnamedLayersNameFollowTheNewSource()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var layer = Comp(project, "645-footage-mp4").CompositionLayers.Single(l => l.SourceId == 32); // a clip
        Assert.NotNull(layer.ClampSourceDuration);

        layer.SetSource(project.Items[30]); // a PNG sequence, which has a duration of its own
        Assert.Equal(project.Items[30].DurationSeconds, layer.ClampSourceDuration);
        Assert.Equal(project.Items[30].Name, layer.Name);

        layer.SetSource(project.Items[26]); // a solid: no duration, no clamp
        Assert.Null(layer.ClampSourceDuration);
        Assert.Equal(project.Items[26].Name, layer.Name);
    }

    [SkippableFact]
    public void AudioOnlyAndPictureSourcesDoNotSwap()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var audio = Comp(project, "351-footage-wav").CompositionLayers.Single(l => l.SourceId == 29);
        var picture = Comp(project, "351-footage-wav").CompositionLayers.Single(l => l.SourceId == 26);
        Assert.Throws<InvalidOperationException>(() => audio.SetSource(project.Items[26]));
        Assert.Throws<InvalidOperationException>(() => picture.SetSource(project.Items[29]));
        Assert.Equal((29u, 26u), (audio.SourceId, picture.SourceId));
        var png = Path.Combine(Path.GetTempPath(), $"aepsharp-layer-{Guid.NewGuid():N}.png");
        File.WriteAllBytes(png, MediaProbeTests.Png(8, 8, 8, 2));
        try
        {
            Assert.Throws<InvalidOperationException>(() => project.Items[29].ReplaceSource(png));
        }
        finally
        {
            File.Delete(png);
        }
    }

    [SkippableFact]
    public void ACompositionThatContainsTheLayersCompositionIsRefused()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var inner = project.Items[78].CompositionLayers.Single(); // in Pre (78), which 124-precomp (65) uses
        Assert.Equal(26u, inner.SourceId);
        Assert.Throws<InvalidOperationException>(() => inner.SetSource(project.Items[65]));
        Assert.Equal(26u, inner.SourceId);
    }

    // ---- refusals that need no corpus ----

    [Fact]
    public void RefusalsChangeNothing()
    {
        var project = AepProject.Open("data/Layer-01.aep");
        var comp = project.Items.Values.Single(i => i.ItemType == ItemType.Composition);
        var shape = comp.CompositionLayers.Single(l => l.SourceId == 0);
        var solid = project.Items.Values.Single(i => i.ItemType == ItemType.Footage);
        var folder = project.Items.Values.First(i => i.ItemType == ItemType.Folder && i != project.RootFolder);
        var layer = comp.CompositionLayers.First(l => l.SourceId == solid.Id);
        var header = layer.HeaderBlock!.GetBytes().ToArray();

        Assert.Throws<InvalidOperationException>(() => shape.SetSource(solid)); // no source to replace
        Assert.Throws<InvalidOperationException>(() => layer.SetSource(comp)); // its own composition
        Assert.Throws<ArgumentException>(() => layer.SetSource(folder));
        var other = AepProject.Open("data/Layer-01.aep").Items.Values.Single(i => i.ItemType == ItemType.Footage);
        Assert.Throws<ArgumentException>(() => layer.SetSource(other)); // another project's item
        Assert.Throws<ArgumentNullException>(() => layer.SetSource(null!));
        Assert.Equal(header, layer.HeaderBlock.GetBytes());
        Assert.Equal(solid.Id, layer.SourceId);
    }

    [Fact]
    public void TheSameSourceAgainChangesNothing()
    {
        var project = AepProject.Open("data/Layer-01.aep");
        var comp = project.Items.Values.Single(i => i.ItemType == ItemType.Composition);
        var solid = project.Items.Values.Single(i => i.ItemType == ItemType.Footage);
        var layer = comp.CompositionLayers.First(l => l.SourceId == solid.Id);
        var before = Reopen(project);
        layer.SetSource(solid);
        using var a = new MemoryStream();
        using var b = new MemoryStream();
        project.Save(a);
        before.Save(b);
        Assert.Equal(b.ToArray(), a.ToArray());
    }
}
