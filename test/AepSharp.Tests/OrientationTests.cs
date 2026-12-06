namespace AepSharp.Tests;

/// <summary>
/// A 3D layer's Orientation is read from its <c>otst</c> list (an <c>otda</c> per value, the static value repeated
/// little-endian in the <c>cdat</c>), and a static one is set in both.
/// </summary>
public class OrientationTests
{
    private static IEnumerable<AepProperty> Orientations(AepProject project) =>
        Layers(project).Where(l => l.Transform is not null)
            .SelectMany(l => l.Transform!.Properties).Where(p => p.MatchName == "ADBE Orientation");

    private static AepProperty Static(AepProject project) =>
        Orientations(project).First(p => p.KeyframeCount == 0 && p.Value!.Any(v => v != 0));

    private static AepProperty Keyed(AepProject project) => Orientations(project).First(p => p.KeyframeCount > 0);

    // EffectCraft's cases 488 (Orientation [10, 20, 30]) and 703 (keys [0, 0, 0] at 0 s, [10, 20, 30] at 2 s).
    [SkippableFact]
    public void TheValuesAreReadFromTheOrientationList()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));

        var fixedOrientation = Static(project);
        Assert.Equal([10.0, 20, 30], fixedOrientation.Value);
        Assert.Equal(3, fixedOrientation.Dimensions);

        var keyed = Keyed(project);
        Assert.Null(keyed.Value);
        Assert.Equal([0.0, 2], keyed.Keyframes.Select(k => k.Time));
        Assert.Equal([0.0, 0, 0], keyed.Keyframes[0].Value);
        Assert.Equal([10.0, 20, 30], keyed.Keyframes[1].Value);
    }

    // Every Orientation of the corpus and a private set reads a value, and passing it back leaves the file.
    [SkippableFact]
    public void EveryStaticOrientationReadsAValueAndAValuePassedBackChangesNothing()
    {
        var read = 0;
        foreach (var file in CorpusAndPrivateFiles())
        {
            var original = File.ReadAllBytes(file);
            var project = AepProject.FromStream(new MemoryStream(original));
            foreach (var orientation in Orientations(project).Where(p => p.KeyframeCount == 0))
            {
                Assert.Equal(3, orientation.Value!.Count);
                if (!orientation.IsIgnored)
                    orientation.SetValue(orientation.Value.ToArray());
                read++;
            }
            Assert.Equal(original, Saved(project));
        }
        Assert.True(read > 0);
    }

    [SkippableFact]
    public void AStaticValueIsWrittenToTheListAndTheValueRecord()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));
        var orientation = Static(project);

        orientation.SetValue(45, 90.5, 359);

        var reread = Static(Reopen(project));
        Assert.Equal([45.0, 90.5, 359], reread.Value);
        var cdat = reread.OrientationList!.SublistFind("tdbs")!.FindByType("cdat")!.GetBytes();
        Assert.Equal([45.0, 90.5, 359], Enumerable.Range(0, 3).Select(i => BitConverter.ToDouble(cdat, i * 8)));
    }

    // A changed Orientation still at its default (all zeros, tdsb 3) is marked written.
    [SkippableFact]
    public void AChangedDefaultIsMarkedWritten()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));
        var index = Orientations(project).ToList().FindIndex(p => p.KeyframeCount == 0 && p.Value!.All(v => v == 0) && !p.IsIgnored);
        Assert.True(index >= 0);

        Orientations(project).ElementAt(index).SetValue(0, 0, 15);

        var reread = Orientations(Reopen(project)).ElementAt(index);
        Assert.Equal([0.0, 0, 15], reread.Value);
        Assert.Equal(0, reread.MetadataList!.FindByType("tdsb")!.GetBytes()[3] & 2);
    }

    [SkippableFact]
    public void KeysAreRefused()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));
        var keyed = Keyed(project);
        var before = Saved(project);

        Assert.Throws<InvalidOperationException>(() => keyed.Keyframes[1].SetValue(1, 2, 3));
        Assert.Throws<InvalidOperationException>(() => keyed.Keyframes[1].SetTime(1));
        Assert.Throws<InvalidOperationException>(() => keyed.RemoveKeyframe(keyed.Keyframes[1]));
        Assert.Throws<InvalidOperationException>(() => Static(project).AddKeyframe(1, [1, 2, 3]));
        Assert.Throws<InvalidOperationException>(() => keyed.SetValue(1, 2, 3));
        Assert.Equal(before, Saved(project));
    }

    [SkippableFact]
    public void AValueOfAnotherShapeIsRefused()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));
        var before = Saved(project);

        Assert.ThrowsAny<ArgumentException>(() => Static(project).SetValue(1, 2));
        Assert.ThrowsAny<ArgumentException>(() => Static(project).SetValue(1, double.NaN, 3));
        Assert.Equal(before, Saved(project));
    }

    // Its expression is in its tdbs, as any property's.
    [SkippableFact]
    public void AnExpressionIsAddedAndRemoved()
    {
        var original = File.ReadAllBytes(CorpusFile("3d.aep"));
        var project = AepProject.FromStream(new MemoryStream(original));

        Static(project).SetExpression("[0, 0, time * 10]");
        Assert.Equal("[0, 0, time * 10]", Static(Reopen(project)).Expression);

        Static(project).SetExpression(null);
        Assert.Equal(original, Saved(project));
    }
}
