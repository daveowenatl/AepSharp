using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using AepSharp.Footage;

namespace AepSharp.Tests;

/// <summary>
/// MediaProbe reads a still's header as After Effects describes the file (py-aep's media_probe.py rules, measured on
/// After Effects 2026). Every file is generated here: the header fields under test, and no more.
/// </summary>
public class MediaProbeTests
{
    private static MediaInfo Probe(string extension, byte[] bytes)
    {
        var path = Path.Combine(Path.GetTempPath(), $"aepsharp-probe-{Guid.NewGuid():N}{extension}");
        File.WriteAllBytes(path, bytes);
        try { return MediaProbe.Probe(path); }
        finally { File.Delete(path); }
    }

    private static readonly byte[] Icc = Encoding.ASCII.GetBytes("a fake ICC profile, only its bytes matter here");

    // ---- PNG ----

    internal static byte[] Chunk(string type, byte[] body)
    {
        var b = new byte[12 + body.Length];
        BinaryPrimitives.WriteUInt32BigEndian(b, (uint)body.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(b, 4);
        body.CopyTo(b, 8);
        return b; // the CRC isn't checked
    }

    internal static byte[] Png(int width, int height, byte bitDepth, byte colorType, params byte[][] chunks)
    {
        var ihdr = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)height);
        ihdr[8] = bitDepth;
        ihdr[9] = colorType;
        return [.. new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }, .. Chunk("IHDR", ihdr),
            .. chunks.SelectMany(c => c), .. Chunk("IDAT", [0]), .. Chunk("IEND", [])];
    }

    internal static byte[] Iccp(byte[] profile)
    {
        using var deflated = new MemoryStream();
        using (var z = new ZLibStream(deflated, CompressionLevel.Optimal))
            z.Write(profile);
        return Chunk("iCCP", [.. "icc"u8, 0, 0, .. deflated.ToArray()]);
    }

    [Fact]
    public void PngRgbIsOpaqueDepth24()
    {
        var info = Probe(".png", Png(200, 120, 8, 2));
        Assert.Equal((MediaFormat.Png, 200, 120, false, 24), (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth));
        Assert.Null(info.IccProfile);
    }

    [Theory]
    [InlineData(8, 6, true, 32)]    // RGBA
    [InlineData(16, 6, true, 64)]   // RGBA, 16 bits
    [InlineData(16, 2, false, 48)]  // RGB, 16 bits
    [InlineData(8, 0, false, 40)]   // gray stays gray
    [InlineData(16, 0, false, -16)]
    [InlineData(8, 4, true, 32)]    // gray + alpha reads as RGBA
    [InlineData(4, 3, false, 32)]   // a palette expands to RGBA at any bit depth
    public void PngDepthFollowsAfterEffects(byte bits, byte colorType, bool alpha, int depth)
    {
        var info = Probe(".png", Png(8, 8, bits, colorType));
        Assert.Equal((alpha, depth), (info.HasAlpha, info.Depth));
    }

    [Fact]
    public void PngTrnsAddsAlphaWithoutChangingDepth()
    {
        var info = Probe(".png", Png(8, 8, 8, 2, Chunk("tRNS", [0, 0, 0, 0, 0, 0])));
        Assert.Equal((true, 24), (info.HasAlpha, info.Depth));
    }

    [Fact]
    public void PngIccpIsInflated()
    {
        Assert.Equal(Icc, Probe(".png", Png(8, 8, 8, 2, Iccp(Icc))).IccProfile);
    }

    [Fact]
    public void PngIccpThatDoesNotInflateCountsAsAbsent()
    {
        Assert.Null(Probe(".png", Png(8, 8, 8, 2, Chunk("iCCP", [.. "icc"u8, 0, 0, 1, 2, 3]))).IccProfile);
    }

    [Fact]
    public void PngWithABadSignatureIsRefused()
    {
        var bytes = Png(8, 8, 8, 2);
        bytes[1] = (byte)'X';
        Assert.Throws<InvalidDataException>(() => Probe(".png", bytes));
    }

    // ---- JPEG ----

    internal static byte[] Segment(byte marker, byte[] body)
    {
        var b = new byte[4 + body.Length];
        b[0] = 0xFF;
        b[1] = marker;
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(2), (ushort)(body.Length + 2));
        body.CopyTo(b, 4);
        return b;
    }

    internal static byte[] Sof(byte marker, int width, int height)
    {
        var body = new byte[6];
        body[0] = 8;
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(1), (ushort)height);
        BinaryPrimitives.WriteUInt16BigEndian(body.AsSpan(3), (ushort)width);
        body[5] = 3;
        return Segment(marker, body);
    }

    private static byte[] IccSegment(int index, int count, byte[] part) =>
        Segment(0xE2, [.. "ICC_PROFILE"u8, 0, (byte)index, (byte)count, .. part]);

    internal static byte[] Jpeg(params byte[][] segments) =>
        [0xFF, 0xD8, .. segments.SelectMany(s => s), 0xFF, 0xDA, 0, 2, 0xFF, 0xD9];

    [Fact]
    public void JpegSizeComesFromTheFrameHeader()
    {
        var info = Probe(".jpg", Jpeg(Segment(0xE0, new byte[14]), Sof(0xC0, 640, 360)));
        Assert.Equal((MediaFormat.Jpeg, 640, 360, false, 24), (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth));
    }

    [Fact]
    public void JpegProgressiveFrameHeaderCounts()
    {
        var info = Probe(".jpeg", Jpeg(Segment(0xC4, new byte[4]), Sof(0xC2, 33, 17)));
        Assert.Equal((33, 17), (info.Width, info.Height));
    }

    [Fact]
    public void JpegIccProfileIsJoinedInChunkOrder()
    {
        var info = Probe(".jpg", Jpeg(IccSegment(2, 2, Icc[10..]), IccSegment(1, 2, Icc[..10]), Sof(0xC0, 8, 8)));
        Assert.Equal(Icc, info.IccProfile);
    }

    // ---- TIFF ----

    private sealed record Tag(ushort Id, ushort Type, uint Count, uint Value, byte[]? Data = null);

    private static byte[] Tiff(bool little, params Tag[] tags)
    {
        var dataAt = 8 + 2 + tags.Length * 12 + 4;
        var data = new List<byte>();
        var ifd = new List<byte>();
        void U16(List<byte> to, ushort v) { var b = new byte[2]; if (little) BinaryPrimitives.WriteUInt16LittleEndian(b, v); else BinaryPrimitives.WriteUInt16BigEndian(b, v); to.AddRange(b); }
        void U32(List<byte> to, uint v) { var b = new byte[4]; if (little) BinaryPrimitives.WriteUInt32LittleEndian(b, v); else BinaryPrimitives.WriteUInt32BigEndian(b, v); to.AddRange(b); }
        U16(ifd, (ushort)tags.Length);
        foreach (var t in tags)
        {
            U16(ifd, t.Id);
            U16(ifd, t.Type);
            U32(ifd, t.Count);
            if (t.Data is { } d)
            {
                U32(ifd, (uint)(dataAt + data.Count));
                data.AddRange(d);
            }
            else if (t.Type == 3 && t.Count == 2) // two SHORTs inline, the first in the high half
            {
                U16(ifd, (ushort)(t.Value >> 16));
                U16(ifd, (ushort)t.Value);
            }
            else if (t.Type == 3)
            {
                U16(ifd, (ushort)t.Value);
                U16(ifd, 0);
            }
            else U32(ifd, t.Value);
        }
        U32(ifd, 0);
        var head = new List<byte>(little ? "II"u8.ToArray() : "MM"u8.ToArray());
        U16(head, 42);
        U32(head, 8);
        return [.. head, .. ifd, .. data];
    }

    // BitsPerSample for more than two samples is stored by offset, in the file's byte order.
    private static Tag[] RgbTags(int samples, ushort bits = 8, bool little = false) =>
    [
        new(0x100, 3, 1, 300), new(0x101, 3, 1, 200),
        samples == 1 ? new(0x102, 3, 1, bits) : new(0x102, 3, (uint)samples, 0, Enumerable.Range(0, samples)
            .SelectMany(_ => little ? new byte[] { (byte)bits, 0 } : new byte[] { 0, (byte)bits }).ToArray()),
        new(0x106, 3, 1, 2), new(0x115, 3, 1, (uint)samples),
    ];

    [Fact]
    public void TiffRgbBigEndian()
    {
        var info = Probe(".tif", Tiff(false, RgbTags(3)));
        Assert.Equal((MediaFormat.Tiff, 300, 200, false, 24, 8, 3, 3, 0),
            (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth, info.BitDepth, info.ColorMode, info.PixelChannels, info.LayerCount));
    }

    [Fact]
    public void TiffRgbaLittleEndianWithAssociatedAlpha()
    {
        var info = Probe(".tiff", Tiff(true, [.. RgbTags(4, 16, little: true), new(0x152, 3, 1, 2)]));
        Assert.Equal((true, 64, 16, 4, 1), (info.HasAlpha, info.Depth, info.BitDepth, info.PixelChannels, info.LayerCount));
    }

    [Fact]
    public void TiffUnspecifiedExtraSampleIsAlphaButNotCounted()
    {
        var info = Probe(".tif", Tiff(false, [.. RgbTags(4), new(0x152, 3, 1, 0)]));
        Assert.Equal((true, 32, 3, 0), (info.HasAlpha, info.Depth, info.PixelChannels, info.LayerCount));
    }

    [Fact]
    public void TiffGrayAndBilevel()
    {
        Tag[] Gray(ushort bits) => [new(0x100, 3, 1, 4), new(0x101, 3, 1, 4), new(0x102, 3, 1, bits), new(0x106, 3, 1, 1), new(0x115, 3, 1, 1)];
        var gray = Probe(".tif", Tiff(false, Gray(8)));
        Assert.Equal((40, 1), (gray.Depth, gray.ColorMode));
        var gray4 = Probe(".tif", Tiff(false, Gray(4)));
        Assert.Equal((40, 8), (gray4.Depth, gray4.BitDepth)); // 2- and 4-bit gray read as 8
        var bilevel = Probe(".tif", Tiff(false, Gray(1)));
        Assert.Equal((0, 0), (bilevel.Depth, bilevel.ColorMode));
    }

    [Fact]
    public void TiffIccProfileIsRead()
    {
        Assert.Equal(Icc, Probe(".tif", Tiff(true, [.. RgbTags(3, little: true), new(0x8773, 7, (uint)Icc.Length, 0, Icc)])).IccProfile);
    }

    [Fact]
    public void TiffPhotoshopLayerDataCountsLayersAndAlpha()
    {
        var block = new byte[12 + 2];
        "8BIMLayr"u8.CopyTo(block);
        BinaryPrimitives.WriteUInt32BigEndian(block.AsSpan(8), 2);
        BinaryPrimitives.WriteInt16BigEndian(block.AsSpan(12), -3);
        byte[] data = [.. "Adobe Photoshop Document Data Block"u8, 0, .. block];
        var info = Probe(".tif", Tiff(false, [.. RgbTags(3), new(0x935C, 7, (uint)data.Length, 0, data)]));
        Assert.Equal((true, 32, 3, 4), (info.HasAlpha, info.Depth, info.LayerCount, info.PixelChannels));
    }

    // A big-endian BigTIFF whose directory holds these SHORT tags.
    private static byte[] BigTiff(params (ushort Tag, ushort Value)[] tags)
    {
        var b = new byte[16 + 8 + tags.Length * 20 + 8];
        "MM"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(2), 43);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(8), 16);
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(16), (ulong)tags.Length);
        for (var i = 0; i < tags.Length; i++)
        {
            var e = b.AsSpan(24 + 20 * i);
            BinaryPrimitives.WriteUInt16BigEndian(e, tags[i].Tag);
            BinaryPrimitives.WriteUInt16BigEndian(e[2..], 3);
            BinaryPrimitives.WriteUInt64BigEndian(e[4..], 1);
            BinaryPrimitives.WriteUInt16BigEndian(e[12..], tags[i].Value);
        }
        return b;
    }

    [Fact]
    public void BigTiffIsRead()
    {
        var info = Probe(".tif", BigTiff((0x100, 70), (0x101, 50), (0x102, 8), (0x106, 2), (0x115, 3)));
        Assert.Equal((70, 50, 24), (info.Width, info.Height, info.Depth));
    }

    // ---- TGA, BMP, GIF ----

    internal static byte[] Tga(byte imageType, byte bits)
    {
        var b = new byte[18];
        b[2] = imageType;
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(12), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(14), 32);
        b[16] = bits;
        return b;
    }

    [Theory]
    [InlineData(2, 32, true, 32)]
    [InlineData(10, 24, false, 24)]
    [InlineData(2, 16, false, 24)]
    [InlineData(1, 8, false, 8)]    // colour-mapped stays indexed
    [InlineData(3, 8, false, 40)]   // grayscale stays gray
    public void TgaDepthFollowsAfterEffects(byte imageType, byte bits, bool alpha, int depth)
    {
        var info = Probe(".tga", Tga(imageType, bits));
        Assert.Equal((MediaFormat.Targa, 64, 32, alpha, depth), (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth));
    }

    [Fact]
    public void BmpIsAlwaysRgbaAndATopDownHeightIsPositive()
    {
        var info = Probe(".bmp", Bmp(90, -45));
        Assert.Equal((MediaFormat.Bmp, 90, 45, true, 32), (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth));
    }

    [Fact]
    public void BmpCoreHeader()
    {
        var b = new byte[14 + 12 + 24 * 5]; // 7 pixels of 24 bits: 21 bytes a row, padded to 24
        "BM"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(10), 26);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(14), 12);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(18), 7);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(20), 5);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(22), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(24), 24);
        Assert.Equal((7, 5), (Probe(".bmp", b).Width, Probe(".bmp", b).Height));
    }

    internal static byte[] Gif(int frames, ushort delay)
    {
        var b = new List<byte>("GIF89a"u8.ToArray()) { 20, 0, 10, 0, 0x80, 0, 0 };
        b.AddRange(new byte[6]); // a two-entry global colour table
        for (var i = 0; i < frames; i++)
        {
            b.AddRange([0x21, 0xF9, 4, 0, (byte)delay, (byte)(delay >> 8), 0, 0]);
            b.AddRange([0x2C, 0, 0, 0, 0, 20, 0, 10, 0, 0, 2, 2, 0x4C, 0x01, 0]);
        }
        b.Add(0x3B);
        return [.. b];
    }

    [Fact]
    public void GifStillIsRgba()
    {
        var info = Probe(".gif", Gif(1, 0));
        Assert.Equal((MediaFormat.Gif, 20, 10, true, 32, 0.0, 0.0),
            (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth, info.DurationSeconds, info.FrameRate));
    }

    [Fact]
    public void AnimatedGifHasADurationAndRate()
    {
        var info = Probe(".gif", Gif(4, 5));
        Assert.Equal((0.2, 20.0), (info.DurationSeconds, info.FrameRate));
    }

    [Fact]
    public void AnimatedGifWithoutDelaysRunsAboutTwoSeconds()
    {
        var info = Probe(".gif", Gif(3, 0));
        Assert.Equal(1.98, info.DurationSeconds, 9);
    }

    // ---- PSD / PSB ----

    private static byte[] Resource(ushort id, byte[] body)
    {
        var b = new byte[12 + body.Length + (body.Length & 1)];
        "8BIM"u8.CopyTo(b);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), id);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), (uint)body.Length);
        body.CopyTo(b, 12);
        return b;
    }

    internal static byte[] Psd(ushort version, ushort channels, ushort bits, ushort mode, byte[] resources, byte[] layerSection)
    {
        var head = new byte[26];
        "8BPS"u8.CopyTo(head);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(4), version);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(12), channels);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(14), 150);
        BinaryPrimitives.WriteUInt32BigEndian(head.AsSpan(18), 250);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(22), bits);
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(24), mode);
        var len = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(len, (uint)resources.Length);
        return [.. head, 0, 0, 0, 0, .. len, .. resources, .. layerSection];
    }

    // A layer section holding one record whose channels are the ids given (-1 is transparency).
    private static byte[] Layers(bool psb, params short[] channelIds)
    {
        var lenSize = psb ? 8 : 4;
        var record = new List<byte>(new byte[16]);
        record.AddRange([0, (byte)channelIds.Length]);
        foreach (var id in channelIds)
        {
            record.AddRange([(byte)(id >> 8), (byte)id]);
            record.AddRange(new byte[lenSize]);
        }
        byte[] info = [0, 1, .. record]; // a count of 1
        byte[] Len(long v) { var b = new byte[lenSize]; if (psb) BinaryPrimitives.WriteInt64BigEndian(b, v); else BinaryPrimitives.WriteInt32BigEndian(b, (int)v); return b; }
        byte[] section = [.. Len(info.Length), .. info];
        return [.. Len(section.Length), .. section];
    }

    internal static readonly byte[] Flattened = [0, 0, 0, 0];

    [Fact]
    public void PsdFlattenedRgb()
    {
        var info = Probe(".psd", Psd(1, 3, 8, 3, [], Flattened));
        Assert.Equal((MediaFormat.Photoshop, 250, 150, false, 24, 0, 3, 3, 1.0),
            (info.Format, info.Width, info.Height, info.HasAlpha, info.Depth, info.LayerCount, info.ColorMode, info.PixelChannels, info.PixelAspect));
    }

    [Fact]
    public void PsdFlattenedAlphaChannelGivesAlphaButIsNotCounted()
    {
        var info = Probe(".psd", Psd(1, 4, 16, 3, [], Flattened));
        Assert.Equal((true, 64, 3), (info.HasAlpha, info.Depth, info.PixelChannels));
    }

    [Fact]
    public void PsdLayeredWithTransparencyIsRgba()
    {
        var info = Probe(".psd", Psd(1, 3, 8, 3, [], Layers(false, -1, 0, 1, 2)));
        Assert.Equal((true, 32, 1, 4), (info.HasAlpha, info.Depth, info.LayerCount, info.PixelChannels));
    }

    [Fact]
    public void PsdBackgroundLayerIsOpaque()
    {
        var info = Probe(".psd", Psd(1, 3, 8, 3, [], Layers(false, 0, 1, 2)));
        Assert.Equal((false, 24, 1), (info.HasAlpha, info.Depth, info.LayerCount));
    }

    [Fact]
    public void PsbLayerSectionUsesEightByteLengths()
    {
        var info = Probe(".psb", Psd(2, 3, 8, 3, [], Layers(true, -1, 0, 1, 2)));
        Assert.Equal((MediaFormat.Photoshop, true, 1), (info.Format, info.HasAlpha, info.LayerCount));
    }

    [Fact]
    public void PsdResourcesGiveAspectAndProfile()
    {
        var aspect = new byte[12];
        BinaryPrimitives.WriteDoubleBigEndian(aspect.AsSpan(4), 1.333);
        var info = Probe(".psd", Psd(1, 3, 8, 3, [.. Resource(1064, aspect), .. Resource(1039, Icc)], Flattened));
        Assert.Equal(4.0 / 3, info.PixelAspect, 12);
        Assert.Equal(Icc, info.IccProfile);
    }

    // Python's Fraction(v).limit_denominator(100), which py-aep uses to snap the stored aspect.
    [Theory]
    [InlineData(1.333, 1.3333333333333333)]
    [InlineData(0.9, 0.9)]
    [InlineData(1.0925, 1.0925925925925926)]
    [InlineData(2.0, 2.0)]
    [InlineData(1.4587, 1.4588235294117646)]
    [InlineData(1.21212121, 1.2121212121212122)]
    [InlineData(0.909090909, 0.9090909090909091)]
    [InlineData(1e-9, 0.0)]
    [InlineData(123.456, 123.45588235294117)]
    public void AspectSnapsAsPythonLimitDenominator(double stored, double expected)
    {
        Assert.Equal(expected, MediaProbe.LimitDenominator(stored, 100));
    }

    [Fact]
    public void PsdWithAnImpossibleHeaderIsRefused()
    {
        Assert.Throws<InvalidDataException>(() => Probe(".psd", Psd(1, 3, 12, 3, [], Flattened)));
    }

    // ---- dispatch and refusals ----

    [Fact]
    public void AnExtensionWithoutAProbeIsRefusedByName()
    {
        var e = Assert.Throws<NotSupportedException>(() => Probe(".mov", new byte[64]));
        Assert.Contains(".mov", e.Message);
    }

    [Fact]
    public void ATruncatedFileIsInvalidData()
    {
        Assert.Throws<InvalidDataException>(() => Probe(".png", Png(8, 8, 8, 2)[..14]));
        Assert.Throws<InvalidDataException>(() => Probe(".psd", Psd(1, 3, 8, 3, [], Flattened)[..20]));
    }

    [Fact]
    public void AMissingFileIsRefused()
    {
        Assert.Throws<FileNotFoundException>(() => MediaProbe.Probe(Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}.png")));
        Assert.Throws<FileNotFoundException>(() => MediaProbe.Probe(Path.Combine(Path.GetTempPath(), $"none-{Guid.NewGuid():N}", "a.png")));
    }

    [Fact]
    public void ACorruptLengthDoesNotAllocateIt()
    {
        // An iCCP chunk claiming 4 GB in a tiny file runs past its end: refused, without reading it.
        var bytes = Png(8, 8, 8, 2, Chunk("iCCP", [1, 2, 3]));
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(33), 0xFFFFFFF0);
        Assert.Throws<InvalidDataException>(() => Probe(".png", bytes));
    }

    // ---- damaged and hostile headers ----

    [Fact]
    public void AnInflatedProfilePastTheCapCountsAsAbsent()
    {
        Assert.Null(Probe(".png", Png(8, 8, 8, 2, Iccp(new byte[MediaProbe.MaxProfile + 1]))).IccProfile);
        Assert.Equal(MediaProbe.MaxProfile, Probe(".png", Png(8, 8, 8, 2, Iccp(new byte[MediaProbe.MaxProfile]))).IccProfile!.Length);
    }

    /// <summary>An uncompressed BMP (BITMAPINFOHEADER) with its pixel array, rows padded to four bytes; a negative height
    /// is top-down.</summary>
    internal static byte[] Bmp(int width, int height, string signature = "BM", ushort bits = 24)
    {
        var row = (Math.Abs(width) * bits + 31) / 32 * 4;
        var b = new byte[54 + row * Math.Abs(height)];
        Encoding.ASCII.GetBytes(signature).CopyTo(b, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2), (uint)b.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(10), 54);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(14), 40);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(18), width);
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(22), height);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(26), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(28), bits);
        return b;
    }

    public static TheoryData<string, byte[]> ImagesWithoutASize()
    {
        var tga = Tga(2, 32);
        tga[12] = tga[13] = 0;
        var gif = Gif(1, 0);
        gif[8] = gif[9] = 0;
        return new()
        {
            { ".png", Png(0, 5, 8, 2) },
            { ".png", Png(5, 0, 8, 2) },
            { ".jpg", Jpeg(Segment(0xE0, new byte[14])) }, // no frame header
            { ".bmp", Bmp(0, 5) },
            { ".tga", tga },
            { ".gif", gif },
        };
    }

    [Theory]
    [MemberData(nameof(ImagesWithoutASize))]
    public void AnImageWithoutASizeIsMalformed(string extension, byte[] bytes) =>
        Assert.Throws<InvalidDataException>(() => Probe(extension, bytes));

    [Fact]
    public void AJpegOrBmpWithoutItsSignatureIsMalformed()
    {
        var jpeg = Jpeg(Sof(0xC0, 8, 8));
        jpeg[0] = jpeg[1] = 0;
        Assert.Throws<InvalidDataException>(() => Probe(".jpg", jpeg));
        Assert.Throws<InvalidDataException>(() => Probe(".bmp", Bmp(8, 6, "XX")));
        Assert.Equal((8, 6), (Probe(".bmp", Bmp(8, 6)).Width, Probe(".bmp", Bmp(8, 6)).Height));
    }

    [Theory]
    [InlineData("/Volumes/m/cta.JPEG", "Jpeg")]
    [InlineData(@"C:\m\cta.psb", "Photoshop")]
    [InlineData("/Volumes/m/cta", null)]
    [InlineData("/Volumes/m/cta.mov", null)]
    public void TheFormatFollowsTheExtension(string path, string? format) => Assert.Equal(format, MediaProbe.FormatOf(path)?.ToString());

    // ---- files cut short, and headers that name no image (PR #58 review) ----

    public static TheoryData<string, byte[]> TruncatedFiles()
    {
        var png = Png(8, 8, 8, 2);
        var gif = Gif(1, 0);
        var bmp = Bmp(8, 6);
        return new()
        {
            { ".png", png[..33] },                        // ends after IHDR, before any image data
            { ".png", png[..^12] },                       // no IEND
            { ".bmp", bmp[..54] },                        // the header without its pixels
            { ".bmp", bmp[..^1] },                        // one byte short
            { ".gif", gif[..^1] },                        // no trailer
            { ".gif", gif[..(gif.Length - 4)] },          // cut inside the frame's image data
            { ".gif", gif[..(13 + 6 + 8 + 1)] },          // ends just after the image separator
        };
    }

    [Theory]
    [MemberData(nameof(TruncatedFiles))]
    public void AFileCutShortIsMalformed(string extension, byte[] bytes) =>
        Assert.Throws<InvalidDataException>(() => Probe(extension, bytes));

    [Fact]
    public void APngWithoutImageDataIsMalformed()
    {
        byte[] png = [.. Png(8, 8, 8, 2)[..33], .. Chunk("IEND", [])];
        Assert.Throws<InvalidDataException>(() => Probe(".png", png));
    }

    [Fact]
    public void ABigTiffDirectoryThatRunsOffTheEndIsMalformed()
    {
        var b = BigTiff((0x100, 70), (0x101, 50), (0x102, 8), (0x106, 2), (0x115, 3));
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(16), 6); // six entries declared, five present
        Assert.Throws<InvalidDataException>(() => Probe(".tif", b[..^8]));
    }

    [Theory]
    [InlineData(0)]  // no image data
    [InlineData(32)] // a compressed colour-mapped type After Effects doesn't list
    public void ATargaOfNoSupportedTypeIsMalformed(byte imageType) =>
        Assert.Throws<InvalidDataException>(() => Probe(".tga", Tga(imageType, 24)));

    [Fact]
    public void AGifWithoutAnImageIsMalformed() =>
        Assert.Throws<InvalidDataException>(() => Probe(".gif", Gif(0, 0)));

    // ExtraSamples lists one value per extra sample: an alpha among them counts, wherever it falls.
    [Theory]
    [InlineData(5, new ushort[] { 0, 2 })]    // inline (two SHORTs)
    [InlineData(6, new ushort[] { 0, 0, 1 })] // stored by offset
    public void ATiffAlphaAmongItsExtraSamplesCounts(int samples, ushort[] extra)
    {
        var data = extra.SelectMany(v => new byte[] { (byte)(v >> 8), (byte)v }).ToArray();
        Tag tag = extra.Length <= 2 ? new(0x152, 3, (uint)extra.Length, (uint)(extra[0] << 16 | extra[1])) : new(0x152, 3, (uint)extra.Length, 0, data);
        var info = Probe(".tif", Tiff(false, [.. RgbTags(samples), tag]));
        Assert.Equal((true, 4, 1), (info.HasAlpha, info.PixelChannels, info.LayerCount));
    }

    // Every ExtraSamples value is read, not the first 64 (PR #58 review).
    [Fact]
    public void ATiffAlphaAfterSixtyFourExtraSamplesCounts()
    {
        var extra = new ushort[66];
        extra[^1] = 2;
        var data = extra.SelectMany(v => new byte[] { (byte)(v >> 8), (byte)v }).ToArray();
        var info = Probe(".tif", Tiff(false, [.. RgbTags(3 + extra.Length), new(0x152, 3, (uint)extra.Length, 0, data)]));
        Assert.Equal((true, 4, 1), (info.HasAlpha, info.PixelChannels, info.LayerCount));
    }

    // ExtraSamples names at most one value per sample (SamplesPerPixel), so a longer list is malformed and isn't scanned.
    [Fact]
    public void ATiffWithMoreExtraSamplesThanSamplesIsMalformed()
    {
        ushort[] extra = [0, 0, 0, 0, 2];
        var data = extra.SelectMany(v => new byte[] { (byte)(v >> 8), (byte)v }).ToArray();
        Assert.Throws<InvalidDataException>(() => Probe(".tif", Tiff(false, [.. RgbTags(4), new(0x152, 3, (uint)extra.Length, 0, data)])));
    }

    // A count past the samples a pixel has is refused before anything is read.
    [Fact]
    public void ATiffClaimingMoreExtraSamplesThanItHoldsIsMalformed() =>
        Assert.Throws<InvalidDataException>(() => Probe(".tif", Tiff(false, [.. RgbTags(4), new(0x152, 3, uint.MaxValue, 0, new byte[4])])));

    // A compressed BMP may leave its image size 0; it still needs pixels after its header (PR #58 review).
    [Theory]
    [InlineData(1u)] // RLE8
    [InlineData(2u)] // RLE4
    public void ACompressedBmpWithNoSizeAndNoPixelsIsMalformed(uint compression)
    {
        var bmp = CompressedBmp(compression, []);
        Assert.Throws<InvalidDataException>(() => Probe(".bmp", bmp));
    }

    [Fact]
    public void ACompressedBmpWithNoSizeButItsPixelsIsRead() =>
        Assert.Equal((8, 6), (Probe(".bmp", CompressedBmp(1, [0, 1])).Width, Probe(".bmp", CompressedBmp(1, [0, 1])).Height));

    // An 8-bit BMP header naming a compression and image size 0, followed by the given pixel bytes (00 01 ends an RLE
    // bitmap).
    private static byte[] CompressedBmp(uint compression, byte[] pixels)
    {
        byte[] b = [.. Bmp(8, 6, bits: 8)[..54], .. pixels];
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(2), (uint)b.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(30), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(34), 0);
        return b;
    }

    [Fact]
    public void AProfilePastTheCapInATiffOrPhotoshopFileIsLeftOut()
    {
        var big = new byte[MediaProbe.MaxProfile + 1];
        Assert.Null(Probe(".tif", Tiff(false, [.. RgbTags(3), new(34675, 7, (uint)big.Length, 0, big)])).IccProfile);
        Assert.Null(Probe(".psd", Psd(1, 3, 8, 3, Resource(1039, big), Flattened)).IccProfile);
        var max = new byte[MediaProbe.MaxProfile];
        Assert.Equal(max.Length, Probe(".psd", Psd(1, 3, 8, 3, Resource(1039, max), Flattened)).IccProfile!.Length);
    }
}
