using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// Decodes a property's keyframes from its tdbs "list" (lhd3 header + ldat items).
/// Record layouts follow py-aep (MIT, github.com/forticheprod/py-aep), which
/// reads and writes files After Effects accepts.
/// </summary>
internal static class KeyframeDecoder
{
    // Every keyframe item starts with an 8-byte header:
    //   s32 time (units of the property's time scale, layer-relative), u8 in
    //   interpolation, u8 out interpolation, then a big-endian u16 whose bits 6..9
    //   hold the label colour and whose low byte holds the temporal flags (bit 3
    //   continuous, 4 auto-Bezier, 5 roving). Label layout per EffectCraft's
    //   aep-format.md §3.5 (case 057: label 9 turns 0x0007 into 0x0247).
    internal const int HeaderSize = 8;

    // Non-spatial numeric payload: 5 × dimensions doubles, grouped by kind:
    // values, in speeds, in influences, out speeds, out influences.
    internal static int MultiDimensionalSize(int dimensions) => HeaderSize + 5 * dimensions * 8;

    // Spatial payload: 3 pad bytes, u8 spatial flags, 4 pad bytes, then doubles:
    // the cached length of the segment to the next key (arc length, or colour
    // distance; EffectCraft's aep-format.md §3.5), in speed, in influence, out speed,
    // out influence, value[d], in tangent[d], out tangent[d]. Colours use this record
    // too (152 bytes for ARGB), with one ease and tangents that carry no meaning.
    internal static int SpatialSize(int dimensions) => HeaderSize + 8 + 5 * 8 + 3 * dimensions * 8;

    /// <summary>The byte offset of a spatial record's cached segment length.</summary>
    internal const int SpatialSegmentLengthOffset = HeaderSize + 8;

    /// <summary>The byte offset of a spatial record's first value.</summary>
    internal const int SpatialValueOffset = HeaderSize + 8 + 5 * 8;

    /// <summary>The byte offset of a plain record's first value.</summary>
    internal const int PlainValueOffset = HeaderSize;

    /// <summary>
    /// The record template a property's keyframes use, from <c>tdb4</c> byte 7: zero for the
    /// plain per-dimension template, non-zero for the spatial one (3 on points and positions,
    /// 1 on colours and paths). Paths (one dimension, 64-byte records) are decoded elsewhere.
    /// </summary>
    internal static bool UsesSpatialRecord(byte[]? tdb4, int dimensions) =>
        tdb4 is { Length: >= 8 } && tdb4[7] != 0 && dimensions > 1;

    /// <summary>
    /// Whether records of <paramref name="itemSize"/> bytes use the spatial template. Byte 7 of the header is not
    /// enough: a shape's Fill Color holds 0 there yet After Effects keys it in 152-byte colour records. The size
    /// decides wherever the two templates differ in length; at three dimensions both are 128 bytes, and the header
    /// decides.
    /// </summary>
    internal static bool IsSpatialRecord(bool spatialHeader, int dimensions, int itemSize) =>
        spatialHeader
        || (dimensions > 1 && itemSize == SpatialSize(dimensions) && itemSize != MultiDimensionalSize(dimensions));

    /// <summary>
    /// The property's own key time scale (units per second), <c>tdb4</c> u32 at 12: the
    /// composition timebase multiplied by the layer's stretch when that is 100 % or more.
    /// Zero when absent.
    /// </summary>
    internal static uint TimeScale(byte[]? tdb4) =>
        HoldsTimeScale(tdb4) ? BinaryPrimitives.ReadUInt32BigEndian(tdb4!.AsSpan(12)) : 0;

    /// <summary>Whether <paramref name="tdb4"/> is long enough to hold a time scale (which may still be 0).</summary>
    internal static bool HoldsTimeScale(byte[]? tdb4) => tdb4 is { Length: >= 16 };

