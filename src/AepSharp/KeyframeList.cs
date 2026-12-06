using System.Buffers.Binary;
using System.Diagnostics.CodeAnalysis;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>The record template of a property's keys (EffectCraft's aep-format.md section 3.5).</summary>
internal enum KeyRecordLayout
{
    /// <summary>Values, then per dimension in speed, in influence, out speed, out influence (8 + 40 n bytes).</summary>
    Plain,

    /// <summary>A position or point: one ease, the values, the spatial in and out tangents (56 + 24 n bytes).</summary>
    Point,

    /// <summary>A colour: the spatial template with flags 0x0001 and no meaningful tangents (56 + 24 n bytes).</summary>
    Colour,
}

/// <summary>
/// Builds what turning a static property into an animated one, adding a key or removing one writes: a key's record,
/// the key list header (<c>lhd3</c>), and the static value (<c>cdat</c>) a property goes back to. The rules are
/// EffectCraft's (aep-export.md R12, R25, R44), each checked against every record of AepSharp's corpus: a static
/// and an animated record of one property differ in <c>tdsb</c> (3 or 1 to 1), <c>tdb4</c> byte 5 bit 0 (static),
/// byte 68 (has keys) and byte 79 (1 on a static point, position, colour or path, 0 once animated), and in holding
/// <c>cdat</c> or a <c>LIST list</c> in its place.
/// </summary>
internal static class KeyframeList
{
    private const int Lhd3Size = 52;

    /// <summary>The shortest <c>tdb4</c> <see cref="MarkAnimated"/> writes (its byte 79).</summary>
    internal const int Tdb4MinLength = 80;

    /// <summary>The shortest <c>lhd3</c> <see cref="PutCounts"/> writes (its word 7).</summary>
    internal const int Lhd3MinLength = 32;

    /// <summary>The most keys a list holds: its count is read back as 16 bits (KeyframeDecoder.Decode).</summary>
    internal const int MaxKeys = ushort.MaxValue;

    /// <summary>The template a static value of <paramref name="cdatLength"/> bytes is keyed with, or null.</summary>
    /// <remarks>
    /// A static value holds the record's doubles but the ease: 5 n for the plain template, 3 n (value and tangents)
    /// for the spatial one (every static record of the corpus, its tail always zero). The lengths differ for every
    /// n, so a shape's Fill Color (whose header says plain) is still recognised as a colour. The template is kept
    /// only when the reader would decode keys of its size the same way (KeyframeDecoder.IsSpatialRecord, which goes
    /// by the header where both templates are 128 bytes, at three dimensions) and the size fits the 16 bits the
    /// reader takes it from, so the keys read back as written. <paramref name="spatialHeader"/> is the header's
    /// own say (<c>tdb4</c> byte 7).
    /// </remarks>
    internal static KeyRecordLayout? LayoutOfStatic(int cdatLength, int dimensions, bool isSpatial, bool spatialHeader)
    {
        if (dimensions <= 0)
            return null;
        KeyRecordLayout layout;
        if (cdatLength == 5 * dimensions * 8)
            layout = KeyRecordLayout.Plain;
        else if (cdatLength == 3 * dimensions * 8 && dimensions > 1)
            layout = isSpatial ? KeyRecordLayout.Point : KeyRecordLayout.Colour;
        else
            return null;
        var size = RecordSize(layout, dimensions);
        var readAsSpatial = KeyframeDecoder.IsSpatialRecord(isSpatial || spatialHeader, dimensions, size);
        return size <= ushort.MaxValue && readAsSpatial == (layout != KeyRecordLayout.Plain) ? layout : null;
    }

    internal static int RecordSize(KeyRecordLayout layout, int dimensions) =>
        layout == KeyRecordLayout.Plain ? KeyframeDecoder.MultiDimensionalSize(dimensions) : KeyframeDecoder.SpatialSize(dimensions);

