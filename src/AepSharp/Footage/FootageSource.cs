using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AepSharp.Rifx;

namespace AepSharp.Footage;

/// <summary>The platform a stored path belongs to, which After Effects records in <c>alas</c>.</summary>
internal enum PathStyle
{
    /// <summary>A path from the root, <c>/Volumes/media/cta.png</c> (macOS).</summary>
    Posix,
    /// <summary>A drive path, <c>D:\media\cta.png</c> (Windows).</summary>
    Drive,
    /// <summary>A UNC path, <c>\\server\share\cta.png</c> (Windows).</summary>
    Unc,
}

/// <summary>
/// A footage item's source, its <c>LIST:Pin</c>: the cached media description (<c>sspc</c>), the importer's record
/// (<c>opti</c>), the path (<c>LIST:Als2</c>) and the colour settings (<c>LIST:CLRS</c>). Writes a still the way After
/// Effects' Replace Footage does, per py-aep's <c>docs/file_format.md</c> and <c>models/sources/file.py</c> (MIT,
/// measured on After Effects 2026): the media fields are re-measured from the file, and the user's Interpret Footage
/// and colour choices that After Effects keeps on a replace (alpha interpretation, pixel-aspect-independent settings,
/// the assigned profile, Linear Light, working-space and Preserve RGB) stay.
/// </summary>
internal sealed class FootageSource(RifxList pin)
{
    /// <summary>The style of an absolute path, or null for a path of neither platform (relative, drive-relative, a bare
    /// server).</summary>
    internal static PathStyle? StyleOf(string path)
    {
        if (path.Length >= 2 && path[0] == '/' && path[1] != '/')
            return PathStyle.Posix;
        if (path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')
            return PathStyle.Drive;
        // A UNC path names a server and a share; a device path (\\?\ or \\.\) names neither.
        if (UncShare(path) is ({ } server, _) && server is not ("?" or "."))
            return PathStyle.Unc;
        return null;
    }

    // The server and share of a path that starts \\server\share, either slash separating them as Windows allows.
    private static (string Server, string Share)? UncShare(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) && path[2..].Split(['\\', '/']) is [{ Length: > 0 } server, { Length: > 0 } share, ..]
            ? (server, share) : null;

    /// <summary>
    /// The path record (<c>alas</c>) of a single file, as After Effects writes it: compact JSON with sorted keys (py-aep's
    /// <c>dump_alas</c>). The platform follows the path's style (1 for a drive or UNC path, 2 for macOS); a UNC path
    /// names its server and share, and every other path leaves them empty (D7: After Effects writes the saving machine's
    /// name for a drive path, which no reader needs). The counts are After Effects' fallback, the path relative to the
    /// project file (<see cref="RelativeCounts"/>).
    /// </summary>
    internal static byte[] Alias(string path, int toProject, int toTarget)
    {
        var style = StyleOf(path) ?? throw new ArgumentException($"\"{path}\" is not an absolute path", nameof(path));
        var (server, share) = style == PathStyle.Unc ? UncShare(path)!.Value : ("", "");
        var json = $"{{\"ascendcount_base\":{toProject},\"ascendcount_target\":{toTarget},\"fullpath\":{JsonString(path)},"
            + $"\"platform\":{(style == PathStyle.Posix ? 2 : 1)},\"server_name\":{JsonString(server)},\"server_volume_name\":{JsonString(share)},"
            + "\"target_is_folder\":false}";
        return Encoding.UTF8.GetBytes(json);
    }

    /// <summary>
    /// The relative path After Effects falls back to when the absolute one is gone: the components of the project file
    /// and of the target below the deepest folder they share (py-aep's <c>relative_path_counts</c>, measured on After
    /// Effects 2026). Paths in different styles, or on different drives, shares or macOS volumes, have none: (0, 0).
    /// Windows paths compare without case.
    /// </summary>
    internal static (int ToProject, int ToTarget) RelativeCounts(string project, string target)
    {
        if (Parts(project) is not { } a || Parts(target) is not { } b || a.Style == PathStyle.Posix != (b.Style == PathStyle.Posix))
            return (0, 0);
        var comparison = a.Style == PathStyle.Posix ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int Volume(List<string> parts, PathStyle style) => style == PathStyle.Posix && parts.Count > 2 && parts[1] == "Volumes" ? 3 : 1;
        var (va, vb) = (Volume(a.Parts, a.Style), Volume(b.Parts, b.Style));
        if (va != vb || !a.Parts.Take(va).SequenceEqual(b.Parts.Take(vb), StringComparer.FromComparison(comparison)))
            return (0, 0);
        var common = 0;
        while (common < Math.Min(a.Parts.Count, b.Parts.Count) && string.Equals(a.Parts[common], b.Parts[common], comparison))
            common++;
        return (a.Parts.Count - common, b.Parts.Count - common);
    }

    // A path's components, its anchor first ("/", "C:", or "\\server\share"), as Python's PurePath.parts: "." components
    // drop out, ".." ones stay.
    private static (PathStyle Style, List<string> Parts)? Parts(string path)
    {
        if (StyleOf(path) is not { } style)
            return null;
        var separators = style == PathStyle.Posix ? new[] { '/' } : ['/', '\\'];
        var parts = path.Split(separators, StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToList();
        switch (style)
        {
            case PathStyle.Posix:
                parts.Insert(0, "/");
                break;
            case PathStyle.Unc:
                parts[0] = $@"\\{parts[0]}\{parts[1]}";
                parts.RemoveAt(1);
                break;
        }
        return (style, parts);
    }

    /// <summary>What a stored still says about its file, for writing it back unchanged.</summary>
    internal sealed record Stored(MediaInfo Info, long DataSize, bool WindowsPath);

    public RifxList Pin { get; } = pin;

    // After Effects reads a footage size as a signed 16-bit value (py-aep, AE 2026).
    internal const int MaxSize = 32767;

    private const int SspcLength = 222;

    // ---- importer codes ----

    private static string Code(MediaFormat format, bool windowsPath) => format switch
    {
        MediaFormat.Png => "png!",
        MediaFormat.Jpeg => "ZPEG",
        MediaFormat.Tiff => "TIF ",
        MediaFormat.Targa => "TPIC",
        MediaFormat.Photoshop => "8BPS",
        // BMP and GIF go through the generic still importer, STIL on Windows and IMIO on macOS; a still opens on
        // either platform with either code, so the code follows the path's platform.
        _ => windowsPath ? "STIL" : "IMIO",
    };

    private static MediaFormat? FormatOf(string code) => code switch
    {
        "png!" => MediaFormat.Png,
        "ZPEG" => MediaFormat.Jpeg,
        "TIF " => MediaFormat.Tiff,
        "TPIC" => MediaFormat.Targa,
        "8BPS" => MediaFormat.Photoshop,
        "STIL" or "IMIO" => MediaFormat.Bmp, // BMP and GIF share the importer; the record doesn't tell them apart
        _ => null,
    };

    // After Effects marks its media formats (sspc 0x70 bit 27, and 0x9C bit 3 for a single file).
    private static bool MediaFlag(MediaFormat format) => format is MediaFormat.Jpeg or MediaFormat.Bmp or MediaFormat.Gif;

    /// <summary>The data size After Effects caches: the file's length, or for a TIFF still and merged Photoshop footage
    /// the decoded pixels (width x height x channels x bytes per channel).</summary>
    public static long DataSize(MediaInfo info, long fileLength) =>
        info.Format is MediaFormat.Tiff or MediaFormat.Photoshop
            ? (long)info.Width * info.Height * info.PixelChannels * (info.BitDepth / 8)
            : fileLength;

    // ---- describing a stored still (the round trip) ----

    /// <summary>The stored still, as the values <see cref="WriteStill"/> takes; null for any other source (a movie, a
    /// sequence, one layer of a file, a solid, a placeholder).</summary>
    public Stored? Describe()
    {
        if (Pin.FindByType("sspc")?.GetBytes() is not { Length: >= SspcLength } s || Als2() is null)
            return null;
        if (FormatOf(Encoding.ASCII.GetString(s, 0x16, 4)) is not { } format)
            return null;
        if (U32(s, 0x26) != 0 || U32(s, 0xA8) != 0 || U32(s, 0xC0) != 0xFFFFFFFF)
            return null;
        var opti = Pin.FindByType("opti")?.GetBytes() ?? [];
        var info = new MediaInfo(format)
        {
            Width = (int)U32(s, 0x1E),
            Height = (int)U32(s, 0x22),
            Depth = BinaryPrimitives.ReadInt16BigEndian(s.AsSpan(0x3E)),
            HasAlpha = s[0x49] != 3,
            PixelAspect = U32(s, 0x8C) == 0 ? 1 : (double)U32(s, 0x88) / U32(s, 0x8C),
            IccProfile = StoredProfile(),
        };
        if (format is MediaFormat.Tiff or MediaFormat.Photoshop)
        {
            if (opti.Length < 0x31)
                return null;
            info = info with
            {
                PixelChannels = BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x1E)),
                BitDepth = BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x28)),
                ColorMode = BinaryPrimitives.ReadUInt16LittleEndian(opti.AsSpan(0x2A)),
                LayerCount = opti[0x30],
            };
        }
        return new Stored(info, (long)BinaryPrimitives.ReadUInt64BigEndian(s.AsSpan(0xCC)), WindowsPath());
    }

    private bool WindowsPath()
    {
        try
        {
            using var json = JsonDocument.Parse(Als2()!.FindByType("alas")!.GetBytes().AsMemory().TrimEnd((byte)0));
            return json.RootElement.TryGetProperty("platform", out var platform) && platform.GetInt32() == 1;
        }
        catch (Exception e) when (e is JsonException or NullReferenceException or InvalidOperationException)
        {
            return false;
        }
    }

    // The embedded profile's bytes, from the Mcsp envelope, when epid names one.
    private byte[]? StoredProfile()
    {
        if (Clrs() is not { } clrs || clrs.FindByType("epid")?.GetBytes() is not { } epid || epid.All(b => b == 0xFF))
            return null;
        var at = clrs.Blocks.FindIndex(b => b.Type == "Mcsp");
        if (at < 0 || at + 1 >= clrs.Blocks.Count || clrs.Blocks[at + 1].GetBytes() is not { Length: > 0 } envelope)
            return null;
        using var json = JsonDocument.Parse(envelope);
        if (json.RootElement.GetProperty("baseProfileType").GetInt32() != 2)
            return null;
        return Convert.FromBase64String(json.RootElement.GetProperty("baseColorProfile").GetProperty("colorProfileData").GetString()!);
    }

    // ---- writing a still ----

    /// <summary>
    /// Describes a still in the Pin: <c>sspc</c>, <c>opti</c> and the colour records re-measured from
    /// <paramref name="info"/>; a sequence's chunks and a layer's name removed. Every new chunk is built before any is
    /// written, so a refusal leaves the Pin as it was.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The size is beyond what After Effects can hold.</exception>
    /// <exception cref="InvalidOperationException">The Pin lacks a chunk a file source has.</exception>
    public void WriteStill(MediaInfo info, long dataSize, bool windowsPath)
    {
        if (info.Width is < 0 or > MaxSize || info.Height is < 0 or > MaxSize)
            throw new ArgumentOutOfRangeException(nameof(info), $"{info.Width}x{info.Height} pixels is beyond the {MaxSize} pixels a side After Effects footage holds");
        if (Pin.FindByType("sspc") is not { } sspcBlock || sspcBlock.GetBytes().Length < SspcLength)
            throw new InvalidOperationException("The footage source has no media description (sspc) to write");
        if (Pin.FindByType("opti") is not { } optiBlock)
            throw new InvalidOperationException("The footage source has no importer record (opti) to write");
        if (Als2() is null)
            throw new InvalidOperationException("The footage source is not a file (it has no path)");
        if (Clrs() is not { } clrs)
            throw new InvalidOperationException("The footage source has no colour settings (CLRS) to write");

        var code = Code(info.Format, windowsPath);
        var sspc = Sspc(sspcBlock.GetBytes(), info, code, dataSize);
        var opti = Opti(info, code);
        var colors = Colors(clrs, info);

        // Commit: nothing below can fail.
        sspcBlock.SetBytes(sspc);
        optiBlock.SetBytes(opti);
        clrs.Blocks.Clear();
        clrs.Blocks.AddRange(colors);
        var sspcAt = Pin.Blocks.IndexOf(sspcBlock);
        if (sspcAt + 1 < Pin.Blocks.Count && Pin.Blocks[sspcAt + 1].Type == "Utf8")
            Pin.Blocks[sspcAt + 1].SetBytes([]); // no layer of the file
        // A sequence's prefix and extension, or its frame names, sit between the path and the record.
        var pathAt = Pin.Blocks.FindIndex(b => b.Data is RifxList { Identifier: "Als2" });
        var optiAt = Pin.Blocks.IndexOf(optiBlock);
        if (pathAt >= 0 && optiAt > pathAt + 1)
            Pin.Blocks.RemoveRange(pathAt + 1, optiAt - pathAt - 1);
    }

    private static byte[] Sspc(byte[] old, MediaInfo info, string code, long dataSize)
    {
        var s = old.ToArray();
        Encoding.ASCII.GetBytes(code, s.AsSpan(0x16));
        Put32(s, 0x1E, (uint)info.Width);
        Put32(s, 0x22, (uint)info.Height);
        Put32(s, 0x26, 0); // a still: no duration, over any divisor that isn't 0
        if (U32(s, 0x2A) == 0)
            Put32(s, 0x2A, 600);
        Put32(s, 0x32, 600);
        Put32(s, 0x3A, 0);
        BinaryPrimitives.WriteInt16BigEndian(s.AsSpan(0x3E), (short)info.Depth);
        s[0x40] = s[0x41] = 1;
        // Alpha: none, or the interpretation the item had (straight when it had none). Byte and bit must agree.
        if (!info.HasAlpha)
            s[0x49] = 3;
        else if (s[0x49] is not (0 or 1 or 2))
            s[0x49] = 0;
        s[0x45] = (byte)((s[0x45] & ~1) | (s[0x49] == 1 ? 1 : 0));
        s.AsSpan(0x4A, 4).Clear(); // no field label
        s[0x4F] = 1;
        s[0x53] = s[0x57] = 0; // fields off
        s.AsSpan(0x60, 6).Clear(); // no audio
        var media = MediaFlag(info.Format);
        Put32(s, 0x70, (U32(s, 0x70) & ~0x08000801u) | (media ? 0x08000000u : 0)); // missing and scripted bits off
        s[0x74] = 0;
        Put32(s, 0x76, 0); // unstamped: After Effects re-reads the file on open (D9)
        Put32(s, 0x7E, 1); // played once (D11)
        var (dividend, divisor) = Aspect(info.PixelAspect, U32(s, 0x88), U32(s, 0x8C));
        Put32(s, 0x88, dividend);
        Put32(s, 0x8C, divisor);
        Put32(s, 0x90, 0); // no pulldown
        Put32(s, 0x94, 0); // no conformed rate (D11)
        Put32(s, 0x98, 0);
        Put32(s, 0x9C, (U32(s, 0x9C) & ~8u) | (media ? 8u : 0));
        BinaryPrimitives.WriteDoubleBigEndian(s.AsSpan(0xA0), 0);
        s.AsSpan(0xA8, 0x14).Clear(); // a single file
        Put32(s, 0xBC, 0xFFFFFFFF); // the whole file, no layer
        Put32(s, 0xC0, 0xFFFFFFFF);
        s[0xC7] = 1; // full frame
        s[0xC9] = 2;
        BinaryPrimitives.WriteUInt64BigEndian(s.AsSpan(0xCC), (ulong)Math.Max(dataSize, 0));
        s[0xD4] = 1;
        s.AsSpan(0xD6, 8).Clear(); // no start timecode
        return s;
    }

    // The aspect as dividend and divisor: the stored terms when they already say it, else the nearest simple fraction.
    private static (uint, uint) Aspect(double aspect, uint oldDividend, uint oldDivisor)
    {
        if (oldDivisor != 0 && (double)oldDividend / oldDivisor == aspect)
            return (oldDividend, oldDivisor);
        if (!(aspect > 0) || !double.IsFinite(aspect))
            return (1, 1);
        // Continued fraction, denominators up to 10,000 (After Effects' own aspects are 1/1, 4/3, 10/11, 768/702).
        long p0 = 0, q0 = 1, p1 = 1, q1 = 0;
        var x = aspect;
        for (var i = 0; i < 32; i++)
        {
            var a = (long)Math.Floor(x);
            var (p2, q2) = (a * p1 + p0, a * q1 + q0);
            if (q2 > 10000 || p2 > uint.MaxValue)
                break;
            (p0, q0, p1, q1) = (p1, q1, p2, q2);
            if (x - a < 1e-12)
                break;
            x = 1 / (x - a);
        }
        return q1 == 0 ? (1u, 1u) : ((uint)p1, (uint)q1);
    }

    private static byte[] Opti(MediaInfo info, string code) => info.Format switch
    {
        MediaFormat.Tiff => PhotoshopRecord("TIF ", " FIT", info),
        MediaFormat.Photoshop => PhotoshopRecord("8BPS", "SPB8", info),
        MediaFormat.Targa => PluginRecord(code),
        _ => GenericRecord(code), // PNG too: After Effects' own 322-byte PNG record isn't transplanted (py-aep)
    };

    // The 58-byte record of After Effects' media importers: kind, version 5, length; the code reversed, FFFFFFFF, no
    // codec, a picture word and a 1.
    private static byte[] GenericRecord(string code)
    {
        var b = new byte[58];
        Encoding.ASCII.GetBytes(code, b);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), 5);
        Put32(b, 6, 58);
        Encoding.ASCII.GetBytes(new string(code.Reverse().ToArray()), b.AsSpan(0x1E));
        Put32(b, 0x22, 0xFFFFFFFF);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x2A), 1); // it has a picture
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x2E), 1);
        return b;
    }

    // The Photoshop-plug-in envelope Targa is read through: version 0x2E, length 30, 4 for Targa, an empty block.
    private static byte[] PluginRecord(string code)
    {
        var b = new byte[30];
        Encoding.ASCII.GetBytes(code, b);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), 0x2E);
        Put32(b, 6, 30);
        b[0x0A] = 4;
        return b;
    }

    // The 602-byte record of whole Photoshop files and TIFF stills; the image fields copy the Photoshop header,
    // little-endian, as After Effects reads the image.
    private static byte[] PhotoshopRecord(string code, string signature, MediaInfo info)
    {
        var b = new byte[602];
        Encoding.ASCII.GetBytes(code, b);
        BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(4), 0x0109);
        Put32(b, 6, 602);
        b[0x0C] = b[0x0D] = 1;
        Put32(b, 0x0E, 0xFFFFFFFF); // the whole file
        Encoding.ASCII.GetBytes(signature, b.AsSpan(0x12));
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x16), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x1E), (ushort)info.PixelChannels);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x20), (uint)info.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(0x24), (uint)info.Width);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x28), (ushort)info.BitDepth);
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(0x2A), (ushort)info.ColorMode);
        b[0x30] = (byte)Math.Min(info.LayerCount, 255);
        return b;
    }

    // ---- colour records ----

    private static readonly byte[] Unset = Enumerable.Repeat((byte)0xFF, 16).ToArray();

    // The CLRS children after a replace: After Effects re-measures the embedded profile (epid, the mcsp and Mcsp
    // envelopes, empd) and keeps everything else, the assigned profile (apid, ocsp) included.
    private static List<RifxBlock> Colors(RifxList clrs, MediaInfo info)
    {
        var blocks = clrs.Blocks.ToList();
        if (blocks.Find(b => b.Type == "epid") is null || blocks.FindIndex(b => b.Type == "Mcsp") is var m && (m < 0 || m + 1 >= blocks.Count || blocks[m + 1].Type != "Utf8"))
            throw new InvalidOperationException("The footage's colour settings (CLRS) lack the records a file source has");
        // Drop the old embedded records: an empd or mcsp marker and the Utf8 that follows it.
        for (var i = blocks.Count - 2; i >= 0; i--)
            if (blocks[i].Type is "empd" or "mcsp" && blocks[i + 1].Type == "Utf8")
                blocks.RemoveRange(i, 2);

        var profile = EmbeddedProfile(info);
        var epidAt = blocks.FindIndex(b => b.Type == "epid");
        blocks[epidAt] = Block("epid", profile is null ? Unset.ToArray() : ProfileId(profile));
        var mcspAt = blocks.FindIndex(b => b.Type == "Mcsp");
        var envelope = profile is null ? [] : Encoding.UTF8.GetBytes(Envelope(ProfileDescription(profile) ?? "", profile));
        blocks[mcspAt + 1] = Block("Utf8", envelope);
        if (profile is not null)
            blocks.InsertRange(mcspAt, [Block("mcsp", [1]), Block("Utf8", envelope.ToArray())]);
        return blocks;
    }

    // The profile After Effects records as embedded. A TIFF or Photoshop file with a profile that isn't RGB is recorded
    // by name instead (empd), which AepSharp doesn't write yet: such a file is recorded without one, and the item's
    // assigned profile applies.
    private static byte[]? EmbeddedProfile(MediaInfo info)
    {
        if (info.IccProfile is not { Length: >= 132 } icc)
            return null;
        if (info.Format is MediaFormat.Tiff or MediaFormat.Photoshop && !icc.AsSpan(16, 4).SequenceEqual("RGB "u8))
            return null;
        return icc;
    }

    private static RifxBlock Block(string type, byte[] data) => new() { Type = type, Data = data, Size = (uint)data.Length };

    /// <summary>The ICC profile ID (ISO 15076-1 7.2.18): the MD5 of the profile with its flags, rendering intent and ID
    /// fields zeroed.</summary>
    internal static byte[] ProfileId(byte[] profile)
    {
        var b = profile.ToArray();
        b.AsSpan(44, 4).Clear();
        b.AsSpan(64, 4).Clear();
        b.AsSpan(84, 16).Clear();
        return MD5.HashData(b);
    }

    /// <summary>The profile's <c>desc</c> text (ICC v2 textDescriptionType or v4 multiLocalizedUnicodeType).</summary>
    internal static string? ProfileDescription(byte[] d)
    {
        if (d.Length < 132)
            return null;
        // Offsets and lengths are read as longs: a damaged profile's can't wrap past the checks. A name out of bounds is
        // no name.
        long count = U32(d, 128);
        for (long i = 0, at = 132; i < count && at + 12 <= d.Length; i++, at += 12)
        {
            if (!d.AsSpan((int)at, 4).SequenceEqual("desc"u8))
                continue;
            long tag = U32(d, (int)at + 4);
            if (tag + 12 > d.Length)
                return null;
            var type = Encoding.ASCII.GetString(d, (int)tag, 4);
            if (type == "desc")
            {
                var end = tag + 12 + U32(d, (int)tag + 8);
                return end > d.Length ? null : Encoding.ASCII.GetString(d, (int)tag + 12, (int)(end - tag - 12)).TrimEnd('\0');
            }
            if (type == "mluc" && tag + 28 <= d.Length && U32(d, (int)tag + 8) > 0)
            {
                long length = U32(d, (int)tag + 20);
                var start = tag + U32(d, (int)tag + 24);
                return start + length > d.Length ? null : Encoding.BigEndianUnicode.GetString(d, (int)start, (int)length).TrimEnd('\0');
            }
            return null;
        }
        return null;
    }

    // An Adobe ICC envelope as After Effects writes it: compact JSON, fixed key order, non-ASCII characters raw.
    internal static string Envelope(string name, byte[] profile) =>
        $"{{\"baseColorProfile\":{{\"colorProfileData\":\"{Convert.ToBase64String(profile)}\",\"colorProfileName\":{JsonString(name)}}},\"baseProfileType\":2}}";

    // A JSON string as Python's json.dumps(ensure_ascii=False) writes it.
    private static string JsonString(string s)
    {
        var b = new StringBuilder("\"");
        foreach (var c in s)
            b.Append(c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                '\n' => "\\n",
                '\r' => "\\r",
                '\t' => "\\t",
                '\b' => "\\b",
                '\f' => "\\f",
                < ' ' => $"\\u{(int)c:x4}",
                _ => c.ToString(),
            });
        return b.Append('"').ToString();
    }

    // ---- helpers ----

    private RifxList? Als2() => Pin.Blocks.Select(b => b.Data).OfType<RifxList>().FirstOrDefault(l => l.Identifier == "Als2");
    private RifxList? Clrs() => Pin.Blocks.Select(b => b.Data).OfType<RifxList>().FirstOrDefault(l => l.Identifier == "CLRS");
    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));
    private static void Put32(byte[] b, int at, uint v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(at), v);
}
