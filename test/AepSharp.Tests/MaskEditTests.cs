namespace AepSharp.Tests;

/// <summary>Setting a mask's feather, opacity and expansion, stored or at their default.</summary>
public class MaskEditTests
{
    private static readonly string[] Editable = ["ADBE Mask Feather", "ADBE Mask Opacity", "ADBE Mask Offset"];

    private static IEnumerable<AepMask> Masks(AepProject project) => Layers(project).SelectMany(l => l.Masks);

    private static AepProperty Property(AepMask mask, string matchName) => mask.Properties.Single(p => p.MatchName == matchName);

    // The feather, opacity and expansion After Effects stored as a static value.
    private static List<AepProperty> StoredStaticValues(AepProject project) =>
        Masks(project).SelectMany(m => m.Properties)
            .Where(p => Editable.Contains(p.MatchName) && p.ValueList is not null && p.KeyframeCount == 0 && p.Expression is null)
            .ToList();

    // Takes each stored record out, as if the property had been left at its default, then sets the value again: the
    // saved project must be After Effects' file byte for byte (the record's bytes, place, time scale and, for a
    // feather, the link). A mask that would be left with no record, which only an EffectCraft file of the corpus has (no
    // path), gives no time scale and is left as it is. Returns the number of records rebuilt.
    private static int AssertRebuildsEveryStoredValue(string path)
    {
        var original = File.ReadAllBytes(path);
        var project = AepProject.FromStream(new MemoryStream(original));
        var properties = StoredStaticValues(project)
            .Where(p => p.EffectValues!.Blocks.Any(b => b.Data is Rifx.RifxList { Identifier: "om-s" })).ToList();
        var values = properties.Select(p => p.Value!.ToArray()).ToList();
        foreach (var property in properties)
        {
            var atom = property.EffectValues!;
            var at = atom.Blocks.FindIndex(b => b.Data == property.ValueList);
            atom.Blocks.RemoveRange(at - 1, 2);   // the tdmn and the LIST tdbs
            property.ValueList = null;
            property.MetadataList = null;
            property.IsMaskDefault = true;
        }

        for (var i = 0; i < properties.Count; i++)
            properties[i].SetValue(values[i]);

        Assert.Equal(original, Saved(project));
        return properties.Count;
    }

    [SkippableFact]
    public void EveryStoredMaskValueOfTheCorpusIsRebuiltByteForByte()
    {
        var rebuilt = Directory.GetFiles(CorpusFolder(), "*.aep").Sum(AssertRebuildsEveryStoredValue);
        Assert.True(rebuilt >= 3, $"only {rebuilt} values rebuilt");
    }

