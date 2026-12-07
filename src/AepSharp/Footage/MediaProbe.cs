using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace AepSharp.Footage;

/// <summary>
/// Reads a still image's header as After Effects describes the file in a footage item's <c>sspc</c>, <c>opti</c> and
/// <c>CLRS</c>: size, alpha, the pixel depth After Effects caches, and the embedded colour profile. Ported from py-aep's
/// <c>resolvers/media_probe.py</c> (MIT), whose rules were measured on After Effects 2026 imports. Pixels are never
/// decoded, but a PNG's chunks, a GIF's blocks and a BMP's pixel array must all be in the file, so a file cut short
/// (an interrupted copy) is refused; a JPEG, TIFF or Photoshop file is checked only as far as its header. Every read is
/// clamped to the bytes the file holds, and a profile larger than <see cref="MaxProfile"/> is skipped unread.
/// </summary>
internal static class MediaProbe
{
    private static readonly Dictionary<string, MediaFormat> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = MediaFormat.Png,
        [".jpg"] = MediaFormat.Jpeg,
        [".jpeg"] = MediaFormat.Jpeg,
        [".jpe"] = MediaFormat.Jpeg,
        [".tif"] = MediaFormat.Tiff,
        [".tiff"] = MediaFormat.Tiff,
        [".tga"] = MediaFormat.Targa,
        [".vda"] = MediaFormat.Targa,
        [".icb"] = MediaFormat.Targa,
        [".vst"] = MediaFormat.Targa,
        [".bmp"] = MediaFormat.Bmp,
        [".rle"] = MediaFormat.Bmp,
        [".dib"] = MediaFormat.Bmp,
        [".gif"] = MediaFormat.Gif,
        [".psd"] = MediaFormat.Photoshop,
        [".psb"] = MediaFormat.Photoshop,
    };

    /// <summary>The largest embedded profile read, 16 MiB: far beyond any real ICC profile, and a bound on what a
    /// compressed one may inflate to.</summary>
    internal const int MaxProfile = 16 << 20;

    /// <summary>The format a file's extension names, as After Effects picks its importer; null for one AepSharp doesn't
    /// read. The path may be another platform's.</summary>
    internal static MediaFormat? FormatOf(string path)
    {
        var name = path[(path.LastIndexOfAny(['/', '\\']) + 1)..];
        var dot = name.LastIndexOf('.');
        return dot >= 0 && Extensions.TryGetValue(name[dot..], out var format) ? format : null;
    }

    /// <summary>Reads the header of the file at <paramref name="path"/>; the format follows its extension, as in After
    /// Effects.</summary>
    /// <exception cref="NotSupportedException">The extension names no format AepSharp reads.</exception>
    /// <exception cref="FileNotFoundException">There is no file at the path.</exception>
    /// <exception cref="InvalidDataException">The file is not a valid file of its format, or is truncated.</exception>
    public static MediaInfo Probe(string path)
    {
        var extension = Path.GetExtension(path);
        if (!Extensions.TryGetValue(extension, out var format))
            throw new NotSupportedException(
                $"Reading '{extension}' files is not supported; supported: {string.Join(", ", Extensions.Keys.Order())}");
        if (!File.Exists(path))
            throw new FileNotFoundException($"No file at '{path}'", path);
        using var stream = File.OpenRead(path);
        var r = new Reader(stream);
        try
        {
            return format switch
            {
                MediaFormat.Png => Png(r),
                MediaFormat.Jpeg => Jpeg(r),
                MediaFormat.Tiff => Tiff(r),
                MediaFormat.Targa => Targa(r),
                MediaFormat.Bmp => Bmp(r),
                MediaFormat.Gif => Gif(r),
                _ => Photoshop(r),
            };
        }
        catch (Exception e) when (e is EndOfStreamException or ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)}: a truncated or malformed {extension} file ({e.Message})", e);
        }
    }

    // ---- depths (sspc 0x3E) ----

    // After Effects' depth for gray pixels by bits per sample.
    private static int GrayDepth(int bits) => bits switch { 1 => 1, 2 => 34, 4 => 36, 8 => 40, 16 => -16, 32 => -32, _ => 0 };

    private static int ColorDepth(bool alpha, int bitsPerChannel) => (alpha ? 4 : 3) * bitsPerChannel;

    // A TIFF or Photoshop image: RGB(A), except that without alpha a gray one stays gray (bilevel: 0) and an indexed one
    // keeps its bits per sample.
    private static int ImageDepth(bool alpha, int bits, bool gray, bool indexed) =>
        alpha || !(gray || indexed) ? ColorDepth(alpha, bits) : indexed ? bits : bits == 1 ? 0 : GrayDepth(bits);

    // ---- PNG ----

    private static readonly byte[] PngSignature = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10];

    private static MediaInfo Png(Reader r)
    {
        if (!r.Bytes(8).AsSpan().SequenceEqual(PngSignature))
            throw new InvalidDataException("Not a PNG file (bad signature)");
        r.Skip(4);
        if (r.Ascii(4) != "IHDR")
            throw new InvalidDataException("A PNG file without its IHDR chunk");
        var width = r.U32();
        var height = r.U32();
        var bits = r.U8();
        var colorType = r.U8();
        var alpha = (colorType & 4) != 0;
        r.Skip(7); // compression, filter, interlace and the CRC
        var (trns, icc) = PngColorChunks(r);
        // Gray stays gray, a palette expands to RGBA at any depth; tRNS adds alpha without changing the depth.
        var depth = colorType switch { 0 => GrayDepth(bits), 3 => ColorDepth(true, 8), _ => ColorDepth(alpha, bits) };
        return new MediaInfo(MediaFormat.Png) { Width = Size(width), Height = Size(height), HasAlpha = alpha || trns, Depth = depth, IccProfile = icc };
    }

    // The tRNS presence and the iCCP profile, both of which come before the image data. Every chunk is walked to IEND
    // (bodies skipped): one that runs past the end of the file, or a file without image data or IEND, is cut short.
    private static (bool Trns, byte[]? Icc) PngColorChunks(Reader r)
    {
        bool trns = false, image = false;
        byte[]? icc = null;
        while (true)
        {
            var length = r.U32();
            var type = r.Ascii(4);
            if (length + 4L > r.Left)
                throw new InvalidDataException($"A PNG file cut short in its {type} chunk");
            if (type == "IEND")
                break;
            if (type == "IDAT")
                image = true;
            else if (type == "tRNS" && !image)
                trns = true;
            else if (type == "iCCP" && !image && length <= MaxProfile)
            {
                icc = Iccp(r.Bytes((int)length));
                r.Skip(4);
                continue;
            }
            r.Skip(length + 4L);
        }
        if (!image)
            throw new InvalidDataException("A PNG file without image data (IDAT)");
        return (trns, icc);
    }

    // A name, NUL, the compression method (0, deflate) and the deflated profile; one that doesn't inflate, or inflates past
    // the cap, is absent.
    private static byte[]? Iccp(byte[] body)
    {
        var nul = Array.IndexOf(body, (byte)0);
        if (nul < 0 || nul + 1 >= body.Length || body[nul + 1] != 0)
            return null;
        try
        {
            using var z = new ZLibStream(new MemoryStream(body, nul + 2, body.Length - nul - 2), CompressionMode.Decompress);
            // Inflated no further than the cap: a few bytes of deflate can expand a thousandfold.
            using var profile = new MemoryStream();
            var buffer = new byte[81920];
            for (int read; (read = z.Read(buffer)) > 0;)
            {
                if (profile.Length + read > MaxProfile)
                    return null;
                profile.Write(buffer, 0, read);
            }
            return profile.ToArray();
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    // ---- JPEG (never alpha) ----

    private static MediaInfo Jpeg(Reader r)
    {
        if (r.U16() != 0xFFD8)
            throw new InvalidDataException("Not a JPEG file (no start of image)");
        uint width = 0, height = 0;
        var icc = new SortedDictionary<int, byte[]>();
        while (r.Left > 0)
        {
            if (r.U8() != 0xFF)
                continue;
            var marker = r.U8();
            while (marker == 0xFF) // fill bytes
                marker = r.U8();
            if (marker == 0xDA) // start of scan: nothing more to read
                break;
            // SOF0 to SOF15 hold the frame size, except DHT (C4), JPG (C8) and DAC (CC).
            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                r.Skip(3);
                height = r.U16();
                width = r.U16();
                continue;
            }
            var length = r.U16();
            if (marker == 0xE2) // APP2: an ICC profile, perhaps split over numbered chunks
            {
                var body = r.UpTo(length - 2);
                if (body.Length >= 14 && body.AsSpan(0, 12).SequenceEqual("ICC_PROFILE\0"u8))
                    icc[body[12]] = body[14..];
                continue;
            }
            r.Skip(length - 2);
        }
        var profile = icc.Values.SelectMany(b => b).ToArray();
        return new MediaInfo(MediaFormat.Jpeg)
        {
            Width = Size(width),
            Height = Size(height),
            Depth = ColorDepth(false, 8),
            IccProfile = profile.Length > 0 ? profile : null,
        };
    }

    // ---- TIFF and BigTIFF ----

    // Colour channels per PhotometricInterpretation; a sample beyond them is alpha.
    private static int TiffBaseChannels(int photometric) => photometric switch { 0 or 1 or 3 => 1, 5 => 4, _ => 3 };

    // The Photoshop colour mode a TIFF reads as (1 gray, 2 indexed, 3 RGB, 4 CMYK, 9 Lab).
    private static int TiffColorMode(int photometric) => photometric switch { 0 or 1 => 1, 3 => 2, 5 => 4, 8 => 9, _ => 3 };

    private const int TiffIccTag = 0x8773;
    private const int TiffPhotoshopTag = 0x935C;

    private sealed class TiffTags
    {
        public long Width, Height;
        public int Samples = 1, Bits = 1, Photometric = 2;
        public bool ExtraAlpha;
        public long? BitsOffset;
        public (long Offset, long Count)? ExtraSamples;
        public (long Offset, long Length)? Icc, Photoshop;
    }

    private static MediaInfo Tiff(Reader r)
    {
        var order = r.Ascii(2);
        if (order is not ("II" or "MM"))
            throw new InvalidDataException($"Not a TIFF file (byte order '{order}')");
        r.Little = order == "II";
        var version = r.U16();
        var t = new TiffTags();
        if (version == 43)
            BigTiffTags(r, t);
        else if (version == 42)
            ClassicTiffTags(r, t);
        else
            throw new InvalidDataException($"Not a TIFF file (magic {version})");
        return TiffInfo(r, t);
    }

    private static void ClassicTiffTags(Reader r, TiffTags t)
    {
        r.Seek(r.U32());
        var count = r.U16();
        for (var i = 0; i < count; i++)
        {
            var entry = r.Bytes(12);
            var tag = r.U16(entry, 0);
            var type = r.U16(entry, 2);
            var length = r.U32(entry, 4);
            long value = type == 3 ? r.U16(entry, 8) : r.U32(entry, 8);
            switch (tag)
            {
                case 0x100: t.Width = value; break;
                case 0x101: t.Height = value; break;
                case 0x102: // BitsPerSample, one SHORT per sample
                    if (length > 2) t.BitsOffset = r.U32(entry, 8);
                    else t.Bits = (int)value;
                    break;
                case 0x106: t.Photometric = (int)value; break;
                case 0x115: t.Samples = (int)value; break;
                case 0x152: // ExtraSamples, one SHORT each: 1 and 2 are (un)associated alpha
                    if (length > 2) t.ExtraSamples = (r.U32(entry, 8), length);
                    else t.ExtraAlpha = InlineShorts(r, entry, 8, (int)length).Any(v => v is 1 or 2);
                    break;
                case TiffPhotoshopTag: t.Photoshop = (value, length); break;
                case TiffIccTag when length > 4: t.Icc = (value, length); break;
            }
        }
    }

    // BigTIFF: 8-byte offsets and 20-byte entries, values of up to 8 bytes inline.
    private static void BigTiffTags(Reader r, TiffTags t)
    {
        if (r.U16() != 8)
            throw new InvalidDataException("A BigTIFF whose offsets are not 8 bytes");
        r.Skip(2);
        r.Seek(checked((long)r.U64()));
        var count = r.U64();
        for (ulong i = 0; i < count; i++)
        {
            var entry = r.Bytes(20); // a directory that runs past the end of the file is cut short
            var tag = r.U16(entry, 0);
            var type = r.U16(entry, 2);
            var length = (long)r.U64(entry, 4);
            if (tag == TiffIccTag)
            {
                if (length > 8) t.Icc = ((long)r.U64(entry, 12), length);
                continue;
            }
            if (tag == TiffPhotoshopTag)
            {
                t.Photoshop = ((long)r.U64(entry, 12), length);
                continue;
            }
            long value;
            switch (type)
            {
                case 3: value = r.U16(entry, 12); break;
                case 4: value = r.U32(entry, 12); break;
                case 16: value = (long)r.U64(entry, 12); break;
                default: continue;
            }
            switch (tag)
            {
                case 0x100: t.Width = value; break;
                case 0x101: t.Height = value; break;
                case 0x102:
                    if (length > 4) t.BitsOffset = (long)r.U64(entry, 12);
                    else t.Bits = (int)value;
                    break;
                case 0x106: t.Photometric = (int)value; break;
                case 0x115: t.Samples = (int)value; break;
                case 0x152:
                    if (length > 4) t.ExtraSamples = ((long)r.U64(entry, 12), length);
                    else t.ExtraAlpha = InlineShorts(r, entry, 12, (int)length).Any(v => v is 1 or 2);
                    break;
            }
        }
    }

    private static IEnumerable<ushort> InlineShorts(Reader r, byte[] entry, int at, int count) =>
        Enumerable.Range(0, count).Select(i => r.U16(entry, at + 2 * i));

    private const int ExtraSamplesChunk = 4096;

    // After Effects gives a TIFF alpha for a sample beyond its colour channels, or for Photoshop layer data. CMYK and
    // YCbCr read as RGB. A palette's alpha sample isn't counted in the channels or layers.
    private static MediaInfo TiffInfo(Reader r, TiffTags t)
    {
        var bits = t.Bits;
        if (t.BitsOffset is { } at)
        {
            r.Seek(at);
            bits = r.U16();
        }
        if (t.ExtraSamples is { } extra)
        {
            // Every value, read in bounded chunks: an alpha may come after any number of other samples. There is one
            // value per extra sample, so no more than SamplesPerPixel (a SHORT); a longer list is malformed.
            if (extra.Count > Math.Min(t.Samples, ushort.MaxValue))
                throw new InvalidDataException($"A TIFF listing {extra.Count} extra samples for {t.Samples} samples a pixel");
            r.Seek(extra.Offset);
            for (var left = extra.Count; left > 0 && !t.ExtraAlpha; left -= ExtraSamplesChunk)
            {
                var values = r.Bytes((int)Math.Min(left, ExtraSamplesChunk) * 2);
                t.ExtraAlpha = Enumerable.Range(0, values.Length / 2).Any(i => r.U16(values, 2 * i) is 1 or 2);
            }
        }
        byte[]? icc = null;
        if (t.Icc is { } span && span.Length <= MaxProfile)
        {
            r.Seek(span.Offset);
            icc = r.UpTo(span.Length);
        }
        int? photoshopLayers = t.Photoshop is { } ps ? PhotoshopLayerCount(r, ps.Offset, ps.Length) : null;
        if (bits is < 1 or > 64)
            throw new InvalidDataException($"Not a valid TIFF file ({bits} bits per sample)");
        if (t.Photometric is 0 or 1 or 3 && bits is > 1 and < 8)
            bits = 8; // 2- and 4-bit gray and palette read as 8 bits; bilevel stays
        var layered = photoshopLayers is not null;
        var baseChannels = TiffBaseChannels(t.Photometric);
        var alpha = t.Samples > baseChannels || layered;
        var countedAlpha = t.ExtraAlpha && t.Photometric != 3;
        return new MediaInfo(MediaFormat.Tiff)
        {
            Width = Size(t.Width),
            Height = Size(t.Height),
            HasAlpha = alpha,
            Depth = ImageDepth(alpha, bits, gray: t.Photometric is 0 or 1, indexed: t.Photometric == 3),
            BitDepth = bits,
            LayerCount = photoshopLayers is > 0 ? photoshopLayers.Value : countedAlpha ? 1 : 0,
            ColorMode = bits == 1 ? 0 : TiffColorMode(t.Photometric),
            PixelChannels = countedAlpha || layered ? baseChannels + 1 : baseChannels,
            IccProfile = icc,
        };
    }

    private static readonly byte[] PhotoshopDataHeader = [.. "Adobe Photoshop Document Data Block"u8, 0];

    // Tag 37724 holds PSD additional-information blocks in the TIFF's byte order (a little-endian file reverses each
    // four-character code); the Layr, Lr16 or Lr32 block opens with the signed layer count. 0 when there is none.
    private static int PhotoshopLayerCount(Reader r, long offset, long length)
    {
        if (length < PhotoshopDataHeader.Length)
            return 0;
        var end = offset + length;
        r.Seek(offset);
        if (!r.UpTo(PhotoshopDataHeader.Length).AsSpan().SequenceEqual(PhotoshopDataHeader))
            return 0;
        while (r.Position + 12 <= end && r.Left >= 12)
        {
            var head = r.Bytes(12);
            var signature = FourCc(head, 0, r.Little);
            var key = FourCc(head, 4, r.Little);
            if (signature != "8BIM")
                break;
            var blockLength = r.U32(head, 8);
            if (key is "Layr" or "Lr16" or "Lr32")
                return r.Left < 2 ? 0 : Math.Abs((int)(short)r.U16());
            r.Skip(blockLength + (-blockLength & 3));
        }
        return 0;
    }

    private static string FourCc(byte[] b, int at, bool reversed)
    {
        var code = Encoding.ASCII.GetString(b, at, 4);
        return reversed ? new string(code.Reverse().ToArray()) : code;
    }

    // ---- TGA, BMP, GIF ----

    // Only a 32-bit TGA has alpha; a colour-mapped one stays indexed and a gray one gray (types 9 to 11 are 1 to 3,
    // run-length encoded).
    private static MediaInfo Targa(Reader r)
    {
        var header = r.Bytes(18);
        r.Little = true;
        var imageType = header[2];
        if (imageType is not (1 or 2 or 3 or 9 or 10 or 11))
            throw new InvalidDataException(imageType == 0 ? "A Targa file with no image" : $"A Targa image of type {imageType}, which isn't read");
        var bits = header[16];
        var alpha = bits == 32;
        var depth = imageType switch { 1 or 9 => bits, 3 or 11 => GrayDepth(bits), _ => ColorDepth(alpha, 8) };
        return new MediaInfo(MediaFormat.Targa) { Width = Size(r.U16(header, 12)), Height = Size(r.U16(header, 14)), HasAlpha = alpha, Depth = depth };
    }

    // After Effects gives every BMP an alpha channel.
    private static MediaInfo Bmp(Reader r)
    {
        if (r.Ascii(2) != "BM")
            throw new InvalidDataException("Not a BMP file (bad signature)");
        r.Little = true;
        r.Skip(8);
        var pixelsAt = r.U32();
        long width, height, bits, compression = 0, imageSize = 0;
        if (r.U32() == 12) // OS/2 BITMAPCOREHEADER
        {
            width = r.U16();
            height = r.U16();
            r.Skip(2);
            bits = r.U16();
        }
        else
        {
            width = r.U32();
            height = Math.Abs((long)(int)r.U32()); // negative: top-down
            r.Skip(2);
            bits = r.U16();
            compression = r.U32();
            imageSize = r.U32();
        }
        // Uncompressed rows are padded to four bytes; a compressed image gives its size, or 0 when it doesn't, and then
        // needs at least its end: two bytes (00 01) for RLE, one for an embedded JPEG or PNG.
        var pixels = compression is 0 or 3 or 6 ? (width * bits + 31) / 32 * 4 * height
            : imageSize > 0 ? imageSize : compression is 1 or 2 ? 2 : 1;
        if (pixelsAt + pixels > r.Position + r.Left)
            throw new InvalidDataException($"A BMP file cut short: {pixels} bytes of pixels from byte {pixelsAt}, in {r.Position + r.Left}");
        return new MediaInfo(MediaFormat.Bmp) { Width = Size(width), Height = Size(height), HasAlpha = true, Depth = ColorDepth(true, 8) };
    }

    // After Effects reads every GIF as RGBA; an animated one plays at the rate its frame delays imply.
    private static MediaInfo Gif(Reader r)
    {
        var signature = r.Ascii(6);
        if (signature is not ("GIF87a" or "GIF89a"))
            throw new InvalidDataException("Not a GIF file (bad signature)");
        r.Little = true;
        var width = r.U16();
        var height = r.U16();
        var packed = r.U8();
        r.Skip(2);
        if ((packed & 0x80) != 0)
            r.Skip(3 * (1 << ((packed & 7) + 1)));
        var (frames, delay) = GifTiming(r);
        if (frames == 0)
            throw new InvalidDataException("A GIF file without an image");
        var info = new MediaInfo(MediaFormat.Gif) { Width = Size(width), Height = Size(height), HasAlpha = true, Depth = ColorDepth(true, 8) };
        if (frames < 2)
            return info;
        // With no delays After Effects stretches the GIF to about two seconds, floor(200 / frames) hundredths a frame.
        if (delay == 0)
            delay = frames * Math.Max(1, 200 / frames);
        var duration = delay / 100.0;
        return info with { DurationSeconds = duration, FrameRate = Math.Round(frames / duration, 3) };
    }

    // The image count and the summed Graphic Control delays, in hundredths of a second. Every block is walked to the
    // trailer: a file that ends before it, or holds something that isn't a block, is cut short.
    private static (int Frames, long Delay) GifTiming(Reader r)
    {
        int frames = 0;
        long delay = 0;
        while (true)
        {
            var block = r.U8();
            if (block == 0x3B) // trailer
                break;
            if (block == 0x21) // extension
            {
                if (r.Left > 0 && r.U8() == 0xF9 && r.Left > 0)
                {
                    var body = r.UpTo(r.U8());
                    if (body.Length >= 3)
                        delay += BinaryPrimitives.ReadUInt16LittleEndian(body.AsSpan(1));
                }
                SkipSubBlocks(r);
            }
            else if (block == 0x2C) // image descriptor
            {
                r.Bytes(8);
                var packed = r.U8();
                if ((packed & 0x80) != 0)
                    r.Bytes(3 * (1 << ((packed & 7) + 1)));
                r.U8(); // LZW minimum code size
                SkipSubBlocks(r);
                frames++;
            }
            else
                throw new InvalidDataException($"A GIF file with 0x{block:X2} where a block belongs");
        }
        return (frames, delay);
    }

    // Data sub-blocks up to their terminator, each of which must be in the file.
    private static void SkipSubBlocks(Reader r)
    {
        for (int size; (size = r.U8()) != 0;)
        {
            if (size > r.Left)
                throw new EndOfStreamException("A GIF data block past the end of the file");
            r.Skip(size);
        }
    }

    // ---- PSD and PSB ----

    // Colour channels per colour mode (0 bitmap, 1 gray, 2 indexed, 3 RGB, 4 CMYK, 8 duotone, 9 Lab).
    private static int PsdBaseChannels(int mode) => mode switch { 0 or 1 or 2 or 8 => 1, 4 => 4, _ => 3 };

    // After Effects composites a layered document to RGBA unless its bottom layer is Photoshop's Background, which
    // has no transparency channel; a flattened document has alpha when it carries an alpha channel, which isn't
    // counted in its pixel channels.
    private static MediaInfo Photoshop(Reader r)
    {
        if (r.Ascii(4) != "8BPS")
            throw new InvalidDataException("Not a PSD or PSB file (bad signature)");
        var version = r.U16();
        r.Skip(6);
        var channels = r.U16();
        var height = r.U32();
        var width = r.U32();
        var bits = r.U16();
        var mode = r.U16();
        if (version is not (1 or 2) || channels is < 1 or > 56 || bits is not (1 or 8 or 16 or 32) || mode is not (0 or 1 or 2 or 3 or 4 or 7 or 8 or 9))
            throw new InvalidDataException($"Not a valid PSD or PSB file (version {version}, {channels} channels, {bits} bits, colour mode {mode})");
        var psb = version == 2;
        var start = r.Position;
        var (aspect, icc) = PhotoshopResources(r);
        r.Seek(start);
        var layers = LayerRecordCount(r, psb);
        var bottomTransparent = layers > 0 && RecordHasTransparency(r, psb);
        var baseChannels = PsdBaseChannels(mode);
        var alpha = bottomTransparent || channels > baseChannels;
        return new MediaInfo(MediaFormat.Photoshop)
        {
            Width = Size(width),
            Height = Size(height),
            HasAlpha = alpha,
            Depth = ImageDepth(alpha, bits, gray: mode is 0 or 1, indexed: mode == 2),
            BitDepth = bits,
            LayerCount = layers,
            ColorMode = mode,
            PixelChannels = bottomTransparent ? baseChannels + 1 : baseChannels,
            PixelAspect = aspect,
            IccProfile = icc,
        };
    }

    // The pixel aspect (resource 1064; 1 when absent) and the ICC profile (resource 1039). Photoshop stores the aspect
    // as a truncated decimal (4/3 as 1.333) and After Effects snaps it to the simple fraction.
    private static (double Aspect, byte[]? Icc) PhotoshopResources(Reader r)
    {
        double aspect = 1;
        byte[]? icc = null;
        r.Skip(r.U32()); // colour mode data
        var sectionLength = r.U32();
        var end = r.Position + Math.Min(sectionLength, r.Left);
        // Each resource: 8BIM, its id, a Pascal name padded to even, and a body padded to even. Bodies are skipped
        // unless kept, so a large section is never read whole.
        while (r.Position + 10 <= end)
        {
            if (r.Ascii(4) != "8BIM")
                break;
            var id = r.U16();
            r.Skip((r.U8() + 2 & ~1) - 1);
            if (r.Position + 4 > end)
                break;
            var size = Math.Min(r.U32(), end - r.Position);
            var next = r.Position + size + (size & 1);
            if (id == 1064 && size >= 12)
            {
                r.Skip(4);
                aspect = BitConverter.Int64BitsToDouble((long)r.U64());
            }
            else if (id == 1039 && size <= MaxProfile)
                icc = r.Bytes((int)size);
            r.Seek(Math.Min(next, end));
        }
        return (aspect > 0 && double.IsFinite(aspect) ? LimitDenominator(aspect, 100) : 1, icc);
    }

    // The layer record count (0 for a flattened document), leaving the reader at the first record. 16- and 32-bit
    // documents keep the Layer Info block empty and hold the records in a global Lr16, Lr32 or Layr block.
    private static int LayerRecordCount(Reader r, bool psb)
    {
        r.Skip(r.U32()); // colour mode data
        r.Skip(r.U32()); // image resources
        long Length() => psb ? (long)r.U64() : r.U32();
        var lengthSize = psb ? 8 : 4;
        if (r.Left < lengthSize)
            return 0;
        var sectionLength = Length();
        if (sectionLength == 0)
            return 0;
        var sectionEnd = r.Position + sectionLength;
        if (Length() != 0)
            return Math.Abs((int)(short)r.U16());
        if (r.Left < 4)
            return 0;
        r.Skip(r.U32()); // global layer mask info
        while (r.Position + 12 <= sectionEnd && r.Left >= 12)
        {
            if (r.Ascii(4) is not ("8BIM" or "8B64"))
                break;
            var key = r.Ascii(4);
            var blockLength = psb && Psb8ByteKeys.Contains(key) ? (long)r.U64() : r.U32();
            if (key is "Lr16" or "Lr32" or "Layr")
                return r.Left < 2 ? 0 : Math.Abs((int)(short)r.U16());
            r.Skip(blockLength + (-blockLength & 3));
        }
        return 0;
    }

    // Additional-information keys whose length is 8 bytes in a PSB.
    private static readonly HashSet<string> Psb8ByteKeys =
        ["LMsk", "Lr16", "Lr32", "Layr", "Mt16", "Mt32", "Mtrn", "Alph", "FMsk", "lnk2", "FEid", "FXid", "PxSD", "cinf"];

    // Whether the layer record at the reader has a transparency channel (id -1).
    private static bool RecordHasTransparency(Reader r, bool psb)
    {
        r.Skip(16); // the bounds
        var count = r.U16();
        var entry = 2 + (psb ? 8 : 4);
        var ids = r.Bytes(count * entry);
        for (var i = 0; i < count; i++)
            if (BinaryPrimitives.ReadInt16BigEndian(ids.AsSpan(i * entry)) == -1)
                return true;
        return false;
    }

    // Python's Fraction.limit_denominator: the closest fraction whose denominator is at most max.
    internal static double LimitDenominator(double value, long max)
    {
        // The exact binary value as a fraction n/d.
        var bits = BitConverter.DoubleToInt64Bits(value);
        var exponent = (int)((bits >> 52) & 0x7FF);
        var mantissa = bits & 0xFFFFFFFFFFFFFL;
        if (exponent == 0) exponent++; else mantissa |= 1L << 52;
        exponent -= 1075;
        System.Numerics.BigInteger n = mantissa, d = 1;
        if (exponent > 0) n <<= exponent; else d <<= -exponent;
        var gcd = System.Numerics.BigInteger.GreatestCommonDivisor(n, d);
        (n, d) = (n / gcd, d / gcd);
        if (d <= max)
            return value;
        System.Numerics.BigInteger p0 = 0, q0 = 1, p1 = 1, q1 = 0, nn = n, dd = d;
        while (true)
        {
            var a = System.Numerics.BigInteger.Divide(nn, dd);
            var q2 = q0 + a * q1;
            if (q2 > max)
                break;
            (p0, q0, p1, q1) = (p1, q1, p0 + a * p1, q2);
            (nn, dd) = (dd, nn - a * dd);
        }
        var k = (max - q0) / q1;
        var (bp, bq) = (p0 + k * p1, q0 + k * q1);
        // Whichever bound is closer; on a tie, the one with the smaller denominator (the second).
        var firstCloser = System.Numerics.BigInteger.Abs(bp * d - n * bq) * q1 <= System.Numerics.BigInteger.Abs(p1 * d - n * q1) * bq;
        return firstCloser ? (double)bp / (double)bq : (double)p1 / (double)q1;
    }

    // A size of no pixels, or one that can't be a size, is malformed (a header without its size reads as 0). Sizes too
    // large for After Effects (FootageSource.MaxSize) are refused where the footage is written.
    private static int Size(long value) =>
        value is >= 1 and <= int.MaxValue ? (int)value : throw new InvalidDataException($"An image size of {value} pixels");

    /// <summary>Header reads over a stream, every read clamped to the bytes left, in the byte order set.</summary>
    private sealed class Reader(Stream stream)
    {
        public bool Little { get; set; }
        public long Position => stream.Position;
        public long Left => Math.Max(stream.Length - stream.Position, 0);

        public void Seek(long offset)
        {
            if (offset < 0 || offset > stream.Length)
                throw new EndOfStreamException($"An offset of {offset} past the end of the file");
            stream.Position = offset;
        }

        public void Skip(long count) => stream.Position = Math.Min(stream.Position + Math.Max(count, 0), stream.Length);

        public byte[] Bytes(int count)
        {
            var b = new byte[count];
            stream.ReadExactly(b);
            return b;
        }

        public byte[] UpTo(long count) => Bytes((int)Math.Min(Math.Max(count, 0), Left));
        public string Ascii(int count) => Encoding.ASCII.GetString(Bytes(count));
        public byte U8() => Bytes(1)[0];
        public ushort U16() => U16(Bytes(2), 0);
        public uint U32() => U32(Bytes(4), 0);
        public ulong U64() => U64(Bytes(8), 0);
        public ushort U16(byte[] b, int at) => Little ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));
        public uint U32(byte[] b, int at) => Little ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
        public ulong U64(byte[] b, int at) => Little ? BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt64BigEndian(b.AsSpan(at));
    }
}
