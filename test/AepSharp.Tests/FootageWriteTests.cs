using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using AepSharp.Footage;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// FootageSource writes a still's description into a footage item's <c>LIST:Pin</c> as After Effects does (py-aep's
/// file_format.md, AE 2026). The corpus round trip (D4) describes every stored still and writes it back: the bytes must
/// come out as After Effects wrote them, apart from what the plan changes on purpose.
/// </summary>
public class FootageWriteTests
{
    private static RifxBlock Block(string type, byte[] data) => new() { Type = type, Size = (uint)data.Length, Data = data };

    private static RifxBlock List(string identifier, params RifxBlock[] blocks)
    {
        var list = new RifxList { Identifier = identifier };
        list.Blocks.AddRange(blocks);
        return new RifxBlock { Type = "LIST", Data = list };
    }

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s);
    private static byte[] Ff() => Enumerable.Repeat((byte)0xFF, 16).ToArray();

    private static readonly byte[] SrgbId = Convert.FromHexString("1d3fda2edb4a89ab60a23c5f7c7d81dd");
    private const string AssignedSrgb = "{\"baseColorProfile\":{\"colorProfileData\":\"AAAA\",\"colorProfileName\":\"sRGB IEC61966-2.1\"},\"baseProfileType\":2}";

    // A movie's Pin as After Effects stores one (conformed, looped, fields separated, audio), with an assigned profile.
    internal static RifxList MoviePin(bool sequence = false)
    {
        var sspc = new byte[222];
        "XCEX"u8.CopyTo(sspc.AsSpan(0x16));
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x1E), 1920);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x22), 1080);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x26), 2631);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x2A), 24);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x32), 24);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x3A), 24 << 16);
        BinaryPrimitives.WriteInt16BigEndian(sspc.AsSpan(0x3E), 24);
        sspc[0x40] = sspc[0x41] = 1;
        sspc[0x49] = 3;
        sspc[0x4F] = 1;
        sspc[0x53] = 1;
        BinaryPrimitives.WriteUInt16BigEndian(sspc.AsSpan(0x60), 3);
        BinaryPrimitives.WriteUInt16BigEndian(sspc.AsSpan(0x62), 4);
        BinaryPrimitives.WriteUInt16BigEndian(sspc.AsSpan(0x64), 2);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x70), 0x08000801);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x76), 0xE6F40A1B);
        sspc[0x7D] = 0x0C;
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x7E), 3);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x88), 1);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x8C), 1);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x94), 25 << 16);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x98), 25 << 16);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0x9C), 8);
        BinaryPrimitives.WriteDoubleBigEndian(sspc.AsSpan(0xA0), 48000);
        if (sequence)
        {
            BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xA8), 2);
            BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xAC), 1);
            BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xB0), 3);
            BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xB4), 3);
            sspc[0xB8] = sspc[0xBA] = sspc[0xBB] = 1;
        }
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xBC), 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(0xC0), 0xFFFFFFFF);
        sspc[0xC7] = 1;
        sspc[0xC9] = 2;
        BinaryPrimitives.WriteUInt64BigEndian(sspc.AsSpan(0xCC), 123456);
        sspc[0xD4] = 1;
        var clrs = List("CLRS",
            Block("epid", Ff()), Block("apid", SrgbId), Block("linl", [2, 0, 0, 0]), Block("embp", [1]), Block("ipws", [0]),
            Block("prgb", [1]), Block("Mcsp", [1]), Block("Utf8", []), Block("ocsp", [1]), Block("Utf8", Utf8(AssignedSrgb)),
            Block("hdrm", [1]), Block("Utf8", Utf8("{}")));
        var blocks = new List<RifxBlock> { Block("sspc", sspc), Block("Utf8", Utf8("a layer")), List("Als2", Block("alas", Utf8("{}"))) };
        if (sequence)
            blocks.AddRange([Block("Utf8", Utf8("seq_")), Block("Utf8", Utf8(".png"))]);
        blocks.AddRange([Block("opti", new byte[58]), Block("pgui", new byte[16]), clrs,
            List("mnfo", Block("strt", new byte[8]), Block("drop", [1])), Block("Utf8", [])]);
        var pin = new RifxList { Identifier = "Pin " };
        pin.Blocks.AddRange(blocks);
        return pin;
    }

    private static byte[] Sspc(RifxList pin) => pin.FindByType("sspc")!.GetBytes();
    private static RifxList Clrs(RifxList pin) => (RifxList)pin.Blocks.Single(b => b.Data is RifxList { Identifier: "CLRS" }).Data;
    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));

    private static MediaInfo Jpeg(int width = 640, int height = 360) => new(MediaFormat.Jpeg) { Width = width, Height = height, Depth = 24 };

    [Fact]
    public void AStillOverAMovieIsDescribedAsAStill()
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(Jpeg(), dataSize: 5000, windowsPath: false);
        var s = Sspc(pin);

        Assert.Equal("ZPEG", Encoding.ASCII.GetString(s, 0x16, 4));
        Assert.Equal((640u, 360u), (U32(s, 0x1E), U32(s, 0x22)));
        Assert.Equal(0u, U32(s, 0x26));                  // no duration
        Assert.NotEqual(0u, U32(s, 0x2A));               // over a divisor that isn't 0
        Assert.Equal(600u, U32(s, 0x32));                // a still's time base
        Assert.Equal(0u, U32(s, 0x3A));                  // no native rate
        Assert.Equal(24, BinaryPrimitives.ReadInt16BigEndian(s.AsSpan(0x3E)));
        Assert.Equal((3, 0), (s[0x49], s[0x45] & 1));    // no alpha
        Assert.Equal(0, s[0x53]);                        // fields off
        Assert.Equal(0u, U32(s, 0x60) | BinaryPrimitives.ReadUInt16BigEndian(s.AsSpan(0x64)));
        Assert.Equal(0.0, BinaryPrimitives.ReadDoubleBigEndian(s.AsSpan(0xA0)));
        Assert.Equal(0x08000000u, U32(s, 0x70));         // media flag on (JPEG); missing and scripted bits off
        Assert.Equal(8u, U32(s, 0x9C));                  // media file
        Assert.Equal(0u, U32(s, 0x76));                  // unstamped: After Effects re-reads the file (D9)
        Assert.Equal(1u, U32(s, 0x7E));                  // loop reset (D11)
        Assert.Equal((0u, 0u), (U32(s, 0x94), U32(s, 0x98))); // conform reset (D11)
        Assert.Equal((1, 2), (s[0xC7], s[0xC9]));
        Assert.Equal(5000UL, BinaryPrimitives.ReadUInt64BigEndian(s.AsSpan(0xCC)));
        Assert.Equal(1, s[0xD4]);
        Assert.Equal(222, s.Length);
    }

    [Fact]
    public void AStillOverASequenceDropsTheSequenceChunksAndFields()
    {
        var pin = MoviePin(sequence: true);
        new FootageSource(pin).WriteStill(Jpeg(), 5000, false);
        var s = Sspc(pin);
        Assert.Equal(new string[] { "sspc", "Utf8", "LIST", "opti", "pgui", "LIST", "LIST", "Utf8" }, pin.Blocks.Select(b => b.Type));
        Assert.True(s.AsSpan(0xA8, 0x14).IndexOfAnyExcept((byte)0) < 0);
        Assert.Empty(pin.Blocks[1].GetBytes()); // no layer name
    }

    [Fact]
    public void TheOptiBlockIsEditedInPlace()
    {
        var pin = MoviePin();
        var opti = pin.FindByType("opti");
        new FootageSource(pin).WriteStill(Jpeg(), 0, false);
        Assert.Same(opti, pin.FindByType("opti"));
    }

    [Theory]
    [InlineData("Png", "png!", false)]
    [InlineData("Jpeg", "ZPEG", true)]
    [InlineData("Gif", "IMIO", true)]
    [InlineData("Bmp", "IMIO", true)]
    public void GenericRecordFormats(string formatName, string code, bool mediaFlag)
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(new MediaInfo(Enum.Parse<MediaFormat>(formatName)) { Width = 4, Height = 4, Depth = 32, HasAlpha = true }, 0, windowsPath: false);
        var opti = pin.FindByType("opti")!.GetBytes();
        Assert.Equal(58, opti.Length);
        Assert.Equal(code, Encoding.ASCII.GetString(opti, 0, 4));
        Assert.Equal((ushort)5, BinaryPrimitives.ReadUInt16BigEndian(opti.AsSpan(4)));
        Assert.Equal(58u, U32(opti, 6));
        Assert.Equal(new string(code.Reverse().ToArray()), Encoding.ASCII.GetString(opti, 0x1E, 4));
        Assert.Equal(0xFFFFFFFFu, U32(opti, 0x22));
        Assert.Equal((1u, 1u), (BinaryPrimitives.ReadUInt32LittleEndian(opti.AsSpan(0x2A)), BinaryPrimitives.ReadUInt32LittleEndian(opti.AsSpan(0x2E))));
        Assert.Equal(mediaFlag ? 0x08000000u : 0u, U32(Sspc(pin), 0x70));
        Assert.Equal((0, 0), (Sspc(pin)[0x49], Sspc(pin)[0x45] & 1)); // alpha, straight
    }

    [Fact]
    public void BmpAndGifOnAWindowsPathUseTheWindowsImporter()
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(new MediaInfo(MediaFormat.Gif) { Width = 4, Height = 4, Depth = 32, HasAlpha = true }, 0, windowsPath: true);
        Assert.Equal("STIL", Encoding.ASCII.GetString(Sspc(pin), 0x16, 4));
    }

    [Fact]
    public void TiffAndPhotoshopWriteTheirRecord()
    {
        var info = new MediaInfo(MediaFormat.Tiff) { Width = 300, Height = 200, Depth = 64, BitDepth = 16, HasAlpha = true, PixelChannels = 4, ColorMode = 3, LayerCount = 1 };
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(info, 0, false);
        var opti = pin.FindByType("opti")!.GetBytes();
        Assert.Equal(602, opti.Length);
        Assert.Equal("TIF ", Encoding.ASCII.GetString(opti, 0, 4));
        Assert.Equal((ushort)0x0109, BinaryPrimitives.ReadUInt16BigEndian(opti.AsSpan(4)));
        Assert.Equal(602u, U32(opti, 6));
        Assert.Equal(0xFFFFFFFFu, U32(opti, 0x0E));
        Assert.Equal(" FIT", Encoding.ASCII.GetString(opti, 0x12, 4));
        Assert.Equal((ushort)4, BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x1E)));
        Assert.Equal((200u, 300u), (BinaryPrimitives.ReadUInt32LittleEndian(opti.AsSpan(0x20)), BinaryPrimitives.ReadUInt32LittleEndian(opti.AsSpan(0x24))));
        Assert.Equal(((ushort)16, (ushort)3, (byte)1), (BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x28)), BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x2A)), opti[0x30]));
        // A TIFF caches its decoded pixels as the data size, not the file's.
        Assert.Equal(300L * 200 * 4 * 2, FootageSource.DataSize(info, fileLength: 99));
    }

    [Fact]
    public void TargaWritesThePluginEnvelope()
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(new MediaInfo(MediaFormat.Targa) { Width = 4, Height = 4, Depth = 24 }, 0, false);
        var opti = pin.FindByType("opti")!.GetBytes();
        Assert.Equal(30, opti.Length);
        Assert.Equal("TPIC", Encoding.ASCII.GetString(opti, 0, 4));
        Assert.Equal((ushort)0x2E, BinaryPrimitives.ReadUInt16BigEndian(opti.AsSpan(4)));
        Assert.Equal(4, opti[0x0A]);
    }

    [Fact]
    public void PhotoshopAspectIsStoredAsAFraction()
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(new MediaInfo(MediaFormat.Photoshop) { Width = 4, Height = 4, Depth = 24, PixelAspect = 4.0 / 3, PixelChannels = 3, ColorMode = 3 }, 0, false);
        Assert.Equal((4u, 3u), (U32(Sspc(pin), 0x88), U32(Sspc(pin), 0x8C)));
    }

    [Fact]
    public void AnEmbeddedProfileIsRecordedAndTheAssignedOneKept()
    {
        var icc = FakeIcc("My RGB");
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(Jpeg() with { IccProfile = icc }, 0, false);
        var clrs = Clrs(pin);
        Assert.Equal(IccId(icc), clrs.FindByType("epid")!.GetBytes());
        Assert.Equal(SrgbId, clrs.FindByType("apid")!.GetBytes()); // the assignment stays, as in After Effects' replace
        var types = clrs.Blocks.Select(b => b.Type).ToArray();
        Assert.Equal(new[] { "epid", "apid", "linl", "embp", "ipws", "prgb", "mcsp", "Utf8", "Mcsp", "Utf8", "ocsp", "Utf8", "hdrm", "Utf8" }, types);
        var envelope = Encoding.UTF8.GetString(clrs.Blocks[7].GetBytes());
        Assert.Equal($"{{\"baseColorProfile\":{{\"colorProfileData\":\"{Convert.ToBase64String(icc)}\",\"colorProfileName\":\"My RGB\"}},\"baseProfileType\":2}}", envelope);
        Assert.Equal(envelope, Encoding.UTF8.GetString(clrs.Blocks[9].GetBytes()));
        Assert.Equal(AssignedSrgb, Encoding.UTF8.GetString(clrs.Blocks[11].GetBytes()));

        // Replaced again by a file without a profile: the embedded records go, the assignment still stays.
        new FootageSource(pin).WriteStill(Jpeg(), 0, false);
        Assert.Equal(Ff(), clrs.FindByType("epid")!.GetBytes());
        Assert.DoesNotContain("mcsp", clrs.Blocks.Select(b => b.Type));
        Assert.Empty(clrs.Blocks[clrs.Blocks.FindIndex(b => b.Type == "Mcsp") + 1].GetBytes());
        Assert.Equal(SrgbId, clrs.FindByType("apid")!.GetBytes());
    }

    [Fact]
    public void ANameWithQuotesAndControlsIsEscapedAsAfterEffectsWritesJson()
    {
        var pin = MoviePin();
        new FootageSource(pin).WriteStill(Jpeg() with { IccProfile = FakeIcc("a \"b\"\\c\td") }, 0, false);
        Assert.Contains("\"colorProfileName\":\"a \\\"b\\\"\\\\c\\td\"", Encoding.UTF8.GetString(Clrs(pin).Blocks[7].GetBytes()));
    }

    [Fact]
    public void ASizeAfterEffectsCannotHoldIsRefusedAndNothingChanges()
    {
        var pin = MoviePin();
        var before = pin.Blocks.Select(b => b.Data is byte[] d ? d.ToArray() : null).ToArray();
        Assert.Throws<ArgumentOutOfRangeException>(() => new FootageSource(pin).WriteStill(Jpeg(32768, 10), 0, false));
        Assert.Equal(before, pin.Blocks.Select(b => b.Data is byte[] d ? d.ToArray() : null).ToArray());
        Assert.Equal(8, pin.Blocks.Count); // the chunk list is untouched as well
    }

    [Fact]
    public void APinWithoutItsChunksIsRefusedAndNothingChanges()
    {
        var pin = MoviePin();
        pin.Blocks.RemoveAll(b => b.Data is RifxList { Identifier: "CLRS" });
        var sspc = Sspc(pin).ToArray();
        Assert.Throws<InvalidOperationException>(() => new FootageSource(pin).WriteStill(Jpeg(), 0, false));
        Assert.Equal(sspc, Sspc(pin));
    }

    // ---- the corpus round trip (D4) ----

    public static IEnumerable<object[]> StillPins()
    {
        var folders = new[] { Environment.GetEnvironmentVariable("AEPSHARP_CORPUS"), Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP") };
        foreach (var folder in folders.Where(f => !string.IsNullOrEmpty(f) && Directory.Exists(f)))
            foreach (var file in Directory.EnumerateFiles(folder!, "*.aep").Order())
                yield return [file];
    }

    // Describe each still footage source the project stores and write it back: what After Effects wrote comes back
    // byte for byte, except the stamp (0 by design, D9), a PNG's record (the generic one py-aep measured; AE's own
    // 322-byte record isn't transplanted), a Targa record's per-save bytes, and the ID of a stored profile that doesn't hash to it (EffectCraft stores a
    // 252-byte sRGB stub under the real profile's ID; After Effects' ID is always the profile's own MD5).
    [SkippableFact]
    public void EveryStoredStillIsWrittenBackAsAfterEffectsWroteIt()
    {
        var files = StillPins().Select(o => (string)o[0]).ToList();
        Skip.If(files.Count == 0, "AEPSHARP_CORPUS and AEPSHARP_PRIVATE_AEP not set");
        var checkedPins = 0;
        foreach (var file in files)
        {
            RifxList tree;
            using (var stream = File.OpenRead(file))
                tree = RifxReader.FromStream(stream);
            foreach (var pin in Pins(tree))
            {
                var source = new FootageSource(pin);
                if (source.Describe() is not { } stored)
                    continue;
                var before = Snapshot(pin);
                source.WriteStill(stored.Info, stored.DataSize, stored.WindowsPath);
                var after = Snapshot(pin);
                Assert.Equal(before.Count, after.Count);
                for (var i = 0; i < before.Count; i++)
                {
                    var (type, expected) = before[i];
                    var actual = after[i].Bytes;
                    Assert.Equal(type, after[i].Type);
                    if (type == "sspc")
                    {
                        expected.AsSpan(0x76, 4).Clear();
                        Assert.True(expected.SequenceEqual(actual), $"{Path.GetFileName(file)}: sspc differs at 0x{Mismatch(expected, actual):X}");
                    }
                    else if (type == "opti" && stored.Info.Format == MediaFormat.Png)
                        Assert.Equal(58, actual.Length);
                    else if (type == "opti" && stored.Info.Format == MediaFormat.Targa)
                    {
                        // After Effects rewrites 0x0A and 0x16-0x1D on every save, with no meaning (py-aep).
                        foreach (var b in new[] { expected, actual })
                        {
                            b.AsSpan(0x0A, 4).Clear();
                            b.AsSpan(0x16, 8).Clear();
                        }
                        Assert.True(expected.SequenceEqual(actual), $"{Path.GetFileName(file)}: Targa opti differs");
                    }
                    else if (type == "epid" && stored.Info.IccProfile is { } icc && !IccId(icc).SequenceEqual(expected))
                        Assert.Equal(IccId(icc), actual); // a profile copy that doesn't hash to its stored ID wasn't written by After Effects
                    else
                        Assert.True(expected.SequenceEqual(actual), $"{Path.GetFileName(file)}: {type} #{i} differs");
                }
                checkedPins++;
            }
        }
        Assert.True(checkedPins > 0, "no still footage in the projects");
    }

    private static int Mismatch(byte[] a, byte[] b) => Enumerable.Range(0, Math.Min(a.Length, b.Length)).FirstOrDefault(i => a[i] != b[i], Math.Min(a.Length, b.Length));

    private static IEnumerable<RifxList> Pins(RifxList list)
    {
        foreach (var block in list.Blocks)
        {
            if (block.Data is not RifxList child)
                continue;
            if (child.Identifier == "Pin ")
                yield return child;
            else
                foreach (var pin in Pins(child))
                    yield return pin;
        }
    }

    // Every chunk of the Pin, lists flattened, in order.
    private static List<(string Type, byte[] Bytes)> Snapshot(RifxList list)
    {
        var out_ = new List<(string, byte[])>();
        foreach (var block in list.Blocks)
        {
            if (block.Data is RifxList child)
            {
                out_.Add(("LIST " + child.Identifier, []));
                out_.AddRange(Snapshot(child));
            }
            else
                out_.Add((block.Type, block.GetBytes().ToArray()));
        }
        return out_;
    }

    // ---- ICC helpers ----

    // A minimal ICC profile: header, one desc tag (ICC v2 textDescriptionType).
    private static byte[] FakeIcc(string description)
    {
        var text = Encoding.ASCII.GetBytes(description);
        var tagAt = 132 + 12;
        var profile = new byte[tagAt + 12 + text.Length + 1];
        BinaryPrimitives.WriteUInt32BigEndian(profile, (uint)profile.Length);
        "RGB "u8.CopyTo(profile.AsSpan(16));
        "acsp"u8.CopyTo(profile.AsSpan(36));
        profile[44] = 7; profile[64] = 9; profile[84] = 5; // flags, intent and ID, all left out of the ID
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(128), 1);
        "desc"u8.CopyTo(profile.AsSpan(132));
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(136), (uint)tagAt);
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(140), (uint)(12 + text.Length + 1));
        "desc"u8.CopyTo(profile.AsSpan(tagAt));
        BinaryPrimitives.WriteUInt32BigEndian(profile.AsSpan(tagAt + 8), (uint)(text.Length + 1));
        text.CopyTo(profile, tagAt + 12);
        return profile;
    }

    private static byte[] IccId(byte[] profile)
    {
        var b = profile.ToArray();
        b.AsSpan(44, 4).Clear();
        b.AsSpan(64, 4).Clear();
        b.AsSpan(84, 16).Clear();
        return MD5.HashData(b);
    }
}
