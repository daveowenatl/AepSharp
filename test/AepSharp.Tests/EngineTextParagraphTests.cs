using AepSharp.EngineModel;

namespace AepSharp.Tests;

/// <summary>Tests that bound wall-clock time run alone, after the parallel ones, so other tests' load can't fail them.</summary>
[CollectionDefinition("Timing", DisableParallelization = true)]
public class TimingCollection;

/// <summary>
/// Paragraph runs: each run entry's /0/5/0 is an array of spans like the style spans, each with its length at /1 and
/// its paragraph sheet at /0/0/5. Built from the model tree, as EngineStyledRunTests builds style spans.
/// </summary>
[Collection("Timing")]
public class EngineTextParagraphTests
{
    private static EngineDict D(params (string k, EngineValue v)[] e)
    {
        var d = new EngineDict();
        foreach (var (k, v) in e) d.Entries.Add(new(k, v));
        return d;
    }

    private static EngineArray Arr(params EngineValue[] items)
    {
        var a = new EngineArray();
        a.Items.AddRange(items);
        return a;
    }

    private static EngineNumber N(double d) => new() { Value = d };
    private static EngineBoolean B(bool b) => new() { Value = b };

    private static EngineValue Span(string runKey, double length, params (string k, EngineValue v)[] keys) =>
        D(("0", D(("0", D((runKey, D(keys)))))), ("1", N(length)));

    private static EngineValue Paragraph(double length, params (string k, EngineValue v)[] keys) => Span("5", length, keys);

    private static EngineValue Style(double length, params (string k, EngineValue v)[] keys) => Span("6", length, keys);

    private static EngineTextDocument Extract(string text, EngineValue[] paragraphs, params EngineValue[] styles)
    {
        var run = D(("0", D(
            ("0", new EngineString { Value = text }),
            ("5", D(("0", Arr(paragraphs)))),
            ("6", D(("0", Arr(styles)))))));
        return EngineTextExtractor.Extract(D(("1", D(("1", Arr(run))))))!;
    }

    [Fact]
    public void EachParagraphReadsItsOwnTextAndSettings()
    {
        var doc = Extract("Ab\rCd\r",
            [
                Paragraph(3, ("0", N(2)), ("1", N(20)), ("2", N(30)), ("3", N(40)), ("4", N(10)), ("5", N(12)), ("7", N(1.5)),
                    ("8", N(1)), ("9", B(false)), ("21", B(true)), ("29", B(true)), ("33", N(1)), ("35", N(0))),
                Paragraph(3, ("0", N(0)), ("1", N(0)), ("33", N(0)), ("35", N(1))),
            ]);

        Assert.Equal(2, doc.Paragraphs.Count);
        var first = doc.Paragraphs[0];
        Assert.Equal("Ab\r", first.Text);
        Assert.Equal(TextJustification.Center, first.Justification);
        Assert.Equal(20.0, first.FirstLineIndent);
        Assert.Equal(30.0, first.StartIndent);
        Assert.Equal(40.0, first.EndIndent);
        Assert.Equal(10.0, first.SpaceBefore);
        Assert.Equal(12.0, first.SpaceAfter);
        Assert.Equal(1.5, first.AutoLeadingFactor);
        Assert.Equal(TextLeadingType.Japanese, first.LeadingType);
        Assert.False(first.AutoHyphenate);
        Assert.True(first.HangingRoman);
        Assert.True(first.EveryLineComposer);
        Assert.Equal(TextDirection.RightToLeft, first.Direction);
        Assert.Equal(TextComposer.LatinCjk, first.Composer);

        var second = doc.Paragraphs[1];
        Assert.Equal("Cd", second.Text);   // the document's closing break is dropped from the last paragraph only
        Assert.Equal(TextJustification.Left, second.Justification);
        Assert.Equal(0.0, second.FirstLineIndent);
        Assert.Equal(TextDirection.LeftToRight, second.Direction);
        Assert.Equal(TextComposer.UniversalType, second.Composer);
        Assert.Null(second.SpaceBefore);   // the sheet lacks it
        Assert.Equal(TextJustification.Center, doc.Justification);   // the document's is the first paragraph's
    }

    [Fact]
    public void HostileParagraphSpanLengthsAreClamped()
    {
        var doc = Extract("ABCD", [Paragraph(-5), Paragraph(2), Paragraph(1e10)]);

        Assert.Equal(["", "AB", "CD"], doc.Paragraphs.Select(p => p.Text));
    }

