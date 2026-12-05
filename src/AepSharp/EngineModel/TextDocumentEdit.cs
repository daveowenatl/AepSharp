namespace AepSharp.EngineModel;

/// <summary>
/// Replaces the characters of a text document (<c>LIST btdk</c>) and keeps its styling. The paths are
/// EffectCraft's (<c>docs/aep-format.md</c> 3.10; <c>crates/aep/src/export/text.rs</c>), with
/// <c>RUN</c> = <c>/1/1[0]/0</c>: the text at <c>RUN/0</c>, ending in <c>\r</c>; paragraph runs at
/// <c>RUN/5/0</c> and style runs at <c>RUN/6/0</c>, each with its length in UTF-16 units at <c>/1</c>;
/// manual kerning at <c>RUN/8</c>; the composed layout After Effects caches at <c>/1/1[0]/1/2</c>. Some documents
/// (327 of the 3,706 surveyed) also keep one run per paragraph at <c>/1/1[0]/1/1/0</c>, whose lengths always equal
/// the paragraph runs'; they are rebuilt as the paragraph runs are.
/// </summary>
internal static class TextDocumentEdit
{
    /// <summary>
    /// The document with <paramref name="text"/> in place of its characters. Line breaks (<c>\r\n</c>,
    /// <c>\n</c>, <c>\r</c>) are stored as <c>\r</c>, which ends a paragraph, and a closing <c>\r</c> is added,
    /// as After Effects stores every text. Paragraph <c>n</c> takes the settings of the document's paragraph
    /// <c>n</c> (or its last one), and each character the style of the old character it replaces
    /// (<see cref="StyleRunMap"/>); neighbouring runs of the same style are merged, as After Effects stores them.
    /// Manual kerning, which belongs to the old characters, is removed, and the composed layout is emptied for
    /// After Effects to lay the text out again.
    /// </summary>
    /// <exception cref="ArgumentException">The text holds a control character other than a line break, or half of a
    /// surrogate pair.</exception>
    /// <exception cref="InvalidOperationException">The document does not parse, is not shaped as above, or its
    /// style runs do not cover its text.</exception>
    public static byte[] ReplaceText(byte[] payload, string text)
    {
        var stored = Stored(text);
        var document = EngineTree.Parse(payload) ?? throw Unknown("does not parse");
        if (document.At("1/1") is not RawArray { Items.Count: 1 })
            throw Unknown("does not hold one run array");
        if (document.At("1/1[0]/0") is not RawDict run || run.Get("0") is not RawAtom { Text: { } old })
            throw Unknown("holds no text");
        if (run.At("5/0") is not RawArray { Items.Count: > 0 } paragraphs || !paragraphs.Items.All(IsRun))
            throw Unknown("holds no paragraph runs");
        if (run.At("6/0") is not RawArray { Items.Count: > 0 } styles || !styles.Items.All(IsRun))
            throw Unknown("holds no style runs");
        // Summed before narrowing, each length checked against what is left before it is added: a 64-bit length
        // such as 2^32 + 2 would otherwise read as 2 and pass, and huge ones wrap the sum round to the text's length.
        // IsRun refused negative lengths, so lengths that sum to the text's each fit in it.
        var storedLengths = Lengths(styles).Select(l => l!.Value).ToList();
        var notCovering = Unknown($"has style runs that do not cover its text ({storedLengths.Count} runs for {old.Length} characters)");
        long covered = 0;
        foreach (var length in storedLengths)
            covered += length <= old.Length - covered ? length : throw notCovering;
        if (covered != old.Length)
            throw notCovering;
        var styleLengths = storedLengths.Select(l => (int)l).ToList();
        if (document.At("1/1[0]/1") is not RawDict composed || composed.Get("2") is null)
            throw Unknown("holds no composed layout");
        var lines = composed.At("1/0") as RawArray;
        if (composed.Get("1") is not null
            && (lines is not { Items.Count: > 0 } || !lines.Items.All(IsRun) || !Lengths(lines).SequenceEqual(Lengths(paragraphs))))
            throw Unknown("holds per-paragraph layout runs that do not match its paragraphs");

        run.Set("0", RawAtom.String(stored));
        var paragraphLengths = ParagraphLengths(stored);
        Rebuild(paragraphs, paragraphLengths);
        if (lines is not null)
            Rebuild(lines, paragraphLengths);
        RebuildStyles(styles, StyleRunMap.Map(old, styleLengths, stored));
        run.Remove("8");
        composed.Set("2", new RawArray());
        return EngineTree.Write(document);
    }

