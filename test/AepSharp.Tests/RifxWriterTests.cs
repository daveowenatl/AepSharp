using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// The writer must give back exactly the bytes it was read from (every committed fixture, and every
/// corpus file when <c>AEPSHARP_CORPUS</c> is set), and must recompute sizes when the tree changes.
/// </summary>
public class RifxWriterTests
{
    public static TheoryData<string> Fixtures()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles("data", "*.aep").Order())
            data.Add(file);
        return data;
    }

    private static byte[] RoundTrip(byte[] bytes) =>
        RifxWriter.ToBytes(RifxReader.FromStream(new MemoryStream(bytes, writable: false)));

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void FixtureWritesBackByteForByte(string file)
    {
        var bytes = File.ReadAllBytes(file);
        Assert.Equal(bytes, RoundTrip(bytes));
    }

    [SkippableFact]
    public void EveryCorpusFileWritesBackByteForByte()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");

        var files = Directory.GetFiles(folder, "*.aep");
        Assert.NotEmpty(files);
        var failed = files.Where(f => { var b = File.ReadAllBytes(f); return !b.AsSpan().SequenceEqual(RoundTrip(b)); }).ToList();
        Assert.Empty(failed);
    }

    [Fact]
    public void ChangedBlockSizesAreRecomputedUpTheTree()
    {
        var bytes = File.ReadAllBytes(Directory.GetFiles("data", "*.aep").Order().First());
        var root = RifxReader.FromStream(new MemoryStream(bytes));

        // Grow the first leaf block by three bytes (odd, so a pad byte appears too).
        var leaf = FirstLeaf(root)!;
        leaf.Data = leaf.GetBytes().Concat(new byte[] { 1, 2, 3 }).ToArray();
        leaf.PadByte = null;
        var written = RifxWriter.ToBytes(root);

        var reread = RifxReader.FromStream(new MemoryStream(written));
        Assert.Equal(leaf.GetBytes(), FirstLeaf(reread)!.GetBytes());
        var rootSize = BinaryPrimitives.ReadUInt32BigEndian(written.AsSpan(4));
        Assert.Equal(written.Length - 8 - (root.TrailingBytes?.Length ?? 0), (long)rootSize);
        Assert.Equal(RifxWriter.ToBytes(reread), written);
    }

    [Fact]
    public void BuiltTreeGetsPadBytesAndPlainIdentifiers()
    {
        var root = new RifxList { Identifier = "Egg!" };
        root.Blocks.Add(new RifxBlock { Type = "abc", Data = new byte[] { 9 } });
        var list = new RifxList { Identifier = "fold" };
        list.Blocks.Add(new RifxBlock { Type = "data", Data = new byte[] { 1, 2 } });
        root.Blocks.Add(new RifxBlock { Type = "LIST", Data = list });

        var bytes = RifxWriter.ToBytes(root);

        byte[] expected =
        [
            .. "RIFX"u8, 0, 0, 0, 0x24, .. "Egg!"u8,
            .. "abc "u8, 0, 0, 0, 1, 9, 0,
            .. "LIST"u8, 0, 0, 0, 0x0E, .. "fold"u8, .. "data"u8, 0, 0, 0, 2, 1, 2,
        ];
        Assert.Equal(expected, bytes);
        var reread = RifxReader.FromStream(new MemoryStream(bytes));
        Assert.Equal(bytes, RifxWriter.ToBytes(reread));
    }

    private static RifxBlock? FirstLeaf(RifxList list)
    {
        foreach (var block in list.Blocks)
        {
            if (block.IsAnomalous)
                continue;
            if (block.Data is RifxList sub)
            {
                if (sub.RawPayload is null && FirstLeaf(sub) is { } found)
                    return found;
            }
            else
                return block;
        }
        return null;
    }
}
