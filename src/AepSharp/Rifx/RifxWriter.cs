using System.Buffers.Binary;
using System.Text;

namespace AepSharp.Rifx;

/// <summary>
/// Writes a RIFX tree back to bytes. Sizes are recomputed from the tree, so blocks can be changed, added
/// or removed; everything the reader keeps (pad byte values, opaque <c>btdk</c> payloads, anomalous blobs
/// written verbatim, the bytes after the container) comes back unchanged, so <c>Write(Read(x)) == x</c>
/// for a file After Effects wrote. Odd bodies get a pad byte (0 unless one was read), as RIFF requires.
/// </summary>
internal static class RifxWriter
{
    public static byte[] ToBytes(RifxList root)
    {
        using var stream = new MemoryStream();
        Write(root, stream);
        return stream.ToArray();
    }

    public static void Write(RifxList root, Stream output) => Write(root, output, null);

    /// <summary>Writes the tree with <paramref name="replacements"/>' bytes in place of their blocks' own (by reference):
    /// a change to the written file that leaves the tree as it was.</summary>
    public static void Write(RifxList root, Stream output, IReadOnlyDictionary<RifxBlock, byte[]>? replacements)
    {
        var buffer = output as MemoryStream ?? new MemoryStream();
        var start = buffer.Position;
        buffer.Write("RIFX"u8);
        WriteSizedList(buffer, root, depth: 0, replacements);
        if (root.TrailingBytes is { } trailing)
            buffer.Write(trailing);
        if (!ReferenceEquals(buffer, output))
        {
            buffer.Position = start;
            buffer.CopyTo(output);
            buffer.Dispose();
        }
    }

    /// <summary>A run of chunks as bytes, with pad bytes (the body of a chunk that nests chunks, e.g. <c>tdsn</c>).</summary>
    internal static byte[] ChunkBytes(IEnumerable<RifxBlock> blocks)
    {
        using var buffer = new MemoryStream();
        WriteBlocks(buffer, blocks.ToList(), depth: 0, null);
        return buffer.ToArray();
    }

    private static void WriteBlocks(MemoryStream buffer, List<RifxBlock> blocks, int depth, IReadOnlyDictionary<RifxBlock, byte[]>? replacements)
    {
        for (var i = 0; i < blocks.Count; i++)
            WriteBlock(buffer, blocks[i], depth, isLast: i == blocks.Count - 1, replacements);
    }

    // A u32 size, then the list's identifier and body; the size is patched once the body is written.
    private static void WriteSizedList(MemoryStream buffer, RifxList list, int depth, IReadOnlyDictionary<RifxBlock, byte[]>? replacements)
    {
        if (depth > RifxReader.MaxDepth)
            throw new InvalidOperationException($"RIFX lists nest deeper than {RifxReader.MaxDepth} levels");
        var sizeAt = buffer.Position;
        buffer.Write(stackalloc byte[4]);
        WriteId(buffer, list.Identifier);
        if (list.RawPayload is { } raw)
            buffer.Write(raw);
        else
            WriteBlocks(buffer, list.Blocks, depth, replacements);
        PatchSize(buffer, sizeAt);
    }

    private static void WriteBlock(MemoryStream buffer, RifxBlock block, int depth, bool isLast, IReadOnlyDictionary<RifxBlock, byte[]>? replacements)
    {
        if (block.IsAnomalous)
        {
            // Raw bytes as read (an oversized chunk's header and the rest of its list, or a tail too
            // short for a header, or a LIST too short for its id): written verbatim, plus the pad a short
            // LIST was missing once a sibling follows it.
            buffer.Write(block.GetBytes());
            if (block.MissingPad && !isLast)
                buffer.WriteByte(0);
            return;
        }

        WriteId(buffer, block.Type);
        long bodySize;
        if (block.Data is RifxList list)
        {
            var bodyStart = buffer.Position + 4;
            WriteSizedList(buffer, list, depth + 1, replacements);
            bodySize = buffer.Position - bodyStart;
        }
        else
        {
            var data = replacements is not null && replacements.TryGetValue(block, out var replaced) ? replaced : block.GetBytes();
            Span<byte> size = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(size, (uint)data.Length);
            buffer.Write(size);
            buffer.Write(data);
            bodySize = data.Length;
        }

        // A pad that was missing stays missing only while the chunk still ends its list: with a sibling
        // after it, the reader would take the sibling's first byte as the pad.
        if (bodySize % 2 != 0 && !(block.MissingPad && isLast))
            buffer.WriteByte(block.PadByte ?? 0);
    }

    private static void PatchSize(MemoryStream buffer, long sizeAt)
    {
        var size = buffer.Position - sizeAt - 4;
        if (size > uint.MaxValue)
            throw new InvalidOperationException("RIFX list is larger than 4 GB");
        var end = buffer.Position;
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)size);
        buffer.Position = sizeAt;
        buffer.Write(bytes);
        buffer.Position = end;
    }

    private static void WriteId(MemoryStream buffer, string id)
    {
        Span<byte> bytes = stackalloc byte[4];
        bytes.Fill((byte)' ');
        Encoding.Latin1.GetBytes(id.AsSpan(0, Math.Min(4, id.Length)), bytes);
        buffer.Write(bytes);
    }
}
