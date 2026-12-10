namespace AepSharp;

/// <summary>
/// One styled span of a text layer's copy, decoded from the EngineData StyleRun.
/// A layer with uniform formatting has a single run; mixed formatting (different
/// fonts, sizes, or colours within one text box) produces several.
/// </summary>
public sealed class AepTextRun
{
    /// <summary>
    /// The run's text. Paragraph breaks are "\r" and stay with the run they end, so a run
    /// can be just "\r" (an empty paragraph whose line height follows this run's size).
    /// The document's final terminator is not included.
    /// </summary>
    public string Text { get; internal set; } = "";

    /// <summary>PostScript font name (resolved from the document font set), or null.</summary>
    public string? FontName { get; internal set; }

    /// <summary>Font size in points, or null if absent.</summary>
    public double? FontSize { get; internal set; }

    /// <summary>Fill colour as RGB components in 0..1, or null if absent.</summary>
    public IReadOnlyList<double>? FillColor { get; internal set; }

    /// <summary>Stroke colour as RGB components in 0..1, or null if absent.</summary>
    public IReadOnlyList<double>? StrokeColor { get; internal set; }

    /// <summary>Tracking in thousandths of an em (After Effects' Tracking field), or null if absent.</summary>
    public double? Tracking { get; internal set; }

    /// <summary>
    /// Font caps option: 0 normal, 1 small caps, 2 all caps, 3 all small caps (After Effects'
    /// fontCapsOption, stored as EngineData key 12). Null if absent (normal).
    /// </summary>
    public int? FontCaps { get; internal set; }

    /// <summary>
    /// Line spacing in points. With auto leading on (the default) this is the font size ×
    /// the paragraph's auto-leading factor (120% by default); otherwise the explicit
    /// leading. Null if absent.
    /// </summary>
    public double? Leading { get; internal set; }

    // The settings below are null when the run's character sheet lacks the key, or stores a value of the wrong type or
    // (for an enum) not a declared value. After Effects writes every one of them in every run.

    /// <summary>Faux bold (<c>TextDocument.fauxBold</c>).</summary>
    public bool? FauxBold { get; internal set; }

    /// <summary>Faux italic (<c>TextDocument.fauxItalic</c>).</summary>
    public bool? FauxItalic { get; internal set; }

    /// <summary>Horizontal scale as a factor: 1 is 100%, as the Character panel's 100% (<c>TextDocument.horizontalScale</c>).</summary>
    public double? HorizontalScale { get; internal set; }

    /// <summary>Vertical scale as a factor: 1 is 100% (<c>TextDocument.verticalScale</c>).</summary>
    public double? VerticalScale { get; internal set; }

    /// <summary>Baseline shift in pixels (<c>TextDocument.baselineShift</c>).</summary>
    public double? BaselineShift { get; internal set; }

    /// <summary>Automatic kerning (<c>TextDocument.autoKernType</c>).</summary>
    public TextKerning? Kerning { get; internal set; }

    /// <summary>
    /// Faux superscript or subscript (<c>TextDocument.fontBaselineOption</c>). A text layer After Effects creates stores
    /// <see cref="TextFontBaseline.Superscript"/> until the option is set.
    /// </summary>
    public TextFontBaseline? FontBaseline { get; internal set; }

    /// <summary>Whether ligatures are used (<c>TextDocument.ligature</c>).</summary>
    public bool? Ligatures { get; internal set; }

    /// <summary>How the characters sit in vertical text (<c>TextDocument.baselineDirection</c>).</summary>
    public TextBaselineDirection? BaselineDirection { get; internal set; }

    /// <summary>Tsume, 0 to 1 (<c>TextDocument.tsume</c>).</summary>
    public double? Tsume { get; internal set; }

    /// <summary>Whether the run is kept from breaking across lines (<c>TextDocument.noBreak</c>).</summary>
    public bool? NoBreak { get; internal set; }

    /// <summary>Whether the fill shows (<c>TextDocument.applyFill</c>).</summary>
    public bool? ApplyFill { get; internal set; }

    /// <summary>Whether the stroke shows (<c>TextDocument.applyStroke</c>).</summary>
    public bool? ApplyStroke { get; internal set; }

    /// <summary>Whether the stroke draws over the fill (<c>TextDocument.strokeOverFill</c>).</summary>
    public bool? StrokeOverFill { get; internal set; }

    /// <summary>The stroke's corner join (<c>TextDocument.lineJoinType</c>).</summary>
    public TextLineJoin? StrokeLineJoin { get; internal set; }

    /// <summary>Stroke width in pixels (<c>TextDocument.strokeWidth</c>).</summary>
    public double? StrokeWidth { get; internal set; }

    /// <summary>Which digits numerals render with (<c>TextDocument.digitSet</c>).</summary>
    public TextDigitSet? DigitSet { get; internal set; }
}
