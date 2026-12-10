using AepSharp.EngineModel;

namespace AepSharp.Tests;

/// <summary>
/// Tests for per-character StyleRun extraction. Builds the EngineData model tree
/// directly (the byte parser is tested separately) mirroring the real structure
/// confirmed against the TESTER ground truth: document /1 -> run /1[0] -> /0 has
/// /0 (text) and /6 (StyleRun). Each StyleRun span: /0/0/6 holds the style dict
/// (/0 font index, /1 size, /53/0/1 fill ARGB, /54/0/1 stroke ARGB), and /1 is the
/// span length.
/// </summary>
public class EngineStyledRunTests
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

    private static EngineString S(string s) => new() { Value = s };
    private static EngineNumber N(double d) => new() { Value = d };

    private static EngineValue Color(params double[] argb) => D(("0", D(("1", Arr(Array.ConvertAll(argb, N))))));

    private static EngineValue Span(double len, int fontIdx, double size, double[] fill, double[] stroke)
    {
        var style = D(
            ("0", N(fontIdx)),
            ("1", N(size)),
            ("53", Color(fill)),
            ("54", Color(stroke)));
        return D(
            ("0", D(("0", D(("6", style))))),
            ("1", N(len)));
    }

    private static EngineValue Document(string text, params EngineValue[] spans)
    {
        var runEntry = D(("0", D(
            ("0", S(text)),
            ("6", D(("0", Arr(spans)))))));
        return D(("1", D(("1", Arr(runEntry)))));
    }

    [Fact]
    public void SplitsTextIntoStyledRunsBySpanLength()
    {
        var doc = EngineTextExtractor.Extract(Document(
            "ABCD",
            Span(2, 0, 100, new double[] { 1, 1, 0, 0 }, new double[] { 1, 0, 0, 0 }),
            Span(2, 1, 50, new double[] { 1, 0, 0, 1 }, new double[] { 1, 1, 1, 1 })));

        Assert.NotNull(doc);
        Assert.Equal(2, doc!.StyledRuns.Count);

        var a = doc.StyledRuns[0];
        Assert.Equal("AB", a.Text);
        Assert.Equal(0, a.FontIndex);
        Assert.Equal(100, a.FontSize);
        Assert.Equal(new double[] { 1, 0, 0 }, a.Fill);   // ARGB -> RGB
        Assert.Equal(new double[] { 0, 0, 0 }, a.Stroke);

        var b = doc.StyledRuns[1];
        Assert.Equal("CD", b.Text);
        Assert.Equal(1, b.FontIndex);
        Assert.Equal(50, b.FontSize);
        Assert.Equal(new double[] { 0, 0, 1 }, b.Fill);   // blue
        Assert.Equal(new double[] { 1, 1, 1 }, b.Stroke); // white
    }

    [Fact]
    public void HostileSpanLengthsDoNotCorruptSlicing()
    {
        // A corrupt blob can carry a negative or absurdly large span length. The
        // cursor must never move backwards (which would duplicate text into later
        // runs) and large lengths must clamp to the remaining text.
        var doc = EngineTextExtractor.Extract(Document(
            "ABCD",
            Span(-5, 0, 10, new double[] { 1, 0, 0, 0 }, new double[] { 1, 0, 0, 0 }),
            Span(2, 0, 10, new double[] { 1, 0, 0, 0 }, new double[] { 1, 0, 0, 0 }),
            Span(1e10, 0, 10, new double[] { 1, 0, 0, 0 }, new double[] { 1, 0, 0, 0 })));

        Assert.Equal(3, doc!.StyledRuns.Count);
        Assert.Equal("", doc.StyledRuns[0].Text);     // negative length -> empty, no rewind
        Assert.Equal("AB", doc.StyledRuns[1].Text);   // starts at 0, not at -5
        Assert.Equal("CD", doc.StyledRuns[2].Text);   // huge length clamps to remainder
    }

    [Fact]
    public void TrimsTrailingCarriageReturnFromLastRun()
    {
        var doc = EngineTextExtractor.Extract(Document(
            "Hi\r",
            Span(3, 0, 20, new double[] { 1, 0, 0, 0 }, new double[] { 1, 0, 0, 0 })));

        var run = Assert.Single(doc!.StyledRuns);
        Assert.Equal("Hi", run.Text);
    }

    [Fact]
    public void KeepsParagraphBreaksThatEndEarlierRuns()
    {
        // Production (CDJR_Comps OfferValueSuffix1): an empty first paragraph in a larger
        // size, then the copy. The first span is just the "\r" that ends the empty line.
        var white = new double[] { 1, 1, 1, 1 };
        var doc = EngineTextExtractor.Extract(Document(
            "\rtotal cash allowance\r",
            Span(1, 0, 42.94473, white, white),
            Span(21, 0, 13.45311, white, white)));

        Assert.Equal(new[] { "\r", "total cash allowance" }, doc!.StyledRuns.Select(r => r.Text));
    }

    private static EngineBoolean B(bool value) => new() { Value = value };

    /// <summary>A span of <paramref name="length"/> characters whose character sheet holds exactly <paramref name="keys"/>.</summary>
    private static EngineValue SheetSpan(double length, params (string k, EngineValue v)[] keys) =>
        D(("0", D(("0", D(("6", D(keys)))))), ("1", N(length)));

    private static EngineStyledRun OnlyRun(params (string k, EngineValue v)[] keys) =>
        Assert.Single(EngineTextExtractor.Extract(Document("Hi", SheetSpan(2, keys)))!.StyledRuns);

    [Fact]
    public void ReadsEveryCharacterSetting()
    {
        var run = OnlyRun(
            ("2", B(true)), ("3", B(true)), ("6", N(0.9)), ("7", N(1.5)), ("9", N(41)), ("11", N(2)), ("13", N(2)),
            ("18", B(true)), ("35", N(3)), ("36", N(0.5)), ("52", B(true)), ("56", B(false)), ("57", B(true)),
            ("58", B(false)), ("62", N(1)), ("63", N(5)), ("70", N(2)));

        Assert.True(run.FauxBold);
        Assert.True(run.FauxItalic);
        Assert.Equal(0.9, run.HorizontalScale);
        Assert.Equal(1.5, run.VerticalScale);
        Assert.Equal(41.0, run.BaselineShift);
        Assert.Equal(TextKerning.Optical, run.Kerning);
        Assert.Equal(TextFontBaseline.Subscript, run.FontBaseline);
        Assert.True(run.Ligatures);
        Assert.Equal(TextBaselineDirection.VerticalCrossStream, run.BaselineDirection);
        Assert.Equal(0.5, run.Tsume);
        Assert.True(run.NoBreak);
        Assert.False(run.ApplyFill);
        Assert.True(run.ApplyStroke);
        Assert.False(run.StrokeOverFill);
        Assert.Equal(TextLineJoin.Round, run.StrokeLineJoin);
        Assert.Equal(5.0, run.StrokeWidth);
        Assert.Equal(TextDigitSet.Hindi, run.DigitSet);
    }

    [Fact]
    public void ACharacterSettingTheSheetLacksIsNull()
    {
        var run = OnlyRun(("1", N(20)));

        Assert.Null(run.FauxBold);
        Assert.Null(run.HorizontalScale);
        Assert.Null(run.Kerning);
        Assert.Null(run.StrokeWidth);
        Assert.Null(run.DigitSet);
    }

    [Fact]
    public void ACharacterSettingOfTheWrongTypeOrNotFiniteIsNull()
    {
        var run = OnlyRun(("2", N(1)), ("6", S("x")), ("9", N(double.NaN)), ("63", N(double.PositiveInfinity)), ("11", B(true)));

        Assert.Null(run.FauxBold);
        Assert.Null(run.HorizontalScale);
        Assert.Null(run.BaselineShift);
        Assert.Null(run.StrokeWidth);
        Assert.Null(run.Kerning);
    }

    [Theory]
    [InlineData("11", 1.5)]   // between members: not truncated to Metrics
    [InlineData("35", 0)]     // below the first member (baseline direction starts at 1)
    [InlineData("70", 5)]     // past the last member
    [InlineData("62", -1)]
    [InlineData("13", double.NaN)]
    public void AnEnumSettingReadsOnlyAWholeDeclaredValue(string key, double stored)
    {
        var run = OnlyRun((key, N(stored)));

        Assert.Null(run.Kerning);
        Assert.Null(run.BaselineDirection);
        Assert.Null(run.DigitSet);
        Assert.Null(run.StrokeLineJoin);
        Assert.Null(run.FontBaseline);
    }
}
