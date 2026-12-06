using AepSharp.Rifx;
using Xunit.Abstractions;

namespace AepSharp.Tests;

public class RifxStructureTests(ITestOutputHelper output)
{
    private static string Temp(byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"trial-rifx-{Guid.NewGuid():N}.aep");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void AFileDiffedWithItselfHasNoDifferences() =>
        Assert.Empty(RifxStructure.Diff(Fixture("Property-01.aep"), Fixture("Property-01.aep")));

    [Fact]
    public void OneChangedPayloadByteIsOneDifferenceAtItsPath()
    {
        var root = RifxReader.FromStream(File.OpenRead(Fixture("Property-01.aep")));
        var leaf = root.Blocks.First(b => b.Data is byte[] { Length: > 0 });
        var bytes = (byte[])leaf.Data;
        bytes[0] ^= 0xFF;
        leaf.SetBytes(bytes);
        var copy = Temp(RifxWriter.ToBytes(root));
        try
        {
            var difference = Assert.Single(RifxStructure.Diff(Fixture("Property-01.aep"), copy));
            Assert.Equal(("payload", $"{leaf.Type}[0]"), (difference.Kind, difference.ChunkPath));
        }
        finally { File.Delete(copy); }
    }

    private static RifxList ReadFixture(string name)
    {
        using var stream = File.OpenRead(Fixture(name));
        return RifxReader.FromStream(stream);
    }

    private static IReadOnlyList<StructureDifference> DiffWithChanged(string name, Action<RifxList> change)
    {
        var root = ReadFixture(name);
        change(root);
        var copy = Temp(RifxWriter.ToBytes(root));
        try { return RifxStructure.Diff(Fixture(name), copy); }
        finally { File.Delete(copy); }
    }

    // A writer that keeps every chunk but moves one past a sibling of another type changes what pairs with what
    // (a match name and its group): that is a difference.
    [Fact]
    public void SwappedSiblingsOfDifferentTypesAreAnOrderDifference()
    {
        var found = DiffWithChanged("Property-01.aep", root =>
        {
            var list = FirstListWithAdjacentTypes(root);
            var i = Enumerable.Range(0, list.Blocks.Count - 1).First(j => Key(list.Blocks[j]) != Key(list.Blocks[j + 1]));
            (list.Blocks[i], list.Blocks[i + 1]) = (list.Blocks[i + 1], list.Blocks[i]);
        });
        Assert.Equal("order", Assert.Single(found).Kind);
    }

    private static string Key(RifxBlock b) => b.Data is RifxList l ? "LIST:" + l.Identifier : b.Type;

    private static RifxList FirstListWithAdjacentTypes(RifxList list)
    {
        if (list.RawPayload is null && list.Blocks.Count > 1 && list.Blocks.Zip(list.Blocks.Skip(1)).Any(x => Key(x.First) != Key(x.Second)))
            return list;
        foreach (var child in list.Blocks.Select(b => b.Data).OfType<RifxList>())
            if (child.RawPayload is null && FirstListWithAdjacentTypesOrNull(child) is { } found) return found;
        throw new InvalidOperationException("no list with siblings of different types");
    }

    private static RifxList? FirstListWithAdjacentTypesOrNull(RifxList list)
    {
        try { return FirstListWithAdjacentTypes(list); } catch (InvalidOperationException) { return null; }
    }

    [Fact]
    public void ALostTrailerIsADifference()
    {
        var root = ReadFixture("Property-01.aep");
        var trailer = Temp(RifxWriter.ToBytes(root));
        root.TrailingBytes = [1, 2, 3];
        var withTrailer = Temp(RifxWriter.ToBytes(root));
        try { Assert.Equal("trailer", Assert.Single(RifxStructure.Diff(withTrailer, trailer)).Kind); }
        finally { File.Delete(trailer); File.Delete(withTrailer); }
    }

    // The writer keeps a pad byte as read; one that changes is a difference even though no payload did.
    [Fact]
    public void AChangedPadByteIsADifference()
    {
        static RifxBlock? Odd(RifxList list) =>
            list.Blocks.FirstOrDefault(b => b.Data is byte[] { Length: var n } && n % 2 == 1 && !b.MissingPad)
            ?? list.Blocks.Select(b => b.Data).OfType<RifxList>().Where(l => l.RawPayload is null).Select(Odd).FirstOrDefault(b => b is not null);
        var found = DiffWithChanged("Property-01.aep", root =>
        {
            var block = Odd(root) ?? throw new InvalidOperationException("no odd-sized chunk");
            block.PadByte = (byte)((block.PadByte ?? 0) ^ 0x55);
        });
        Assert.Equal("pad", Assert.Single(found).Kind);
    }

    [Fact]
    public void AChangedRootFormIsADifference() =>
        Assert.Equal("root", Assert.Single(DiffWithChanged("Property-01.aep", root => root.Identifier = "Egg?")).Kind);

    // A text edit rewrites the layer's text document (btdk, an opaque list; O10) and nothing else.
    [SkippableFact]
    public void ASourceTextEditChangesOnlyTheTextDocument()
    {
        var project = AepProject.Open(CorpusFile("text.aep"));
        TrialCatalogue.Layer(project, "113-text-Hello-size60-fillorange", 1).SetSourceText("Goodbye");
        var edited = Temp(Saved(project));
        try
        {
            var difference = Assert.Single(RifxStructure.Diff(CorpusFile("text.aep"), edited));
            Assert.Equal("payload", difference.Kind);
            Assert.EndsWith("LIST:btdk[0]", difference.ChunkPath);
        }
        finally { File.Delete(edited); }
    }

    // EffectCraft's exporter against the original: printed, and recorded in the trial plan as its baseline (R5, D6).
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void EffectCraftsExportOfAnUneditedFile()
    {
        var input = CorpusFile("masks.aep");
        var exported = Path.Combine(Path.GetTempPath(), $"trial-rifx-{Guid.NewGuid():N}.aep");
        var baseline = Path.Combine(Path.GetTempPath(), $"trial-rifx-{Guid.NewGuid():N}.aep");
        try
        {
            Assert.True(Phase3Capability.Run(input, exported, baseline, "add-composition", "", 0).Ok);
            var differences = RifxStructure.Diff(input, baseline);
            output.WriteLine($"{differences.Count} differences");
            foreach (var group in differences.GroupBy(d => (d.Kind, Chunk: RifxStructure.LastChunk(d.ChunkPath))).OrderByDescending(g => g.Count()))
                output.WriteLine($"{group.Count(),6} {group.Key.Kind} {group.Key.Chunk}");
            Assert.NotEmpty(differences);   // an exporter that matched byte for byte would make this baseline moot
        }
        finally
        {
            File.Delete(exported);
            File.Delete(baseline);
        }
    }
}
