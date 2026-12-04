using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>Setting effect parameters left at their default, which adds the value record After Effects writes.</summary>
public class DefaultParameterTests
{
    private static string Fixture(string name) => Path.Combine("data", name);

    private static byte[] Saved(AepProject project)
    {
        using var stream = new MemoryStream();
        project.Save(stream);
        return stream.ToArray();
    }

    private static AepProject Reopen(AepProject project) => AepProject.FromStream(new MemoryStream(Saved(project)));

    private static IEnumerable<AepProperty> Parameters(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition)
            .SelectMany(c => c.CompositionLayers).SelectMany(l => l.Effects).SelectMany(e => e.Properties);

    // Static values After Effects stored for a kind of parameter a record can be built for.
    private static List<AepProperty> StoredStaticValues(AepProject project) =>
        Parameters(project).Where(p => p.ValueList is not null && p.Value is not null && p.Definition is not null
            && EffectValueRecord.Supports(p.Definition.GetBytes()) && p.KeyframeCount == 0 && p.Keyframes.Count == 0
            && p.Expression is null).ToList();

    // Takes each value record out, as if the parameter had been left at its default, then sets the value again: the
    // saved project must be After Effects' file byte for byte (the record's bytes, place, time scale and aspect).
    private static int AssertRebuildsEveryStoredValue(string path)
    {
        var original = File.ReadAllBytes(path);
        var project = AepProject.FromStream(new MemoryStream(original));
        var parameters = StoredStaticValues(project);
        var values = parameters.Select(p => p.Value!.ToArray()).ToList();
        foreach (var parameter in parameters)
        {
            var group = parameter.EffectValues!;
            var at = group.Blocks.FindIndex(b => b.Data == parameter.ValueList);
            group.Blocks.RemoveRange(at - 1, 2);   // the tdmn and the LIST tdbs
            parameter.ValueList = null;
        }

        for (var i = 0; i < parameters.Count; i++)
            parameters[i].SetValue(values[i]);

        Assert.Equal(original, Saved(project));
        return parameters.Count;
    }

    [SkippableFact]
    public void EveryStoredValueOfTheCorpusIsRebuiltByteForByte()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");

        var rebuilt = Directory.GetFiles(folder, "*.aep").Sum(AssertRebuildsEveryStoredValue);
        Assert.True(rebuilt >= 150, $"only {rebuilt} values rebuilt");
    }

    [Fact]
    public void ASliderAtItsDefaultCanBeSet()
    {
        // The slider was never changed, so After Effects stored no value for it (only parT's default).
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var slider = Parameters(project).First(p => p.MatchName == "ADBE Slider Control-0001");
        Assert.Null(slider.ValueList);
        Assert.Equal([0.0], slider.Value);

        slider.SetValue(42.5);

        Assert.Equal([42.5], slider.Value);
        var reread = Parameters(Reopen(project)).First(p => p.MatchName == "ADBE Slider Control-0001");
        Assert.Equal([42.5], reread.Value);
        Assert.NotNull(reread.ValueList);
    }

    [Fact]
    public void ARefusedValueLeavesTheProjectUnchanged()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var before = Saved(project);
        var slider = Parameters(project).First(p => p.MatchName == "ADBE Slider Control-0001");

        Assert.Throws<ArgumentException>(() => slider.SetValue(1, 2));
        Assert.Throws<ArgumentException>(() => slider.SetValue(double.NaN));

        Assert.Null(slider.ValueList);
        Assert.Equal(before, Saved(project));
    }

    [Fact]
    public void SettingADefaultTwiceAddsOneRecord()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var slider = Parameters(project).First(p => p.MatchName == "ADBE Slider Control-0001");
        var group = slider.EffectValues!;
        var count = group.Blocks.Count;

        slider.SetValue(1);
        slider.SetValue(2);

        Assert.Equal(count + 2, group.Blocks.Count);
        Assert.Equal([2.0], Parameters(Reopen(project)).First(p => p.MatchName == "ADBE Slider Control-0001").Value);
    }

    [SkippableFact]
    public void AParameterOfAKindWithoutAKnownRecordIsRefusedAtItsDefault()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        // A group marker or other parameter whose kind has no known record (and no value of its own).
        var unsupported = Parameters(project).FirstOrDefault(p => p.ValueList is null
            && p.Definition is { } d && !EffectValueRecord.Supports(d.GetBytes())
            && p.PropertyType is not (PropertyType.Mask or PropertyType.LayerSelect));
        Skip.If(unsupported is null, "no such parameter in the fixture");
        var before = Saved(project);

        Assert.Throws<InvalidOperationException>(() => unsupported!.SetValue(0));
        Assert.Equal(before, Saved(project));
    }
}
