using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>The kind of cue point a marker carries.</summary>
public enum AepMarkerCueType
{
    /// <summary>An event cue point; also every marker without a cue point name.</summary>
    Event = 4,

    /// <summary>A navigation cue point.</summary>
    Navigation = 5,
}

/// <summary>
/// A layer or composition marker. Layout per EffectCraft's aep-format.md §3.11 (each field verified
/// against After Effects' read-back): an <c>mrst</c> list holds a <c>tdbs</c> whose key list gives the
/// times, and one <c>mrky/Nmrd</c> list per marker in the same order, with a 20-byte <c>NmHd</c> (cue
/// type u32 at 0, cue parameter pair count u32 at 4, duration u32 at 8 in 1/600 s, label u8 at 16)
/// followed by the comment, chapter, URL, frame target and cue point name strings, then the cue
/// parameters as key, value strings.
/// </summary>
public sealed class AepMarker
{
    /// <summary>
    /// The marker's time in seconds: layer time for a layer marker (see
    /// <see cref="AepLayer.ToCompositionTime"/>), composition time for a composition marker. NaN when the
    /// time scale is unknown.
    /// </summary>
    public double Time { get; internal set; }

    /// <summary>The marker's duration in seconds; 0 for a marker without one.</summary>
    public double Duration { get; internal set; }

    public string Comment { get; internal set; } = "";

    /// <summary>The marker's <c>Nmrd</c> record, which <see cref="SetComment"/> writes.</summary>
    internal RifxList? Record { get; set; }

    /// <summary>Sets the marker's comment in the project, to be written by <see cref="AepProject.Save(Stream)"/>.</summary>
    /// <exception cref="InvalidOperationException">The marker's record holds no comment string.</exception>
    /// <exception cref="ArgumentException">The comment holds a NUL character, which would end it when read.</exception>
    public void SetComment(string comment)
    {
        ArgumentNullException.ThrowIfNull(comment);
        if (comment.Contains('\0'))
            throw new ArgumentException("A comment cannot hold a NUL character", nameof(comment));
        if (Record?.Blocks.FirstOrDefault(b => b.Type == "Utf8" && b.Data is byte[]) is not { } block)
            throw new InvalidOperationException("This marker's record holds no comment string");
        block.SetBytes(System.Text.Encoding.UTF8.GetBytes(comment));
        Comment = comment;
    }
    public string Chapter { get; internal set; } = "";
    public string Url { get; internal set; } = "";

    /// <summary>The URL's frame target (e.g. <c>_blank</c>).</summary>
    public string FrameTarget { get; internal set; } = "";

    public string CuePointName { get; internal set; } = "";
    public AepMarkerCueType CueType { get; internal set; } = AepMarkerCueType.Event;

    /// <summary>The cue point's parameters, in stored order.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Parameters { get; internal set; } = Array.Empty<KeyValuePair<string, string>>();

    /// <summary>Timeline label colour index; 0 for none.</summary>
    public int Label { get; internal set; }

    private const double DurationUnitsPerSecond = 600;

    /// <summary>The markers below <paramref name="holder"/>: a layer's <c>Layr</c>, or a composition's <c>SecL</c>.</summary>
    internal static IReadOnlyList<AepMarker> FromHolder(RifxList holder, uint fallbackTimeBase)
    {
        var (groups, _) = AepProperty.IndexedGroupToMap(holder.SublistMerge("tdgp"));
        return groups.TryGetValue("ADBE Marker", out var mrst) && mrst.Identifier == "mrst"
            ? Parse(mrst, fallbackTimeBase)
            : Array.Empty<AepMarker>();
    }

    /// <summary>Reads the markers of an <c>mrst</c> list; <paramref name="fallbackTimeBase"/> serves when the list's tdb4 stores no time scale.</summary>
    internal static IReadOnlyList<AepMarker> Parse(RifxList mrst, uint fallbackTimeBase)
    {
        var times = mrst.SublistFind("tdbs") is { } tdbs ? KeyframeDecoder.Decode(tdbs, dimensions: 0, isSpatial: false) : [];
        var records = mrst.SublistFind("mrky")?.SublistFilter("Nmrd") ?? [];
        var markers = new List<AepMarker>(records.Count);
        for (var i = 0; i < records.Count; i++)
        {
            var marker = Decode(records[i]);
            if (i < times.Count)
            {
                var timeBase = times[i].TimeBase != 0 ? times[i].TimeBase : fallbackTimeBase;
                marker.Time = timeBase == 0 ? double.NaN : (double)times[i].TimeUnits / timeBase;
            }
            else
                marker.Time = double.NaN;
            markers.Add(marker);
        }
        return markers;
    }

    private static AepMarker Decode(RifxList nmrd)
    {
        var marker = new AepMarker { Record = nmrd };
        var pairs = 0;
        if (nmrd.FindByType("NmHd")?.GetBytes() is { Length: >= 17 } header)
        {
            if (BinaryPrimitives.ReadUInt32BigEndian(header) == (uint)AepMarkerCueType.Navigation)
                marker.CueType = AepMarkerCueType.Navigation;
            pairs = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(4)), 4096);
            marker.Duration = BinaryPrimitives.ReadUInt32BigEndian(header.AsSpan(8)) / DurationUnitsPerSecond;
            marker.Label = header[16];
        }

        var strings = nmrd.Blocks.Where(b => b.Type == "Utf8" && b.Data is byte[]).Select(b => b.ToAsciiString()).ToList();
        string At(int index) => index < strings.Count ? strings[index] : "";
        marker.Comment = At(0);
        marker.Chapter = At(1);
        marker.Url = At(2);
        marker.FrameTarget = At(3);
        marker.CuePointName = At(4);
        var parameters = new List<KeyValuePair<string, string>>();
        for (var p = 0; p < pairs && 5 + 2 * p + 1 < strings.Count; p++)
            parameters.Add(new(strings[5 + 2 * p], strings[5 + 2 * p + 1]));
        marker.Parameters = parameters;
        return marker;
    }
}
