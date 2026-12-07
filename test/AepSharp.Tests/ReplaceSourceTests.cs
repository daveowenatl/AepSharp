using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// <c>AepItem.ReplaceSource</c>: a file footage item takes a new still, probed from the media file and written into its
/// <c>Pin</c> (FootageWriteTests covers the bytes). The item's model follows; a refusal changes nothing.
/// </summary>
public class ReplaceSourceTests
{
    private static RifxBlock Block(string type, byte[] data) => new() { Type = type, Size = (uint)data.Length, Data = data };

    private static AepItem Footage(string name = "", RifxList? pin = null, bool proxy = false, byte[]? nameBytes = null)
    {
        var idta = new byte[20];
        BinaryPrimitives.WriteUInt16BigEndian(idta, 0x07);
        BinaryPrimitives.WriteUInt32BigEndian(idta.AsSpan(16), 42);
        var item = new RifxList { Identifier = "Item" };
        item.Blocks.Add(Block("Utf8", nameBytes ?? Encoding.UTF8.GetBytes(name)));
        item.Blocks.Add(Block("idta", idta));
        item.Blocks.Add(new RifxBlock { Type = "LIST", Data = pin ?? FootageWriteTests.MoviePin() });
        if (proxy)
            item.Blocks.Add(new RifxBlock { Type = "LIST", Data = FootageWriteTests.MoviePin() });
        return AepItem.Parse(item, new AepProject());
    }

