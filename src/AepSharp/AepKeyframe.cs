using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>How a property's value changes into or out of a keyframe.</summary>
public enum KeyframeInterpolation
{
    Linear = 1,
    Bezier = 2,
    Hold = 3,
}

/// <summary>
/// Temporal ease on one side of a keyframe. Speed is in the property's stored
/// units per second (fractions per second for percent properties such as
/// Opacity and Scale); influence is a percentage of the segment duration (0–100).
/// </summary>
public readonly record struct AepKeyframeEase(double Speed, double Influence);

/// <summary>A single keyframe of an animated property.</summary>
public sealed class AepKeyframe
{
    /// <summary>Keyframe time as stored: timebase units relative to the layer's start.</summary>
    public int TimeUnits { get; internal set; }

    /// <summary>
    /// Units per second for <see cref="TimeUnits"/>: the property's own time scale, which is
    /// the composition's timebase multiplied by the layer's stretch when that is 100 % or more,
    /// or the composition's timebase when the property stores none. Zero when neither is known.
    /// </summary>
    public uint TimeBase { get; internal set; }

    /// <summary>
    /// Keyframe time in seconds of layer time. Use <see cref="AepLayer.ToCompositionTime"/>
    /// (<c>StartTime + Time × Stretch</c>) for composition time. NaN when the timebase is unknown.
    /// </summary>
    public double Time => TimeBase == 0 ? double.NaN : (double)TimeUnits / TimeBase;

    public KeyframeInterpolation InInterpolation { get; internal set; }
    public KeyframeInterpolation OutInterpolation { get; internal set; }

    /// <summary>Keyframe value as stored (percent properties are fractions). Null for keyframe kinds without a numeric value.</summary>
    public IReadOnlyList<double>? Value { get; internal set; }

    /// <summary>Incoming ease, one entry per dimension (a single entry for 1D and spatial properties).</summary>
    public IReadOnlyList<AepKeyframeEase> InEase { get; internal set; } = Array.Empty<AepKeyframeEase>();

    /// <summary>Outgoing ease, one entry per dimension (a single entry for 1D and spatial properties).</summary>
    public IReadOnlyList<AepKeyframeEase> OutEase { get; internal set; } = Array.Empty<AepKeyframeEase>();

    /// <summary>Incoming spatial tangent, relative to <see cref="Value"/>. Null for non-spatial properties.</summary>
    public IReadOnlyList<double>? InSpatialTangent { get; internal set; }

    /// <summary>Outgoing spatial tangent, relative to <see cref="Value"/>. Null for non-spatial properties.</summary>
    public IReadOnlyList<double>? OutSpatialTangent { get; internal set; }

    public bool TemporalContinuous { get; internal set; }
    public bool TemporalAutoBezier { get; internal set; }
    public bool Roving { get; internal set; }
    public bool SpatialContinuous { get; internal set; }
    public bool SpatialAutoBezier { get; internal set; }

    /// <summary>Timeline label colour index.</summary>
    public int Label { get; internal set; }

    /// <summary>
    /// For a keyed path (a mask's shape, a shape layer's Path): the path at this keyframe. Null for
    /// other properties. See <see cref="AepProperty.PathAtTime"/> for the path between keys.
    /// </summary>
    public AepPath? Path { get; internal set; }

    /// <summary>The <c>ldat</c> chunk holding the key's record; null for a keyframe built in code.</summary>
    internal RifxBlock? Record { get; set; }

    /// <summary>The byte offset of the key's record in <see cref="Record"/>.</summary>
    internal int RecordOffset { get; set; }

    /// <summary>The byte offset of the first value in the key's record; -1 when it holds none.</summary>
    internal int ValueOffset { get; set; } = -1;

    /// <summary>The property the key belongs to, for its value scale and its neighbouring keys.</summary>
    internal AepProperty? Owner { get; set; }

    /// <summary>The key's place in its <see cref="Owner"/>'s keyframes, set with them.</summary>
    internal int Index { get; set; } = -1;

    // The key's place among its owner's keys, checked: -1 when the key is not where it was put.
    private int Place() =>
        Owner?.Keyframes is { } keys && Index >= 0 && Index < keys.Count && ReferenceEquals(keys[Index], this) ? Index : -1;

