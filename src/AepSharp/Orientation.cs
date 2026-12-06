using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// A 3D layer's Orientation (<c>ADBE Orientation</c>), which After Effects keeps in a <c>LIST otst</c> rather than a
/// plain value list: the <c>tdbs</c> (its metadata, its expression and, when animated, its key records, which hold no
/// value) and a <c>LIST otky</c> of one <c>otda</c> per value, three big-endian <c>f64</c> degrees (X, Y, Z). A static
/// value is also in the <c>tdbs</c>'s <c>cdat</c>, as the same three doubles little-endian: so in all 9,323 static
/// Orientations of the corpus and a private set of 128 projects. Keyed, there is one <c>otda</c> per key, in key
/// order (5 of 5).
/// </summary>
/// <remarks>
/// The layout is EffectCraft's (<c>aep-format.md</c>, sections 3.4 and 3.12, github.com/storytold/effectcraft, MIT OR
/// Apache-2.0); the little-endian <c>cdat</c> is this library's reading of every sample.
/// </remarks>
internal static class Orientation
{
    internal const string MatchName = "ADBE Orientation";

    private const int Length = 24;

    /// <summary>Puts the values of <paramref name="otst"/>'s <c>otda</c>s over what its <c>tdbs</c> decoded.</summary>
    internal static void Apply(AepProperty property, RifxList otst)
    {
        property.OrientationList = otst;
        property.Dimensions = 3;
        var values = Values(otst);
        if (property.KeyframeCount == 0)
        {
            property.Value = values.Count == 1 ? Read(values[0]) : null;
            return;
        }
        property.Value = null;
        for (var i = 0; i < property.Keyframes.Count; i++)
            property.Keyframes[i].Value = values.Count == property.Keyframes.Count ? Read(values[i]) : null;
    }

    /// <summary>Writes a static value into the <c>otda</c> and the <c>cdat</c>; true when a stored byte changed.</summary>
    internal static bool Write(RifxList otst, double[] value)
    {
        if (Values(otst) is not [var otda] || otst.SublistFind("tdbs")?.FindByType("cdat") is not { } cdat
            || cdat.GetBytes().Length != Length)
            throw new InvalidOperationException($"'{MatchName}' stores no static value of the form this library writes");
        var big = new byte[Length];
        var little = new byte[Length];
        for (var i = 0; i < 3; i++)
        {
            BinaryPrimitives.WriteDoubleBigEndian(big.AsSpan(i * 8), value[i]);
            BinaryPrimitives.WriteDoubleLittleEndian(little.AsSpan(i * 8), value[i]);
        }
        var changed = !otda.GetBytes().AsSpan().SequenceEqual(big) || !cdat.GetBytes().AsSpan().SequenceEqual(little);
        otda.SetBytes(big);
        cdat.SetBytes(little);
        return changed;
    }

    private static List<RifxBlock> Values(RifxList otst) =>
        otst.SublistFind("otky")?.Blocks.Where(b => b.Type == "otda" && b.Data is byte[] { Length: Length }).ToList() ?? [];

    private static double[] Read(RifxBlock otda)
    {
        var bytes = otda.GetBytes();
        return [BinaryPrimitives.ReadDoubleBigEndian(bytes), BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(8)), BinaryPrimitives.ReadDoubleBigEndian(bytes.AsSpan(16))];
    }
}
