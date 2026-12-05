using System.Text;
using AepSharp.EngineModel;

namespace AepSharp.Tests;

public class SourceTextEditTests
{
    // A document shaped as After Effects stores one: two paragraphs (left, then right aligned), one style run, manual
    // kerning and a composed layout.
    private static byte[] Document(string text, params int[] styleRuns)
    {
        var styles = string.Concat(styleRuns.Select(n => $" << /0 /s /1 {n} >>"));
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

    [Fact]
    public void AMultiStyleTextIsNotSet()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => TextDocumentEdit.ReplaceText(Document("A\rB\r", 1, 3), "X"));

        Assert.Contains("more than one style", refused.Message);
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
    public void ADocumentOfAnotherShapeIsRefused(string document) =>
        Assert.Throws<InvalidOperationException>(() => TextDocumentEdit.ReplaceText(Encoding.Latin1.GetBytes(document), "X"));

    private static AepLayer TextLayer(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .First(l => l.SourceText is not null);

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

        layer.SetSourceText("New copy\nSecond line");

        Assert.Equal("New copy\rSecond line", layer.SourceText);
        var saved = Saved(project);
        var reopened = TextLayer(AepProject.FromStream(new MemoryStream(saved)));
        Assert.Equal("New copy\rSecond line", reopened.SourceText);
        Assert.Equal(layer.TextRuns.Select(r => (r.Text, r.FontName, r.FontSize)), reopened.TextRuns.Select(r => (r.Text, r.FontName, r.FontSize)));
        Assert.Equal(layer.Name, reopened.Name);

        // With the old document back in place, the project writes exactly the original file.
        layer.TextDocumentList.RawPayload = original;
        Assert.Equal(File.ReadAllBytes(path), Saved(project));
    }

    [Fact]
    public void AnAnimatedSourceTextIsNotSet()
    {
        var layer = TextLayer(AepProject.Open(Path.Combine("data", "Property-01.aep")));
        var original = layer.TextDocumentList!.RawPayload;
        layer.Text!.Properties.Single(p => p.MatchName == "ADBE Text Document").KeyframeCount = 2;

        var refused = Assert.Throws<InvalidOperationException>(() => layer.SetSourceText("X"));

        Assert.Contains("keyframes", refused.Message);
        Assert.Same(original, layer.TextDocumentList.RawPayload);
    }

    [Fact]
    public void ALayerWithoutTextIsNotSet()
    {
        var layer = AepProject.Open(Path.Combine("data", "Property-01.aep")).Items.Values
            .Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers).First(l => l.SourceText is null);

        Assert.Throws<InvalidOperationException>(() => layer.SetSourceText("X"));
    }

    // Every single-style text layer of the corpus: the new text is saved and read back, and every other byte of the
    // project stays as After Effects wrote it.
    [SkippableFact]
    public void EveryCorpusTextLayerTakesNewText()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !File.Exists(Path.Combine(folder, "text.aep")), "AEPSHARP_CORPUS not set");
        var path = Path.Combine(folder, "text.aep");
        var project = AepProject.Open(path);
        var layers = project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .Where(l => l.TextDocumentList is not null).ToList();
        var originals = layers.ToDictionary(l => l, l => l.TextDocumentList!.RawPayload!);
        var set = 0;

        foreach (var layer in layers)
        {
            if (layer.TextRuns.Count > 1)
            {
                Assert.Throws<InvalidOperationException>(() => layer.SetSourceText("X"));
                continue;
            }
            layer.SetSourceText($"Layer {set}\nline two");
            set++;
        }

        Assert.True(set > 0);
        var reopened = AepProject.FromStream(new MemoryStream(Saved(project))).Items.Values.Where(i => i.ItemType == ItemType.Composition)
            .SelectMany(c => c.CompositionLayers).Where(l => l.SourceText is not null).ToList();
        Assert.Equal(layers.Count(l => l.TextRuns.Count <= 1 && l.SourceText!.StartsWith("Layer ")), reopened.Count(l => l.SourceText!.StartsWith("Layer ")));
        foreach (var (layer, original) in originals)
            layer.TextDocumentList!.RawPayload = original;
        Assert.Equal(File.ReadAllBytes(path), Saved(project));
    }
}
