namespace AepSharp.EngineModel;

/// <summary>
/// Which old style run each character of a new text takes when it replaces an old one, as a text editor styles a
/// span typed over a selection (<c>docs/designs/multi-style-source-text.md</c>). The longest common prefix and
/// suffix keep their characters' styles; the changed middle takes the old middle's, position by position; a pure
/// insertion takes the style of the character before it, or after it at the start. No step splits a surrogate
/// pair.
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
        // A prefix may end inside a pair: the middle's first unit, its low half, then takes the old low half's style,
        // which is its high half's. A suffix may not begin inside one: the new high half, placed by position, could
        // take another style than its low half kept.
        var suffix = 0;
        while (suffix < oldText.Length - prefix && suffix < newText.Length - prefix
               && oldText[^(suffix + 1)] == newText[^(suffix + 1)])
            suffix++;
        if (suffix > 0 && char.IsLowSurrogate(newText[^suffix]))
            suffix--;

        var oldMiddle = oldText.Length - prefix - suffix;
        var newMiddle = newText.Length - prefix - suffix;
        var style = new int[newText.Length];
        for (var i = 0; i < prefix; i++)
            style[i] = oldStyle[i];
        for (var i = 0; i < newMiddle; i++)
        {
            var at = prefix + i;
            style[at] = i > 0 && char.IsLowSurrogate(newText[at]) ? style[at - 1]
                : oldMiddle > 0 ? oldStyle[prefix + Math.Min(i, oldMiddle - 1)]
                : prefix > 0 ? oldStyle[prefix - 1]
                : oldText.Length > 0 ? oldStyle[0]
                : 0;
        }
        for (var i = 0; i < suffix; i++)
            style[^(i + 1)] = oldStyle[^(i + 1)];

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
}
