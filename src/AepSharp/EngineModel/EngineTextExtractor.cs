using System.Linq;

namespace AepSharp.EngineModel;

/// <summary>The text content of an EngineData document, run by run.</summary>
internal sealed class EngineTextDocument
{
    public required IReadOnlyList<string> Runs { get; init; }

    /// <summary>All runs joined, without the closing <c>\r</c> After Effects ends every document with.</summary>
    public string Text { get; init; } = "";

    /// <summary>PostScript names of every font in the document's font set, in order.</summary>
    public IReadOnlyList<string> Fonts { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Per-character style spans (the EngineData StyleRun), each covering a slice of
    /// the text with its own font/size/colour. One span for uniform text; multiple
    /// when the copy mixes styles.
    /// </summary>
    public IReadOnlyList<EngineStyledRun> StyledRuns { get; init; } = Array.Empty<EngineStyledRun>();

    /// <summary>The paragraph runs, in order, each with its slice of the text and its settings.</summary>
    public IReadOnlyList<EngineParagraph> Paragraphs { get; init; } = Array.Empty<EngineParagraph>();

    /// <summary>First paragraph's justification, or null if absent or not a declared value.</summary>
    public TextJustification? Justification { get; init; }

    /// <summary>True when the layer's text frame is a box (paragraph text).</summary>
    public bool IsBoxText { get; init; }

    /// <summary>The text frame's line orientation as stored, or null when absent (horizontal text).</summary>
    public int? LineOrientation { get; init; }

    /// <summary>Box [width, height], or null for point text / an incomplete outline.</summary>
    public IReadOnlyList<double>? BoxSize { get; init; }

    /// <summary>Box top-left [x, y] in layer coordinates, or null for point text.</summary>
    public IReadOnlyList<double>? BoxPosition { get; init; }
}

/// <summary>One styled span of text within a document (a StyleRun entry).</summary>
internal sealed record EngineStyledRun
{
    public string Text { get; init; } = "";

    /// <summary>Index into the document font set, or null if absent.</summary>
    public int? FontIndex { get; set; }

    public double? FontSize { get; set; }

    /// <summary>Fill colour as RGB components in 0..1, or null if absent.</summary>
    public IReadOnlyList<double>? Fill { get; set; }

    /// <summary>Stroke colour as RGB components in 0..1, or null if absent.</summary>
    public IReadOnlyList<double>? Stroke { get; set; }

    /// <summary>Tracking in thousandths of an em, or null if absent.</summary>
    public double? Tracking { get; set; }

    /// <summary>Font caps: 0 normal, 1 small caps, 2 all caps, 3 all small caps; null if absent.</summary>
    public int? FontCaps { get; set; }

    public bool? FauxBold { get; set; }
    public bool? FauxItalic { get; set; }
    public double? HorizontalScale { get; set; }
    public double? VerticalScale { get; set; }
    public double? BaselineShift { get; set; }
    public TextKerning? Kerning { get; set; }
    public TextFontBaseline? FontBaseline { get; set; }
    public bool? Ligatures { get; set; }
    public TextBaselineDirection? BaselineDirection { get; set; }
    public double? Tsume { get; set; }
    public bool? NoBreak { get; set; }
    public bool? ApplyFill { get; set; }
    public bool? ApplyStroke { get; set; }
    public bool? StrokeOverFill { get; set; }
    public TextLineJoin? StrokeLineJoin { get; set; }
    public double? StrokeWidth { get; set; }
    public TextDigitSet? DigitSet { get; set; }

    /// <summary>The auto leading flag as stored (key 4), or null if absent (auto).</summary>
    public bool? AutoLeading { get; set; }

    /// <summary>The explicit leading as stored (key 5), or null if absent.</summary>
    public double? ExplicitLeading { get; set; }