    /// <summary>
    /// Sets the key's value in the project, in the units <see cref="Value"/> uses, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. The key's ease, interpolation and spatial tangents are kept as stored:
    /// a speed is in value units per second, so a large change in value can change the curve's shape. On a spatial or
    /// colour key, the cached length of the segments into and out of the key, and of the next segment out past a
    /// neighbour whose spatial tangents are automatic, is cleared (written 0, which After
    /// Effects reads as not yet computed and fills in itself). A Position whose dimensions are separated is read from
    /// X/Y/Z Position instead, so its own keys' values and times have no effect there.
    /// </summary>
    /// <exception cref="InvalidOperationException">The key holds no numeric value this library can write (a path or
    /// marker key, or a record of a size it does not know), belongs to a layer or mask reference parameter, or was not
    /// read from a project.</exception>
    /// <exception cref="ArgumentException">The number of components differs from <see cref="Value"/>'s, or a component
    /// is not a finite number.</exception>
    public void SetValue(params double[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (Value is null || Record is null || ValueOffset < 0)
            throw new InvalidOperationException("This keyframe stores no numeric value this library can replace");
        if (Owner?.PropertyType is PropertyType.Mask or PropertyType.LayerSelect)
            throw new InvalidOperationException($"'{Owner.MatchName}' is a reference, not a value");
        var spatial = ValueOffset == KeyframeDecoder.SpatialValueOffset;
        if (spatial && Place() < 0)
            throw new InvalidOperationException("This keyframe is not among its property's keyframes");
        if (value.Length != Value.Count)
            throw new ArgumentException($"The keyframe has {Value.Count} components, got {value.Length}", nameof(value));
        if (value.Any(v => !double.IsFinite(v)))
            throw new ArgumentException("A keyframe takes finite numbers only", nameof(value));

        // Written in place: every check is done, and the chunk keeps its length (one copy per edit would make
        // editing all of a property's keys quadratic in their number).
        var bytes = Record.GetBytes();
        var changed = false;
        for (var i = 0; i < value.Length; i++)
        {
            var scale = Owner?.ValueScale is { } s && i < s.Length ? s[i] : 1;
            changed |= ValueEncoding.Write(bytes.AsSpan(RecordOffset + ValueOffset + i * 8, 8), value[i], scale);
        }

        // A spatial record caches at 16 the length of the segment to the next key (EffectCraft's aep-format.md
        // section 3.5): this key's and the previous key's segments end elsewhere now. A neighbour with automatic
        // spatial tangents takes them from the keys on both sides of it, so its other segment (the one before the
        // previous key, or the one after the next) changes shape too. After Effects computes the length by
        // integration, so it cannot be matched to the bit; 0 is what EffectCraft's exporter writes and After Effects
        // reads back and fills in (aep-export.md R25, read-back y2).
        if (changed && spatial)
        {
            var place = Place();
            ClearSegmentLength(place);
            ClearSegmentLength(place - 1);
            if (KeyAt(place - 1) is { SpatialAutoBezier: true })
                ClearSegmentLength(place - 2);
            if (KeyAt(place + 1) is { SpatialAutoBezier: true })
                ClearSegmentLength(place + 1);
        }
        Value = value.ToArray();
    }

    private AepKeyframe? KeyAt(int place) =>
        Owner is { Keyframes: var keys } && place >= 0 && place < keys.Count ? keys[place] : null;

    // Clears the cached length of the segment starting at the key at <paramref name="place"/>, if it shares this
    // key's record.
    private void ClearSegmentLength(int place)
    {
        if (KeyAt(place) is { Record: { } record } key && ReferenceEquals(record, Record))
            record.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset, 8).Clear();
    }

    /// <summary>
    /// Moves the key to <paramref name="time"/> seconds of layer time (as <see cref="Time"/> reads it), rounded to the
    /// property's time scale, to be written by <see cref="AepProject.Save(Stream)"/>. The key keeps its place among
    /// the property's keys: the new time must lie strictly between its neighbours'. The key's ease speeds (and an
    /// auto-Bezier key's stored tangents) are kept as stored, as with <see cref="SetValue"/>. Edits to one project are
    /// not safe from several threads at once: the property's keys share one record, written in place.
    /// </summary>
    /// <exception cref="InvalidOperationException">The key was not read from a project, its time scale is unknown, or it
    /// is roving (After Effects times a roving key itself).</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time is not finite, does not fit the stored range, or does not
    /// lie strictly between the neighbouring keys' times.</exception>
    public void SetTime(double time)
    {
        if (Record is null || Owner is null)
            throw new InvalidOperationException("This keyframe was not read from a project");
        if (TimeBase == 0)
            throw new InvalidOperationException("This keyframe's time scale is unknown");
        if (Roving)
            throw new InvalidOperationException("A roving keyframe's time is set by After Effects");
        var scaled = time * TimeBase;
        if (!double.IsFinite(scaled) || Math.Round(scaled) is < int.MinValue or > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(time), time, "The time does not fit the keyframe's stored range");
        var units = (int)Math.Round(scaled);

        var keys = Owner.Keyframes;
        var index = Place();
        if (index < 0)
            throw new InvalidOperationException("This keyframe is not among its property's keyframes");
        if ((index > 0 && units <= keys[index - 1].TimeUnits) || (index < keys.Count - 1 && units >= keys[index + 1].TimeUnits))
            throw new ArgumentOutOfRangeException(nameof(time), time, "A keyframe's new time must lie strictly between its neighbours' times");

        // In place, as in SetValue: the chunk keeps its length.
        BinaryPrimitives.WriteInt32BigEndian(Record.GetBytes().AsSpan(RecordOffset), units);
        TimeUnits = units;
    }

    private const uint SyntheticTimeBase = 1_000_000;

    /// <summary>
    /// A keyframe built by a caller rather than read from a file, for <see cref="Keyframes.Evaluate"/>:
    /// <paramref name="time"/> in seconds (microsecond resolution), the value as After Effects stores
    /// it (percent properties as fractions), and one ease per dimension applied on both sides when
    /// given (the After Effects default ease, speed 0 and influence 16.67 %, otherwise).
    /// </summary>
    public static AepKeyframe Create(
        double time,
        IReadOnlyList<double> value,
        KeyframeInterpolation interpolation = KeyframeInterpolation.Bezier,
        AepKeyframeEase? inEase = null,
        AepKeyframeEase? outEase = null)
    {
        var defaultEase = new AepKeyframeEase(0, 100.0 / 6);
        return new AepKeyframe
        {
            TimeUnits = checked((int)Math.Round(time * SyntheticTimeBase)),
            TimeBase = SyntheticTimeBase,
            InInterpolation = interpolation,
            OutInterpolation = interpolation,
            Value = value.ToArray(),
            InEase = Enumerable.Repeat(inEase ?? defaultEase, value.Count).ToArray(),
            OutEase = Enumerable.Repeat(outEase ?? defaultEase, value.Count).ToArray(),
        };
    }
}
