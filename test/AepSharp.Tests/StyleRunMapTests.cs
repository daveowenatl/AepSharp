using AepSharp.EngineModel;

namespace AepSharp.Tests;

public class StyleRunMapTests
{
    // Runs written as "text|text|text" (each | a style boundary), mapped and written back the same way, each run
    // prefixed with its old run's index.
    private static string Map(string old, string @new)
    {
        var oldRuns = old.Split('|');
        var runs = StyleRunMap.Map(string.Concat(oldRuns), oldRuns.Select(r => r.Length).ToList(), @new);
        var text = new System.Text.StringBuilder();
        var at = 0;
        foreach (var (run, length) in runs)
        {
            text.Append(text.Length == 0 ? "" : "|").Append(run).Append(':').Append(@new, at, length);
            at += length;
        }
        Assert.Equal(@new.Length, at);
        return text.ToString();
    }

    [Theory]
    // The unchanged start and end keep their styles; the changed middle takes the old middle's, in order.
    [InlineData("$|250/mo\r", "$1,299/mo\r", "0:$|1:1,299/mo\r")]
    [InlineData("$|250\r", "$1,299\r", "0:$|1:1,299\r")]
    [InlineData("$|8,000|\r\r", "$9,999,999\r\r", "0:$|1:9,999,999|2:\r\r")]
    [InlineData("$|8,000|\r\r", "$9\r\r", "0:$|1:9|2:\r\r")]
    [InlineData("$|8,000|\r\r", "$9,999\r", "0:$|1:9,999|2:\r")]
    [InlineData("\r|for 36 weeks\r", "\rfor 12 weeks\r", "0:\r|1:for 12 weeks\r")]
    [InlineData("\r|for 36 weeks\r", "for 12 weeks\r", "0:f|1:or 12 weeks\r")]
    [InlineData("H|el|lo\r", "Help\r", "0:H|1:el|2:p\r")]
    [InlineData("H|el|lo\r", "World\r", "0:W|1:or|2:ld\r")]
    // An insertion takes the style of the character before it, or after it at the start.
    [InlineData("H|el|lo\r", "Hel-lo\r", "0:H|1:el-|2:lo\r")]
    [InlineData("H|el|lo\r", ">Hello\r", "0:>H|1:el|2:lo\r")]
    [InlineData("$|250\r", "From $250\r", "0:From $|1:250\r")]
    // Repeated text: the common start is kept first, so the copy is taken as typed after it.
    [InlineData("H|i\r", "Hi Hi\r", "0:H|1:i Hi\r")]
    // An insertion between two styles takes the side whose neighbouring character is of its kind (digit, letter,
    // space, other): a price that keeps its last digits gains digits in the digits' style, not the $'s.
    [InlineData("$|250\r", "$1,250\r", "0:$|1:1,250\r")]
    [InlineData("$|99\r", "$199\r", "0:$|1:199\r")]
    [InlineData("$|250/mo\r", "$1,250/mo\r", "0:$|1:1,250/mo\r")]
    [InlineData("$|8,000|\r\r", "$18,000\r\r", "0:$|1:18,000|2:\r\r")]
    [InlineData("$|8,000|\r\r", "$8,0001\r\r", "0:$|1:8,0001|2:\r\r")]
    // Its first letter or digit gives the inserted text's kind; when both sides are of it, the left one wins.
    [InlineData("$|250\r", "$+1,250\r", "0:$|1:+1,250\r")]
    [InlineData("ab|cd\r", "abXcd\r", "0:abX|1:cd\r")]
    // Only after a symbol or a paragraph end: after a space or a letter, an insertion stays left, as typing does.
    [InlineData("Sale ends |Friday\r", "Sale ends this Friday\r", "0:Sale ends this |1:Friday\r")]
    [InlineData("$|250\r", "$x250\r", "0:$x|1:250\r")]
    // After a paragraph end, the insertion starts the next paragraph and takes its style, whatever its kind.
    [InlineData("\r|weeks left\r", "\r12 weeks left\r", "0:\r|1:12 weeks left\r")]
    // A run whose characters are all removed is dropped.
    [InlineData("H|el|lo\r", "Hlo\r", "0:H|2:lo\r")]
    [InlineData("H|el|lo\r", "\r", "2:\r")]
    // One style stays one run.
    [InlineData("Hello\r", "Goodbye, world\r", "0:Goodbye, world\r")]
    [InlineData("\r", "Anything\r", "0:Anything\r")]
    // Unchanged text keeps every run.
    [InlineData("H|el|lo\r", "Hello\r", "0:H|1:el|2:lo\r")]
    public void EachNewCharacterTakesTheStyleOfTheOldOneItReplaces(string old, string @new, string expected) =>
        Assert.Equal(expected, Map(old, @new));

    // Built here: xUnit would serialise a lone surrogate in InlineData as U+FFFD.
    [Fact]
    public void ASurrogatePairIsNeverSplitBetweenStyles()
    {
        var grin = "\U0001F600";
        var smile = "\U0001F642";
        // The pairs share their high surrogate: the common prefix must not stop between its two halves.
        Assert.Equal($"0:$|1:{smile}9\r", Map($"$|{grin}9\r", $"${smile}9\r"));
        // Taken position by position, the pair's two halves would take the styles of x and y.
        Assert.Equal($"0:{grin}|1:\r", Map("x|y\r", $"{grin}\r"));
        Assert.Equal($"0:{grin}|1:x\r", Map($"{smile}|x\r", $"{grin}x\r"));
        // An old document that splits a pair between two runs (After Effects writes none) gets one style per pair.
        Assert.Equal([(0, 2), (1, 1)], StyleRunMap.Map($"{grin}\r", [1, 2], $"{smile}\r"));
        // A digit past U+FFFF (U+1D7D9, a double-struck one) is a digit, inserted or beside the insertion.
        var one = "\U0001D7D9";
        Assert.Equal($"0:$|1:{one}250\r", Map("$|250\r", $"${one}250\r"));
        Assert.Equal($"0:$|1:1{one}\r", Map($"$|{one}\r", $"$1{one}\r"));
        // U+1FA00 and U+1F600 share their low surrogate: a suffix holding it would leave the new high half to take
        // Q's style by position, and the low half the emoji's.
        Assert.Equal("0:\U0001FA00|1:\r", Map("Q|\U0001F600\r", "\U0001FA00\r"));
    }
}
