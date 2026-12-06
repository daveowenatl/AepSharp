using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// File footage without a name of its own shows the name After Effects gives it: an image sequence its numbered name
/// (not its folder's), one layer of a Photoshop file <c>layer/file</c>.
/// </summary>
public class FootageNameTests
{
    // The corpus's two sequences: seq_001.png to seq_003.png and shot_0101.exr to shot_0103.exr (EffectCraft's cases
    // 353 and 603). Before, each was named after its folder.
    [SkippableTheory]
    [InlineData("seq_[001-003].png")]
    [InlineData("shot_[0101-0103].exr")]
    public void ASequenceShowsItsNumberedName(string name)
    {
        var names = Directory.GetFiles(CorpusFolder(), "*.aep")
            .SelectMany(f => AepProject.Open(f).Items.Values).Select(i => i.Name);
        Assert.Contains(name, names);
    }

    private static RifxBlock Chunk(string type, byte[] data) => new() { Type = type, Data = data, Size = (uint)data.Length };

    private static RifxBlock List(string identifier, params RifxBlock[] blocks) =>
        new() { Type = "LIST", Data = new RifxList { Identifier = identifier, Blocks = [.. blocks] } };

    private static RifxBlock Utf8(string text) => Chunk("Utf8", Encoding.UTF8.GetBytes(text));