    /// <summary>
    /// Line spacing in points: the explicit leading, or font size × the first
    /// paragraph's auto-leading factor while auto leading is on. Null when absent.
    /// </summary>
    public double? Leading { get; set; }
}

/// <summary>One paragraph's style (a ParagraphRun span's sheet).</summary>
internal sealed record EngineParagraph
{
    /// <summary>The paragraph's text, ending in its "\r" except for the document's last paragraph.</summary>
    public string Text { get; init; } = "";

    public double? FirstLineIndent { get; set; }
    public double? StartIndent { get; set; }
    public double? EndIndent { get; set; }
    public double? SpaceBefore { get; set; }
    public double? SpaceAfter { get; set; }
    public TextLeadingType? LeadingType { get; set; }
    public bool? AutoHyphenate { get; set; }
    public bool? HangingRoman { get; set; }
    public bool? EveryLineComposer { get; set; }
    public TextDirection? Direction { get; set; }
    public TextComposer? Composer { get; set; }

    /// <summary>Justification, or null if absent or not a declared value.</summary>
    public TextJustification? Justification { get; set; }

    /// <summary>The auto-leading factor, or null if absent (1.2).</summary>
    public double? AutoLeadingFactor { get; set; }
}

/// <summary>
/// Pulls the text out of a parsed EngineData document by structure (not heuristic):
/// the document is the top-level <c>/1</c> dict; its <c>/1</c> is the run array; each
/// run's <c>/0/0</c> is the run's string. Concatenating the runs gives the full copy
/// and fixes the heuristic's multi-run truncation and CJK drop.
/// </summary>
internal static class EngineTextExtractor
{
    /// <summary>A style-sheet key the extractor reads, and how its value sets a member of <typeparamref name="T"/>.</summary>
    internal sealed record TextKey<T>(string Key, Action<EngineValue, T> Read);

    /// <summary>
    /// Every character-sheet key the extractor reads. Reading goes through this table, so it is the record of what is
    /// read: ReaderCompletenessTests fails on a key the files change that is neither here nor on its known-gaps list.
    /// </summary>
    internal static readonly IReadOnlyList<TextKey<EngineStyledRun>> CharacterKeys =
    [
        new(EngineDataSchema.FontIndex, (v, r) => r.FontIndex = v is EngineNumber n ? (int)n.Value : null),
        new(EngineDataSchema.FontSize, (v, r) => r.FontSize = (v as EngineNumber)?.Value),
        new(EngineDataSchema.AutoLeading, (v, r) => r.AutoLeading = (v as EngineBoolean)?.Value),
        new(EngineDataSchema.Leading, (v, r) => r.ExplicitLeading = (v as EngineNumber)?.Value),
        new(EngineDataSchema.Tracking, (v, r) => r.Tracking = (v as EngineNumber)?.Value),
        new(EngineDataSchema.FontCaps, (v, r) => r.FontCaps = v is EngineNumber n ? (int)n.Value : null),
        new(EngineDataSchema.FillColor, (v, r) => r.Fill = Color(v)),
        new(EngineDataSchema.StrokeColor, (v, r) => r.Stroke = Color(v)),
        new(EngineDataSchema.FauxBold, (v, r) => r.FauxBold = Boolean(v)),
        new(EngineDataSchema.FauxItalic, (v, r) => r.FauxItalic = Boolean(v)),
        new(EngineDataSchema.HorizontalScale, (v, r) => r.HorizontalScale = Finite(v)),
        new(EngineDataSchema.VerticalScale, (v, r) => r.VerticalScale = Finite(v)),
        new(EngineDataSchema.BaselineShift, (v, r) => r.BaselineShift = Finite(v)),
        new(EngineDataSchema.AutoKern, (v, r) => r.Kerning = Member<TextKerning>(v)),
        new(EngineDataSchema.FontBaseline, (v, r) => r.FontBaseline = Member<TextFontBaseline>(v)),
        new(EngineDataSchema.Ligatures, (v, r) => r.Ligatures = Boolean(v)),
        new(EngineDataSchema.BaselineDirection, (v, r) => r.BaselineDirection = Member<TextBaselineDirection>(v)),
        new(EngineDataSchema.Tsume, (v, r) => r.Tsume = Finite(v)),
        new(EngineDataSchema.NoBreak, (v, r) => r.NoBreak = Boolean(v)),
        new(EngineDataSchema.ApplyFill, (v, r) => r.ApplyFill = Boolean(v)),
        new(EngineDataSchema.ApplyStroke, (v, r) => r.ApplyStroke = Boolean(v)),
        new(EngineDataSchema.StrokeOverFill, (v, r) => r.StrokeOverFill = Boolean(v)),
        new(EngineDataSchema.LineJoin, (v, r) => r.StrokeLineJoin = Member<TextLineJoin>(v)),
        new(EngineDataSchema.StrokeWidth, (v, r) => r.StrokeWidth = Finite(v)),
        new(EngineDataSchema.DigitSet, (v, r) => r.DigitSet = Member<TextDigitSet>(v)),
    ];

