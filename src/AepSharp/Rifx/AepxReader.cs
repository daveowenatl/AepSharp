using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Xml;

namespace AepSharp.Rifx;

/// <summary>
/// Reads an <c>.aepx</c> (the XML form of a project) into the same chunk tree <see cref="RifxReader"/>
/// gives for the <c>.aep</c>. Mapping per EffectCraft's aep-format.md §1 "The XML form", and its
/// craft-aep reader:
/// <list type="bullet">
/// <item>Each child of the root element is a top-level chunk, in order.</item>
/// <item>An element with a <c>bdata</c> attribute is a data chunk whose body is that hex; <c>btdk</c> is the opaque list.</item>
/// <item><c>&lt;string&gt;</c> is a <c>Utf8</c> chunk, holding its text exactly.</item>
/// <item><c>numS</c> (u32) and <c>ppSn</c> (f64) hold their number as text in a <c>&lt;string&gt;</c>.</item>
/// <item><c>tdsn</c>, <c>pdnm</c> and <c>fnam</c> are data chunks whose body is their child chunks.</item>
/// <item><c>&lt;fileReference&gt;</c> is the <c>alas</c> JSON, built from its attributes.</item>
/// <item><c>&lt;ProjectXMPMetadata&gt;</c> is the XMP packet after the container.</item>
/// <item>Any other element is a <c>LIST</c> of its children.</item>
/// <item>An element whose name is not a 1-4 character id is skipped.</item>
/// </list>
/// Hostile input fails with <see cref="InvalidDataException"/>: DTDs are refused, so no entity is
/// expanded, and nesting stops at <see cref="RifxReader.MaxDepth"/>.
/// </summary>
internal static class AepxReader
{
    private const string Root = "AfterEffectsProject";
    private static readonly string[] NestedIds = ["tdsn", "pdnm", "fnam"];

