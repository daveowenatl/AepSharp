using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// The version words of <c>head</c> and <c>svap</c>, and the XML form <c>.aepx</c>: read into the same chunk
/// tree as the <c>.aep</c> saved from the same state (EffectCraft's aep-format.md §1).
/// </summary>
public class AepxAndVersionTests
{
    [Theory]
    [InlineData(0x0f110e02u, 26, 2, 1, 6, 2, "26.2.1x2")]
    [InlineData(0x0f0b0661u, 25, 6, 0, 6, 0x61, "25.6.0x97")]
    [InlineData(0x0f030641u, 24, 6, 0, 6, 0x41, "24.6.0x65")]
    public void VersionWordsDecodeAsAfterEffectsReportsThem(uint word, int major, int minor, int bugFix, int stage, int build, string text)
    {
        var version = AeVersion.Decode(word);

        Assert.Equal((major, minor, bugFix, stage, build), (version.Major, version.Minor, version.BugFix, version.Stage, version.Build));
        Assert.Equal(word, version.Word);
        Assert.Equal(text, version.ToString());
    }

    private static string? Corpus(string file)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, file);
        Skip.If(path is null || !File.Exists(path), "AEPSHARP_CORPUS not set");
        return path;
    }

    // The container's bytes with the save counter (head bytes 16-19) zeroed and the XMP packet left out:
    // the only things that differ between an .aep and the .aepx saved right after it.
    private static byte[] Comparable(RifxList root)
    {
        root.TrailingBytes = null;
        if (root.FindByType("head") is { } head)
        {
            var bytes = head.GetBytes().ToArray();
            bytes.AsSpan(16, 4).Clear();
            head.Data = bytes;
        }
        return RifxWriter.ToBytes(root);
    }

    [SkippableFact]
    public void AepxReadsIntoTheTreeOfItsAep()
    {
        var aep = RifxReader.FromStream(File.OpenRead(Corpus("aepx-pair.aep")!));
        var aepx = AepxReader.FromStream(File.OpenRead(Corpus("aepx-pair.aepx")!));

        Assert.NotNull(aepx.TrailingBytes);
        Assert.StartsWith("<?xpacket", Encoding.UTF8.GetString(aepx.TrailingBytes!));
        Assert.Equal(Comparable(aep), Comparable(aepx));
    }

    [SkippableFact]
    public void AepxOpensAsTheSameProject()
    {
        var aep = AepProject.Open(Corpus("aepx-pair.aep")!);
        var aepx = AepProject.Open(Corpus("aepx-pair.aepx")!);

        Assert.Equal(aep.Items.Count, aepx.Items.Count);
        Assert.Equal(aep.Items.Values.Select(i => i.Name).Order(), aepx.Items.Values.Select(i => i.Name).Order());
        Assert.Equal("26.2.1x2", aepx.FileVersion.ToString());
        Assert.Equal(aep.SavedByVersion, aepx.SavedByVersion);
    }

    [Theory]
    [InlineData(0x0b0006ebu)]
    [InlineData(0x0b708e4au)]
    public void OlderWordsKeepTheirWordButAreNotDecoded(uint word)
    {
        var version = AeVersion.Decode(word);

        Assert.False(version.IsKnownLayout);
        Assert.Equal((0, 0, 0), (version.Major, version.Minor, version.Build));
        Assert.Equal($"0x{word:x8}", version.ToString());
    }

    [Fact]
    public void FixtureExposesItsVersionWord()
    {
        var project = AepProject.Open(Path.Combine("data", "Item-01.aep"));

        Assert.Equal(0x0b0006ebu, project.FileVersion!.Value.Word);
        Assert.False(project.FileVersion.Value.IsKnownLayout);
    }

    private static RifxList ReadXml(string xml) => AepxReader.FromStream(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

    private const string Open = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<AfterEffectsProject xmlns=\"http://www.adobe.com/products/aftereffects\">";

    [Fact]
    public void ElementsMapToChunks()
    {
        var root = ReadXml(Open + """
            <head bdata="0a0b"/>
            <Pin><tdsn><string>Name</string></tdsn><numS><string>7</string></numS><ppSn><string>150.000000000</string></ppSn></Pin>
            <Pefl>
            </Pefl>
            <btdk bdata="3c3c"/>
            <Als2><fileReference fullpath="C:\a.mov" platform="Win" target_is_folder="false" ascendcount_base="2"/></Als2>
            <string>  spaced </string>
            <toolong bdata="00"/>
            <ProjectXMPMetadata><![CDATA[<?xpacket?>]]></ProjectXMPMetadata>
            </AfterEffectsProject>
            """);

        Assert.Equal(["head", "LIST", "LIST", "LIST", "LIST", "Utf8"], root.Blocks.Select(b => b.Type));
        Assert.Equal(new byte[] { 0x0a, 0x0b }, root.Blocks[0].GetBytes());
        var pin = root.SublistFind("Pin ")!;
        Assert.Equal("Name", pin.FindByType("tdsn")!.ToAsciiString());
        Assert.Equal(new byte[] { 0, 0, 0, 7 }, pin.FindByType("numS")!.GetBytes());
        Assert.Equal(new byte[] { 0x40, 0x62, 0xC0, 0, 0, 0, 0, 0 }, pin.FindByType("ppSn")!.GetBytes());
        Assert.Empty(root.SublistFind("Pefl")!.Blocks);
        Assert.Equal("<<"u8.ToArray(), root.SublistFind("btdk")!.RawPayload);
        Assert.Equal("""{"fullpath":"C:\\a.mov","platform":1,"target_is_folder":false,"ascendcount_base":2}""",
            Encoding.UTF8.GetString(root.SublistFind("Als2")!.FindByType("alas")!.GetBytes()));
        Assert.Equal("  spaced ", Encoding.UTF8.GetString(root.Blocks[5].GetBytes()));
        Assert.Equal("<?xpacket?>", Encoding.UTF8.GetString(root.TrailingBytes!));
    }

    [Theory]
    [InlineData("<!DOCTYPE x [<!ENTITY a \"aaaa\">]><AfterEffectsProject/>")]
    [InlineData("<NotAProject/>")]
    [InlineData("<AfterEffectsProject><head bdata=\"0g\"/></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><head bdata=\"abc\"/></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><numS><string>x</string></numS></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><Fold></AfterEffectsProject>")]
    [InlineData("<AfterEffectsProject><Fold>")]
    public void MalformedAepxFailsCleanly(string xml) =>
        Assert.Throws<InvalidDataException>(() => ReadXml(xml));

    [Fact]
    public void DeepNestingIsRefused()
    {
        var xml = "<AfterEffectsProject>" + string.Concat(Enumerable.Repeat("<a>", 200)) + string.Concat(Enumerable.Repeat("</a>", 200)) + "</AfterEffectsProject>";
        Assert.Throws<InvalidDataException>(() => ReadXml(xml));
    }

    [Theory]
    [InlineData("<?xml version=\"1.0\"?><AfterEffectsProject><head bdata=\"00\"/></AfterEffectsProject>")]
    [InlineData("\uFEFF  \n<AfterEffectsProject><head bdata=\"00\"/></AfterEffectsProject>")]
    public void XmlIsToldFromItsFirstBytes(string xml) =>
        Assert.Equal("head", AepProject.ReadTree(new MemoryStream(Encoding.UTF8.GetBytes(xml))).Blocks.Single().Type);

    [Fact]
    public void RifxIsToldFromItsSignature()
    {
        byte[] bytes = [.. "RIFX"u8, 0, 0, 0, 12, .. "Egg!"u8, .. "head"u8, 0, 0, 0, 0];
        Assert.Equal("head", AepProject.ReadTree(new MemoryStream(bytes)).Blocks.Single().Type);
    }

    [Theory]
    [InlineData("")]
    [InlineData("RIF")]
    [InlineData("garbage")]
    public void NeitherFormFailsCleanly(string head)
    {
        var ex = Record.Exception(() => AepProject.ReadTree(new MemoryStream(Encoding.UTF8.GetBytes(head))));
        Assert.True(ex is InvalidDataException or EndOfStreamException, ex?.GetType().Name);
    }
}
