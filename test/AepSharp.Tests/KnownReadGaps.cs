namespace AepSharp.Tests;

/// <summary>
/// What the files store that AepSharp does not read yet, each with its reason. ReaderCompletenessTests fails on a
/// root group or a changing text key that is neither read nor here, and on an entry here that is now read or that
/// no scanned file stores.
/// </summary>
internal static class KnownReadGaps
{
    /// <param name="Reason">Why it is not read.</param>
    /// <param name="EmptyOnly">Listed only while every file holds the group empty: a populated one is a gap.</param>
    internal sealed record Gap(string Reason, bool EmptyOnly = false);

    internal static readonly IReadOnlyDictionary<string, Gap> RootGroups = new Dictionary<string, Gap>
    {
        ["ADBE Material Options Group"] = new("3D material options; PR B (reader completeness plan, scope 5)"),
        ["ADBE Extrsn Options Group"] = new("3D extrusion options; PR B (scope 5)"),
        ["ADBE Plane Options Group"] = new("plane curvature options; PR B (scope 5)"),
        ["ADBE Source Options Group"] = new("source options; PR B (scope 5)"),
        ["ADBE Audio Group"] = new("audio levels; PR B (scope 5)"),
        ["ADBE Layer Overrides"] = new("always empty in the scanned files; nothing to read", EmptyOnly: true),
        ["ADBE Data Group"] = new("always empty in the scanned files; nothing to read", EmptyOnly: true),
        ["ADBE Layer Sets"] = new("always empty in the scanned files; nothing to read", EmptyOnly: true),
    };

    /// <summary>Character-sheet keys, with why each is not read.</summary>
    internal static readonly IReadOnlyDictionary<string, string> CharacterKeys = new Dictionary<string, string>
    {
        ["2"] = "faux bold; not read yet (reader completeness, PR A)",
        ["3"] = "faux italic; not read yet (reader completeness, PR A)",
        ["6"] = "horizontal scale; not read yet (reader completeness, PR A)",
        ["7"] = "vertical scale; not read yet (reader completeness, PR A)",
        ["9"] = "baseline shift; not read yet (reader completeness, PR A)",
        ["11"] = "kerning; not read yet (reader completeness, PR A)",
        ["13"] = "font baseline (superscript, subscript); not read yet (reader completeness, PR A)",
        ["18"] = "ligatures; not read yet (reader completeness, PR A)",
        ["35"] = "baseline direction; not read yet (reader completeness, PR A)",
        ["36"] = "tsume; not read yet (reader completeness, PR A)",
        ["52"] = "no break; not read yet (reader completeness, PR A)",
        ["56"] = "apply fill; not read yet (reader completeness, PR A)",
        ["57"] = "apply stroke; not read yet (reader completeness, PR A)",
        ["58"] = "stroke over fill; not read yet (reader completeness, PR A)",
        ["62"] = "line join; not read yet (reader completeness, PR A)",
        ["63"] = "stroke width; not read yet (reader completeness, PR A)",
        ["68"] = "unnamed: changed only by a byte edit (corpus case 734); measure/text-unnamed-keys",
        ["70"] = "digit set; not read yet (reader completeness, PR A)",
    };

    /// <summary>Paragraph-sheet keys, with why each is not read.</summary>
    internal static readonly IReadOnlyDictionary<string, string> ParagraphKeys = new Dictionary<string, string>
    {
        ["1"] = "first-line indent; not read yet (reader completeness, PR A)",
        ["2"] = "start indent; not read yet (reader completeness, PR A)",
        ["3"] = "end indent; not read yet (reader completeness, PR A)",
        ["4"] = "space before; not read yet (reader completeness, PR A)",
        ["5"] = "space after; not read yet (reader completeness, PR A)",
        ["8"] = "leading type; not read yet (reader completeness, PR A)",
        ["9"] = "auto hyphenate; not read yet (reader completeness, PR A)",
        ["21"] = "hanging Roman punctuation; not read yet (reader completeness, PR A)",
        ["24"] = "unnamed: changed only by a byte edit (corpus case 732); measure/text-unnamed-keys",
        ["29"] = "every-line composer; not read yet (reader completeness, PR A)",
        ["33"] = "direction (right to left); not read yet (reader completeness, PR A)",
        ["34"] = "unnamed: changed only by a paragraph reset (corpus case 727); measure/text-unnamed-keys",
        ["35"] = "composer engine; not read yet (reader completeness, PR A)",
    };
}
