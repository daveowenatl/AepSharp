using System.Text;

namespace AepSharp.EngineModel;

/// <summary>
/// Which old style run each character of a new text takes when it replaces an old one, as a text editor styles a
/// span typed over a selection (<c>docs/designs/multi-style-source-text.md</c>). The longest common prefix and
/// suffix keep their characters' styles; the changed middle takes the old middle's, position by position; a pure
/// insertion takes the style of the character before it, or after it at the start. Between two styles, it takes the
/// right side after a paragraph end (it starts that paragraph), and after a symbol when the right character is of its
/// kind (<see cref="Kind"/>): <c>$</c> | <c>250</c> set to <c>$1,250</c> keeps <c>250</c> as the common end, and
/// <c>1,</c> belongs with the digits, not the <c>$</c>. A surrogate pair always takes one style.
/// </summary>
internal static class StyleRunMap
{
    /// <summary>
    /// The new text's runs, in order: each the index of the old run whose style it takes and its length in UTF-16
    /// units. Neighbours from the same old run are one run, and no run is empty.
    /// </summary>
    /// <param name="oldText">The stored old text.</param>
    /// <param name="oldRuns">The old style runs' lengths; they sum to <paramref name="oldText"/>'s length.</param>
    /// <param name="newText">The stored new text.</param>
    public static List<(int Run, int Length)> Map(string oldText, IReadOnlyList<int> oldRuns, string newText)
    {
        var oldStyle = new int[oldText.Length];
        for (int run = 0, at = 0; run < oldRuns.Count; at += oldRuns[run], run++)
            Array.Fill(oldStyle, run, at, oldRuns[run]);

        var prefix = 0;
        while (prefix < oldText.Length && prefix < newText.Length && oldText[prefix] == newText[prefix])
            prefix++;
        var suffix = 0;
        while (suffix < oldText.Length - prefix && suffix < newText.Length - prefix
               && oldText[^(suffix + 1)] == newText[^(suffix + 1)])
            suffix++;

        var oldMiddle = oldText.Length - prefix - suffix;
        var newMiddle = newText.Length - prefix - suffix;
        var style = new int[newText.Length];
        for (var i = 0; i < prefix; i++)
            style[i] = oldStyle[i];
        var inserted = oldMiddle == 0 && newMiddle > 0 ? InsertionStyle(oldText, oldStyle, prefix, newText.AsSpan(prefix, newMiddle)) : 0;
        for (var i = 0; i < newMiddle; i++)
            style[prefix + i] = oldMiddle > 0 ? oldStyle[prefix + Math.Min(i, oldMiddle - 1)] : inserted;
        for (var i = 0; i < suffix; i++)
            style[^(i + 1)] = oldStyle[^(i + 1)];
        // One style per surrogate pair, wherever the prefix, the suffix or the old runs put its halves.
        for (var i = 1; i < newText.Length; i++)
            if (char.IsLowSurrogate(newText[i]) && char.IsHighSurrogate(newText[i - 1]))
                style[i] = style[i - 1];

        var runs = new List<(int Run, int Length)>();
        foreach (var run in style)
        {
            if (runs.Count > 0 && runs[^1].Run == run)
                runs[^1] = (run, runs[^1].Length + 1);
            else
                runs.Add((run, 1));
        }
        return runs;
    }

    // The style of text inserted at `at`: the character before it's, as typing does, or after it's at the start. Between
    // two styles, the right one's after a paragraph end, or after a symbol when the right character is of the inserted
    // text's kind; after a space or a letter, the left one's ("Sale ends " | "Friday" keeps "this " out of Friday's).
    private static int InsertionStyle(string oldText, int[] oldStyle, int at, ReadOnlySpan<char> inserted)
    {
        if (oldText.Length == 0)
            return 0;
        if (at == 0)
            return oldStyle[0];
        if (at == oldText.Length || oldStyle[at - 1] == oldStyle[at])
            return oldStyle[at - 1];
        if (oldText[at - 1] == '\r')
            return oldStyle[at];
        // Whole characters, not UTF-16 units: a digit past U+FFFF is a digit. Its first letter or digit gives the
        // inserted text's kind: "1," is digits, "-" (none) its first character's.
        Rune.DecodeFromUtf16(inserted, out var sample, out _);
        foreach (var rune in inserted.EnumerateRunes())
            if (Rune.IsLetterOrDigit(rune))
            {
                sample = rune;
                break;
            }
        Rune.DecodeLastFromUtf16(oldText.AsSpan(0, at), out var left, out _);
        Rune.DecodeFromUtf16(oldText.AsSpan(at), out var right, out _);
        return Kind(left) == CharKind.Other && Kind(right) == Kind(sample) ? oldStyle[at] : oldStyle[at - 1];
    }

    private enum CharKind { Digit, Letter, Space, Other }

    // A digit, letter, white space (a paragraph end included) or anything else: half a pair is Other.
    private static CharKind Kind(Rune c) =>
        Rune.IsDigit(c) ? CharKind.Digit : Rune.IsLetter(c) ? CharKind.Letter : Rune.IsWhiteSpace(c) ? CharKind.Space : CharKind.Other;
}
