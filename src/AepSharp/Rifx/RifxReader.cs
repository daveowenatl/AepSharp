using System.Buffers.Binary;
using System.Text;

namespace AepSharp.Rifx;

/// <summary>
/// Reads a RIFX (big-endian RIFF) stream into a tree of lists and blocks. Hostile input fails with
/// <see cref="EndOfStreamException"/> or <see cref="InvalidDataException"/>: sizes are tracked as 64-bit
/// values so a short list cannot wrap its remaining length round, nothing is allocated from a size the
/// file merely declares (the bytes must exist first), and nesting stops at <see cref="MaxDepth"/>
/// instead of overflowing the stack. Limits as in EffectCraft's craft-aep reader.
/// </summary>
internal static class RifxReader
{
    /// <summary>
    /// LIST identifiers whose contents are an opaque payload, not RIFF chunks.
    /// "btdk" carries a text layer's EngineData (PostScript-style text); parsing it
    /// as chunks only "works" by accident when its leading bytes misparse as an
    /// oversized chunk. Captured raw into <see cref="RifxList.RawPayload"/> instead.
    /// </summary>
    private static readonly string[] OpaqueListIdentifiers = ["btdk"];

    /// <summary>Deepest LIST nesting accepted. The deepest test project (a shape layer) nests 13 levels.</summary>
    internal const int MaxDepth = 64;

    /// <summary>Most bytes kept after the container (After Effects writes a few-KB XMP packet there).</summary>
    internal const int MaxTrailingBytes = 16 << 20;

    private const int HeaderSize = 8;

    // Larger payloads on a stream that cannot report its length are read in pieces of this size,
    // so a declared size never becomes one allocation before its bytes have arrived.
    private const int ChunkedReadSize = 1 << 20;

    public static RifxList FromStream(Stream stream)
    {
        long pos = 0;
        Span<byte> b4 = stackalloc byte[4];
        ReadExact(stream, b4, ref pos);
        var magic = Encoding.ASCII.GetString(b4);
        if (magic != "RIFX")
            throw new InvalidDataException($"Expected RIFX magic, got '{magic}'");

        ReadExact(stream, b4, ref pos);
        var fileSize = BinaryPrimitives.ReadUInt32BigEndian(b4);
        if (fileSize < 4)
            throw new InvalidDataException($"RIFX container declares {fileSize} bytes, fewer than its form type");
        var root = ReadList(stream, fileSize, depth: 0, ref pos);
        root.TrailingBytes = ReadTrailer(stream);
        return root;
    }

    // Whatever follows the container (the XMP packet) is kept for a byte-exact write back. The stream is
    // read to its end; more than MaxTrailingBytes is refused rather than buffered.
    private static byte[]? ReadTrailer(Stream stream)
    {
        using var trailing = new MemoryStream();
        var buffer = new byte[81920];
        int n;
        while ((n = stream.Read(buffer)) > 0)
        {
            if (trailing.Length + n > MaxTrailingBytes)
                throw new InvalidDataException($"More than {MaxTrailingBytes} bytes follow the RIFX container");
            trailing.Write(buffer, 0, n);
        }
        return trailing.Length > 0 ? trailing.ToArray() : null;
    }

    private static RifxList ReadList(Stream stream, long limit, int depth, ref long pos)
    {
        if (depth > MaxDepth)
            throw new InvalidDataException($"RIFX lists nest deeper than {MaxDepth} levels");

        var list = new RifxList { Offset = pos };
        long bytesRead = 0;

        var idBytes = new byte[4];
        bytesRead += ReadExact(stream, idBytes, ref pos);
        list.Identifier = Encoding.Latin1.GetString(idBytes);

        if (Array.IndexOf(OpaqueListIdentifiers, list.Identifier) >= 0)
        {
            list.RawPayload = ReadBytes(stream, limit - bytesRead, ref pos);
            return list;
        }

        while (bytesRead < limit)
        {
            var remaining = limit - bytesRead;
            if (remaining < HeaderSize)
            {
                // Too few bytes left for a chunk header: keep them rather than reading past the list.
                list.Blocks.Add(new RifxBlock
                {
                    Offset = pos,
                    Type = "ANON",
                    Data = ReadBytes(stream, remaining, ref pos),
                    Size = (uint)remaining,
                    IsAnomalous = true,
                });
                break;
            }
            var (block, n) = ReadBlock(stream, remaining, depth, ref pos);
            bytesRead += n;
            list.Blocks.Add(block);
        }

        return list;
    }

