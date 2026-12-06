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

    // Only the colour's twelve bytes change: alpha before them and the name after them are kept. No corpus needed.
    [Fact]
    public void OnlyTheColourBytesChange()
    {
        var opti = Enumerable.Range(0, 282).Select(i => (byte)(i * 7 + 3)).ToArray();
        var solid = new AepItem
        {
            ItemType = ItemType.Footage,
            FootageType = FootageType.Solid,
            SolidOptions = new Rifx.RifxBlock { Type = "opti", Data = opti.ToArray(), Size = 282 },
        };

        solid.SetSolidColor(0.25, 0.5, 0.75);

        var written = solid.SolidOptions.GetBytes();
        Assert.Equal(opti[..14], written[..14]);
        Assert.Equal(opti[26..], written[26..]);
        Assert.Equal(0.5f, System.Buffers.Binary.BinaryPrimitives.ReadSingleBigEndian(written.AsSpan(18)));
        Assert.Equal([0.25, 0.5, 0.75], solid.SolidColor!);
    }

    // A rename and a recolour of the same solid, in either order, both reach the file (the name and colour share a
    // chunk, which a rename replaces).
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void ARenameAndARecolourBothStay(bool renameFirst)
    {
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var solid = Solids(project).First();

        if (renameFirst)
            solid.Rename("Backdrop");
        solid.SetSolidColor(0.25, 0.5, 0.75);
        if (!renameFirst)
            solid.Rename("Backdrop");

        var reread = Solids(Reopen(project)).Single(s => s.Id == solid.Id);
        Assert.Equal([0.25, 0.5, 0.75], reread.SolidColor!);
        Assert.Equal("Backdrop", reread.Name);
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

    [SkippableFact]
    public void FootageThatIsNotASolidIsRefused()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var footage = project.Items.Values.First(i => i.ItemType == ItemType.Footage && i.FootageType != FootageType.Solid);
        var original = Saved(project);

        Assert.Throws<InvalidOperationException>(() => footage.SetSolidColor(1, 0, 0));
        Assert.Equal(original, Saved(project));
    }
}