    private sealed class TempFile : IDisposable
    {
        public string Path { get; }
        public TempFile(string extension, byte[] bytes)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"aepsharp-replace-{Guid.NewGuid():N}{extension}");
            File.WriteAllBytes(Path, bytes);
        }
        public void Dispose() => File.Delete(Path);
    }

    private static byte[] Png(int width = 320, int height = 200) => MediaProbeTests.Png(width, height, 8, 6);

    private static byte[] Bmp(int width, int height) => MediaProbeTests.Bmp(width, height);

    private static string Code(AepItem item) => Encoding.ASCII.GetString(item.SourcePin!.FindByType("sspc")!.GetBytes(), 0x16, 4);

    [Fact]
    public void AMovieReplacedByAPngBecomesThatStill()
    {
        using var png = new TempFile(".png", Png());
        var item = Footage();
        Assert.Equal((1920, 1080), (item.Width, item.Height));

        item.ReplaceSource(png.Path);

        Assert.Equal((320, 200), (item.Width, item.Height));
        Assert.Equal(FootageType.Image, item.FootageType);
        Assert.Equal((0.0, 0.0), (item.DurationSeconds, item.Framerate));
        Assert.Equal(png.Path, item.SourcePath);
        Assert.Equal("png!", Code(item));
        Assert.True(item.SourceReplaced);
    }

    [Fact]
    public void AnUnnamedItemTakesTheNewFileNameAndANamedOneKeepsItsName()
    {
        using var png = new TempFile(".png", Png());
        var unnamed = Footage();
        unnamed.ReplaceSource(png.Path);
        Assert.Equal(Path.GetFileName(png.Path), unnamed.Name);

        var named = Footage("Hero");
        named.ReplaceSource(png.Path);
        Assert.Equal("Hero", named.Name);
    }

    [Fact]
    public void TheStoredPathCanNameAnotherMachinesFile()
    {
        using var bmp = new TempFile(".bmp", Bmp(8, 6));
        var item = Footage();
        item.ReplaceSource(@"\\render\media\cta.bmp", bmp.Path);
        Assert.Equal(@"\\render\media\cta.bmp", item.SourcePath);
        Assert.Equal("STIL", Code(item)); // BMP on a Windows path: the Windows importer
        Assert.Equal((8, 6), (item.Width, item.Height));
        Assert.Equal("cta.bmp", item.Name);

        item.ReplaceSource("/Volumes/media/cta.bmp", bmp.Path);
        Assert.Equal("IMIO", Code(item));
        item.ReplaceSource(@"D:\media\cta.bmp", bmp.Path);
        Assert.Equal("STIL", Code(item));
    }

    // A file cut short (an interrupted download) is refused before the item changes.
    [Fact]
    public void AFileCutShortIsRefusedAndTheItemKeepsItsSource()
    {
        using var bmp = new TempFile(".bmp", Bmp(8, 6)[..54]);
        var item = Footage();
        var (path, width, height) = (item.SourcePath, item.Width, item.Height);
        Assert.Throws<InvalidDataException>(() => item.ReplaceSource("/Volumes/media/cta.bmp", bmp.Path));
        Assert.Equal((path, width, height), (item.SourcePath, item.Width, item.Height));
    }

    // A name record holding an empty wrapped string reads as no name, here as when the project is parsed.
    [Fact]
    public void AnEmptyWrappedNameIsNoName()
    {
        using var png = new TempFile(".png", Png());
        var item = Footage(nameBytes: [.. "Utf8"u8, 0, 0, 0, 0]);
        Assert.Equal("", item.Name);
        item.ReplaceSource("/Volumes/media/cta.png", png.Path);
        Assert.Equal("cta.png", item.Name);
    }

    public static TheoryData<string> PathsOfNoStyle => new() { "cta.png", @"media\cta.png", "./cta.png", "C:cta.png", @"\\server", "",
        @"\\?\C:\media\cta.png", @"\\.\pipe\cta.png", @"\\?\UNC\render\media\cta.png" }; // device paths name no file share

    [Theory]
    [MemberData(nameof(PathsOfNoStyle))]
    public void APathOfNoPlatformsStyleIsRefused(string path)
    {
        using var png = new TempFile(".png", Png());
        var item = Footage();
        Assert.ThrowsAny<ArgumentException>(() => item.ReplaceSource(path, png.Path));
        Assert.Equal(1920, item.Width);
    }

    [Fact]
    public void RefusalsChangeNothing()
    {
        var item = Footage();
        var before = Snapshot(item);
        Assert.Throws<FileNotFoundException>(() => item.ReplaceSource("/nowhere/" + Guid.NewGuid() + ".png"));
        using (var mov = new TempFile(".mov", new byte[64]))
            Assert.Throws<NotSupportedException>(() => item.ReplaceSource(mov.Path));
        using (var bad = new TempFile(".png", [1, 2, 3]))
            Assert.Throws<InvalidDataException>(() => item.ReplaceSource(bad.Path));
        using (var huge = new TempFile(".png", Png(40000, 10)))
            Assert.Throws<ArgumentOutOfRangeException>(() => item.ReplaceSource(huge.Path));
        Assert.Equal(before, Snapshot(item));
        Assert.Equal((1920, 1080, "a layer"), (item.Width, item.Height, Encoding.UTF8.GetString(item.SourcePin!.Blocks[1].GetBytes())));
        Assert.False(item.SourceReplaced);
    }

    [Fact]
    public void ANullPathOrAMissingPathRecordIsRefused()
    {
        using var png = new TempFile(".png", Png());
        Assert.Throws<ArgumentNullException>(() => Footage().ReplaceSource(null!, png.Path));

        var pin = FootageWriteTests.MoviePin();
        pin.SublistFind("Als2")!.Blocks.RemoveAll(b => b.Type == "alas");
        var item = Footage(pin: pin);
        var before = Snapshot(item);
        var e = Assert.Throws<InvalidOperationException>(() => item.ReplaceSource(png.Path));
        Assert.Contains("path record", e.Message);
        Assert.Equal(before, Snapshot(item));
    }

    [Fact]
    public void AnAnimatedGifIsRefusedAsAMovieIs()
    {
        using var gif = new TempFile(".gif", MediaProbeTests.Gif(3, 5));
        var item = Footage();
        var before = Snapshot(item);
        var e = Assert.Throws<NotSupportedException>(() => item.ReplaceSource(gif.Path));
        Assert.Contains("animated", e.Message);
        Assert.Equal(before, Snapshot(item));

        using var still = new TempFile(".gif", MediaProbeTests.Gif(1, 0));
        item.ReplaceSource(still.Path);
        Assert.Equal((20, 10, FootageType.Image), (item.Width, item.Height, item.FootageType));
    }

    [Fact]
    public void TheStoredPathMustNameTheProbedFilesFormat()
    {
        using var png = new TempFile(".png", Png());
        var item = Footage();
        var before = Snapshot(item);
        Assert.Throws<ArgumentException>(() => item.ReplaceSource("/Volumes/media/cta.jpg", png.Path));
        Assert.Throws<ArgumentException>(() => item.ReplaceSource("/Volumes/media/cta", png.Path));
        Assert.Equal(before, Snapshot(item));
        item.ReplaceSource(@"D:\media\CTA.PNG", png.Path); // the extension's case doesn't matter
        Assert.Equal("png!", Code(item));
    }

    [Fact]
    public void AMergedPhotoshopFileIsPhotoshopFootage()
    {
        using var psd = new TempFile(".psd", MediaProbeTests.Psd(1, 3, 8, 3, [], MediaProbeTests.Flattened));
        var item = Footage();
        item.ReplaceSource(psd.Path);
        Assert.Equal((250, 150, FootageType.Photoshop), (item.Width, item.Height, item.FootageType));
    }

    [SkippableFact]
    public void AReplacedPhotoshopStillReadsBackAsItsModelSays()
    {
        var project = AepProject.Open(CorpusFile("footage-precomp.aep"));
        var item = project.Items.Values.Single(i => i.Name == "still.tga");
        using var psd = new TempFile(".psd", MediaProbeTests.Psd(1, 3, 8, 3, [], MediaProbeTests.Flattened));
        item.ReplaceSource(psd.Path);
        using var saved = new MemoryStream();
        project.Save(saved);
        saved.Position = 0;
        var reread = AepProject.FromStream(saved).Items[item.Id];
        Assert.Equal((item.Width, item.Height, item.FootageType), (reread.Width, reread.Height, reread.FootageType));
    }

    // An embedded profile whose desc tag points or measures past its end: the profile is kept, with no name.
    public static TheoryData<uint, uint, string> DamagedDescriptions => new()
    {
        { 0xFFFFFFF8, 10, "desc" }, // the tag's offset wraps past the end
        { 150, 0xFFFFFFFF, "desc" }, // the text's length wraps
        { 150, 0xFFFFFFFF, "mluc" }, // a record's length wraps
    };

    private static byte[] Profile(uint tag, uint length, string type)
    {
        var icc = new byte[200];
        "RGB "u8.CopyTo(icc.AsSpan(16));
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(128), 1);
        "desc"u8.CopyTo(icc.AsSpan(132));
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(136), tag);
        if (tag != 150)
            return icc;
        Encoding.ASCII.GetBytes(type).CopyTo(icc, 150);
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(158), type == "mluc" ? 1 : length);
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(170), length); // mluc: the record's length
        BinaryPrimitives.WriteUInt32BigEndian(icc.AsSpan(174), 28); // and its offset
        return icc;
    }

    [Theory]
    [MemberData(nameof(DamagedDescriptions))]
    public void ADamagedProfileNameIsNoName(uint tag, uint length, string type)
    {
        var icc = Profile(tag, length, type);
        Assert.Null(AepSharp.Footage.FootageSource.ProfileDescription(icc));
        using var png = new TempFile(".png", MediaProbeTests.Png(8, 8, 8, 2, MediaProbeTests.Iccp(icc)));
        var item = Footage();
        item.ReplaceSource(png.Path);
        Assert.Equal(8, item.Width);
    }

    private static string Snapshot(AepItem item) => string.Join("|", item.SourcePin!.Blocks.Select(b => b.Data is byte[] d ? Convert.ToHexString(d) : b.Type));

    [Fact]
    public void AnItemWithAProxyIsRefused()
    {
        using var png = new TempFile(".png", Png());
        var item = Footage(proxy: true);
        var e = Assert.Throws<InvalidOperationException>(() => item.ReplaceSource(png.Path));
        Assert.Contains("proxy", e.Message);
    }

    [Fact]
    public void OnlyFileFootageCanBeReplaced()
    {
        using var png = new TempFile(".png", Png());
        var project = AepProject.Open("data/Item-01.aep");
        foreach (var item in project.Items.Values.Where(i => i.SourcePath is null))
            Assert.Throws<InvalidOperationException>(() => item.ReplaceSource(png.Path));
    }

    // ---- through a whole project ----

    private static string CorpusFile(string name)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");
        return Path.Combine(folder!, name);
    }

    [SkippableFact]
    public void AReplacedStillIsReadBackFromTheSavedProject()
    {
        var file = CorpusFile("footage-precomp.aep");
        using var png = new TempFile(".png", Png(100, 50));
        var project = AepProject.Open(file);
        var tga = project.Items.Values.Single(i => i.Name == "still.tga");
        tga.ReplaceSource(png.Path);

        using var saved = new MemoryStream();
        project.Save(saved);
        saved.Position = 0;
        var reread = AepProject.FromStream(saved).Items[tga.Id];
        Assert.Equal((100, 50, FootageType.Image), (reread.Width, reread.Height, reread.FootageType));
        Assert.Equal("png!", Code(reread));
        Assert.Equal(png.Path, reread.SourcePath);
        Assert.Equal(Path.GetFileName(png.Path), reread.Name);
    }

    // An .aepx keeps the path as <fileReference> attributes; the reader turns them into alas JSON (D15·12).
    [SkippableFact]
    public void AnAepxFootageItemIsReplacedAndSavedAsAnAep()
    {
        var xml = File.ReadAllText(CorpusFile("aepx-pair.aepx"));
        // Turn the solid into file footage: the PNG description of footage-precomp's still, and a path.
        var source = AepProject.Open(CorpusFile("footage-precomp.aep")).Items.Values.Single(i => i.Name == "test8x8.png").SourcePin!;
        string Hex(string type) => Convert.ToHexString(source.FindByType(type)!.GetBytes()).ToLowerInvariant();
        var pinAt = xml.IndexOf("<Pin>", StringComparison.Ordinal);
        var sspcAt = xml.IndexOf("<sspc bdata=\"", pinAt, StringComparison.Ordinal);
        var sspcEnd = xml.IndexOf("/>", sspcAt, StringComparison.Ordinal) + 2;
        var optiAt = xml.IndexOf("<opti bdata=\"", pinAt, StringComparison.Ordinal);
        var optiEnd = xml.IndexOf("/>", optiAt, StringComparison.Ordinal) + 2;
        xml = xml[..sspcAt] + $"<sspc bdata=\"{Hex("sspc")}\"/><string/><Als2><fileReference fullpath=\"/Users/x/old.png\" platform=\"2\" ascendcount_base=\"0\" ascendcount_target=\"0\" target_is_folder=\"0\"/></Als2>"
            + xml[(xml.IndexOf("<string/>", sspcEnd, StringComparison.Ordinal) + "<string/>".Length)..optiAt]
            + $"<opti bdata=\"{Hex("opti")}\"/>" + xml[optiEnd..];
        using var aepx = new MemoryStream(Encoding.UTF8.GetBytes(xml));
        var project = AepProject.FromStream(aepx);
        var item = project.Items.Values.Single(i => i.SourcePath == "/Users/x/old.png");

        using var png = new TempFile(".png", Png(64, 32));
        item.ReplaceSource(png.Path);
        using var saved = new MemoryStream();
        project.Save(saved);
        saved.Position = 0;
        var reread = AepProject.FromStream(saved).Items[item.Id];
        Assert.Equal((64, 32, FootageType.Image), (reread.Width, reread.Height, reread.FootageType));
        Assert.Equal(png.Path, reread.SourcePath);
    }
}
