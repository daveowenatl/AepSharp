namespace AepSharp.Tests;

public class CatalogueTests
{
    public static TheoryData<string> CaseIds() => new(TrialCatalogue.All.Select(c => c.Id));

    // No EffectCraft: AepSharp reads its own edit back as the case expects.
    [SkippableTheory, MemberData(nameof(CaseIds))]
    public void AepSharpReadsBackEachCase(string id)
    {
        var c = TrialCatalogue.All.Single(x => x.Id == id);
        var project = AepProject.Open(CorpusFile(c.CorpusFile));
        c.Edit(project);
        var reopened = Reopen(project);
        Assert.Empty(TrialComparison.CompareCase(c, TrialComparison.SelfDump(reopened, c), reopened));
    }

    [SkippableTheory, MemberData(nameof(CaseIds)), Trait("Category", "EffectCraft")]
    public void EffectCraftReadsBackEachCase(string id)
    {
        var c = TrialCatalogue.All.Single(x => x.Id == id);
        var project = AepProject.Open(CorpusFile(c.CorpusFile));
        c.Edit(project);
        var path = Path.Combine(Path.GetTempPath(), $"trial-{Guid.NewGuid():N}.aep");
        project.Save(path);
        try
        {
            var dump = TrialDumpRunner.RunInEffectCraft(path, TrialComparison.SamplesOf(c));
            Assert.Empty(TrialComparison.Suppress(TrialComparison.CompareCase(c, dump, project), KnownDisagreement.LoadAll()));
        }
        finally { File.Delete(path); }
    }

    // The footage cases' PNG is a whole image After Effects can decode: each chunk's CRC holds, and the image data
    // inflates to one filtered row per line. A file left at the path by an earlier run is replaced.
    [Fact]
    public void TheFootageCasesUseADecodablePng()
    {
        var path = TrialCatalogue.Media(5, 3);
        File.WriteAllBytes(path, MediaProbeTests.Png(5, 3, 8, 2)); // the header-only fixture an earlier run wrote
        var png = File.ReadAllBytes(TrialCatalogue.Media(5, 3));
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 13, 10, 26, 10 }, png[..8]);
        var idat = new List<byte>();
        var types = new List<string>();
        for (var at = 8; at < png.Length;)
        {
            var length = (int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at));
            var typeAndBody = png.AsSpan(at + 4, 4 + length);
            Assert.Equal(BitwiseCrc(typeAndBody), System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length)));
            var type = System.Text.Encoding.ASCII.GetString(typeAndBody[..4]);
            types.Add(type);
            if (type == "IDAT") idat.AddRange(typeAndBody[4..].ToArray());
            at += 12 + length;
        }
        Assert.Equal(["IHDR", "IDAT", "IEND"], types);
        Assert.Equal(0xAE426082u, BitwiseCrc("IEND"u8)); // the CRC every PNG ends with
        using var z = new System.IO.Compression.ZLibStream(new MemoryStream([.. idat]), System.IO.Compression.CompressionMode.Decompress);
        using var rows = new MemoryStream();
        z.CopyTo(rows);
        Assert.Equal(3 * (1 + 5 * 3), rows.Length);
    }

    // CRC-32 as the PNG specification gives it, bit by bit (the catalogue's writer uses a table).
    private static uint BitwiseCrc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
        }
        return ~crc;
    }

    [Fact]
    public void APathMissingFromTheDumpIsAMismatchNotAPass()
    {
        var c = new TrialCase("t/absent", "x.aep", "t", _ => { },
            [new Observation("Comp 01", 1, "ADBE Transform Group/ADBE Nope", ObservationKind.Value, [1])]);
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        Assert.Equal("absent", Assert.Single(TrialComparison.CompareCase(c, dump)).Reason);
    }

    [Fact]
    public void AValueOutsideItsToleranceIsAMismatch()
    {
        var c = new TrialCase("t/value", "x.aep", "t", _ => { },
            [new Observation("Comp 01", 1, "ADBE Transform Group/ADBE Opacity", ObservationKind.Value, [99.9])]);
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        var mismatch = Assert.Single(TrialComparison.CompareCase(c, dump));
        Assert.Equal(("value", "[99.9]", "[100]"), (mismatch.Reason, mismatch.Expected, mismatch.Actual));
    }

    [Fact]
    public void CaseIdsAreUnique() =>
        Assert.Equal(TrialCatalogue.All.Count, TrialCatalogue.All.Select(c => c.Id).Distinct().Count());
}
