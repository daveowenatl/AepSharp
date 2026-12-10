namespace AepSharp.EngineModel;

/// <summary>
/// Named keys for the EngineData document layout. EngineData keys are positional
/// numbers, so the same digit means different things at different depths — these
/// constants pin the meaning at each site. All mappings were validated against
/// ground truth (a purpose-built multi-style template plus production files); see
/// the key-path notes on <see cref="EngineTextExtractor"/>.
/// </summary>
internal static class EngineDataSchema
{
    // --- top level (the blob is a bare dict body) ---

    /// <summary>Top-level resource dict: font set, kinsoku tables, defaults.</summary>
    public const string ResourceDict = "0";

    /// <summary>Top-level text document dict.</summary>
    public const string Document = "1";

    // --- resource dict ---

    /// <summary>In the resource dict: the font set; its entry array sits under <see cref="Entry"/>.</summary>
    public const string FontSet = "1";

    /// <summary>In the resource dict: the text frame set; frame 0 is at Entry[0]/Entry.</summary>
    public const string FrameSet = "8";

    // --- text frame dict (resource /8/0[0]/0), per py-aep ---

    /// <summary>In a frame: the box geometry dict. Present only for box (paragraph) text.</summary>
    public const string FrameBox = "1";

    /// <summary>In a frame's box dict: the outline as a flat [x0, y0, x1, y1, ...] array.</summary>
    public const string BoxOutline = "0";

    /// <summary>In a frame: the dict holding <see cref="LineOrientation"/>.</summary>
    public const string FrameOrientation = "2";

    /// <summary>
    /// In a frame's <see cref="FrameOrientation"/> dict: the line orientation. Absent for horizontal text, 2 for vertical
    /// right to left (EffectCraft corpus case 575: <c>lineOrientation</c> set by After Effects scripting).
    /// </summary>
    public const string LineOrientation = "1";

    // --- document dict ---

    /// <summary>In the document dict: the paragraph-run array. Each run's text is at Entry/Entry.</summary>
    public const string RunArray = "1";

    /// <summary>
    /// Generic positional wrapper ("/0") used throughout: run -> content, span ->
    /// style holder, font entry -> descriptor, colour -> value holder.
    /// </summary>
    public const string Entry = "0";

    // --- inside a run's content dict ---

    /// <summary>The per-paragraph ParagraphRun dict; its span array sits under <see cref="Entry"/>.</summary>
    public const string ParagraphRun = "5";

    /// <summary>The per-character StyleRun dict; its span array sits under <see cref="Entry"/>.</summary>
    public const string StyleRun = "6";

    // --- inside a ParagraphRun span's /0/0 holder: the paragraph style dict is at ParagraphRun ---

    /// <summary>In a paragraph style: justification, 0..6 (left, right, center, then the four full-justify variants).</summary>
    public const string Justification = "0";

    /// <summary>In a paragraph style: the auto-leading factor (default 1.2).</summary>
    public const string AutoLeadingFactor = "7";

    /// <summary>In a paragraph style: first-line indent in pixels (corpus case 560).</summary>
    public const string FirstLineIndent = "1";

    /// <summary>In a paragraph style: start indent in pixels (corpus case 561).</summary>
    public const string StartIndent = "2";

    /// <summary>In a paragraph style: end indent in pixels (corpus case 562).</summary>
    public const string EndIndent = "3";

    /// <summary>In a paragraph style: space before in pixels (corpus case 563).</summary>
    public const string SpaceBefore = "4";

    /// <summary>In a paragraph style: space after in pixels (corpus case 564).</summary>
    public const string SpaceAfter = "5";

    /// <summary>In a paragraph style: leading type, 0 Roman, 1 Japanese (py-aep's LeadingType; corpus case 572).</summary>
    public const string LeadingType = "8";

    /// <summary>In a paragraph style: auto hyphenate, a boolean (corpus case 556).</summary>
    public const string AutoHyphenate = "9";

    /// <summary>In a paragraph style: hanging Roman punctuation, a boolean (corpus case 558).</summary>
    public const string HangingRoman = "21";