    internal static IReadOnlyList<AepKeyframe> Decode(RifxList tdbs, int dimensions, bool isSpatial)
    {
        var tdb4 = tdbs.FindByType("tdb4")?.GetBytes();
        var spatialRecordHeader = isSpatial || UsesSpatialRecord(tdb4, dimensions);
        var timeScale = TimeScale(tdb4);
        var list = tdbs.SublistFind("list");
        var lhd3 = list?.FindByType("lhd3")?.GetBytes();
        var ldatBlock = list?.FindByType("ldat");
        var ldat = ldatBlock?.GetBytes();
        if (lhd3 is null || lhd3.Length < 20 || ldat is null)
            return Array.Empty<AepKeyframe>();

        var count = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(10));
        var itemSize = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(18));
        if (count == 0 || itemSize < HeaderSize)
            return Array.Empty<AepKeyframe>();
        var spatialRecord = IsSpatialRecord(spatialRecordHeader, dimensions, itemSize);

        // A truncated ldat yields only the complete items it holds.
        var available = Math.Min((int)count, ldat.Length / itemSize);
        var keyframes = new List<AepKeyframe>(available);
        for (var i = 0; i < available; i++)
        {
            var keyframe = DecodeItem(ldat.AsSpan(i * itemSize, itemSize), dimensions, spatialRecord, isSpatial);
            keyframe.TimeBase = timeScale;
            keyframe.Locate(ldatBlock!, i * itemSize);
            keyframes.Add(keyframe);
        }
        return keyframes;
    }

    /// <summary>
    /// Keys of a path property: 64-byte records holding the common header and one ease (in speed, in
    /// influence, out speed, out influence as f64s at 24..55), paired in order with the property's
    /// <c>shap</c> shapes, one per key (EffectCraft's aep-format.md §3.5/§3.8, cases 093, 599, 700).
    /// </summary>
    internal static IReadOnlyList<AepKeyframe> DecodePath(RifxList tdbs, IReadOnlyList<AepPath?> shapes)
    {
        var timeScale = TimeScale(tdbs.FindByType("tdb4")?.GetBytes());
        var list = tdbs.SublistFind("list");
        var lhd3 = list?.FindByType("lhd3")?.GetBytes();
        var ldatBlock = list?.FindByType("ldat");
        var ldat = ldatBlock?.GetBytes();
        if (lhd3 is null || lhd3.Length < 20 || ldat is null)
            return Array.Empty<AepKeyframe>();

        var count = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(10));
        var itemSize = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(18));
        if (count == 0 || itemSize < HeaderSize)
            return Array.Empty<AepKeyframe>();

        var available = Math.Min((int)count, ldat.Length / itemSize);
        var keyframes = new List<AepKeyframe>(available);
        for (var i = 0; i < available; i++)
        {
            var item = ldat.AsSpan(i * itemSize, itemSize);
            var keyframe = DecodeItem(item, dimensions: 0, spatialRecord: false, isSpatial: false);
            keyframe.TimeBase = timeScale;
            if (item.Length >= 56)
            {
                keyframe.InEase = [Ease(ReadDouble(item[24..], 0), ReadDouble(item[24..], 1))];
                keyframe.OutEase = [Ease(ReadDouble(item[24..], 2), ReadDouble(item[24..], 3))];
            }
            keyframe.Path = i < shapes.Count ? shapes[i] : null;
            keyframe.Locate(ldatBlock!, i * itemSize);
            keyframes.Add(keyframe);
        }
        return keyframes;
    }

    internal static AepKeyframe DecodeItem(ReadOnlySpan<byte> item, int dimensions, bool spatialRecord, bool isSpatial)
    {
        var temporalFlags = item[7];
        var keyframe = new AepKeyframe
        {
            TimeUnits = BinaryPrimitives.ReadInt32BigEndian(item),
            InInterpolation = ToInterpolation(item[4]),
            OutInterpolation = ToInterpolation(item[5]),
            Label = (BinaryPrimitives.ReadUInt16BigEndian(item[6..]) >> 6) & 0xF,
            TemporalContinuous = (temporalFlags & (1 << 3)) != 0,
            TemporalAutoBezier = (temporalFlags & (1 << 4)) != 0,
            Roving = (temporalFlags & (1 << 5)) != 0,
        };

        if (dimensions <= 0)
            return keyframe;

        if (spatialRecord && item.Length >= SpatialSize(dimensions))
        {
            var payload = item[HeaderSize..];
            var doubles = payload[8..];
            keyframe.InEase = [Ease(ReadDouble(doubles, 1), ReadDouble(doubles, 2))];
            keyframe.OutEase = [Ease(ReadDouble(doubles, 3), ReadDouble(doubles, 4))];
            keyframe.Value = ReadDoubles(doubles, 5, dimensions);
            // Writable only when the record is exactly this template: a guessed template must not be written to.
            if (item.Length == SpatialSize(dimensions))
                keyframe.Layout = isSpatial ? KeyRecordLayout.Point : KeyRecordLayout.Colour;
            if (!isSpatial)
                return keyframe;

            var spatialFlags = payload[3];
            keyframe.SpatialContinuous = (spatialFlags & 1) != 0;
            keyframe.SpatialAutoBezier = (spatialFlags & (1 << 1)) != 0;
            keyframe.InSpatialTangent = ReadDoubles(doubles, 5 + dimensions, dimensions);
            keyframe.OutSpatialTangent = ReadDoubles(doubles, 5 + 2 * dimensions, dimensions);
            return keyframe;
        }

        if (spatialRecord)
            return keyframe;

        if (item.Length >= MultiDimensionalSize(dimensions))
        {
            var doubles = item[HeaderSize..];
            keyframe.Value = ReadDoubles(doubles, 0, dimensions);
            if (item.Length == MultiDimensionalSize(dimensions))
                keyframe.Layout = KeyRecordLayout.Plain;
            var inEase = new AepKeyframeEase[dimensions];
            var outEase = new AepKeyframeEase[dimensions];
            for (var d = 0; d < dimensions; d++)
            {
                inEase[d] = Ease(ReadDouble(doubles, dimensions + d), ReadDouble(doubles, 2 * dimensions + d));
                outEase[d] = Ease(ReadDouble(doubles, 3 * dimensions + d), ReadDouble(doubles, 4 * dimensions + d));
            }
            keyframe.InEase = inEase;
            keyframe.OutEase = outEase;
        }

        return keyframe;
    }

    // Influence is stored as a fraction (0–1); expose it as After Effects reports it (0–100).
    private static AepKeyframeEase Ease(double speed, double influenceFraction) => new(speed, influenceFraction * 100.0);

    // Stored as 1/2/3; After Effects scripting exposes 6612/6613/6614.
    private static KeyframeInterpolation ToInterpolation(byte raw) => raw switch
    {
        2 => KeyframeInterpolation.Bezier,
        3 => KeyframeInterpolation.Hold,
        _ => KeyframeInterpolation.Linear,
    };

    private static double ReadDouble(ReadOnlySpan<byte> doubles, int index) =>
        BinaryPrimitives.ReadDoubleBigEndian(doubles.Slice(index * 8, 8));

    private static double[] ReadDoubles(ReadOnlySpan<byte> doubles, int start, int length)
    {
        var values = new double[length];
        for (var i = 0; i < length; i++)
            values[i] = ReadDouble(doubles, start + i);
        return values;
    }
}