    private static byte[] Sspc(uint first, uint last, uint digits)
    {
        var sspc = new byte[222];
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(172), first);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(176), last);
        BinaryPrimitives.WriteUInt32BigEndian(sspc.AsSpan(180), digits);
        return sspc;
    }

    private static byte[] Opti(string firstFile)
    {
        var opti = new byte[322];
        Encoding.UTF8.GetBytes(firstFile).CopyTo(opti, 58);
        return opti;
    }

    // A Pin whose alias is a folder, as a sequence's is.
    private static RifxList Pin(params RifxBlock[] betweenAliasAndOptions) => Pin(true, betweenAliasAndOptions);

    private static RifxList Pin(bool folder, params RifxBlock[] betweenAliasAndOptions) => new()
    {
        Identifier = "Pin ",
        Blocks =
        [
            Utf8(""),
            List("Als2", Chunk("alas", Encoding.UTF8.GetBytes($"{{\"fullpath\":\"/footage/shot\",\"target_is_folder\":{(folder ? "true" : "false")}}}"))),
            .. betweenAliasAndOptions,
            Chunk("opti", []),
        ],
    };

    private static RifxBlock Count(uint count)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, count);
        return Chunk("StVS", bytes);
    }

    private static string? Listed(params RifxBlock[] list) =>
        AepItem.SequenceName(Pin(List("StVc", list)), Sspc(uint.MaxValue, uint.MaxValue, 0), Opti("x.png"));

    // An empty prefix is not written: the lone Utf8 is the suffix when the first file's name ends with it, the prefix
    // when it starts with it.
    [Theory]
    [InlineData(".png", "0001.png", "[0001-0005].png")]
    [InlineData("frame_", "frame_0001", "frame_[0001-0005]")]
    public void ALoneNamePartIsPlacedByTheFirstFilesName(string part, string firstFile, string expected) =>
        Assert.Equal(expected, AepItem.SequenceName(Pin(Utf8(part)), Sspc(1, 5, 4), Opti(firstFile)));

    // Without that evidence (an empty part, a first file both starting and ending with it, or none stored), a part
    // starting with '.' is the suffix and anything else is not read (EffectCraft's single_name_part).
    [Theory]
    [InlineData("", "0001.png", null)]
    [InlineData(".png", ".png0001.png", "[0001-0005].png")]
    [InlineData("ab", "ab01ab", null)]
    [InlineData(".exr", "", "[0001-0005].exr")]
    [InlineData("frame_", "", null)]
    public void ALoneNamePartWithoutEvidenceIsAnExtensionOrNothing(string part, string firstFile, string? expected) =>
        Assert.Equal(expected, AepItem.SequenceName(Pin(Utf8(part)), Sspc(1, 5, 4), Opti(firstFile)));

    // More than two parts: the first two are the prefix and suffix.
    [Fact]
    public void TheFirstTwoNamePartsAreThePrefixAndSuffix() =>
        Assert.Equal("a_[01-02].png", AepItem.SequenceName(Pin(Utf8("a_"), Utf8(".png"), Utf8("x")), Sspc(1, 2, 2), Opti("a_01.png")));

    // Footage whose alias is a file is no sequence, whatever its numbering.
    [Fact]
    public void FootageWhoseAliasIsAFileIsNotASequence() =>
        Assert.Null(AepItem.SequenceName(Pin(false, Utf8("seq_"), Utf8(".png")), Sspc(1, 3, 3), Opti("seq_001.png")));

    // Only what lies between Als2 and opti names it: a Utf8 after opti does not.
    [Fact]
    public void NamePartsAfterTheOptionsAreNotRead()
    {
        var pin = Pin(Utf8(".png"));
        pin.Blocks.Add(Utf8("other"));
        Assert.Equal("[0001-0005].png", AepItem.SequenceName(pin, Sspc(1, 5, 4), Opti("0001.png")));
    }

    [Fact]
    public void AListedSequenceTakesItsFirstFilesName()
    {
        var count = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(count, 2);
        var pin = Pin(List("StVc", Chunk("StVS", count), Utf8("b.png"), Utf8("c.png")));

        Assert.Equal("b.png", AepItem.SequenceName(pin, Sspc(uint.MaxValue, uint.MaxValue, 0), Opti("b.png")));
    }

    [Fact]
    public void AListedSequenceWithAPathForAFileNameIsNotNamedAfterIt() =>
        Assert.Null(Listed(Count(2), Utf8("b.png"), Utf8("../x.png")));

    // The count in StVS is required and bounds the list: names past it are not the list's; empty names are skipped.
    [Fact]
    public void AListIsReadUpToItsCount()
    {
        Assert.Null(Listed(Utf8("b.png")));
        Assert.Null(Listed(Chunk("StVS", [1, 0]), Utf8("b.png")));
        Assert.Null(Listed(Count(0), Utf8("b.png")));
        Assert.Equal("b.png", Listed(Count(1), Utf8("b.png"), Utf8("../x.png")));
        Assert.Equal("c.png", Listed(Count(2), Utf8(""), Utf8("c.png")));
    }

    [Fact]
    public void ASingleFileIsNotASequence() =>
        Assert.Null(AepItem.SequenceName(Pin(), Sspc(0, 0, 0), Opti("still.png")));

    // One layer of a Photoshop file: the layer's index at opti 14 (-1 for the merged image) and its name at 344.
    [Theory]
    [InlineData(2, "Headline", "Headline")]
    [InlineData(-1, "Headline", "")]
    public void APhotoshopLayersNameIsReadForALayerOnly(int index, string layerName, string expected)
    {
        var opti = new byte[602];
        BinaryPrimitives.WriteInt32BigEndian(opti.AsSpan(14), index);
        Encoding.UTF8.GetBytes(layerName).CopyTo(opti, 344);

        Assert.Equal(expected, AepItem.PhotoshopLayerName(opti));
    }

    // Every Photoshop item of the corpus and a private set is the merged image, named after its file as before.
    [SkippableFact]
    public void AMergedPhotoshopImageKeepsItsFilesName()
    {
        var items = CorpusAndPrivateFiles().SelectMany(f => AepProject.Open(f).Items.Values)
            .Where(i => i.FootageType == FootageType.Photoshop && i.SourcePath is not null).ToList();

        Assert.NotEmpty(items);
        Assert.All(items, i => Assert.DoesNotContain("/", i.Name));
    }
}
