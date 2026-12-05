using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// Damaged input must fail in the documented way: <see cref="AepProject.FromStream"/> either returns
/// a project or throws <see cref="InvalidDataException"/> / <see cref="EndOfStreamException"/>, never
/// anything else, and never allocates from a size the file merely claims. The recipe (cuts across
/// the file, seeded bit flips, runs of 0x00 / 0xFF) follows EffectCraft's
/// <c>crates/aep/tests/it/import/robustness.rs</c>. Runs over the committed fixtures, and over the
/// EffectCraft corpus too when <c>AEPSHARP_CORPUS</c> is set.
/// </summary>
public class FuzzRobustnessTests
{
    public static TheoryData<string> Fixtures()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles("data", "*.aep").Order())
            data.Add(file);
        return data;
    }

    private static void AssertFailsCleanly(byte[] bytes, string what)
    {
        try
        {
            using var stream = new MemoryStream(bytes, writable: false);
            AepProject.FromStream(stream);
        }
        catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
        {
        }
        catch (Exception ex)
        {
            Assert.Fail($"{what}: {ex.GetType().Name}: {ex.Message}\n{ex.StackTrace}");
        }
    }

    private static IEnumerable<int> Cuts(int length)
    {
        for (var i = 1; i <= 40; i++)
            yield return (int)((long)length * i / 41);
        foreach (var n in new[] { length - 1, length - 2, 11, 12, 13, 100 })
            if (n > 0 && n < length)
                yield return n;
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void TruncatedFilesFailCleanly(string file)
    {
        var bytes = File.ReadAllBytes(file);
        foreach (var cut in Cuts(bytes.Length).Distinct())
            AssertFailsCleanly(bytes[..cut], $"{Path.GetFileName(file)} cut at {cut}");
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void FlippedBytesFailCleanly(string file)
    {
        var original = File.ReadAllBytes(file);
        var state = 0x9E3779B97F4A7C15UL ^ (ulong)original.Length;
        ulong Next()
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
            return state;
        }

        for (var round = 0; round < 40; round++)
        {
            var bytes = (byte[])original.Clone();
            var flips = 1 + (int)(Next() % 6);
            for (var f = 0; f < flips; f++)
                bytes[8 + (int)(Next() % (ulong)(bytes.Length - 8))] ^= (byte)(1 << (int)(Next() % 8));
            AssertFailsCleanly(bytes, $"{Path.GetFileName(file)} flip round {round}");

            // A run of 0xFF or 0x00 over (likely) a size field.
            bytes = (byte[])original.Clone();
            var start = 8 + (int)(Next() % (ulong)(bytes.Length - 8));
            var length = Math.Min(1 + (int)(Next() % 64), bytes.Length - start);
            bytes.AsSpan(start, length).Fill(round % 2 == 0 ? (byte)0xFF : (byte)0x00);
            AssertFailsCleanly(bytes, $"{Path.GetFileName(file)} run round {round} at {start}+{length}");
        }
    }

    [SkippableFact]
    public void CorpusFilesFailCleanlyWhenCut()
    {
        var folder = CorpusFolder();
        foreach (var file in Directory.GetFiles(folder, "*.aep").Order())
        {
            var bytes = File.ReadAllBytes(file);
            foreach (var cut in Cuts(bytes.Length).Distinct().Take(12))
                AssertFailsCleanly(bytes[..cut], $"{Path.GetFileName(file)} cut at {cut}");
        }
    }

    // ---- hostile structure ------------------------------------------------------

    private static byte[] Rifx(uint declaredSize, params byte[][] parts)
    {
        var body = parts.SelectMany(p => p).ToArray();
        var bytes = new byte[8 + body.Length];
        Encoding.ASCII.GetBytes("RIFX").CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), declaredSize);
        body.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] Chunk(string type, uint size)
    {
        var bytes = new byte[8];
        Encoding.ASCII.GetBytes(type).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), size);
        return bytes;
    }

    // A Utf8 string whose length field is near 2^32: adding the header's 8 bytes to it wrapped, so the length passed
    // the check and the read threw ArgumentOutOfRangeException. It is read as plain text instead.
    [Theory]
    [InlineData(0xFFFFFFF8u)]
    [InlineData(0xFFFFFFFFu)]
    public void AStringLengthNearTheLimitIsNotTrusted(uint length)
    {
        var data = new byte[11];
        Encoding.ASCII.GetBytes("Utf8").CopyTo(data, 0);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(4), length);
        "abc"u8.CopyTo(data.AsSpan(8));
        var block = new RifxBlock { Type = "Utf8", Data = data, Size = (uint)data.Length };

        Assert.EndsWith("abc", block.ToAsciiString());
    }

    [Fact]
    public void AHugeDeclaredSizeIsNotAllocated()
    {
        // 20 bytes that claim a 2 GB file and a 2 GB chunk: must fail on the missing bytes, not allocate.
        var bytes = Rifx(0x7FFF_FFF0, Encoding.ASCII.GetBytes("Egg!"), Chunk("nhed", 0x7FFF_FF00));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<EndOfStreamException>(() => RifxReader.FromStream(new MemoryStream(bytes)));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 16 << 20, "allocated from a declared size");
    }

    [Fact]
    public void AHugeOpaqueListIsNotAllocated()
    {
        var bytes = Rifx(0x7FFF_FFF0, Encoding.ASCII.GetBytes("Egg!"), Chunk("LIST", 0x7FFF_FF00), Encoding.ASCII.GetBytes("btdk"));
        var before = GC.GetAllocatedBytesForCurrentThread();

        Assert.Throws<EndOfStreamException>(() => RifxReader.FromStream(new MemoryStream(bytes)));
        Assert.True(GC.GetAllocatedBytesForCurrentThread() - before < 16 << 20, "allocated from a declared size");
    }

    [Fact]
    public void AListEndingInsideAChunkHeaderDoesNotRunIntoItsSiblings()
    {
        // The inner LIST declares 6 bytes: its id plus 2 bytes, too few for a chunk header. Reading must
        // stop at the list's end instead of wrapping the remaining length round to ~4 GB.
        var inner = Chunk("LIST", 6).Concat(Encoding.ASCII.GetBytes("tdgp")).Concat(new byte[] { 1, 2 }).ToArray();
        var sibling = Chunk("abcd", 2).Concat(new byte[] { 9, 9 }).ToArray();
        var bytes = Rifx((uint)(4 + inner.Length + sibling.Length), Encoding.ASCII.GetBytes("Egg!"), inner, sibling);

        var root = RifxReader.FromStream(new MemoryStream(bytes));

        Assert.Equal(2, root.Blocks.Count);
        Assert.Equal("abcd", root.Blocks[1].Type);
    }

    [Fact]
    public void DeepNestingFailsInsteadOfOverflowingTheStack()
    {
        // 100 000 nested LISTs, each 12 bytes deeper: recursion without a limit kills the process.
        const int depth = 100_000;
        var bytes = new byte[8 + 4 + depth * 12];
        Encoding.ASCII.GetBytes("RIFX").CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), (uint)(bytes.Length - 8));
        Encoding.ASCII.GetBytes("Egg!").CopyTo(bytes, 8);
        for (var i = 0; i < depth; i++)
        {
            var at = 12 + i * 12;
            Encoding.ASCII.GetBytes("LIST").CopyTo(bytes, at);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at + 4), (uint)(bytes.Length - at - 8));
            Encoding.ASCII.GetBytes("tdgp").CopyTo(bytes, at + 8);
        }

        Assert.Throws<InvalidDataException>(() => RifxReader.FromStream(new MemoryStream(bytes)));
    }

    [Fact]
    public void ANonEggFormIsRefused()
    {
        var bytes = Rifx(4, Encoding.ASCII.GetBytes("WAVE"));

        Assert.Throws<InvalidDataException>(() => AepProject.FromStream(new MemoryStream(bytes)));
    }
}
