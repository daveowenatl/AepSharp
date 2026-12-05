namespace AepSharp.EngineModel;

/// <summary>
/// Replaces the characters of a text document (<c>LIST btdk</c>) and keeps its styling. The paths are
/// EffectCraft's (<c>docs/aep-format.md</c> 3.10; <c>crates/aep/src/export/text.rs</c>), with
/// <c>RUN</c> = <c>/1/1[0]/0</c>: the text at <c>RUN/0</c>, ending in <c>\r</c>; paragraph runs at
/// <c>RUN/5/0</c> and style runs at <c>RUN/6/0</c>, each with its length in UTF-16 units at <c>/1</c>;
/// manual kerning at <c>RUN/8</c>; the composed layout After Effects caches at <c>/1/1[0]/1/2</c>.
/// </summary>
internal static class TextDocumentEdit
{
    /// <summary>
    /// The document with <paramref name="text"/> in place of its characters. Line breaks (<c>\r\n</c>,
    /// <c>\n</c>, <c>\r</c>) are stored as <c>\r</c>, which ends a paragraph, and a closing <c>\r</c> is added,
    /// as After Effects stores every text. Paragraph <c>n</c> takes the settings of the document's paragraph
    /// <c>n</c> (or its last one), and the text keeps its one style. Manual kerning, which belongs to the old
    /// characters, is removed, and the composed layout is emptied for After Effects to lay the text out again.
    /// </summary>
    /// <exception cref="ArgumentException">The text holds a control character other than a line break.</exception>
    /// <exception cref="InvalidOperationException">The document does not parse, is not shaped as above, or holds
    /// more than one style run.</exception>
    public static byte[] ReplaceText(byte[] payload, string text)
    {
        var stored = Stored(text);
        var document = EngineTree.Parse(payload) ?? throw Unknown("does not parse");
        if (document.At("1/1") is not RawArray { Items.Count: 1 })
            throw Unknown("does not hold one run array");
        if (document.At("1/1[0]/0") is not RawDict run || run.Get("0") is not RawAtom { Text: not null })
            throw Unknown("holds no text");
        if (run.At("5/0") is not RawArray { Items.Count: > 0 } paragraphs || !paragraphs.Items.All(IsRun))
            throw Unknown("holds no paragraph runs");
        if (run.At("6/0") is not RawArray styles || !styles.Items.All(IsRun))
            throw Unknown("holds no style runs");
        if (styles.Items.Count != 1)
            throw new InvalidOperationException("The text has more than one style: setting it is not supported yet");
        if (document.At("1/1[0]/1") is not RawDict composed || composed.Get("2") is null)
            throw Unknown("holds no composed layout");

        run.Set("0", RawAtom.String(stored));
        var old = paragraphs.Items.Cast<RawDict>().ToList();
        paragraphs.Items.Clear();
        var start = 0;
        for (var end = stored.IndexOf('\r'); end >= 0; end = stored.IndexOf('\r', start))
        {
            var paragraph = Copy(old[Math.Min(paragraphs.Items.Count, old.Count - 1)]);
            paragraph.Set("1", RawAtom.Int(end + 1 - start));
            paragraphs.Items.Add(paragraph);
            start = end + 1;
        }
        ((RawDict)styles.Items[0]).Set("1", RawAtom.Int(stored.Length));
        run.Remove("8");
        composed.Set("2", new RawArray());
        return EngineTree.Write(document);
    }

    private static string Stored(string text)
    {
        var stored = text.Replace("\r\n", "\r").Replace('\n', '\r');
        foreach (var c in stored)
            if (char.IsControl(c) && c != '\r')
                throw new ArgumentException(
                    $"The text holds the control character U+{(int)c:X4}; only line breaks are stored as After Effects stores them", nameof(text));
        return stored + "\r";
    }

    private static bool IsRun(RawNode node) => node is RawDict run && run.Get("1") is RawAtom { Integer: >= 0 };

    // A paragraph run for one more paragraph: its entries shared, so setting its length leaves the original as it is.
    private static RawDict Copy(RawDict run)
    {
        var copy = new RawDict();
        copy.Entries.AddRange(run.Entries);
        return copy;
    }

    private static InvalidOperationException Unknown(string what) =>
        new($"The layer's text document {what}: it is not shaped as this library writes");
}