    private static (RifxBlock block, long bytesRead) ReadBlock(Stream stream, long limit, int depth, ref long pos)
    {
        var block = new RifxBlock { Offset = pos };
        long bytesRead = 0;
        Span<byte> b4 = stackalloc byte[4];

        bytesRead += ReadExact(stream, b4, ref pos);
        block.Type = Encoding.Latin1.GetString(b4);

        bytesRead += ReadExact(stream, b4, ref pos);
        block.Size = BinaryPrimitives.ReadUInt32BigEndian(b4);

        // Kept raw (header and the bytes that follow) and written back verbatim: a chunk larger than its
        // list's remainder takes that remainder; a LIST too short to hold its own id takes its declared
        // body and pad, since reading it as a list would run past its end into its siblings.
        long rawLength = -1;
        if (block.Size > limit - bytesRead)
            rawLength = limit - bytesRead;
        else if (block.Type == "LIST" && block.Size < 4)
            rawLength = Math.Min(block.Size + block.Size % 2, limit - bytesRead);
        if (rawLength >= 0)
        {
            var rest = ReadBytes(stream, rawLength, ref pos);
            bytesRead += rest.Length;
            var combined = new byte[HeaderSize + rest.Length];
            Encoding.Latin1.GetBytes(block.Type).CopyTo(combined, 0);
            b4.CopyTo(combined.AsSpan(4));
            rest.CopyTo(combined, HeaderSize);
            block.Type = "ANON";
            block.Data = combined;
            block.IsAnomalous = true;
            // A short LIST with an odd size that ends its list has no pad; the writer adds one if a sibling follows.
            block.MissingPad = block.Size < 4 && block.Size % 2 != 0 && rest.Length == block.Size;
            return (block, bytesRead);
        }

        if (block.Type == "LIST")
        {
            var subList = ReadList(stream, block.Size, depth + 1, ref pos);
            bytesRead += block.Size;
            block.Data = subList;
        }
        else
        {
            var data = ReadBytes(stream, block.Size, ref pos);
            bytesRead += data.Length;
            block.Data = data;
        }

        // An odd body is followed by one pad byte, unless the enclosing list ends first.
        if (block.Size % 2 != 0)
        {
            if (bytesRead < limit)
            {
                Span<byte> pad = stackalloc byte[1];
                bytesRead += ReadExact(stream, pad, ref pos);
                block.PadByte = pad[0];
            }
            else
                block.MissingPad = true;
        }

        return (block, bytesRead);
    }

    /// <summary>
    /// Reads <paramref name="count"/> bytes, allocating only for bytes that exist: a seekable stream
    /// is checked against its length first, any other stream is read in pieces.
    /// </summary>
    private static byte[] ReadBytes(Stream stream, long count, ref long pos)
    {
        if (count <= 0)
            return [];
        if (stream.CanSeek && count > stream.Length - stream.Position)
            throw new EndOfStreamException("Unexpected end of RIFX stream");
        if (count > Array.MaxLength)
            throw new InvalidDataException("RIFX chunk is larger than this reader can hold");
        if (stream.CanSeek || count <= ChunkedReadSize)
        {
            var bytes = new byte[count];
            ReadExact(stream, bytes, ref pos);
            return bytes;
        }

        using var buffer = new MemoryStream();
        var piece = new byte[ChunkedReadSize];
        for (var left = count; left > 0; left -= piece.Length)
        {
            var span = piece.AsSpan(0, (int)Math.Min(piece.Length, left));
            ReadExact(stream, span, ref pos);
            buffer.Write(span);
        }
        return buffer.ToArray();
    }

    private static uint ReadExact(Stream stream, Span<byte> buffer, ref long pos)
    {
        int totalRead = 0;
        while (totalRead < buffer.Length)
        {
            int read = stream.Read(buffer[totalRead..]);
            if (read == 0)
                throw new EndOfStreamException("Unexpected end of RIFX stream");
            totalRead += read;
        }
        pos += totalRead;
        return (uint)totalRead;
    }
}