    [SkippableFact]
    public void EveryStoredMaskValueOfThePrivateSetIsRebuiltByteForByte()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_PRIVATE_AEP not set");
        Assert.True(Directory.GetFiles(folder, "*.aep").Sum(AssertRebuildsEveryStoredValue) > 0);
    }

    // Every mask lists its feather, opacity and expansion, at their default when the file stores none, in After
    // Effects' order.
    [SkippableFact]
    public void EveryMaskListsItsProperties()
    {
        var masks = Masks(AepProject.Open(CorpusFile("masks.aep"))).ToList();

        Assert.NotEmpty(masks);
        Assert.All(masks, m => Assert.Equal(Editable, m.Properties.Select(p => p.MatchName).Where(Editable.Contains)));
        var unstored = masks.SelectMany(m => m.Properties).Where(p => p.ValueList is null && Editable.Contains(p.MatchName)).ToList();
        Assert.NotEmpty(unstored);
        Assert.All(unstored, p => Assert.Equal(p.MatchName switch { "ADBE Mask Feather" => [0.0, 0.0], "ADBE Mask Opacity" => [1.0], _ => [0.0] }, p.Value!));
        // Named and numbered as a stored one is, so neither changes once its record is written.
        Assert.All(masks.SelectMany(m => m.Properties), p => Assert.Equal(p.MatchName, p.Name));
        Assert.All(masks, m => Assert.Equal(Enumerable.Range(1, m.Properties.Count).Select(i => (uint)i), m.Properties.Select(p => p.Index)));
    }

    // Each property at its default has its own default: changing one's array changes no other mask's, in this
    // project or the next one read.
    [SkippableFact]
    public void DefaultsAreNotShared()
    {
        var opacities = Masks(AepProject.Open(CorpusFile("masks.aep"))).Select(m => Property(m, "ADBE Mask Opacity")).Where(p => p.ValueList is null).ToList();
        Assert.True(opacities.Count >= 2);

        ((double[])opacities[0].Value!)[0] = 0.25;

        Assert.Equal([1.0], opacities[1].Value!);
        Assert.All(Masks(AepProject.Open(CorpusFile("masks.aep"))).Select(m => Property(m, "ADBE Mask Opacity")).Where(p => p.ValueList is null),
            p => Assert.Equal([1.0], p.Value!));
    }

    private static bool Unlinked(AepProperty feather) => (feather.ValueList!.FindByType("tdsb")!.GetBytes()[2] & 0x20) != 0;

    // A feather given two different values, by a value or a key, is marked unlinked, as After Effects marks every such
    // feather; equal values leave it linked, and making them equal later keeps the mark.
    [SkippableFact]
    public void AFeatherWithTwoDifferentValuesIsUnlinked()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var feathers = Masks(project).Select(m => Property(m, "ADBE Mask Feather")).Where(p => p.ValueList is null).Take(4).ToList();
        Assert.Equal(4, feathers.Count);

        feathers[0].SetValue(12, 4);
        feathers[1].SetValue(5, 5);
        feathers[2].AddKeyframe(0, 12, 4);
        feathers[3].AddKeyframe(0, 5, 5);
        feathers[3].AddKeyframe(1, 5, 5);

        Assert.True(Unlinked(feathers[0]));
        Assert.False(Unlinked(feathers[1]));
        Assert.True(Unlinked(feathers[2]));
        Assert.False(Unlinked(feathers[3]));

        feathers[3].Keyframes[1].SetValue(5, 9);
        feathers[1].SetValue(6, 2);
        feathers[0].SetValue(3, 3);
        Assert.True(Unlinked(feathers[3]));
        Assert.True(Unlinked(feathers[1]));
        Assert.True(Unlinked(feathers[0]));
        Assert.All(feathers, f => Assert.True(Unlinked(Masks(Reopen(project)).Select(m => Property(m, "ADBE Mask Feather")).ElementAt(Masks(project).ToList().FindIndex(m => m.Properties.Contains(f))))));
    }

    // A mask that stores no record at all (only an EffectCraft file of the corpus has one: After Effects always stores
    // the path) gives no time scale: every edit that would add a record is refused and writes nothing.
    [SkippableFact]
    public void AMaskWithNoRecordIsRefused()
    {
        var refused = 0;
        foreach (var file in Directory.GetFiles(CorpusFolder(), "*.aep"))
        {
            var project = AepProject.Open(file);
            var original = Saved(project);
            foreach (var property in Masks(project).Where(m => m.Properties.All(p => p.ValueList is null && p.Path is null)).SelectMany(m => m.Properties))
            {
                var value = property.Value!.Select(_ => 0.5).ToArray();
                Assert.Throws<InvalidOperationException>(() => property.SetValue(value));
                Assert.Throws<InvalidOperationException>(() => property.AddKeyframe(0, value));
                Assert.Throws<InvalidOperationException>(() => property.SetExpression("value"));
                Assert.True(property.IsMaskDefault);
                refused++;
            }
            Assert.Equal(original, Saved(project));
        }
        Assert.True(refused > 0, "no mask without a record");
    }

    // A first key on a property at its default takes the layer's time base when the mask's other record stores none
    // (a time scale of 0), as a stored property's first key does.
    [SkippableFact]
    public void AFirstKeyTakesTheLayersTimeBaseWhenTheMaskStoresNone()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var mask = Masks(project).First(m => Property(m, "ADBE Mask Opacity").ValueList is null && m.Shape?.MetadataList?.FindByType("tdb4") is not null);
        var tdb4 = mask.Shape!.MetadataList!.FindByType("tdb4")!;
        var zeroed = tdb4.GetBytes().ToArray();
        zeroed.AsSpan(12, 4).Clear();
        tdb4.SetBytes(zeroed);
        var opacity = Property(mask, "ADBE Mask Opacity");

        var key = opacity.AddKeyframe(1, 0.5);

        Assert.Equal(opacity.LayerTimeBase, key.TimeBase);
        Assert.Equal(1, key.Time, 6);
    }

    // A mask that stores none of the three takes all of them, reads them at once and after saving, and the values
    // go where After Effects keeps them (the rebuild tests check the bytes).
    [SkippableFact]
    public void AMaskAtItsDefaultsTakesNewValues()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var index = Masks(project).ToList().FindIndex(m => Editable.All(e => Property(m, e).ValueList is null));
        Assert.True(index >= 0, "no mask at its defaults");
        var mask = Masks(project).ElementAt(index);

        Property(mask, "ADBE Mask Offset").SetValue(-6);
        Property(mask, "ADBE Mask Feather").SetValue(12, 4);
        Property(mask, "ADBE Mask Opacity").SetValue(0.5);

        Assert.Equal([12, 4], mask.Feather);
        Assert.Equal(0.5, mask.Opacity);
        Assert.Equal(-6, mask.Expansion);
        var reread = Masks(Reopen(project)).ElementAt(index);
        Assert.Equal([12, 4], reread.Feather);
        Assert.Equal(0.5, reread.Opacity);
        Assert.Equal(-6, reread.Expansion);
        Assert.All(Editable, e => Assert.NotNull(Property(reread, e).ValueList));
    }

    // Every stored static value takes a new one and gives the file back when set back.
    private static int EditEveryStoredValue(string file)
    {
        var project = AepProject.Open(file);
        var original = Saved(project);
        var properties = StoredStaticValues(project);
        var before = properties.Select(p => p.Value!.ToArray()).ToList();

        foreach (var property in properties)
            property.SetValue(property.Value!.Select(v => v == 0.25 ? 0.5 : 0.25).ToArray());
        var reread = StoredStaticValues(AepProject.FromStream(new MemoryStream(Saved(project))));
        Assert.Equal(properties.Select(p => p.Value!.ToArray()), reread.Select(p => p.Value!.ToArray()));

        for (var i = 0; i < properties.Count; i++)
            properties[i].SetValue(before[i]);
        Assert.Equal(original, Saved(project));
        return properties.Count;
    }

    [SkippableFact]
    public void EveryStoredMaskValueTakesANewOne()
    {
        var corpus = Directory.GetFiles(CorpusFolder(), "*.aep").Sum(EditEveryStoredValue);
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP");
        var priv = string.IsNullOrEmpty(folder) || !Directory.Exists(folder) ? 0 : Directory.GetFiles(folder, "*.aep").Sum(EditEveryStoredValue);
        Assert.True(corpus + priv >= 3, $"only {corpus + priv} values");
    }

    // A key added to an opacity at its default first gets the record; removing the keys leaves the last one's value.
    [SkippableFact]
    public void AnOpacityAtItsDefaultTakesKeys()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var index = Masks(project).ToList().FindIndex(m => Property(m, "ADBE Mask Opacity").ValueList is null);
        var opacity = Property(Masks(project).ElementAt(index), "ADBE Mask Opacity");

        opacity.AddKeyframe(0, 0);
        opacity.AddKeyframe(1, 1);

        var reread = Property(Masks(Reopen(project)).ElementAt(index), "ADBE Mask Opacity");
        Assert.Equal(2, reread.KeyframeCount);
        Assert.Equal([0.0, 1.0], reread.Keyframes.Select(k => k.Time));

        opacity.RemoveKeyframe(opacity.Keyframes[1]);
        opacity.RemoveKeyframe(opacity.Keyframes[0]);
        Assert.Equal(0, Masks(Reopen(project)).ElementAt(index).Opacity);
    }

    // An expression added to a feather at its default leaves the default in its new record.
    [SkippableFact]
    public void AFeatherAtItsDefaultTakesAnExpression()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var index = Masks(project).ToList().FindIndex(m => Property(m, "ADBE Mask Feather").ValueList is null);
        var feather = Property(Masks(project).ElementAt(index), "ADBE Mask Feather");

        feather.SetExpression("[10, 10]");

        var reread = Property(Masks(Reopen(project)).ElementAt(index), "ADBE Mask Feather");
        Assert.Equal("[10, 10]", reread.Expression);
        Assert.Equal([0.0, 0.0], reread.Value!);
    }

    [SkippableTheory]
    [InlineData("ADBE Mask Feather", new[] { 1.0 })]
    [InlineData("ADBE Mask Opacity", new[] { 0.5, 0.5 })]
    [InlineData("ADBE Mask Offset", new[] { double.NaN })]
    public void AWrongValueAddsNoRecord(string matchName, double[] value)
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var original = Saved(project);
        var property = Masks(project).SelectMany(m => m.Properties).First(p => p.MatchName == matchName && p.ValueList is null);

        Assert.ThrowsAny<ArgumentException>(() => property.SetValue(value));

        Assert.Null(property.ValueList);
        Assert.Equal(original, Saved(project));
    }
}