    /// <summary>Every paragraph-sheet key the extractor reads; see <see cref="CharacterKeys"/>.</summary>
    internal static readonly IReadOnlyList<TextKey<EngineParagraph>> ParagraphKeys =
    [
        new(EngineDataSchema.Justification, (v, p) => p.Justification = Member<TextJustification>(v)),
        new(EngineDataSchema.AutoLeadingFactor, (v, p) => p.AutoLeadingFactor = Finite(v)),
        new(EngineDataSchema.FirstLineIndent, (v, p) => p.FirstLineIndent = Finite(v)),
        new(EngineDataSchema.StartIndent, (v, p) => p.StartIndent = Finite(v)),
        new(EngineDataSchema.EndIndent, (v, p) => p.EndIndent = Finite(v)),
        new(EngineDataSchema.SpaceBefore, (v, p) => p.SpaceBefore = Finite(v)),
        new(EngineDataSchema.SpaceAfter, (v, p) => p.SpaceAfter = Finite(v)),
        new(EngineDataSchema.LeadingType, (v, p) => p.LeadingType = Member<TextLeadingType>(v)),
        new(EngineDataSchema.AutoHyphenate, (v, p) => p.AutoHyphenate = Boolean(v)),
        new(EngineDataSchema.HangingRoman, (v, p) => p.HangingRoman = Boolean(v)),
        new(EngineDataSchema.EveryLineComposer, (v, p) => p.EveryLineComposer = Boolean(v)),
        new(EngineDataSchema.Direction, (v, p) => p.Direction = Member<TextDirection>(v)),
        new(EngineDataSchema.Composer, (v, p) => p.Composer = Member<TextComposer>(v)),
    ];

    private static bool? Boolean(EngineValue value) => (value as EngineBoolean)?.Value;

    private static double? Finite(EngineValue value) => value is EngineNumber { Value: var d } && double.IsFinite(d) ? d : null;

    /// <summary>
    /// The member of <typeparamref name="T"/> a stored number names: only a whole number that is a declared value, so a
    /// damaged 1.5 or an undeclared code reads null instead of a near or unnamed member.
    /// </summary>
    internal static T? Member<T>(EngineValue value) where T : struct, Enum
    {
        if (value is not EngineNumber { Value: var d } || d != Math.Floor(d) || d < int.MinValue || d > int.MaxValue)
            return null;
        var member = (T)Enum.ToObject(typeof(T), (int)d);
        return Enum.IsDefined(member) ? member : null;
    }

    private static T ReadSheet<T>(EngineDict sheet, IReadOnlyList<TextKey<T>> keys, T target)
    {
        foreach (var key in keys)
        {
            if (sheet.Get(key.Key) is { } value)
                key.Read(value, target);
        }
        return target;
    }

    /// <summary>
    /// <paramref name="text"/> without the one <c>\r</c> After Effects closes a text document with (every document
    /// in the corpus ends in exactly one; <see cref="AepLayer.SetSourceText"/> writes one). Spaces and empty
    /// paragraphs before it are text and are kept; a document without the closing break is returned as stored.
    /// </summary>
    internal static string WithoutClosingBreak(string text) => text.EndsWith('\r') ? text[..^1] : text;