    /// <summary>In a paragraph style: every-line composer, a boolean (corpus case 559).</summary>
    public const string EveryLineComposer = "29";

    /// <summary>In a paragraph style: direction, 0 left to right, 1 right to left (py-aep's ParagraphDirection; corpus 569).</summary>
    public const string Direction = "33";

    /// <summary>In a paragraph style: composer engine, 0 Latin CJK, 1 Universal Type (py-aep's ComposerEngine; corpus 733).</summary>
    public const string Composer = "35";

    // --- inside a StyleRun span ---

    /// <summary>Number of characters of the run text this span covers.</summary>
    public const string SpanLength = "1";

    // --- inside a span's character-style dict (validated against the multi-style template) ---

    /// <summary>Index into the document font set.</summary>
    public const string FontIndex = "0";

    /// <summary>Font size in points.</summary>
    public const string FontSize = "1";

    /// <summary>Auto leading on/off (default on).</summary>
    public const string AutoLeading = "4";

    /// <summary>Explicit leading in points (ignored while auto leading is on).</summary>
    public const string Leading = "5";

    /// <summary>Tracking in thousandths of an em.</summary>
    public const string Tracking = "8";

    /// <summary>Font caps: 0 normal, 1 small caps, 2 all caps, 3 all small caps (py-aep FontCapsOption).</summary>
    public const string FontCaps = "12";

    /// <summary>Faux bold, a boolean.</summary>
    public const string FauxBold = "2";

    /// <summary>Faux italic, a boolean.</summary>
    public const string FauxItalic = "3";

    /// <summary>Horizontal scale as a factor (1 is 100%; corpus case 539).</summary>
    public const string HorizontalScale = "6";

    /// <summary>Vertical scale as a factor (1 is 100%; corpus case 540).</summary>
    public const string VerticalScale = "7";

    /// <summary>Baseline shift in pixels (corpus case 541).</summary>
    public const string BaselineShift = "9";

    /// <summary>Automatic kerning: 0 none, 1 metrics, 2 optical (py-aep's AutoKernType; corpus cases 542, 543).</summary>
    public const string AutoKern = "11";

    /// <summary>Font baseline: 0 normal, 1 superscript, 2 subscript (py-aep's FontBaselineOption; corpus 526-528).</summary>
    public const string FontBaseline = "13";

    /// <summary>Ligatures, a boolean (corpus case 555).</summary>
    public const string Ligatures = "18";

    /// <summary>Baseline direction: 1 with the stream, 2 rotated, 3 cross-stream (py-aep; corpus cases 573, 576).</summary>
    public const string BaselineDirection = "35";

    /// <summary>Tsume, 0 to 1 (corpus case 553).</summary>
    public const string Tsume = "36";

    /// <summary>No break, a boolean (corpus case 552).</summary>
    public const string NoBreak = "52";

    /// <summary>Whether the fill shows, a boolean (corpus case 546).</summary>
    public const string ApplyFill = "56";

    /// <summary>Whether the stroke shows, a boolean (corpus case 544).</summary>
    public const string ApplyStroke = "57";

    /// <summary>Whether the stroke draws over the fill, a boolean (corpus case 550).</summary>
    public const string StrokeOverFill = "58";

    /// <summary>Stroke line join: 0 miter, 1 round, 2 bevel (py-aep's LineJoinType; corpus case 548).</summary>
    public const string LineJoin = "62";

    /// <summary>Stroke width in pixels (corpus case 545).</summary>
    public const string StrokeWidth = "63";

    /// <summary>Digit set: 0 default, 1 Arabic, 2 Hindi, 3 Farsi, 4 Arabic right to left (py-aep's DigitSet; corpus 571, 578).</summary>
    public const string DigitSet = "70";

    /// <summary>Fill colour; the tuple lives at Entry/<see cref="ColorValue"/>.</summary>
    public const string FillColor = "53";

    /// <summary>Stroke colour; the tuple lives at Entry/<see cref="ColorValue"/>.</summary>
    public const string StrokeColor = "54";

    /// <summary>Inside a colour dict's Entry: the ARGB numeric array.</summary>
    public const string ColorValue = "1";
}
