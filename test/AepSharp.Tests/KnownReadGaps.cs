namespace AepSharp.Tests;

/// <summary>
/// What the files store that AepSharp does not read yet, by layer root group match name and by text style-sheet key.
/// ReaderCompletenessTests fails on a root group or a changing text key that is neither read nor here, and on an entry here that is now read or that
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
        ["ADBE MTrackers"] = new("Motion Trackers: the Tracker panel's trackers and track points; only the private set stores one"),
    };

    /// <summary>Character-sheet keys, with why each is not read.</summary>
    internal static readonly IReadOnlyDictionary<string, string> CharacterKeys = new Dictionary<string, string>
    {
        ["68"] = "unnamed: changed only by a byte edit (corpus case 734); measure/text-unnamed-keys",
        ["20"] = PrivateSetKey + "; probably contextual ligatures, by Photoshop's character key order, which every read key fits",
        ["27"] = PrivateSetKey + "; probably connection forms, by Photoshop's character key order, which every read key fits",
        ["38"] = PrivateSetKey + "; probably language, by Photoshop's character key order, which every read key fits",
        ["87"] = PrivateSetKey + "; past the end of Photoshop's character key order",
        ["88"] = PrivateSetKey + "; past the end of Photoshop's character key order",
    };

    /// <summary>Paragraph-sheet keys, with why each is not read.</summary>
    internal static readonly IReadOnlyDictionary<string, string> ParagraphKeys = new Dictionary<string, string>
    {
        ["24"] = "unnamed: changed only by a byte edit (corpus case 732); measure/text-unnamed-keys",
        ["34"] = "unnamed: changed only by a paragraph reset (corpus case 727); measure/text-unnamed-keys",
        ["26"] = PrivateSetKey + "; probably kinsoku (the line-breaking rule set), by Illustrator's paragraph key order, which every read key fits",
        ["32"] = PrivateSetKey + "; probably the paragraph's default character style, by the same order",
    };

    private const string PrivateSetKey = "unnamed: changes only in the private set (reader completeness T5, 2026-12-10); measure/text-unnamed-keys";

    /// <summary>
    /// Entries only the private set stores (found by the guard's run over it, T5). The check that every entry is stored
    /// holds them only when the private set was scanned, since no other machine has it.
    /// </summary>
    internal static readonly IReadOnlySet<string> StoredOnlyByThePrivateSet = new HashSet<string>
    {
        "root group ADBE MTrackers",
        "character key 20", "character key 27", "character key 38", "character key 87", "character key 88",
        "paragraph key 26", "paragraph key 32",
    };
}