    public static EngineTextDocument? Extract(EngineValue root)
    {
        if (root is not EngineDict top) return null;
        if (top.Get(EngineDataSchema.Document) is not EngineDict document) return null;
        if (document.Get(EngineDataSchema.RunArray) is not EngineArray runArray) return null;

        var runs = new List<string>();
        foreach (var item in runArray.Items)
        {
            if (item is EngineDict run
                && run.Get(EngineDataSchema.Entry) is EngineDict inner
                && inner.Get(EngineDataSchema.Entry) is EngineString text)
            {
                runs.Add(text.Value);
            }
        }

        var (styledRuns, paragraphs) = ExtractRuns(runArray);
        var outline = BoxOutline(top, out var isBoxText);
        return new EngineTextDocument
        {
            Runs = runs,
            Text = EngineTextExtractor.WithoutClosingBreak(string.Concat(runs)),
            Fonts = ExtractFonts(top),
            StyledRuns = styledRuns,
            Paragraphs = paragraphs,
            Justification = paragraphs.Count > 0 ? paragraphs[0].Justification : null,
            IsBoxText = isBoxText,
            LineOrientation = Frame(top)?.Get(EngineDataSchema.FrameOrientation) is EngineDict orientation
                && orientation.Get(EngineDataSchema.LineOrientation) is EngineNumber o ? (int)o.Value : null,
            BoxSize = outline is null ? null : [Math.Abs(outline[12] - outline[0]), Math.Abs(outline[13] - outline[1])],
            BoxPosition = outline is null ? null : [outline[0], outline[1]],
        };
    }

    /// <summary>
    /// The layer's text frame lives in the resource dict at <c>/0/8/0[0]/0</c>. A box
    /// (paragraph) text frame carries a <c>/1</c> dict whose <c>/0</c> is the box outline
    /// as a flat [x, y, ...] array of 16 vertices tracing the corners with repeats (vertex
    /// 0 is the top-left, vertex 6 the bottom-right); point text has none. Size is
    /// |v6 − v0| and position is v0, as py-aep computes them (needs at least 7 vertices).
    /// </summary>
    private static double[]? BoxOutline(EngineDict top, out bool isBoxText)
    {
        isBoxText = false;
        if (Frame(top)?.Get(EngineDataSchema.FrameBox) is not EngineDict box)
            return null;

        isBoxText = true;
        if (box.Get(EngineDataSchema.BoxOutline) is not EngineArray coords
            || coords.Items.Count < 14
            || !coords.Items.All(c => c is EngineNumber))
            return null;
        return coords.Items.Cast<EngineNumber>().Select(n => n.Value).ToArray();
    }

    /// <summary>The layer's first text frame, the resource dict's <c>/8/0[0]/0</c>; null when absent.</summary>
    private static EngineDict? Frame(EngineDict top) =>
        top.Get(EngineDataSchema.ResourceDict) is EngineDict resource
        && resource.Get(EngineDataSchema.FrameSet) is EngineDict frameSet
        && frameSet.Get(EngineDataSchema.Entry) is EngineArray { Items.Count: > 0 } frames
        && frames.Items[0] is EngineDict frameEntry
        && frameEntry.Get(EngineDataSchema.Entry) is EngineDict frame
            ? frame
            : null;

