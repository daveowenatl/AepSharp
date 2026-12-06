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