    public static RifxList FromStream(Stream stream)
    {
        try
        {
            // XmlTextReader with Normalization off takes text as written, as craft-aep does: line endings
            // are not folded to LF (a chunk body's CR must survive) and character references to control
            // characters are accepted. DTDs stay refused, so no entity is ever expanded.
            // Not disposed: XmlTextReader would close the caller's stream, and it holds nothing else.
            var reader = new XmlTextReader(stream)
            {
                Normalization = false,
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                WhitespaceHandling = WhitespaceHandling.All,
            };
            reader.MoveToContent();
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != Root)
                throw new InvalidDataException($"Expected an <{Root}> root element, got <{reader.LocalName}>");

            var root = new RifxList { Identifier = "Egg!" };
            ReadChildren(reader, root, depth: 0, isRoot: true);
            // Read to the end so whatever follows the root is checked too (a second root is an XmlException);
            // trailing comments and processing instructions are allowed.
            while (reader.Read()) { }
            return root;
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException($"Malformed .aepx: {ex.Message}", ex);
        }
    }

    // On entry the reader is on the parent's start tag; on exit it is past the parent's end tag.
    private static void ReadChildren(XmlReader reader, RifxList list, int depth, bool isRoot)
    {
        if (depth > RifxReader.MaxDepth)
            throw new InvalidDataException($".aepx elements nest deeper than {RifxReader.MaxDepth} levels");
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return;
        }
        reader.Read();
        while (reader.NodeType != XmlNodeType.EndElement)
        {
            if (reader.NodeType != XmlNodeType.Element)
            {
                if (!reader.Read())
                    throw new InvalidDataException("Malformed .aepx: unexpected end of document");
                continue;
            }
            if (isRoot && reader.LocalName == "ProjectXMPMetadata")
            {
                // Always consumed (a second one is read and dropped), so the loop advances.
                var xmp = Encoding.UTF8.GetBytes(ReadText(reader));
                list.TrailingBytes ??= xmp;
                continue;
            }
            if (ReadElement(reader, depth) is { } block)
                list.Blocks.Add(block);
        }
        reader.Read();
    }

    // On entry the reader is on the element's start tag; on exit it is past its end.
    private static RifxBlock? ReadElement(XmlReader reader, int depth)
    {
        var name = reader.LocalName;
        if (name == "string")
            return Data("Utf8", Encoding.UTF8.GetBytes(ReadText(reader)));
        if (name == "fileReference")
        {
            var json = AliasJson(reader);
            reader.Skip();
            return Data("alas", Encoding.UTF8.GetBytes(json));
        }
        if (name.Length is < 1 or > 4 || name.Any(c => c > 0xFF))
        {
            reader.Skip();
            return null;
        }
        var id = name.PadRight(4);

        if (reader.GetAttribute("bdata") is { } hex)
        {
            reader.Skip();
            var bytes = Hex(hex);
            return id == "btdk"
                ? new RifxBlock { Type = "LIST", Data = new RifxList { Identifier = id, RawPayload = bytes } }
                : Data(id, bytes);
        }

        var children = new RifxList { Identifier = id };
        ReadChildren(reader, children, depth + 1, isRoot: false);

        if (id is "numS" or "ppSn")
        {
            if (children.Blocks is not [{ Type: "Utf8" } only])
                throw new InvalidDataException($"Malformed .aepx: <{name}> without its number");
            var text = Encoding.UTF8.GetString(only.GetBytes()).Trim();
            var body = new byte[id == "numS" ? 4 : 8];
            if (id == "numS")
            {
                if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n < int.MinValue || n > uint.MaxValue)
                    throw new InvalidDataException($"Malformed .aepx: numS '{text}' is not a 32-bit integer");
                BinaryPrimitives.WriteUInt32BigEndian(body, unchecked((uint)n));
            }
            else
            {
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v))
                    throw new InvalidDataException($"Malformed .aepx: ppSn '{text}' is not a number");
                BinaryPrimitives.WriteDoubleBigEndian(body, v);
            }
            return Data(id, body);
        }
        if (Array.IndexOf(NestedIds, id) >= 0)
            return Data(id, RifxWriter.ChunkBytes(children.Blocks));
        return new RifxBlock { Type = "LIST", Data = children };
    }

    private static RifxBlock Data(string id, byte[] bytes) => new() { Type = id, Data = bytes, Size = (uint)bytes.Length };

    // The element's text content, exactly (white space included); nested elements are skipped.
    private static string ReadText(XmlReader reader)
    {
        if (reader.IsEmptyElement)
        {
            reader.Read();
            return "";
        }
        var text = new StringBuilder();
        reader.Read();
        while (reader.NodeType != XmlNodeType.EndElement)
        {
            switch (reader.NodeType)
            {
                case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace:
                    text.Append(reader.Value);
                    reader.Read();
                    break;
                case XmlNodeType.Element:
                    reader.Skip();
                    break;
                default:
                    if (!reader.Read())
                        throw new InvalidDataException("Malformed .aepx: unexpected end of document");
                    break;
            }
        }
        reader.Read();
        return text.ToString();
    }

    private static byte[] Hex(string hex)
    {
        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Malformed .aepx: a bdata attribute is not hex", ex);
        }
    }

    // The footage alias JSON, one key per attribute in order: the counts as numbers, platform Win as 1,
    // target_is_folder as a boolean, the rest as strings (craft-aep's alias_json).
    private static string AliasJson(XmlReader reader)
    {
        var json = new StringBuilder("{");
        var first = true;
        for (var i = 0; i < reader.AttributeCount; i++)
        {
            reader.MoveToAttribute(i);
            if (reader.Prefix == "xmlns" || reader.Name == "xmlns")
                continue;
            if (!first)
                json.Append(',');
            first = false;
            var (key, value) = (reader.Name, reader.Value);
            JsonString(json, key);
            json.Append(':');
            // The parsed number, not the attribute text: "+5" or "007" would not be valid JSON.
            var isNumber = long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number);
            var numberText = number.ToString(CultureInfo.InvariantCulture);
            switch (key, value)
            {
                case ("ascendcount_base" or "ascendcount_target", _) when isNumber:
                    json.Append(numberText);
                    break;
                case ("platform", "Win"):
                    json.Append('1');
                    break;
                case ("platform", _) when isNumber:
                    json.Append(numberText);
                    break;
                case ("target_is_folder", "0" or "false"):
                    json.Append("false");
                    break;
                case ("target_is_folder", "1" or "true"):
                    json.Append("true");
                    break;
                default:
                    JsonString(json, value);
                    break;
            }
        }
        reader.MoveToElement();
        return json.Append('}').ToString();
    }

    private static void JsonString(StringBuilder json, string s)
    {
        json.Append('"');
        foreach (var c in s)
        {
            _ = c switch
            {
                '"' => json.Append("\\\""),
                '\\' => json.Append("\\\\"),
                '\n' => json.Append("\\n"),
                '\r' => json.Append("\\r"),
                '\t' => json.Append("\\t"),
                < ' ' => json.Append($"\\u{(int)c:x4}"),
                _ => json.Append(c),
            };
        }
        json.Append('"');
    }
}
