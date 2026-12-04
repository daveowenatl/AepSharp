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

    /// <summary>
    /// Writes every component of <paramref name="value"/> into consecutive doubles of <paramref name="slots"/>, each
    /// as a fraction of its scale in <paramref name="scales"/> (1 where there is none), as <see cref="Write"/> does.
    /// </summary>
    /// <returns>True when any stored bits changed.</returns>
    public static bool WriteAll(Span<byte> slots, IReadOnlyList<double> value, double[]? scales)
    {
        var changed = false;
        for (var i = 0; i < value.Count; i++)
            changed |= Write(slots.Slice(i * 8, 8), value[i], scales is { } s && i < s.Length ? s[i] : 1);
        return changed;
    }

    /// <summary>Refuses a value whose number of components is not <paramref name="components"/>.</summary>
    /// <param name="subject">What holds the value, as the message names it: a quoted match name, or "The keyframe".</param>
    public static void CheckComponents(double[] value, int? components, string subject)
    {
        if (value.Length != components)
            throw new ArgumentException($"{subject} has {components} components, got {value.Length}", nameof(value));
    }

    /// <summary>Refuses a value with a component that is not a finite number.</summary>
    /// <param name="subject">What holds the value, as the message names it: a quoted match name, or "A keyframe".</param>
    public static void CheckFinite(double[] value, string subject)
    {
        if (value.Any(v => !double.IsFinite(v)))
            throw new ArgumentException($"{subject} takes finite numbers only", nameof(value));
    }
}
