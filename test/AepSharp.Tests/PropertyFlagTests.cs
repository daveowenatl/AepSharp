namespace AepSharp.Tests;

/// <summary>
/// The property flags (<c>tdsb</c>): byte 2 bit 3 says a Position's dimensions are separated; byte 3 bit 1 is the
/// Timeline's hidden flag, set on a property that does not apply to its layer (py-aep's TdsbChunk, checked against
/// After Effects' <c>dimensionsSeparated</c> and <c>canSetExpression</c> in py-aep's samples).
/// </summary>
public class PropertyFlagTests
{
    private static string Corpus(string file)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, file);
        Skip.If(path is null || !File.Exists(path), "AEPSHARP_CORPUS not set");
        return path!;
    }

    private static AepProject Reopen(AepProject project)
    {
        using var output = new MemoryStream();
        project.Save(output);
        return AepProject.FromStream(new MemoryStream(output.ToArray()));
    }

    private static AepLayer Layer(AepProject project, string composition, string layer) =>
        project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == composition)
            .CompositionLayers.Single(l => l.Name == layer);

    // An ambient or environment light's Position does not apply, so After Effects hides it (tdsb 3); it is not
    // separated, and holds [0, 0, -1333.33] (EffectCraft's aep-format.md 3.4).
    [SkippableTheory]
    [InlineData("702-light-ambient-int50-color", "A")]
    [InlineData("704-light-environment-default", "E")]
    public void AHiddenPositionIsNotSeparated(string composition, string name)
    {
        var layer = Layer(AepProject.Open(Corpus("3d.aep")), composition, name);

        Assert.Equal([0, 0, 0, 3], layer.FindTransformProperty("ADBE Position")!.ValueList!.FindByType("tdsb")!.GetBytes());
        Assert.False(layer.PositionDimensionsSeparated);
        Assert.NotNull(layer.Position);
        Assert.Equal(-1333.33, layer.Position![2], 2);
    }

    // A separated leader as After Effects stores it (py-aep's transform_separated: 00 00 08 03), and the same flags
    // without the separation bit.
    [SkippableTheory]
    [InlineData(new byte[] { 0, 0, 8, 3 }, true)]
    [InlineData(new byte[] { 0, 0, 8, 1 }, true)]
    [InlineData(new byte[] { 0, 0, 0, 3 }, false)]
    public void SeparationIsReadFromTheLockByte(byte[] flags, bool separated)
    {
        var project = AepProject.Open(Corpus("3d.aep"));
        Layer(project, "702-light-ambient-int50-color", "A").FindTransformProperty("ADBE Position")!.ValueList!
            .FindByType("tdsb")!.SetBytes(flags);

        var layer = Layer(Reopen(project), "702-light-ambient-int50-color", "A");

        Assert.Equal(separated, layer.PositionDimensionsSeparated);
        Assert.Equal(separated, layer.Position is null);
    }
}
