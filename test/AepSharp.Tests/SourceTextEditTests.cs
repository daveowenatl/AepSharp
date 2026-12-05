using System.Text;
using AepSharp.EngineModel;
using AepSharp.Rifx;

namespace AepSharp.Tests;

public class SourceTextEditTests
{
    // A document shaped as After Effects stores one: two paragraphs (left, then right aligned), style runs (one by
    // default, each named for its style), manual kerning and a composed layout.
    private static byte[] Document(string text, params long[] styleRuns) =>
        StyledDocument(text, styleRuns.Select((n, i) => ("stuvw"[i].ToString(), n)).ToArray());

    private static byte[] StyledDocument(string text, params (string Style, long Length)[] styleRuns)
    {
        var styles = string.Concat(styleRuns.Select(r => $" << /0 /{r.Style} /1 {r.Length} >>"));
        return Encoding.Latin1.GetBytes(" /0 << /1 [ ] >> /1 << /1 [ << /0 << /0 ")
            .Concat(RawAtom.String(text).Bytes)
            .Concat(Encoding.Latin1.GetBytes(
                $" /5 << /0 [ << /0 /left /1 2 >> << /0 /right /1 2 >> ] >> /6 << /0 [{styles} ] >> /8 << /0 [ << /1 4 >> ] >> >> /1 << /2 [ 1 2 ] >> >> ] >>"))
            .ToArray();
    }

    [Fact]
    public void ParagraphsTakeTheSettingsOfTheOldOnesAndTheLastRepeats()
    {
        var written = TextDocumentEdit.ReplaceText(Document("A\rB\r", 4), "X\nYY\r\nZ");

        var expected = Encoding.Latin1.GetBytes(" /0 << /1 [ ] >> /1 << /1 [ << /0 << /0 ")
            .Concat(RawAtom.String("X\rYY\rZ\r").Bytes)
            .Concat(Encoding.Latin1.GetBytes(
                " /5 << /0 [ << /0 /left /1 2 >> << /0 /right /1 3 >> << /0 /right /1 2 >> ] >> /6 << /0 [ << /0 /s /1 7 >> ] >> >> /1 << /2 [ ] >> >> ] >>"))
            .ToArray();
        Assert.Equal(Encoding.Latin1.GetString(expected), Encoding.Latin1.GetString(written));
    }

    // The same document with one layout run per paragraph beside the composed layout, as 327 surveyed documents keep.
    private static byte[] DocumentWithLineRuns(string lineRuns) =>
        Encoding.Latin1.GetBytes(Encoding.Latin1.GetString(Document("A\rB\r", 4)).Replace("/1 << /2 [ 1 2 ]", $"/1 << /1 << /0 [{lineRuns} ] >> /2 [ 1 2 ]"));

    [Fact]
    public void LayoutRunsPerParagraphAreRebuiltAsTheParagraphsAre()
    {
        var written = EngineTree.Parse(TextDocumentEdit.ReplaceText(
            DocumentWithLineRuns(" << /0 << /1 1 >> /1 2 >> << /0 << /1 7 >> /1 2 >>"), "X\nYY\nZ"))!;

        Assert.Equal(" << /0 [ << /0 << /1 1 >> /1 2 >> << /0 << /1 7 >> /1 3 >> << /0 << /1 7 >> /1 2 >> ] >>",
            Encoding.Latin1.GetString(EngineTree.Write(new RawDict { Entries = { new("k", written.At("1/1[0]/1/1")!) } }))[3..]);
    }

    [Theory]
    [InlineData(" << /0 << /1 1 >> /1 4 >>")]
    [InlineData("")]
    [InlineData(" << /0 << /1 1 >> /1 2 >> << /0 << /1 1 >> /1 x >>")]
    public void LayoutRunsThatDoNotMatchTheParagraphsAreRefused(string lineRuns) =>
        Assert.Throws<InvalidOperationException>(() => TextDocumentEdit.ReplaceText(DocumentWithLineRuns(lineRuns), "X"));