    private static string Stored(string text)
    {
        var stored = text.Replace("\r\n", "\r").Replace('\n', '\r');
        for (var i = 0; i < stored.Length; i++)
        {
            var c = stored[i];
            if (char.IsControl(c) && c != '\r')
                throw new ArgumentException(
                    $"The text holds the control character U+{(int)c:X4}; only line breaks are stored as After Effects stores them", nameof(text));
            // Half of a surrogate pair would be written as U+FFFD, a different character.
            if (char.IsHighSurrogate(c) && i + 1 < stored.Length && char.IsLowSurrogate(stored[i + 1]))
                i++;
            else if (char.IsSurrogate(c))
                throw new ArgumentException($"The text holds an unpaired surrogate U+{(int)c:X4} at {i}", nameof(text));
        }
        return stored + "\r";
    }

    // The length of each paragraph in UTF-16 units, its closing \r included.
    private static List<int> ParagraphLengths(string stored)
    {
        var lengths = new List<int>();
        var start = 0;
        for (var end = stored.IndexOf('\r'); end >= 0; end = stored.IndexOf('\r', start))
        {
            lengths.Add(end + 1 - start);
            start = end + 1;
        }
        return lengths;
    }

    // One run per paragraph: run n takes the settings of the old run n, or of the last old one.
    private static void Rebuild(RawArray runs, List<int> lengths)
    {
        var old = runs.Items.Cast<RawDict>().ToList();
        runs.Items.Clear();
        foreach (var length in lengths)
        {
            var run = Copy(old[Math.Min(runs.Items.Count, old.Count - 1)]);
            run.Set("1", RawAtom.Int(length));
            runs.Items.Add(run);
        }
    }

    // Each run a copy of the old run whose style it takes; a neighbour of the same style joins the run before it.
    private static void RebuildStyles(RawArray runs, List<(int Run, int Length)> map)
    {
        var old = runs.Items.Cast<RawDict>().ToList();
        var lengths = new List<int>();
        runs.Items.Clear();
        foreach (var (index, length) in map)
        {
            if (runs.Items.Count > 0 && SameStyle(old[index], (RawDict)runs.Items[^1]))
            {
                lengths[^1] += length;
                ((RawDict)runs.Items[^1]).Set("1", RawAtom.Int(lengths[^1]));
                continue;
            }
            var run = Copy(old[index]);
            run.Set("1", RawAtom.Int(length));
            runs.Items.Add(run);
            lengths.Add(length);
        }
    }

    // Two runs hold the same style when everything but their length is stored the same.
    private static bool SameStyle(RawDict a, RawDict b) =>
        a.Entries.Where(e => e.Key != "1").Select(e => e.Key).Order()
            .SequenceEqual(b.Entries.Where(e => e.Key != "1").Select(e => e.Key).Order())
        && a.Entries.Where(e => e.Key != "1").All(e => Same(e.Value, b.Get(e.Key)));

    private static bool Same(RawNode? a, RawNode? b) => (a, b) switch
    {
        (RawAtom x, RawAtom y) => x.Bytes.AsSpan().SequenceEqual(y.Bytes),
        (RawDict x, RawDict y) => x.Entries.Count == y.Entries.Count && x.Entries.All(e => Same(e.Value, y.Get(e.Key))),
        (RawArray x, RawArray y) => x.Items.Count == y.Items.Count && x.Items.Zip(y.Items).All(p => Same(p.First, p.Second)),
        _ => false,
    };

    private static IEnumerable<long?> Lengths(RawArray runs) => runs.Items.Select(r => ((RawAtom)r.At("1")!).Integer);

    private static bool IsRun(RawNode node) => node is RawDict run && run.Get("1") is RawAtom { Integer: >= 0 };

    // A run for one more paragraph: its entries shared, so setting its length leaves the original as it is.
    private static RawDict Copy(RawDict run)
    {
        var copy = new RawDict();
        copy.Entries.AddRange(run.Entries);
        return copy;
    }

    private static InvalidOperationException Unknown(string what) =>
        new($"The layer's text document {what}: it is not shaped as this library writes");
}
