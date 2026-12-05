using System.Text;

namespace AepSharp.EngineModel;

/// <summary>
/// A node of an EngineData document kept for writing back: dictionaries and arrays as trees, every
/// other value (number, name, boolean, string) as its stored bytes. <see cref="EngineDataParser"/> reads
/// the same syntax into decoded values, which cannot be written back unchanged; this tree can.
/// </summary>
internal abstract class RawNode
{
    /// <summary>The node at a <c>/</c>-separated path of keys and <c>[n]</c> indices (<c>1/1[0]/0</c>), or null.</summary>
    public RawNode? At(string path)
    {
        RawNode? node = this;
        foreach (var step in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var open = step.IndexOf('[');
            var key = open < 0 ? step : step[..open];
            node = (node as RawDict)?.Get(key);
            if (open >= 0)
            {
                if (!step.EndsWith(']') || !int.TryParse(step.AsSpan(open + 1, step.Length - open - 2), out var index))
                    return null;
                node = node is RawArray array && index >= 0 && index < array.Items.Count ? array.Items[index] : null;
            }
            if (node is null)
                return null;
        }
        return node;
    }
}

/// <summary>A dictionary (<c>&lt;&lt; /key value … &gt;&gt;</c>), its keys in stored order.</summary>
internal sealed class RawDict : RawNode
{
    public List<KeyValuePair<string, RawNode>> Entries { get; } = [];

    public RawNode? Get(string key)
    {
        foreach (var entry in Entries)
            if (entry.Key == key)
                return entry.Value;
        return null;
    }

    /// <summary>Replaces the value of <paramref name="key"/>, or adds it last.</summary>
    public void Set(string key, RawNode value)
    {
        var at = Entries.FindIndex(e => e.Key == key);
        if (at >= 0)
            Entries[at] = new(key, value);
        else
            Entries.Add(new(key, value));
    }

    public void Remove(string key) => Entries.RemoveAll(e => e.Key == key);
}

/// <summary>An array (<c>[ value … ]</c>).</summary>
internal sealed class RawArray : RawNode
{
    public List<RawNode> Items { get; } = [];
}

/// <summary>A number, name, boolean or string, as its stored bytes (a string with its parentheses and escapes).</summary>
internal sealed class RawAtom(byte[] bytes) : RawNode
{
    public byte[] Bytes { get; } = bytes;

    /// <summary>The atom read as an integer, or null when it is not one.</summary>
    public long? Integer => long.TryParse(Encoding.ASCII.GetString(Bytes), System.Globalization.NumberStyles.AllowLeadingSign,
        System.Globalization.CultureInfo.InvariantCulture, out var value) ? value : null;

    /// <summary>A string atom's text (<c>(</c>, <c>FE FF</c>, UTF-16BE, <c>)</c>), or null when the atom is not one.</summary>
    public string? Text
    {
        get
        {
            if (Bytes.Length < 2 || Bytes[0] != (byte)'(')
                return null;
            var raw = ParenString.ReadRaw(Bytes, 0, out var next, out var terminated);
            if (!terminated || next != Bytes.Length || raw.Length < 2 || raw[0] != 0xFE || raw[1] != 0xFF || raw.Length % 2 != 0)
                return null;
            return Encoding.BigEndianUnicode.GetString(raw, 2, raw.Length - 2);
        }
    }

    /// <summary>A string atom as After Effects writes one: <c>(</c>, <c>FE FF</c>, UTF-16BE, <c>)</c>, with <c>(</c>, <c>)</c> and <c>\</c> escaped.</summary>
    public static RawAtom String(string text)
    {
        var bytes = new List<byte> { (byte)'(' };
        void Push(byte b)
        {
            if (b is (byte)'(' or (byte)')' or (byte)'\\')
                bytes.Add((byte)'\\');
            bytes.Add(b);
        }
        Push(0xFE);
        Push(0xFF);
        foreach (var b in Encoding.BigEndianUnicode.GetBytes(text))
            Push(b);
        bytes.Add((byte)')');
        return new RawAtom([.. bytes]);
    }

    public static RawAtom Int(long value) =>
        new(Encoding.ASCII.GetBytes(value.ToString(System.Globalization.CultureInfo.InvariantCulture)));
}

