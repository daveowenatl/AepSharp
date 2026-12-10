namespace AepSharp;

/// <summary>
/// One paragraph of a text layer's copy, decoded from the EngineData ParagraphRun. Each setting is null when the
/// paragraph's sheet lacks the key, or stores a value of the wrong type or (for an enum) not a declared value; After
/// Effects writes every one of them in every paragraph.
/// </summary>
public sealed class AepTextParagraph
{
    /// <summary>The paragraph's text, ending in its "\r" break except for the last paragraph.</summary>
    public string Text { get; internal set; } = "";

    /// <summary>Justification (<c>TextDocument.justification</c>).</summary>
    public TextJustification? Justification { get; internal set; }

    /// <summary>First-line indent in pixels (<c>TextDocument.firstLineIndent</c>).</summary>
    public double? FirstLineIndent { get; internal set; }

    /// <summary>Start indent in pixels (<c>TextDocument.startIndent</c>).</summary>
    public double? StartIndent { get; internal set; }

    /// <summary>End indent in pixels (<c>TextDocument.endIndent</c>).</summary>
    public double? EndIndent { get; internal set; }

    /// <summary>Space before the paragraph in pixels (<c>TextDocument.spaceBefore</c>).</summary>
    public double? SpaceBefore { get; internal set; }

    /// <summary>Space after the paragraph in pixels (<c>TextDocument.spaceAfter</c>).</summary>
    public double? SpaceAfter { get; internal set; }

    /// <summary>
    /// The factor auto leading multiplies a run's font size by (1.2 is After Effects' 120%). A run whose paragraphs
    /// have different factors reads <see cref="AepTextRun.Leading"/> null; its lines' spacing comes from here.
    /// </summary>
    public double? AutoLeadingFactor { get; internal set; }

    /// <summary>How line spacing is measured (<c>TextDocument.leadingType</c>).</summary>
    public TextLeadingType? LeadingType { get; internal set; }

    /// <summary>Whether words are hyphenated automatically (<c>TextDocument.autoHyphenate</c>).</summary>
    public bool? AutoHyphenate { get; internal set; }

    /// <summary>Whether Roman punctuation hangs outside the margins (<c>TextDocument.hangingRoman</c>).</summary>
    public bool? HangingRoman { get; internal set; }

    /// <summary>Whether the Every-Line Composer is used rather than the Single-Line (<c>TextDocument.everyLineComposer</c>).</summary>
    public bool? EveryLineComposer { get; internal set; }

    /// <summary>Writing direction (<c>TextDocument.direction</c>).</summary>
    public TextDirection? Direction { get; internal set; }

    /// <summary>The line composer engine (<c>TextDocument.composerEngine</c>).</summary>
    public TextComposer? Composer { get; internal set; }
}
