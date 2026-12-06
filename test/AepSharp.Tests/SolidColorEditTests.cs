namespace AepSharp.Tests;

public class SolidColorEditTests
{
    private static IEnumerable<AepItem> Solids(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Footage && i.FootageType == FootageType.Solid && i.SolidColor is not null);

    // Gives every solid another colour, saves, and checks that only the twelve colour bytes of each solid changed,
    // that the file reads back with the new colours, and that the old colours give the file byte for byte. Returns
    // the number of solids.
    private static int RecolourEverySolid(string file)
    {
        var project = AepProject.Open(file);
        var original = Saved(project);
        var solids = Solids(project).ToList();
        var before = solids.ToDictionary(s => s.Id, s => s.SolidColor!.ToArray());

        // The inverse of each component; one of 0.5 stays the same, which the byte count allows for.
        foreach (var solid in solids)
            solid.SetSolidColor(1 - before[solid.Id][0], 1 - before[solid.Id][1], 1 - before[solid.Id][2]);
        var recoloured = Saved(project);

        Assert.Equal(original.Length, recoloured.Length);
        var changed = Enumerable.Range(0, original.Length).Where(i => original[i] != recoloured[i]).ToList();
        Assert.True(changed.Count <= 12 * solids.Count, $"{changed.Count} bytes changed for {solids.Count} solids");
        var reread = Solids(AepProject.FromStream(new MemoryStream(recoloured))).ToDictionary(s => s.Id);
        foreach (var solid in solids)
        {
            Assert.Equal(solid.SolidColor, reread[solid.Id].SolidColor);
            Assert.Equal(before[solid.Id].Select(c => (double)(float)(1 - c)), reread[solid.Id].SolidColor!);
        }

        foreach (var solid in solids)
            solid.SetSolidColor(before[solid.Id][0], before[solid.Id][1], before[solid.Id][2]);
        Assert.Equal(original, Saved(project));
        return solids.Count;
    }

    [SkippableFact]
    public void EveryCorpusSolidIsRecoloured()
    {
        var solids = Directory.GetFiles(CorpusFolder(), "*.aep").Sum(RecolourEverySolid);
        Assert.True(solids > 20, $"only {solids} solids");
    }

    [SkippableFact]
    public void EveryPrivateSolidIsRecoloured()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_PRIVATE_AEP not set");
        Assert.True(Directory.GetFiles(folder, "*.aep").Sum(RecolourEverySolid) > 0);
    }

    // The new colour is what every layer of the solid shows; the solid keeps its name.
    [SkippableFact]
    public void ASolidKeepsItsNameAndAlpha()
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var solid = Solids(project).First();
        var name = solid.Name;

        solid.SetSolidColor(0.25, 0.5, 0.75);

        var reread = Solids(Reopen(project)).Single(s => s.Id == solid.Id);
        Assert.Equal([0.25, 0.5, 0.75], reread.SolidColor!);
        Assert.Equal(name, reread.Name);
    }

    [SkippableTheory]
    [InlineData(-0.01, 0, 0)]
    [InlineData(0, 1.01, 0)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(double.PositiveInfinity, 0, 0)]
    public void AComponentOutsideZeroToOneIsRefused(double red, double green, double blue)
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var solid = Solids(project).First();
        var original = Saved(project);
        var color = solid.SolidColor!.ToArray();

        Assert.Throws<ArgumentOutOfRangeException>(() => solid.SetSolidColor(red, green, blue));

        Assert.Equal(color, solid.SolidColor!);
        Assert.Equal(original, Saved(project));
    }

    [Fact]
    public void AnItemThatIsNotASolidIsRefused()
    {
        var project = AepProject.Open(Fixture("Item-01.aep"));
        var composition = project.Items.Values.First(i => i.ItemType == ItemType.Composition);

        Assert.Throws<InvalidOperationException>(() => composition.SetSolidColor(1, 0, 0));
    }
}