    internal static int ValueOffset(KeyRecordLayout layout) =>
        layout == KeyRecordLayout.Plain ? KeyframeDecoder.PlainValueOffset : KeyframeDecoder.SpatialValueOffset;

    /// <summary>
    /// A new key at <paramref name="timeUnits"/> with zero values: linear in and out with no ease, as every linear
    /// key of the corpus is stored, or hold in and out when <paramref name="hold"/> (a checkbox or popup, which
    /// After Effects keys with hold only; interpolation 3, as the corpus stores hold keys of other properties: it has
    /// no keyed checkbox or popup to confirm the rest of the record against). A point carries flags
    /// 0x0007 and its automatic tangent switch (u32 at 8) set, with zero tangents; a colour carries flags 0x0001
    /// (EffectCraft's keys.rs spatial_record). The cached segment length is 0, for After Effects to compute.
    /// </summary>
    internal static byte[] NewRecord(KeyRecordLayout layout, int dimensions, int timeUnits, bool hold)
    {
        var record = new byte[RecordSize(layout, dimensions)];
        BinaryPrimitives.WriteInt32BigEndian(record, timeUnits);
        var interpolation = (byte)(hold ? KeyframeInterpolation.Hold : KeyframeInterpolation.Linear);
        record[4] = interpolation;
        record[5] = interpolation;
        switch (layout)
        {
            case KeyRecordLayout.Point:
                record[7] = 0x07;
                BinaryPrimitives.WriteUInt32BigEndian(record.AsSpan(8), 1);
                break;
            case KeyRecordLayout.Colour:
                record[7] = 0x01;
                break;
        }
        return record;
    }