/// <summary>
/// Reads and writes an EngineData document (a top-level run of <c>/key value</c> pairs) as a
/// <see cref="RawDict"/>. Writing uses After Effects' own spacing (one space between tokens, <c> /key value</c>
/// at the top level), so a document read from a file writes back as the same bytes: every text document of
/// 152 projects (3,706) does. The syntax and spacing follow EffectCraft's <c>crates/aep/src/export/textdoc.rs</c>.
/// </summary>
internal static class EngineTree
{
    /// <summary>The document, or null when it is not well formed or nests deeper than <see cref="EngineDataParser.MaxDepth"/>.</summary>
    public static RawDict? Parse(ReadOnlySpan<byte> data)
    {
        var reader = new Reader(data);
        var document = new RawDict();
        while (true)
        {
            reader.SkipWhitespace();
            if (reader.AtEnd)
                return document;
            if (reader.Name() is not { } key || reader.Value(0) is not { } value)
                return null;
            document.Entries.Add(new(key, value));
        }
    }

    public static byte[] Write(RawDict document)
    {
        using var output = new MemoryStream();
        foreach (var (key, value) in document.Entries)
        {
            WriteKey(output, key);
            WriteValue(output, value, 0);
        }
        return output.ToArray();
    }

    private static void WriteKey(MemoryStream output, string key)
    {
        output.Write(" /"u8);
        output.Write(Encoding.Latin1.GetBytes(key));
        output.WriteByte((byte)' ');
    }

    private static void WriteValue(MemoryStream output, RawNode node, int depth)
    {
        if (depth > EngineDataParser.MaxDepth)
            throw new InvalidOperationException($"EngineData nests deeper than {EngineDataParser.MaxDepth} levels");
        switch (node)
        {
            case RawAtom atom:
                output.Write(atom.Bytes);
                break;
            case RawArray array:
                output.WriteByte((byte)'[');
                foreach (var item in array.Items)
                {
                    output.WriteByte((byte)' ');
                    WriteValue(output, item, depth + 1);
                }
                output.Write(" ]"u8);
                break;
            case RawDict dict:
                output.Write("<<"u8);
                foreach (var (key, value) in dict.Entries)
                {
                    WriteKey(output, key);
                    WriteValue(output, value, depth + 1);
                }
                output.Write(" >>"u8);
                break;
        }
    }

    private static bool IsWhitespace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' or 0;

    private static bool IsDelimiter(byte c) =>
        IsWhitespace(c) || c is (byte)'/' or (byte)'[' or (byte)']' or (byte)'(' or (byte)')' or (byte)'<' or (byte)'>';

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> data = data;
        private int position;

        public readonly bool AtEnd => position >= data.Length;

        private readonly bool StartsWith(ReadOnlySpan<byte> token) => data[position..].StartsWith(token);

        public void SkipWhitespace()
        {
            while (position < data.Length && IsWhitespace(data[position]))
                position++;
        }

        // A name token without its slash; null when the next byte is not a slash.
        public string? Name()
        {
            if (AtEnd || data[position] != (byte)'/')
                return null;
            var start = ++position;
            while (position < data.Length && !IsDelimiter(data[position]))
                position++;
            return Encoding.Latin1.GetString(data[start..position]);
        }

        public RawNode? Value(int depth)
        {
            if (depth > EngineDataParser.MaxDepth)
                return null;
            SkipWhitespace();
            if (AtEnd)
                return null;
            if (StartsWith("<<"u8))
            {
                position += 2;
                var dict = new RawDict();
                while (true)
                {
                    SkipWhitespace();
                    if (StartsWith(">>"u8))
                    {
                        position += 2;
                        return dict;
                    }
                    if (Name() is not { } key || Value(depth + 1) is not { } value)
                        return null;
                    dict.Entries.Add(new(key, value));
                }
            }
            var start = position;
            switch (data[position])
            {
                case (byte)'[':
                    position++;
                    var array = new RawArray();
                    while (true)
                    {
                        SkipWhitespace();
                        if (AtEnd)
                            return null;
                        if (data[position] == (byte)']')
                        {
                            position++;
                            return array;
                        }
                        if (Value(depth + 1) is not { } item)
                            return null;
                        array.Items.Add(item);
                    }
                case (byte)'(':
                    ParenString.ReadRaw(data, position, out position, out var terminated);
                    return terminated ? new RawAtom(data[start..position].ToArray()) : null;
                case (byte)'/':
                    Name();
                    return new RawAtom(data[start..position].ToArray());
                default:
                    while (position < data.Length && !IsDelimiter(data[position]))
                        position++;
                    return position == start ? null : new RawAtom(data[start..position].ToArray());
            }
        }
    }
}
