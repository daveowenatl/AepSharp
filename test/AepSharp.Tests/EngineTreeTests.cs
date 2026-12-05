using System.Text;
using AepSharp.EngineModel;
using AepSharp.Rifx;

namespace AepSharp.Tests;

public class EngineTreeTests
{
    // After Effects' spacing: one space between tokens, " /key value" at the top level.
    private static readonly byte[] Sample = Encoding.Latin1.GetBytes(" /98 << /0 13 >> /0 << /1 [ 1.0 .5 (\u00FE\u00FF\u0000A\u0000\\)) /nil << >> [ ] ] >>");

    [Fact]
    public void ADocumentWritesBackAsItsOwnBytes()
    {
        var document = EngineTree.Parse(Sample)!;

        Assert.Equal(Sample, EngineTree.Write(document));
        Assert.Equal(".5", Encoding.ASCII.GetString(((RawAtom)document.At("0/1[1]")!).Bytes));
        Assert.Equal(13, ((RawAtom)document.At("98/0")!).Integer);
        Assert.Equal("A)", ((RawAtom)document.At("0/1[2]")!).Text);
    }

    [Theory]
    [InlineData("0/1[9]")]
    [InlineData("0/1[x]")]
    [InlineData("0/2")]
    [InlineData("98/0/1")]
    public void APathThatLeadsNowhereIsNull(string path) => Assert.Null(EngineTree.Parse(Sample)!.At(path));

    // "(", ")" and "\" are escaped wherever they fall, also as one byte of a UTF-16 code unit (U+0128 is 01 28).
    [Theory]
    [InlineData("A)")]
    [InlineData("\\(x)")]
    [InlineData("\u0128\u2029")]
    [InlineData("Hello\rWorld\r")]
    [InlineData("\U0001F600")]
    public void AStringIsWrittenAsAfterEffectsWritesOne(string text)
    {
        var atom = RawAtom.String(text);

        Assert.Equal(text, atom.Text);
        var document = EngineTree.Parse(Encoding.Latin1.GetBytes(" /0 ").Concat(atom.Bytes).ToArray())!;
        Assert.Equal(atom.Bytes, ((RawAtom)document.Get("0")!).Bytes);
    }

    [Fact]
    public void AStringIsUtf16AfterAByteOrderMark() =>
        Assert.Equal(Encoding.Latin1.GetBytes("(\u00FE\u00FF\u0000A\u0000\\))"), RawAtom.String("A)").Bytes);

    [Fact]
    public void AnEditedDocumentWritesItsChange()
    {
        var document = EngineTree.Parse(Sample)!;

        ((RawDict)document.Get("98")!).Set("0", RawAtom.Int(-7));
        ((RawDict)document.Get("98")!).Set("1", RawAtom.String("B"));
        ((RawDict)document.Get("0")!).Remove("1");

        Assert.Equal(" /98 << /0 -7 /1 (\u00FE\u00FF\u0000B) >> /0 << >>", Encoding.Latin1.GetString(EngineTree.Write(document)));
    }

    [Theory]
    [InlineData("/a << /b")]
    [InlineData("/a [ 1 2")]
    [InlineData("/a (unterminated")]
    [InlineData("/a (ends in an escape\\")]
    [InlineData("<<")]
    [InlineData("/")]
    [InlineData("/a >>")]
    [InlineData("/a ]")]
    [InlineData("a 1")]
    [InlineData("/a << 1 2 >>")]
    public void ADamagedDocumentIsNull(string text) => Assert.Null(EngineTree.Parse(Encoding.Latin1.GetBytes(text)));

    [Fact]
    public void ADocumentNestedTooDeeplyIsNullNotAStackOverflow()
    {
        var deep = "/a " + string.Concat(Enumerable.Repeat("[ ", 100_000));

        Assert.Null(EngineTree.Parse(Encoding.Latin1.GetBytes(deep)));
    }

    // Every text document of the test data and, when AEPSHARP_CORPUS is set, the EffectCraft corpus, parsed and
    // written back: the bytes must be the ones After Effects wrote.
    [SkippableFact]
    public void EveryCorpusTextDocumentWritesBackAsItsOwnBytes()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");

        var documents = Directory.GetFiles(folder, "*.aep").Concat(Directory.GetFiles("data", "*.aep"))
            .SelectMany(TextDocuments).ToList();

        Assert.NotEmpty(documents);
        Assert.All(documents, payload => Assert.Equal(payload, EngineTree.Write(EngineTree.Parse(payload)!)));
    }

    private static IEnumerable<byte[]> TextDocuments(string path)
    {
        using var stream = File.OpenRead(path);
        var pending = new Stack<RifxList>([AepProject.ReadTree(stream)]);
        while (pending.TryPop(out var list))
        {
            if (list.Identifier == "btdk" && list.RawPayload is { } payload)
                yield return payload;
            foreach (var block in list.Blocks)
                if (block.Data is RifxList sub)
                    pending.Push(sub);
        }
    }
}