    /// <summary>
    /// Each run entry's /0 holds its text at /0 and two span lists over that text: the StyleRun at /6/0 (character
    /// sheets at each span's /0/0/6) and the ParagraphRun at /5/0 (paragraph sheets at /0/0/5). A span's /1 is how many
    /// characters it covers. A run's auto leading takes the factor of the paragraphs it covers.
    /// </summary>
    private static (List<EngineStyledRun> Runs, List<EngineParagraph> Paragraphs) ExtractRuns(EngineArray runArray)
    {
        var runs = new List<EngineStyledRun>();
        var paragraphs = new List<EngineParagraph>();
        foreach (var item in runArray.Items)
        {
            if (item is not EngineDict run || run.Get(EngineDataSchema.Entry) is not EngineDict inner)
                continue;
            var text = (inner.Get(EngineDataSchema.Entry) as EngineString)?.Value ?? "";

            var ranges = new List<(int Start, int End, EngineParagraph Paragraph)>();
            foreach (var (start, slice, sheet) in Spans(text, inner, EngineDataSchema.ParagraphRun))
            {
                var paragraph = new EngineParagraph { Text = slice };
                if (sheet is not null)
                    ReadSheet(sheet, ParagraphKeys, paragraph);
                paragraphs.Add(paragraph);
                ranges.Add((start, start + slice.Length, paragraph));
            }

            foreach (var (start, slice, sheet) in Spans(text, inner, EngineDataSchema.StyleRun))
            {
                var styled = new EngineStyledRun { Text = slice };
                if (sheet is not null)
                {
                    ReadSheet(sheet, CharacterKeys, styled);
                    styled.Leading = Leading(styled, ranges, start, start + slice.Length);
                }
                runs.Add(styled);
            }
        }

        // Every document ends with a paragraph terminator "\r" that is not part of the copy; drop it from the last run
        // and the last paragraph only. A "\r" ending any other run is a real paragraph break (a span can hold just "\r",
        // e.g. an empty first line in a larger size).
        if (runs.Count > 0 && runs[^1].Text.EndsWith('\r'))
            runs[^1] = runs[^1] with { Text = runs[^1].Text[..^1] };
        if (paragraphs.Count > 0 && paragraphs[^1].Text.EndsWith('\r'))
            paragraphs[^1] = paragraphs[^1] with { Text = paragraphs[^1].Text[..^1] };
        return (runs, paragraphs);
    }

    /// <summary>
    /// The spans of the <paramref name="runKey"/> span list in a run entry: each span's start in
    /// <paramref name="text"/>, its slice, and its sheet at /0/0/&lt;runKey&gt; (null when absent).
    /// </summary>
    private static IEnumerable<(int Start, string Slice, EngineDict? Sheet)> Spans(string text, EngineDict inner, string runKey)
    {
        if (inner.Get(runKey) is not EngineDict spanRun || spanRun.Get(EngineDataSchema.Entry) is not EngineArray spans)
            yield break;

        var pos = 0;
        foreach (var spanValue in spans.Items)
        {
            if (spanValue is not EngineDict span)
                continue;
            // A corrupt blob can carry a negative or out-of-int-range span length; clamp to [0, remaining] so the
            // cursor never rewinds (which would duplicate text into later spans) and never overflows.
            var rawLen = (span.Get(EngineDataSchema.SpanLength) as EngineNumber)?.Value ?? 0;
            var len = double.IsNaN(rawLen) ? 0 : (int)Math.Clamp(rawLen, 0, text.Length - pos);
            var start = pos;
            pos += len;

            var sheet = (span.Get(EngineDataSchema.Entry) as EngineDict)?.Get(EngineDataSchema.Entry) is EngineDict holder
                ? holder.Get(runKey) as EngineDict
                : null;
            yield return (start, Slice(text, start, len), sheet);
        }
    }

