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
        // Refused as any animated property's value is.
        Assert.Throws<InvalidOperationException>(() => keyed.SetValue(1, 2, 3));
        Assert.Equal(before, Saved(project));
    }

    // After Effects interpolates keyed Orientation as one rotation, along the shortest arc, not angle by angle: the values
    // it read back for EffectCraft's cases 703 and 802 (linear keys, 1e-3 degrees).
    [SkippableTheory]
    [InlineData(0.5, 3.4341, 4.4691, 7.7129)]
    [InlineData(1.0, 6.2643, 9.3531, 15.2190)]
    [InlineData(1.5, 8.4650, 14.5598, 22.6095)]
    public void BetweenKeysTheRotationMovesAlongTheShortestArc(double time, double x, double y, double z)
    {
        var keyed = Keyed(AepProject.Open(CorpusFile("3d.aep")));

        AssertNear([x, y, z], keyed.ValueAtTime(time)!, 1e-3);
        Assert.Equal([0.0, 0, 0], keyed.ValueAtTime(0));
        Assert.Equal([10.0, 20, 30], keyed.ValueAtTime(2));
    }

    // The other read-backs: a larger rotation, and the shortest way round written in [0, 360).
    [SkippableTheory]
    [InlineData(60, 80, 40, 0.5, 30.6186, 35.7617, 28.4317, 1e-3)]
    [InlineData(60, 80, 40, 0.25, 16.9201, 16.0688, 16.0629, 1e-3)]
    [InlineData(0, 0, 270, 0.5, 0, 0, 315, 1e-9)]
    [InlineData(0, 0, 270, 0.25, 0, 0, 337.5, 1e-9)]
    [InlineData(350, 0, 0, 0.5, 355, 0, 0, 1e-9)]
    [InlineData(0, 0, 720, 0.5, 0, 0, 0, 1e-9)]
    public void TheShortestArcIsTakenFromTheFirstKey(double bx, double by, double bz, double fraction, double x, double y, double z, double tolerance)
    {
        var keyed = Keyed(AepProject.Open(CorpusFile("3d.aep")));
        keyed.Keyframes[1].Value = [bx, by, bz];

        AssertNear([x, y, z], keyed.ValueAtTime(2 * fraction)!, tolerance);
    }

    private static void AssertNear(double[] expected, IReadOnlyList<double> actual, double tolerance) =>
        Assert.True(expected.Zip(actual).All(p => Math.Abs(p.First - p.Second) <= tolerance), $"[{string.Join(", ", actual)}]");

    // A keyed Orientation's expression is in its tdbs beside the key records, as a static one's.
    [SkippableFact]
    public void AKeyedOrientationsExpressionIsAddedAndRemoved()
    {
        var original = File.ReadAllBytes(CorpusFile("3d.aep"));
        var project = AepProject.FromStream(new MemoryStream(original));

        Keyed(project).SetExpression("value");
        Assert.Equal("value", Keyed(Reopen(project)).Expression);

        Keyed(project).SetExpression(null);
        Assert.Equal(original, Saved(project));
    }

    // An otst without its single value reads none, and refuses one rather than write half of it.
    [SkippableFact]
    public void WithoutItsValueAStaticOrientationReadsNoneAndRefusesOne()
    {
        var project = AepProject.Open(CorpusFile("3d.aep"));
        var orientation = Static(project);
        var otky = orientation.OrientationList!.SublistFind("otky")!;
        otky.Blocks.RemoveAll(b => b.Type == "otda");
        Orientation.Apply(orientation, orientation.OrientationList);

        Assert.Null(orientation.Value);
        Assert.Throws<InvalidOperationException>(() => orientation.SetValue(1, 2, 3));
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
