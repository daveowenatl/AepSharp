using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// Editing a project in place and saving it: names, static property values and marker comments are written
/// into the chunks they were read from, and nothing else in the file changes.
/// </summary>
public class EditTests
{
    private static string Fixture(string name) => Path.Combine("data", name);

    private static string Corpus(string file)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, file);
        Skip.If(path is null || !File.Exists(path), "AEPSHARP_CORPUS not set");
        return path!;
    }

    private static byte[] Saved(AepProject project)
    {
        using var output = new MemoryStream();
        project.Save(output);
        return output.ToArray();
    }

    private static AepProject Reopen(AepProject project) => AepProject.FromStream(new MemoryStream(Saved(project)));

    private static IEnumerable<AepLayer> Layers(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers);

    private static IEnumerable<AepProperty> Flatten(AepProperty? group) =>
        group is null ? [] : group.Properties.SelectMany(p => Flatten(p).Prepend(p));

    public static TheoryData<string> Fixtures() => new(Directory.GetFiles("data", "*.aep").Select(Path.GetFileName)!);

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void AnUneditedProjectSavesAsItWasRead(string file)
    {
        var bytes = File.ReadAllBytes(Fixture(file));

        Assert.Equal(bytes, Saved(AepProject.FromStream(new MemoryStream(bytes))));
    }

    [Fact]
    public void RenamedItemsAndLayersReadBack()
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition);
        var layer = comp.CompositionLayers[0];

        comp.Rename("Hero Comp ✓");
        layer.Rename("Headline");
        var reread = Reopen(project);

        Assert.Equal("Hero Comp ✓", reread.Items[comp.Id].Name);
        Assert.Equal("Headline", reread.Items[comp.Id].CompositionLayers[0].Name);
    }

    [Fact]
    public void RenamingBackRestoresTheOriginalBytes()
    {
        var bytes = File.ReadAllBytes(Fixture("Layer-01.aep"));
        var project = AepProject.FromStream(new MemoryStream(bytes));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition);
        var name = comp.Name;

        comp.Rename("Something much longer than the original name");
        Assert.NotEqual(bytes, Saved(project));
        comp.Rename(name);

        Assert.Equal(bytes, Saved(project));
    }

    private static IEnumerable<AepProperty> EffectParameters(AepProject project) =>
        Layers(project).SelectMany(l => l.Effects.SelectMany(Flatten));

    [Fact]
    public void AParameterLeftAtItsDefaultIsRefused()
    {
        // The slider was never changed, so After Effects stored no value for it (only parT's default).
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var slider = EffectParameters(project).First(p => p.MatchName == "ADBE Slider Control-0001");

        Assert.Equal([0.0], slider.Value);
        Assert.Throws<InvalidOperationException>(() => slider.SetValue(1));
    }

    [Fact]
    public void ObjectsWithoutAValueOrNameAreRefused()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var layer = Layers(project).First(l => l.Effects.Count > 0);

        Assert.Throws<InvalidOperationException>(() => layer.Effects[0].SetValue(1));
        Assert.Throws<ArgumentException>(() => layer.Rename(""));
        Assert.Throws<InvalidOperationException>(() => project.RootFolder.Rename("x"));
    }

    [SkippableFact]
    public void AnEffectParameterIsWrittenAndReadBack()
    {
        var project = AepProject.Open(Corpus("effects.aep"));
        var slider = EffectParameters(project).First(p => p.MatchName == "ADBE Slider Control-0001" && p.ValueList is not null);
        var index = EffectParameters(project).ToList().IndexOf(slider);

        Assert.Throws<ArgumentException>(() => slider.SetValue(1, 2));
        slider.SetValue(42.5);

        Assert.Equal([42.5], EffectParameters(Reopen(project)).ElementAt(index).Value);
    }

    [SkippableFact]
    public void AValueEditChangesOnlyThatValuesBytes()
    {
        var bytes = File.ReadAllBytes(Corpus("effects.aep"));
        var project = AepProject.FromStream(new MemoryStream(bytes));
        var slider = EffectParameters(project).First(p => p.MatchName == "ADBE Slider Control-0001" && p.ValueList is not null);
        var cdat = slider.ValueList!.FindByType("cdat")!;
        var body = (Start: cdat.Offset + 8, End: cdat.Offset + 8 + cdat.Size);

        slider.SetValue(-7.25);
        var saved = Saved(project);

        Assert.Equal(bytes.Length, saved.Length);
        var changed = Enumerable.Range(0, bytes.Length).Where(i => bytes[i] != saved[i]).ToList();
        Assert.NotEmpty(changed);
        Assert.All(changed, i => Assert.InRange(i, body.Start, body.End - 1));
    }

    [SkippableFact]
    public void ATransformValueIsWrittenAndReadBack()
    {
        var project = AepProject.Open(Corpus("layers-comps.aep"));
        var layer = Layers(project).First(l => l.FindTransformProperty("ADBE Opacity")?.Value is not null);

        layer.FindTransformProperty("ADBE Opacity")!.SetValue(0.42);

        Assert.Equal([0.42], Layers(Reopen(project)).First(l => l.Id == layer.Id).FindTransformProperty("ADBE Opacity")!.Value);
    }

    [Fact]
    public void SavingToAPathReplacesTheFileAndLeavesNoTemporaryFile()
    {
        var folder = Directory.CreateTempSubdirectory("aepsharp-save-").FullName;
        try
        {
            var path = Path.Combine(folder, "project.aep");
            File.Copy(Fixture("Layer-01.aep"), path);
            var project = AepProject.Open(path);
            project.Items.Values.First(i => i.ItemType == ItemType.Composition).Rename("Saved");

            project.Save(path);

            Assert.Equal(["project.aep"], Directory.GetFiles(folder).Select(Path.GetFileName));
            Assert.Contains(AepProject.Open(path).Items.Values, i => i.Name == "Saved");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [SkippableFact]
    public void AnchorPointsAreWrittenInTheUnitsTheyAreReadIn()
    {
        var project = AepProject.Open(Corpus("layers-comps.aep"));
        var (layer, anchor) = Layers(project)
            .Select(l => (l, a: l.FindTransformProperty("ADBE Anchor Point")))
            .First(x => x.a?.ValueScale is not null && x.a.Value is not null);

        anchor!.SetValue(10, 20, 0);
        var reread = Layers(Reopen(project)).First(l => l.Id == layer.Id);

        var value = reread.FindTransformProperty("ADBE Anchor Point")!.Value!;
        Assert.Equal(10, value[0], 9);
        Assert.Equal(20, value[1], 9);
    }

    [SkippableFact]
    public void AnimatedValuesAreRefused()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var keyed = Layers(project).SelectMany(l => Flatten(l.Transform)).First(p => p.KeyframeCount > 0);

        Assert.Throws<InvalidOperationException>(() => keyed.SetValue(keyed.Keyframes[0].Value!.ToArray()));
    }

    [SkippableFact]
    public void MarkerCommentsAreWrittenAndReadBack()
    {
        var project = AepProject.Open(Corpus("markers.aep"));
        var layer = Layers(project).First(l => l.Markers.Count > 0);
        var comp = project.Items.Values.First(i => i.Markers.Count > 0);

        layer.Markers[0].SetComment("Swap the product shot here");
        comp.Markers[^1].SetComment("");
        var reread = Reopen(project);

        Assert.Equal("Swap the product shot here", Layers(reread).First(l => l.Id == layer.Id).Markers[0].Comment);
        Assert.Equal("", reread.Items[comp.Id].Markers[^1].Comment);
        Assert.Equal(layer.Markers[0].Time, Layers(reread).First(l => l.Id == layer.Id).Markers[0].Time);
    }

    [SkippableFact]
    public void AnAepxSavesAsTheBinaryProject()
    {
        var aep = RifxReader.FromStream(File.OpenRead(Corpus("aepx-pair.aep")));
        var fromXml = RifxReader.FromStream(new MemoryStream(Saved(AepProject.Open(Corpus("aepx-pair.aepx")))));

        // The pair differs only in the save counter (head bytes 16-19) and the XMP packet.
        foreach (var root in new[] { aep, fromXml })
        {
            root.TrailingBytes = null;
            var head = root.FindByType("head")!;
            var bytes = head.GetBytes().ToArray();
            bytes.AsSpan(16, 4).Clear();
            head.Data = bytes;
        }
        Assert.Equal(RifxWriter.ToBytes(aep), RifxWriter.ToBytes(fromXml));
    }
}
