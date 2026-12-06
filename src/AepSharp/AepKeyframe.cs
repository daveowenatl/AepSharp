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
/// Opacity and Scale; pixels per second for the Anchor Point of a layer with a source, as its
/// <see cref="AepProperty.Value"/> is in pixels); influence is a percentage of the segment duration (0–100).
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

    /// <summary>Keyframe value in the units <see cref="AepProperty.Value"/> uses: as stored (percent properties are
    /// fractions), but in pixels for the Anchor Point of a layer with a source. Null for keyframe kinds without a numeric
    /// value.</summary>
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
    internal RifxBlock? Record { get; private set; }

    /// <summary>The byte offset of the key's record in <see cref="Record"/>.</summary>
    internal int RecordOffset { get; private set; }

    /// <summary>The template of the key's record, when this library can write it; null when it cannot (a path or
    /// marker key, or a record whose size is not its template's).</summary>
    internal KeyRecordLayout? Layout { get; set; }

    /// <summary>The byte offset of the first value in the key's record; -1 when it is not writable.</summary>
    internal int ValueOffset => Layout is { } layout ? KeyframeList.ValueOffset(layout) : -1;

    /// <summary>Whether the key's record is of the spatial template (a point or a colour), which caches the length of
    /// the segment to the next key.</summary>
    internal bool HasSpatialRecord => Layout is KeyRecordLayout.Point or KeyRecordLayout.Colour;

    /// <summary>The property the key belongs to, for its value scale and its neighbouring keys.</summary>
    internal AepProperty? Owner { get; private set; }

    /// <summary>The key's place in its <see cref="Owner"/>'s keyframes, set with them.</summary>
    internal int Index { get; private set; } = -1;

    /// <summary>Makes the key the <paramref name="index"/>th of <paramref name="owner"/>'s keyframes.</summary>
    internal void Bind(AepProperty owner, int index)
    {
        Owner = owner;
        Index = index;
    }

    /// <summary>Points the key at its record: <paramref name="offset"/> bytes into <paramref name="record"/>.</summary>
    internal void Locate(RifxBlock record, int offset)
    {
        Record = record;
        RecordOffset = offset;
    }

    /// <summary>
    /// Cuts the key off from the project once it is removed: it belongs to no property and writes to no record, so
    /// an edit to it is refused instead of landing in a chunk now holding other keys.
    /// </summary>
    internal void Detach()
    {
        Owner = null;
        Index = -1;
        Record = null;
        Layout = null;
    }

    // The key's place among its owner's keys, checked: -1 when the key is not where it was put.
    internal int Place() =>
        Owner?.Keyframes is { } keys && Index >= 0 && Index < keys.Count && ReferenceEquals(keys[Index], this) ? Index : -1;

    /// <summary>
    /// Sets the key's value in the project, in the units <see cref="Value"/> uses, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. The key's ease, interpolation and spatial tangents are kept as stored:
    /// a speed is in value units per second, so a large change in value can change the curve's shape. On a spatial or
    /// colour key, the cached length of the segments into and out of the key, and of the next segment out past a
    /// neighbour whose spatial tangents are automatic, is cleared (written 0, which After
    /// Effects reads as not yet computed and fills in itself). A key of a property After Effects ignores
    /// (<see cref="AepProperty.IsIgnored"/>) is refused, as the edit would have no effect.
    /// </summary>
    /// <exception cref="InvalidOperationException">The key holds no numeric value this library can write (a path or
    /// marker key, or a record of a size it does not know), belongs to a layer or mask reference parameter, to an
    /// effect's group start or end marker, or to a property After Effects ignores (<see cref="AepProperty.IsIgnored"/>),
    /// or was not read from a project.</exception>
    /// <exception cref="ArgumentException">The number of components differs from <see cref="Value"/>'s, or a component
    /// is not a finite number.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A component is outside the range After Effects allows the property: a
    /// mask's feather, opacity or expansion beyond its panel's range, an effect colour's channel outside 0 to 255 (below
    /// 0 in a project of 32 bits per channel), a checkbox other than 0 or 1, a popup choice that is not one of its
    /// items, or a slider's value outside its valid range or (an integer slider's) not whole.</exception>
    public void SetValue(params double[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (Value is null || Record is null || Layout is null)
            throw new InvalidOperationException("This keyframe stores no numeric value this library can replace");
        Owner?.RefuseEdit(AepProperty.Edit.Key);
        var spatial = HasSpatialRecord;
        if (spatial && Place() < 0)
            throw new InvalidOperationException("This keyframe is not among its property's keyframes");
        ValueEncoding.CheckComponents(value, Value.Count, "The keyframe");
        ValueEncoding.CheckFinite(value, "A keyframe");
        Owner?.CheckRange(value);

        // Written in place: every check is done, and the chunk keeps its length (one copy per edit would make
        // editing all of a property's keys quadratic in their number).
        var changed = ValueEncoding.WriteAll(Record.GetBytes().AsSpan(RecordOffset + ValueOffset), value, Owner?.ValueScale);

        if (changed)
            Owner?.KeysChanged();
        // This key's and the previous key's segments end elsewhere now.
        if (changed && spatial)
        {
            var place = Place();
            Owner!.ClearSegmentLengths(place - 1, place);
        }
        Value = value.ToArray();
        Owner?.MarkFeatherUnlinked(value);
    }

    /// <summary>
    /// Moves the key to <paramref name="time"/> seconds of layer time (as <see cref="Time"/> reads it), rounded to the
    /// property's time scale, to be written by <see cref="AepProject.Save(Stream)"/>. The key keeps its place among
    /// the property's keys: the new time must lie strictly between its neighbours'. The key's ease speeds (and an
    /// auto-Bezier key's stored tangents) are kept as stored, as with <see cref="SetValue"/>. Edits to one project are
    /// not safe from several threads at once: the property's keys share one record, written in place.
    /// </summary>
    /// <exception cref="InvalidOperationException">The key was not read from a project, its time scale is unknown, it
    /// is roving (After Effects times a roving key itself), or it belongs to a layer or mask reference parameter, to an
    /// effect's group start or end marker, or to a property After Effects ignores
    /// (<see cref="AepProperty.IsIgnored"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time is not finite, does not fit the stored range, or does not
    /// lie strictly between the neighbouring keys' times.</exception>
    public void SetTime(double time)
    {
        if (Record is null || Owner is null)
            throw new InvalidOperationException("This keyframe was not read from a project");
        Owner.RefuseEdit(AepProperty.Edit.Key);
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
        if (units != TimeUnits)
            Owner.KeysChanged();
        TimeUnits = units;
    }

    private const uint SyntheticTimeBase = 1_000_000;

    /// <summary>
    /// A keyframe built by a caller rather than read from a file, for <see cref="Keyframes.Evaluate"/>:
    /// <paramref name="time"/> in seconds (to the microsecond within 2,147.48 s of zero; beyond, to the finest power
    /// of ten that fits, down to a whole second past 214,748,364 s), the value as After Effects stores
    /// it (percent properties as fractions), and one ease per dimension applied on both sides when
    /// given (the After Effects default ease, speed 0 and influence 16.67 %, otherwise).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The time is not finite, or lies more than 2,147,483,647 s from
    /// zero.</exception>
    public static AepKeyframe Create(
        double time,
        IReadOnlyList<double> value,
        KeyframeInterpolation interpolation = KeyframeInterpolation.Bezier,
        AepKeyframeEase? inEase = null,
        AepKeyframeEase? outEase = null)
    {
        // Evaluation reads Time (units over base), so each key may take its own base: a microsecond where the time
        // fits the stored int, a tenth as fine for each power of ten it does not.
        var timeBase = SyntheticTimeBase;
        while (double.IsFinite(time) && timeBase > 1 && Math.Abs(Math.Round(time * timeBase)) > int.MaxValue)
            timeBase /= 10;
        var scaled = Math.Round(time * timeBase);
        if (!double.IsFinite(scaled) || Math.Abs(scaled) > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(time), time, "The time does not fit a keyframe's stored range");
        var defaultEase = new AepKeyframeEase(0, 100.0 / 6);
        return new AepKeyframe
        {
            TimeUnits = (int)scaled,
            TimeBase = timeBase,
            InInterpolation = interpolation,
            OutInterpolation = interpolation,
            Value = value.ToArray(),
            InEase = Enumerable.Repeat(inEase ?? defaultEase, value.Count).ToArray(),
            OutEase = Enumerable.Repeat(outEase ?? defaultEase, value.Count).ToArray(),
        };
    }
}