    /// <summary>An empty key list (<c>LIST list</c>) of records of <paramref name="recordSize"/> bytes.</summary>
    internal static RifxBlock NewList(int recordSize)
    {
        byte[] records = [];
        var lhd3 = new byte[Lhd3Size];
        BinaryPrimitives.WriteUInt32BigEndian(lhd3, 0x00d0_0bee);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3.AsSpan(24), 1);
        PutCounts(lhd3, 0, recordSize);
        var list = new RifxList
        {
            Identifier = "list",
            Blocks =
            [
                new RifxBlock { Type = "lhd3", Data = lhd3, Size = Lhd3Size },
                new RifxBlock { Type = "ldat", Data = records, Size = (uint)records.Length },
            ],
        };
        return new RifxBlock { Type = "LIST", Data = list };
    }

    // The key list header (lhd3) is u32 words: 2 the key count, 3 the count in blocks of four, 4 the record size, 5
    // and 7 the capacity (PutCounts). The reader takes the count and the size from the low 16 bits of words 2 and 4
    // (u16 at 10 and 18, as py-aep reads them), which is why a list holds at most MaxKeys keys.

    /// <summary>The key count as the reader takes it (u16 at 10); 0 for a header too short to hold it.</summary>
    internal static int ReadCount(byte[]? lhd3) =>
        lhd3 is { Length: >= 12 } ? BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(10)) : 0;

    /// <summary>
    /// The records of a key list (or a shape's point list, which shares the header): the count and record size as
    /// the reader takes them, and the <c>ldat</c> holding the records. False when the list, its header or its data
    /// is missing, or the header is too short to hold the record size.
    /// </summary>
    internal static bool TryReadList(RifxList? list, out int count, out int recordSize, [MaybeNullWhen(false)] out RifxBlock ldat)
    {
        count = recordSize = 0;
        ldat = null;
        if (list?.FindByType("lhd3")?.GetBytes() is not { Length: >= 20 } lhd3 || list.FindByType("ldat") is not { } data)
            return false;
        count = ReadCount(lhd3);
        recordSize = BinaryPrimitives.ReadUInt16BigEndian(lhd3.AsSpan(18));
        ldat = data;
        return true;
    }

    /// <summary>
    /// Whether the header's full count and size words (u32 at 8 and 16, which <see cref="PutCounts"/> writes) hold
    /// exactly <paramref name="count"/> and <paramref name="recordSize"/>.
    /// </summary>
    internal static bool HoldsExactly(ReadOnlySpan<byte> lhd3, int count, int recordSize) =>
        BinaryPrimitives.ReadUInt32BigEndian(lhd3[8..]) == count && BinaryPrimitives.ReadUInt32BigEndian(lhd3[16..]) == recordSize;

    /// <summary>
    /// Sets a key list header's counts: word 2 the key count, word 3 the count in blocks of four (at least one),
    /// word 4 the record size, words 5 and 7 the capacity, a multiple of four (EffectCraft's put_key_counts, read
    /// back by After Effects with 3, 5 and 20 keys; every list of the corpus has 2 or 3 keys, 1, 4 and 4).
    /// </summary>
    internal static void PutCounts(Span<byte> lhd3, int count, int recordSize)
    {
        var blocks = Math.Max(1, (count + 3) / 4);
        var capacity = Math.Max(2, blocks * 4);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3[8..], (uint)count);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3[12..], (uint)blocks);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3[16..], (uint)recordSize);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3[20..], (uint)capacity);
        BinaryPrimitives.WriteUInt32BigEndian(lhd3[28..], (uint)capacity);
    }

    /// <summary>
    /// The static value a property goes back to from its one key: the key's stored values, bits as they are, then
    /// the zeros of the rest of the template.
    /// </summary>
    internal static byte[] StaticValue(KeyRecordLayout layout, int dimensions, ReadOnlySpan<byte> record)
    {
        var cdat = new byte[(layout == KeyRecordLayout.Plain ? 5 : 3) * dimensions * 8];
        record.Slice(ValueOffset(layout), dimensions * 8).CopyTo(cdat);
        return cdat;
    }

    /// <summary>Sets the header bytes and switch that tell an animated record from a static one.</summary>
    internal static void MarkAnimated(RifxList tdbs, bool animated, KeyRecordLayout layout)
    {
        var tdb4 = tdbs.FindByType("tdb4")!;
        var header = tdb4.GetBytes().ToArray();
        header[5] = (byte)(animated ? header[5] & ~1 : header[5] | 1);
        header[68] = (byte)(animated ? 1 : 0);
        header[79] = (byte)(!animated && layout != KeyRecordLayout.Plain ? 1 : 0);
        tdb4.SetBytes(header);

        // An animated record of the corpus has tdsb 1, as After Effects writes a property it animates; After Effects
        // recomputes the flag on load, so a record made static keeps it.
        if (animated)
            MarkWritten(tdbs);
    }

    /// <summary>
    /// Clears bit 1 of <c>tdsb</c> byte 3, which marks a record still at its default (tdsb 3) as written (tdsb 1), as
    /// After Effects saves a property it animates, gives an expression or changes from its default: every record with
    /// an expression of a private set of 128 projects has it clear (8,914), and so does every static effect value that
    /// differs from its definition's default (5,485).
    /// </summary>
    /// <returns>True when the record was marked as at its default.</returns>
    internal static bool MarkWritten(RifxList tdbs) => SetDefaultMark(tdbs, atDefault: false);

    /// <summary>Marks a record as at its default again: the inverse of <see cref="MarkWritten"/>.</summary>
    internal static void MarkDefault(RifxList tdbs) => SetDefaultMark(tdbs, atDefault: true);

    private static bool SetDefaultMark(RifxList tdbs, bool atDefault)
    {
        if (tdbs.FindByType("tdsb") is not { } tdsb || tdsb.GetBytes() is not { Length: >= 4 } flags
            || ((flags[3] & 2) != 0) == atDefault)
            return false;
        var marked = flags.ToArray();
        marked[3] = (byte)(atDefault ? marked[3] | 2 : marked[3] & ~2);
        tdsb.SetBytes(marked);
        return true;
    }
}