    // Built here: xUnit would serialise a lone surrogate in InlineData as U+FFFD.
    [Fact]
    public void HalfASurrogatePairIsRefused()
    {
        foreach (var text in new[] { "a" + (char)0xD800 + "b", "a" + (char)0xDC00, "end" + (char)0xD83D, (char)0xDE00 + "x" })
            Assert.Throws<ArgumentException>(() => TextDocumentEdit.ReplaceText(Document("A\rB\r", 4), text));
    }

    [Theory]
    [InlineData("", "\r", new[] { 1 })]
    [InlineData("One", "One\r", new[] { 4 })]
    [InlineData("Trailing\n", "Trailing\r\r", new[] { 9, 1 })]
    [InlineData("\u00E9\U0001F600", "\u00E9\U0001F600\r", new[] { 4 })]
    public void LengthsAreUtf16UnitsIncludingEachParagraphsEnd(string text, string stored, int[] paragraphs)
    {
        var written = EngineTree.Parse(TextDocumentEdit.ReplaceText(Document("A\rB\r", 4), text))!;

        Assert.Equal(stored, ((RawAtom)written.At("1/1[0]/0/0")!).Text);
        Assert.Equal(paragraphs, ((RawArray)written.At("1/1[0]/0/5/0")!).Items.Select(p => (int)((RawAtom)p.At("1")!).Integer!));
        Assert.Equal(stored.Length, ((RawAtom)written.At("1/1[0]/0/6/0[0]/1")!).Integer);
    }

    private static string StyleRuns(byte[] written) =>
        string.Join(" ", ((RawArray)EngineTree.Parse(written)!.At("1/1[0]/0/6/0")!).Items
            .Select(r => Encoding.Latin1.GetString(((RawAtom)r.At("0")!).Bytes) + ((RawAtom)r.At("1")!).Integer));

    // Each new character takes the style of the old one it replaces (StyleRunMapTests), and each run keeps its
    // dictionary with its new length.
    [Fact]
    public void AMultiStyleTextKeepsItsStyles() =>
        Assert.Equal("/s1 /t9", StyleRuns(TextDocumentEdit.ReplaceText(Document("$250/mo\r", 1, 7), "$1,299/mo")));

    // After Effects never stores two neighbouring runs of the same style (survey: 100 multi-style documents), so a
    // removed run's neighbours merge when their styles are equal.
    [Fact]
    public void NeighboursOfTheSameStyleMerge() =>
        Assert.Equal("/s3", StyleRuns(TextDocumentEdit.ReplaceText(StyledDocument("xYz\r", ("s", 1), ("t", 1), ("s", 2)), "xz")));

    // Every stored value counts, nested ones included: a fill or size that differs keeps the runs apart.
    [Theory]
    [InlineData("s /2 << /0 [ 1 0 ] >>", "s /2 << /0 [ 1 0 ] >>", 1)]
    [InlineData("s /2 << /0 [ 1 0 ] >>", "s /2 << /0 [ 1 1 ] >>", 2)]
    [InlineData("s /2 << /0 1 >>", "s /2 << /0 2 >>", 2)]
    [InlineData("s /2 << /0 1 >>", "s /2 << /3 1 >>", 2)]
    public void NeighboursMergeOnlyWhenEveryValueIsEqual(string left, string right, int runs) =>
        Assert.Equal(runs, ((RawArray)EngineTree.Parse(TextDocumentEdit.ReplaceText(
            StyledDocument("xYz\r", (left, 1), ("t", 1), (right, 2)), "xz"))!.At("1/1[0]/0/6/0")!).Items.Count);

