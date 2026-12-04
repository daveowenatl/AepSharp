using System.Buffers.Binary;

namespace AepSharp;

/// <summary>Writes a value component into its stored big-endian double, as a fraction of its scale.</summary>
internal static class ValueEncoding
{
    /// <summary>
    /// Stores <paramref name="value"/> / <paramref name="scale"/> in <paramref name="slot"/>, unless the stored double
    /// already reads back as <paramref name="value"/>: a value scaled to pixels and divided again need not return the
    /// stored double (0.1 * 3 / 3 is 0.10000000000000002), so a component passed back as read keeps its bits. The
    /// comparison is with the stored bytes, not with a cached reading of them, so an edit is never mistaken for one.
    /// </summary>
    /// <returns>True when the stored bits changed.</returns>
    public static bool Write(Span<byte> slot, double value, double scale)
    {
        var current = BinaryPrimitives.ReadDoubleBigEndian(slot);
        if (BitConverter.DoubleToInt64Bits(current * scale) == BitConverter.DoubleToInt64Bits(value))
            return false;
        var stored = value / scale;
        var changed = BitConverter.DoubleToInt64Bits(current) != BitConverter.DoubleToInt64Bits(stored);
        BinaryPrimitives.WriteDoubleBigEndian(slot, stored);
        return changed;
    }
}