    /// <summary>
    /// The paragraphs whose characters a run over [<paramref name="start"/>, <paramref name="end"/>) shares; an empty
    /// run is in the paragraph holding its start, and an empty paragraph span holds no characters. A run no paragraph
    /// span reaches (spans shorter than the text) takes the last paragraph starting at or before it, else the first.
    /// The spans are contiguous and in order, so a binary search finds the first one: the work is the run's own
    /// paragraphs, not every paragraph per run.
    /// </summary>
    private static List<EngineParagraph> Covered(List<(int Start, int End, EngineParagraph Paragraph)> ranges, int start, int end)
    {
        var covered = new List<EngineParagraph>();
        for (var i = FirstEndingAfter(ranges, start); i < ranges.Count && ranges[i].Start < Math.Max(end, start + 1); i++)
        {
            if (ranges[i].Start < ranges[i].End)
                covered.Add(ranges[i].Paragraph);
        }
        if (covered.Count == 0 && ranges.Count > 0)
        {
            var (lo, hi) = (0, ranges.Count);
            while (lo < hi)
            {
                var mid = (lo + hi) / 2;
                if (ranges[mid].Start <= start) lo = mid + 1; else hi = mid;
            }
            covered.Add(ranges[Math.Max(lo - 1, 0)].Paragraph);
        }
        return covered;
    }

    /// <summary>The index of the first range ending after <paramref name="position"/> (the ends never decrease).</summary>
    private static int FirstEndingAfter(List<(int Start, int End, EngineParagraph Paragraph)> ranges, int position)
    {
        var (lo, hi) = (0, ranges.Count);
        while (lo < hi)
        {
            var mid = (lo + hi) / 2;
            if (ranges[mid].End <= position) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    // With auto leading on (the default), After Effects stores a sentinel in the explicit leading key and displays font
    // size × the paragraph's auto-leading factor (1.2 by default). Per py-aep's TextDocument.leading. A run over
    // paragraphs whose factors differ has no one line spacing, so it reads null; with no paragraph runs the explicit
    // value stands.
    private static double? Leading(EngineStyledRun run, List<(int Start, int End, EngineParagraph Paragraph)> paragraphs, int start, int end)
    {
        if (run.ExplicitLeading is not { } explicitLeading)
            return null;
        if (run.AutoLeading is not false && paragraphs.Count > 0 && run.FontSize is { } fontSize)
        {
            var factors = Covered(paragraphs, start, end).Select(p => p.AutoLeadingFactor ?? 1.2).Distinct().ToList();
            return factors.Count == 1 ? fontSize * factors[0] : null;
        }
        return explicitLeading;
    }

    private static string Slice(string text, int start, int length)
    {
        if (start >= text.Length || length <= 0)
            return "";
        return text.Substring(start, Math.Min(length, text.Length - start));
    }

    /// <summary>
    /// A colour is nested at &lt;styleKey&gt;/0/1 as a numeric array. Observed as an
    /// ARGB 4-tuple (leading component 1); return the trailing RGB components.
    /// </summary>
    private static IReadOnlyList<double>? Color(EngineValue value)
    {
        if (value is not EngineDict colour
            || colour.Get(EngineDataSchema.Entry) is not EngineDict colour0
            || colour0.Get(EngineDataSchema.ColorValue) is not EngineArray arr)
            return null;

        var nums = arr.Items.OfType<EngineNumber>().Select(n => n.Value).ToList();
        if (nums.Count == 4)
            nums = nums.Skip(1).ToList();
        return nums.Count > 0 ? nums : null;
    }

    /// <summary>
    /// Font set lives in the resource dict: /0 -> /1 -> /0 is an array of font entries,
    /// each entry's /0/0/0 being the PostScript name string.
    /// </summary>
    private static IReadOnlyList<string> ExtractFonts(EngineDict top)
    {
        if (top.Get(EngineDataSchema.ResourceDict) is not EngineDict resource
            || resource.Get(EngineDataSchema.FontSet) is not EngineDict fontSet
            || fontSet.Get(EngineDataSchema.Entry) is not EngineArray entries)
            return Array.Empty<string>();

        var fonts = new List<string>();
        foreach (var entry in entries.Items)
        {
            if (entry is EngineDict e
                && e.Get(EngineDataSchema.Entry) is EngineDict a
                && a.Get(EngineDataSchema.Entry) is EngineDict b
                && b.Get(EngineDataSchema.Entry) is EngineString name)
            {
                fonts.Add(name.Value);
            }
        }
        return fonts;
    }
}