    [Theory]
    [InlineData("8", 0.5)]
    [InlineData("33", 2)]
    [InlineData("35", -1)]
    public void AParagraphEnumReadsOnlyAWholeDeclaredValue(string key, double stored)
    {
        var paragraph = Assert.Single(Extract("A", [Paragraph(1, (key, N(stored)))]).Paragraphs);

        Assert.Null(paragraph.LeadingType);
        Assert.Null(paragraph.Direction);
        Assert.Null(paragraph.Composer);
    }

    [Fact]
    public void AutoLeadingUsesEachRunsOwnParagraphFactor()
    {
        // Regression contract (D9): before, every run used the first paragraph's factor, so the second run read 48.
        var doc = Extract("Ab\rCd\r",
            [Paragraph(3, ("7", N(1.2))), Paragraph(3, ("7", N(1.5)))],
            Style(3, ("1", N(40)), ("5", N(0.01))),
            Style(3, ("1", N(40)), ("5", N(0.01))));

        Assert.Equal([48.0, 60.0], doc.StyledRuns.Select(r => r.Leading!.Value).Select(v => Math.Round(v, 9)));
    }

    [Fact]
    public void AutoLeadingIsNullForARunOverParagraphsWithDifferentFactors()
    {
        // One style span covers both paragraphs (D14): no single line spacing is right, so Leading is null.
        var doc = Extract("Ab\rCd\r",
            [Paragraph(3, ("7", N(1.2))), Paragraph(3, ("7", N(1.5)))],
            Style(6, ("1", N(40)), ("5", N(0.01))));

        Assert.Null(Assert.Single(doc.StyledRuns).Leading);
    }

    [Fact]
    public void AutoLeadingOfARunOverParagraphsWithOneFactorIsThatFactor()
    {
        var doc = Extract("Ab\rCd\r",
            [Paragraph(3, ("7", N(1.5))), Paragraph(3, ("7", N(1.5)))],
            Style(6, ("1", N(40)), ("5", N(0.01))));

        Assert.Equal(60.0, Assert.Single(doc.StyledRuns).Leading!.Value, 9);
    }

    [Fact]
    public void ExplicitLeadingIgnoresTheParagraphs()
    {
        var doc = Extract("Ab\rCd\r",
            [Paragraph(3, ("7", N(1.2))), Paragraph(3, ("7", N(1.5)))],
            Style(6, ("1", N(40)), ("4", B(false)), ("5", N(52))));

        Assert.Equal(52.0, Assert.Single(doc.StyledRuns).Leading);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void ANonFiniteAutoLeadingFactorIsNullAndLeadingUsesTheDefault(double factor)
    {
        var doc = Extract("Ab", [Paragraph(2, ("7", N(factor)))], Style(2, ("1", N(40)), ("5", N(0.01))));

        Assert.Null(Assert.Single(doc.Paragraphs).AutoLeadingFactor);
        Assert.Equal(48.0, Assert.Single(doc.StyledRuns).Leading!.Value, 9);
    }

    [Fact]
    public void AnEmptyParagraphSpanDoesNotChangeTheLeadingOfTheRunAroundIt()
    {
        // A zero-length paragraph span (a corrupt or clamped length) covers no characters, so its factor is not the run's.
        var doc = Extract("A\rB\r",
            [Paragraph(2, ("7", N(1.2))), Paragraph(0, ("7", N(1.5))), Paragraph(2, ("7", N(1.2)))],
            Style(4, ("1", N(40)), ("5", N(0.01))));

        Assert.Equal(48.0, Assert.Single(doc.StyledRuns).Leading!.Value, 9);
    }

    [Fact]
    public void ManyParagraphAndStyleSpansExtractInLinearTime()
    {
        // A run looks up its paragraphs by position, not by scanning every paragraph: 60,000 of each takes about
        // 7 s scanning (3.6e9 checks; 40,000 took 3.3 s) and about 0.3 s by position, run alone.
        const int count = 60_000;
        var paragraphs = Enumerable.Range(0, count).Select(_ => Paragraph(1, ("7", N(1.2)))).ToArray();
        var styles = Enumerable.Range(0, count).Select(_ => Style(1, ("1", N(40)), ("5", N(0.01)))).ToArray();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var doc = Extract(new string('a', count), paragraphs, styles);
        watch.Stop();

        Assert.Equal(count, doc.StyledRuns.Count);
        Assert.All(doc.StyledRuns, r => Assert.Equal(48.0, r.Leading!.Value, 9));
        // gstack-timing-ok: the bound separates complexity classes (seconds against milliseconds), not a tuned latency.
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"took {watch.Elapsed}");
    }
}
