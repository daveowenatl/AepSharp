using System.Buffers.Binary;
using System.Text;

namespace AepSharp.Rifx;

internal class RifxBlock
{
    public string Type { get; set; } = "";
    public uint Size { get; set; }
    public object Data { get; set; } = Array.Empty<byte>();

    /// <summary>Absolute byte offset of this block's 4-byte type tag within the stream.</summary>
    public long Offset { get; set; }

    /// <summary>
    /// True when the declared size exceeded the bytes remaining in the enclosing list and the
    /// reader fell back to capturing the remainder as an anonymous ("ANON") blob. A reliable
    /// signal that the file is truncated or its structure has drifted from what we expect.
    /// </summary>
    public bool IsAnomalous { get; set; }

    /// <summary>
    /// The pad byte that followed an odd-sized body, as read (After Effects writes 0, but the value is kept
    /// so a file writes back byte for byte). Null for even bodies, blocks built in code, and an odd body
    /// at the very end of its list that had no pad (<see cref="MissingPad"/>).
    /// </summary>
    public byte? PadByte { get; set; }

    /// <summary>True when an odd-sized body ended its list without a pad byte; the writer then omits it too.</summary>
    public bool MissingPad { get; set; }

    /// <summary>The body of a data chunk. A <c>LIST</c> where a data chunk belongs is malformed input.</summary>
    public byte[] GetBytes() => Data as byte[]
        ?? throw new InvalidDataException($"Malformed project: '{Type}' holds a list where data was expected");

    public string ToAsciiString()
    {
        var data = GetBytes();
        if (data.Length >= 8
            && Encoding.ASCII.GetString(data, 0, 4).Equals("Utf8", StringComparison.OrdinalIgnoreCase))
        {
            var strLen = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
            // Against the bytes present, and without adding to the length: a length near 2^32 would wrap.
            if (strLen <= (uint)(data.Length - 8))
                return Encoding.UTF8.GetString(data, 8, (int)strLen).TrimEnd('\0');
        }
        return Encoding.UTF8.GetString(data).TrimEnd('\0');
    }

    /// <summary>Replaces a data chunk's body; the writer pads and sizes it afresh.</summary>
    public void SetBytes(byte[] data)
    {
        Data = data;
        Size = (uint)data.Length;
        PadByte = null;
        MissingPad = false;
    }

    public ushort ToUInt16() => BinaryPrimitives.ReadUInt16BigEndian(GetBytes());
    public uint ToUInt32() => BinaryPrimitives.ReadUInt32BigEndian(GetBytes());
}
