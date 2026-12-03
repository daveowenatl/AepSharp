using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// Regressions for the pre-landing review of the EffectCraft-survey stack (#11-#14, #16): each test
/// failed before its fix. Hostile-input cases must end in the documented exceptions or a correct tree.
/// </summary>
public class ReviewRegressionTests
{
    private static RifxList Xml(string xml) => AepxReader.FromStream(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    private static byte[] Header(string id, uint size)
    {
        var bytes = new byte[8];
        Encoding.ASCII.GetBytes(id).CopyTo(bytes, 0);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), size);
        return bytes;
    }

    private static byte[] Rifx(params byte[][] body)
    {
        var content = body.SelectMany(b => b).ToArray();
        return [.. Header("RIFX", (uint)(4 + content.Length)), .. "Egg!"u8, .. content];
    }

    // ---- D1: confirmed bugs ----

    [Fact]
    public async Task DuplicateXmpElementsDoNotHangTheReader()
    {
        var read = Task.Run(() => Xml("<AfterEffectsProject><ProjectXMPMetadata>one</ProjectXMPMetadata><ProjectXMPMetadata>two</ProjectXMPMetadata></AfterEffectsProject>"));

        Assert.True(await Task.WhenAny(read, Task.Delay(TimeSpan.FromSeconds(5))) == read, "reader hung on a second ProjectXMPMetadata");
        Assert.Equal("one", Encoding.UTF8.GetString((await read).TrailingBytes!));
    }

    [Fact]
    public void AListWhereExEnExpectsAStringFailsAsInvalidData()
    {
        var xml = "<AfterEffectsProject><ExEn><abcd/></ExEn></AfterEffectsProject>";

        Assert.Throws<InvalidDataException>(() => AepProject.FromStream(new MemoryStream(Encoding.UTF8.GetBytes(xml))));
    }

    [Fact]
    public void AListDeclaringFewerBytesThanItsIdIsKeptRawAndRoundTrips()
    {
        // LIST size 2 (shorter than its own 4-byte id), then a sibling that must survive intact.
        var bytes = Rifx([.. Header("LIST", 2), .. "AB"u8], [.. Header("test", 2), 7, 7]);

        var root = RifxReader.FromStream(new MemoryStream(bytes));

        Assert.Equal(["ANON", "test"], root.Blocks.Select(b => b.Type));
        Assert.Null(root.TrailingBytes);
        Assert.Equal(bytes, RifxWriter.ToBytes(root));
    }

    [Fact]
    public void NegativeDisplayStartTimeIsSigned()
    {
        var cdta = new byte[184];
        BinaryPrimitives.WriteInt32BigEndian(cdta.AsSpan(164), -1000);
        BinaryPrimitives.WriteUInt32BigEndian(cdta.AsSpan(168), 1000);
        var item = new AepItem();

        AepItem.ReadCompositionSettings(item, cdta, 30);

        Assert.Equal(-1.0, item.DisplayStartTime, 9);
    }

    private static AepPath Shape(int vertices, bool closed = true) => new()
    {
        Closed = closed,
        Bounds = new AepPathBounds(0, 0, 1, 1),
        Vertices = Enumerable.Range(0, vertices).Select(i => new AepPathPoint(i, i)).ToArray(),
        InTangents = new AepPathPoint[vertices],
        OutTangents = new AepPathPoint[vertices],
    };

    private static AepKeyframe Key(int seconds, AepPath? path, KeyframeInterpolation interpolation = KeyframeInterpolation.Linear) => new()
    {
        TimeUnits = seconds * 100,
        TimeBase = 100,
        InInterpolation = interpolation,
        OutInterpolation = interpolation,
        Path = path,
    };

    [Fact]
    public void PathAtAnInteriorKeyIsThatKeysPath()
    {
        var (a, b, c) = (Shape(3, closed: true), Shape(4, closed: false), Shape(4, closed: false));
        var prop = new AepProperty { Keyframes = [Key(0, a), Key(1, b), Key(2, c)] };

        Assert.Same(b, prop.PathAtTime(1.0));
    }

    [Fact]
    public void HeldPathKeepsTheEarlierKeysPathEvenWhenVertexCountsDiffer()
    {
        var (a, b) = (Shape(3), Shape(4));
        var prop = new AepProperty { Keyframes = [Key(0, a, KeyframeInterpolation.Hold), Key(1, b, KeyframeInterpolation.Hold)] };

        Assert.Same(a, prop.PathAtTime(0.5));
    }

    [Fact]
    public void ChunkThatLostItsPadGetsOneWhenASiblingFollows()
    {
        byte[] bytes = [.. "RIFX"u8, 0, 0, 0, 0x0D, .. "Egg!"u8, .. "abcd"u8, 0, 0, 0, 1, 7];
        var root = RifxReader.FromStream(new MemoryStream(bytes));
        Assert.True(root.Blocks[0].MissingPad);
        Assert.Equal(bytes, RifxWriter.ToBytes(root));

        root.Blocks.Add(new RifxBlock { Type = "next", Data = new byte[] { 1, 2 } });
        var reread = RifxReader.FromStream(new MemoryStream(RifxWriter.ToBytes(root)));

        Assert.Equal(["abcd", "next"], reread.Blocks.Select(b => b.Type));
        Assert.Equal(new byte[] { 1, 2 }, reread.Blocks[1].GetBytes());
    }

    private const string MinimalProject = "<AfterEffectsProject xmlns=\"http://www.adobe.com/products/aftereffects\"><head bdata=\"0a0b\"/></AfterEffectsProject>";

    [Fact]
    public void Utf16AepxIsReadAsXml()
    {
        var bytes = Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes(MinimalProject)).ToArray();

        var root = AepProject.ReadTree(new MemoryStream(bytes));

        Assert.Equal("head", root.Blocks.Single().Type);
    }

    [Fact]
    public void AepxAfterLongLeadingWhiteSpaceIsReadAsXml()
    {
        var root = AepProject.ReadTree(new MemoryStream(Encoding.UTF8.GetBytes(new string(' ', 200) + MinimalProject)));

        Assert.Equal("head", root.Blocks.Single().Type);
    }

    [Fact]
    public void AepxTextIsTakenAsWritten()
    {
        var root = Xml("<AfterEffectsProject><string>a\r\nb\rc&#x3;d</string></AfterEffectsProject>");

        Assert.Equal("a\r\nb\rc\u0003d", Encoding.UTF8.GetString(root.Blocks.Single().GetBytes()));
    }

    [Fact]
    public void ShortListThatLostItsPadGetsOneWhenASiblingFollows()
    {
        // A terminal LIST declaring 1 byte, with no pad before the container ends.
        var bytes = Rifx([.. Header("LIST", 1), (byte)'A']);
        var root = RifxReader.FromStream(new MemoryStream(bytes));
        Assert.Equal(bytes, RifxWriter.ToBytes(root));

        root.Blocks.Add(new RifxBlock { Type = "next", Data = new byte[] { 1, 2 } });
        var reread = RifxReader.FromStream(new MemoryStream(RifxWriter.ToBytes(root)));

        Assert.Equal(["ANON", "next"], reread.Blocks.Select(b => b.Type));
        Assert.Equal(new byte[] { 1, 2 }, reread.Blocks[1].GetBytes());
    }

    [Theory]
    [InlineData("<AfterEffectsProject/><!--ok--><other/>")]
    [InlineData("<AfterEffectsProject/>trailing")]
    public void ContentAfterTheRootFails(string xml) =>
        Assert.Throws<InvalidDataException>(() => Xml(xml));

    [Fact]
    public void CommentsAfterTheRootAreAllowed() =>
        Assert.Empty(Xml("<AfterEffectsProject/><!--ok--><?pi x?>\n").Blocks);

    // ---- D2: bounded memory on untrusted streams ----

    private sealed class NonSeekable(Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    // Endless 'X' bytes: anything that buffers the whole stream first never returns.
    private sealed class Endless : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) { buffer.AsSpan(offset, count).Fill((byte)'X'); return count; }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public void NonSeekableStreamsOpen()
    {
        using var file = File.OpenRead(Path.Combine("data", "Item-01.aep"));

        Assert.NotEmpty(AepProject.FromStream(new NonSeekable(file)).Items);
    }

    [Fact]
    public async Task BadMagicOnAnEndlessStreamFailsFast()
    {
        var open = Task.Run(() => AepProject.FromStream(new Endless()));

        Assert.True(await Task.WhenAny(open, Task.Delay(TimeSpan.FromSeconds(10))) == open, "FromStream buffered an endless stream");
        await Assert.ThrowsAsync<InvalidDataException>(() => open);
    }

    [Fact]
    public void AnOversizedTrailerIsRefused()
    {
        var container = File.ReadAllBytes(Path.Combine("data", "Item-01.aep"));
        var bytes = container.Concat(new byte[RifxReader.MaxTrailingBytes + 1]).ToArray();

        Assert.Throws<InvalidDataException>(() => RifxReader.FromStream(new MemoryStream(bytes)));
    }

    // ---- D4: edge branches ----

    [Fact]
    public void PathBetweenKeysWithDifferentVertexCountsIsNull()
    {
        var prop = new AepProperty { Keyframes = [Key(0, Shape(3)), Key(1, Shape(4))] };

        Assert.Null(prop.PathAtTime(0.5));
    }

    [Fact]
    public void PathFallsBackToTheStaticShapeWhenAKeyHasNone()
    {
        var still = Shape(3);
        var prop = new AepProperty { Path = still, Keyframes = [Key(0, Shape(3)), Key(1, null)] };

        Assert.Same(still, prop.PathAtTime(0.5));
    }

    [Fact]
    public void PathClampsOutsideItsKeys()
    {
        var (a, b) = (Shape(3), Shape(3));
        var prop = new AepProperty { Keyframes = [Key(1, a), Key(2, b)] };

        Assert.Same(a, prop.PathAtTime(0));
        Assert.Same(b, prop.PathAtTime(9));
    }

    [Fact]
    public void ListEndingInsideAChunkHeaderRoundTrips()
    {
        // The inner LIST holds its id plus 2 bytes, too few for a chunk header: kept as ANON.
        var bytes = Rifx([.. Header("LIST", 6), .. "tdgp"u8, 1, 2], [.. Header("abcd", 2), 9, 9]);

        Assert.Equal(bytes, RifxWriter.ToBytes(RifxReader.FromStream(new MemoryStream(bytes))));
    }

    [Theory]
    [InlineData("<AfterEffectsProject><numS><string>4294967296</string></numS></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><numS><string>-2147483649</string></numS></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><ppSn><string>abc</string></ppSn></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><numS/></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><ppSn><string>1</string><string>2</string></ppSn></AfterEffectsProject>")]
    public void OutOfRangeOrMissingNumbersFail(string xml) =>
        Assert.Throws<InvalidDataException>(() => Xml(xml));

    [Theory]
    [InlineData("4294967295", new byte[] { 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData("-2147483648", new byte[] { 0x80, 0, 0, 0 })]
    public void NumSAcceptsBothReadingsOfFourBytes(string text, byte[] expected) =>
        Assert.Equal(expected, Xml($"<AfterEffectsProject><numS><string>{text}</string></numS></AfterEffectsProject>").Blocks.Single().GetBytes());

    [Fact]
    public void AliasNumbersAreWrittenAsJsonNumbersAndNamespacesAreLeftOut()
    {
        var root = Xml("""<AfterEffectsProject><Als2><fileReference xmlns:x="urn:x" ascendcount_base="+5" platform="007" fullpath="a&quot;b"/></Als2></AfterEffectsProject>""");

        Assert.Equal("""{"ascendcount_base":5,"platform":7,"fullpath":"a\"b"}""",
            Encoding.UTF8.GetString(root.SublistFind("Als2")!.FindByType("alas")!.GetBytes()));
    }
}