    [Theory]
    [InlineData(1, 2)]
    [InlineData(2, 3)]
    [InlineData(4, 1)]
    // Lengths past 32 bits: narrowed, 2^32 + 2 would read as 2 and -1 + 5 as 4, both covering the text; and two
    // int.MaxValue halves must not overflow the sum.
    [InlineData(4294967298L, 2)]
    [InlineData(4294967295L, 5)]
    [InlineData(int.MaxValue, int.MaxValue)]
    [InlineData(long.MaxValue, long.MaxValue)]
    [InlineData(-1, 5)]
    public void StyleRunsThatDoNotCoverTheTextAreRefused(long first, long second)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => TextDocumentEdit.ReplaceText(Document("A\rB\r", first, second), "X"));

        Assert.Contains("style runs", refused.Message);
    }

    // Added without a bound, 1 + 2 * long.MaxValue + 5 wraps round to 4, the text's length.
    [Fact]
    public void StyleRunLengthsThatWrapRoundAreRefused()
    {
        var refused = Assert.Throws<InvalidOperationException>(() =>
            TextDocumentEdit.ReplaceText(Document("A\rB\r", 1, long.MaxValue, long.MaxValue, 5), "X"));

        Assert.Contains("style runs", refused.Message);
    }

    [Theory]
    [InlineData("a\tb")]
    [InlineData("a\u0003b")]
    [InlineData("a\0b")]
    [InlineData("a\u0085b")]
    public void AControlCharacterOtherThanALineBreakIsRefused(string text) =>
        Assert.Throws<ArgumentException>(() => TextDocumentEdit.ReplaceText(Document("A\rB\r", 4), text));

    [Theory]
    [InlineData(" /1 << /1 [ ] >>")]
    [InlineData(" /1 << /1 [ << /0 << /0 1 >> >> ] >>")]
    [InlineData(" /1 << /1 [ << /0 << /0 (\u00FE\u00FF\u0000A) >> >> ] >>")]
    [InlineData(" /1 << /1 [ << /0 << /0 (\u00FE\u00FF\u0000A) /5 << /0 [ << /1 1 >> ] >> /6 << /0 [ << /1 1 >> ] >> >> >> ] >>")]
    [InlineData(" /1 << /1 [ << /0 << /0 (\u00FE\u00FF\u0000A) /5 << /0 [ << /1 x >> ] >> /6 << /0 [ << /1 1 >> ] >> >> /1 << /2 [ ] >> >> ] >>")]
    [InlineData(" /1 << /1 [ << /0 << /0 (\u00FE\u00FF\u0000A) /5 << /0 [ << /1 1 >> ] >> /6 << /0 [ << /1 1 >> ] >> >> /1 << /2 [ ] >> >> << >> ] >>")]
    [InlineData(" /1 << /1 [ << /0")]
    [InlineData(" /1 << /1 [ << /0 << /0 (\u00FE\u00FF\u0000A) /5 << /0 [ << /1 1 >> ] >> /6 << /0 [ ] >> >> /1 << /2 [ ] >> >> ] >>")]
    public void ADocumentOfAnotherShapeIsRefused(string document) =>
        Assert.Throws<InvalidOperationException>(() => TextDocumentEdit.ReplaceText(Encoding.Latin1.GetBytes(document), "X"));

    private static AepLayer TextLayer(AepProject project) => TextLayers(project).First();

    private static IEnumerable<AepLayer> TextLayers(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .Where(l => l.SourceText is not null);

    private static byte[] Saved(AepProject project)
    {
        using var stream = new MemoryStream();
        project.Save(stream);
        return stream.ToArray();
    }

    [Fact]
    public void TheNewTextIsSavedAndNothingElseChanges()
    {
        var path = Path.Combine("data", "Property-01.aep");
        var project = AepProject.Open(path);
        var layer = TextLayer(project);
        var original = layer.TextDocumentList!.RawPayload!;
        var style = Style(layer.TextRuns.Single());

        layer.SetSourceText("New copy\nSecond line");

        Assert.Equal("New copy\rSecond line", layer.SourceText);
        var saved = Saved(project);
        var reopened = TextLayer(AepProject.FromStream(new MemoryStream(saved)));
        Assert.Equal("New copy\rSecond line", reopened.SourceText);
        Assert.Equal(style, Style(reopened.TextRuns.Single()));
        Assert.Equal(layer.Name, reopened.Name);

        // With the old document back in place, the project writes exactly the original file.
        layer.TextDocumentList.RawPayload = original;
        Assert.Equal(File.ReadAllBytes(path), Saved(project));
    }

    // What is set is what is read back, in the layer and from the saved file: trailing spaces and empty last
    // paragraphs included. A line break reads as \r, the paragraph end After Effects stores.
    [Theory]
    [InlineData("Tail  ", "Tail  ")]
    [InlineData(" ", " ")]
    [InlineData("", "")]
    [InlineData("Line\n", "Line\r")]
    [InlineData("Two\r\n\r\n", "Two\r\r")]
    [InlineData("Last line  \nnext ", "Last line  \rnext ")]
    public void TheTextSetIsTheTextRead(string text, string read)
    {
        var project = AepProject.Open(Path.Combine("data", "Property-01.aep"));
        var layer = TextLayer(project);

        layer.SetSourceText(text);

        Assert.Equal(read, layer.SourceText);
        Assert.Equal(read, TextLayer(AepProject.FromStream(new MemoryStream(Saved(project)))).SourceText);
    }

    private static (string? Font, double? Size, string? Fill, string? Stroke, double? Tracking, double? Leading) Style(AepTextRun run) =>
        (run.FontName, run.FontSize, run.FillColor is null ? null : string.Join(",", run.FillColor),
            run.StrokeColor is null ? null : string.Join(",", run.StrokeColor), run.Tracking, run.Leading);

    // Property-01 with its Source Text changed as a keyed one would be: a key list (lhd3 count 2) in the btds tdbs,
    // or a second text document beside the first. No sample of keyed Source Text exists, so each is refused.
    [Theory]
    [InlineData("key list")]
    [InlineData("second document")]
    public void AnAnimatedSourceTextIsNotSet(string change)
    {
        var root = RifxReader.FromStream(File.OpenRead(Path.Combine("data", "Property-01.aep")));
        var btds = Lists(root).First(l => l.Identifier == "btds");
        if (change == "key list")
        {
            var header = new byte[48];
            header[11] = 2;
            var list = new RifxList { Identifier = "list", Blocks = { new RifxBlock { Type = "lhd3", Data = header } } };
            btds.SublistFind("tdbs")!.Blocks.Add(new RifxBlock { Type = "LIST", Data = list });
        }
        else
        {
            var document = btds.SublistFind("btdk")!;
            btds.Blocks.Add(new RifxBlock { Type = "LIST", Data = new RifxList { Identifier = "btdk", RawPayload = document.RawPayload } });
        }
        var layer = TextLayer(AepProject.FromStream(new MemoryStream(RifxWriter.ToBytes(root))));
        var original = layer.TextDocumentList!.RawPayload;

        var refused = Assert.Throws<InvalidOperationException>(() => layer.SetSourceText("X"));

        Assert.Contains("keyframes", refused.Message);
        Assert.Same(original, layer.TextDocumentList.RawPayload);
        if (change == "key list")
            Assert.Equal(2, layer.Text!.Properties.Single(p => p.MatchName == "ADBE Text Document").KeyframeCount);
    }

    private static IEnumerable<RifxList> Lists(RifxList list) =>
        list.Blocks.Select(b => b.Data).OfType<RifxList>().SelectMany(l => Lists(l).Prepend(l));

    [Fact]
    public void ALayerWithoutTextIsNotSet()
    {
        var layer = AepProject.Open(Path.Combine("data", "Property-01.aep")).Items.Values
            .Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers).First(l => l.SourceText is null);

        Assert.Throws<InvalidOperationException>(() => layer.SetSourceText("X"));
    }

    // Every text layer of the corpus: setting the text it holds keeps every style run; new text around it is saved
    // and read back with the styles it had, and every other byte of a binary project stays as After Effects wrote it.
    [SkippableFact]
    public void EveryCorpusTextLayerTakesNewText()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "text.aep")), "AEPSHARP_CORPUS not set");

        var set = Directory.GetFiles(folder, "*.aep").Concat(Directory.GetFiles(folder, "*.aepx")).Sum(SetsEveryTextLayer);

        Assert.True(set > 70, $"{set} layers set");
    }

    // The range-style sample: Hello with H, el and lo in three fills. Help keeps the three, the p in lo's.
    [SkippableFact]
    public void ARangeStyledCorpusTextKeepsItsStyles()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "text.aep")), "AEPSHARP_CORPUS not set");
        var project = AepProject.Open(Path.Combine(folder, "text.aep"));
        var layer = TextLayers(project).Single(l => l.TextRuns.Count == 3);
        var styles = layer.TextRuns.Select(Style).ToList();
        Assert.Equal(["H", "el", "lo"], layer.TextRuns.Select(r => r.Text));

        layer.SetSourceText("Help");

        var reopened = TextLayers(AepProject.FromStream(new MemoryStream(Saved(project)))).Single(l => l.SourceText == "Help");
        Assert.Equal(["H", "el", "p"], reopened.TextRuns.Select(r => r.Text));
        Assert.Equal(styles, reopened.TextRuns.Select(Style));
    }

    // Each style run's dictionary as stored, its length left out: every slot counts, superscript and baseline shift
    // included.
    private static List<string> RunStyles(AepLayer layer) =>
        ((RawArray)EngineTree.Parse(layer.TextDocumentList!.RawPayload!)!.At("1/1[0]/0/6/0")!).Items.Cast<RawDict>()
            .Select(run =>
            {
                var style = new RawDict();
                style.Entries.AddRange(run.Entries.Where(e => e.Key != "1"));
                return Convert.ToHexString(EngineTree.Write(new RawDict { Entries = { new("k", style) } }));
            }).ToList();

    private static int SetsEveryTextLayer(string path)
    {
        var project = AepProject.Open(path);
        var layers = project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .Where(l => l.TextDocumentList is not null).ToList();
        var originals = layers.ToDictionary(l => l, l => l.TextDocumentList!.RawPayload!);
        var styles = new Dictionary<string, List<string>>();
        var set = 0;

        foreach (var layer in layers)
        {
            var before = RunStyles(layer);
            // text.aep's A\u0003B: After Effects' other paragraph break, refused by SetSourceText (a line break is \r).
            var text = layer.SourceText!.Replace('\u0003', '\n');
            layer.SetSourceText(text);
            Assert.Equal(before, RunStyles(layer));
            // Each a pure insertion: it takes the style of the character beside it, and every run stays as stored.
            layer.SetSourceText($"Layer {set}: {text}");
            layer.SetSourceText($"Layer {set}: {text}!\nline two");
            Assert.Equal(before, RunStyles(layer));
            styles[layer.SourceText!] = before;
            set++;
        }

        var reopened = AepProject.FromStream(new MemoryStream(Saved(project))).Items.Values.Where(i => i.ItemType == ItemType.Composition)
            .SelectMany(c => c.CompositionLayers).Where(l => l.SourceText?.StartsWith("Layer ") == true).ToList();
        Assert.Equal(set, reopened.Count);
        Assert.All(reopened, l => Assert.Equal(styles[l.SourceText!], RunStyles(l)));
        if (path.EndsWith(".aep", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (layer, original) in originals)
                layer.TextDocumentList!.RawPayload = original;
            Assert.Equal(File.ReadAllBytes(path), Saved(project));
        }
        return set;
    }
}
