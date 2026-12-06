using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// The parameters After Effects keeps in an effect's arbitrary data rather than in value records of their own:
/// Levels' Input Black, Input White, Gamma, Output Black and Output White (of the RGB channel), and Hue/Saturation's
/// Master Hue, Master Saturation and Master Lightness. Their visible parameters never have a record; the values are in
/// the <c>aRbp</c> of the <c>LIST aRbs</c> that follows the data parameter's record (Levels' Histogram, Hue/
/// Saturation's Channel Range), which every instance of a private set of 128 projects and the EffectCraft corpus has
/// (24 of 24).
/// </summary>
/// <remarks>
/// Layouts from EffectCraft's <c>aep-format.md</c>, section 3.7 (github.com/storytold/effectcraft, MIT OR
/// Apache-2.0). Levels (108 bytes): <c>u32</c> <c>0x000f10a7</c>, <c>u32</c> 1, then five channels (RGB, Red, Green,
/// Blue, Alpha) of five <c>f32</c>: input black, input white, gamma, output black, output white; the RGB values are
/// verified against After Effects, the other channels only read from their defaults, so they are not exposed.
/// Hue/Saturation (180 bytes): <c>i32</c> master hue, saturation and lightness at 0, 4 and 8, then six colour ranges.
/// <para>
/// Only the layout every sample holds is bound: one <c>aRbp</c>, a data record without keys or an expression, the
/// visible parameter without a record of its own, and the effect's Channel (Channel Control) at RGB (Master), as in
/// every sample and in EffectCraft's verified cases. Anything else binds nothing, so the parameters stay refused rather
/// than edit one key of animated data, or a channel After Effects may not show.
/// </para>
/// </remarks>
internal static class EffectData
{
    private sealed record Layout(string ChannelParameter, string DataParameter, int Length, bool Whole, (string Parameter, int Offset)[] Slots);

    private static readonly Dictionary<string, Layout> Layouts = new()
    {
        ["ADBE Easy Levels2"] = new("ADBE Easy Levels2-0001", "ADBE Easy Levels2-0002", 108, Whole: false,
        [
            ("ADBE Easy Levels2-0003", 8), ("ADBE Easy Levels2-0004", 12), ("ADBE Easy Levels2-0005", 16),
            ("ADBE Easy Levels2-0006", 20), ("ADBE Easy Levels2-0007", 24),
        ]),
        ["ADBE HUE SATURATION"] = new("ADBE HUE SATURATION-0001", "ADBE HUE SATURATION-0003", 180, Whole: true,
        [
            ("ADBE HUE SATURATION-0004", 0), ("ADBE HUE SATURATION-0005", 4), ("ADBE HUE SATURATION-0006", 8),
        ]),
    };

    private const uint LevelsTag = 0x000f_10a7;

    /// <summary>True for a parameter whose value is kept in its effect's data.</summary>
    internal static bool IsKeptInData(string matchName) =>
        Layouts.Values.Any(l => l.Slots.Any(s => s.Parameter == matchName));

    /// <summary>
    /// Points the effect's kept parameters at its data and reads their values from it. A data block of another length
    /// (or a Levels block without its tag), animated data, or a Channel other than RGB (Master) binds nothing, and a
    /// parameter with a record of its own is not bound, so those parameters stay refused or keep their record.
    /// </summary>
    internal static void Bind(AepProperty effect, RifxList? values)
    {
        if (values is null || !Layouts.TryGetValue(effect.MatchName, out var layout) || Find(values, layout.DataParameter) is not { } data)
            return;
        var bytes = data.GetBytes();
        if (bytes.Length != layout.Length || (!layout.Whole && BinaryPrimitives.ReadUInt32BigEndian(bytes) != LevelsTag))
            return;
        // Without a record of its own the Channel is at its default, 1 (a popup whose effect borrows its definitions reads
        // no Value then).
        if (effect.PropertyList.FirstOrDefault(p => p.MatchName == layout.ChannelParameter) is { } channel
            && (channel.ValueList is not null || channel.MetadataList is not null)
            && (channel.KeyframeCount > 0 || channel.Expression is not null || channel.Value is not [1]))
            return;
        foreach (var (name, offset) in layout.Slots)
            if (effect.PropertyList.FirstOrDefault(p => p.MatchName == name) is { ValueList: null, MetadataList: null } parameter)
            {
                var slot = new Slot(data, offset, layout.Whole);
                parameter.DataSlot = slot;
                parameter.Value = [slot.Read()];
            }
    }

    // The aRbp of the LIST aRbs right after the data parameter's record (tdmn, LIST tdbs, LIST aRbs), when it is the only
    // one and the record has no keys (a LIST list) or expression (a Utf8): keyed data is one aRbp per key, which a static
    // write would edit only the first of.
    private static RifxBlock? Find(RifxList values, string dataParameter)
    {
        var blocks = values.Blocks;
        for (var i = 0; i + 2 < blocks.Count; i++)
            if (blocks[i].Type == "tdmn" && blocks[i].Data is byte[] name && Encoding.ASCII.GetString(name).TrimEnd('\0') == dataParameter)
                return blocks[i + 1].Data is RifxList { Identifier: "tdbs" } record && blocks[i + 2].Data is RifxList { Identifier: "aRbs" } aRbs
                    && record.SublistFind("list") is null && record.FindByType("Utf8") is null
                    && aRbs.Blocks.Where(b => b.Type == "aRbp").ToList() is [var only]
                    ? only
                    : null;
        return null;
    }

    /// <summary>One value in an effect's data: an <c>f32</c> (Levels) or an <c>i32</c> (Hue/Saturation).</summary>
    internal sealed class Slot(RifxBlock data, int offset, bool whole)
    {
        /// <summary>True when the value is stored as a whole number.</summary>
        internal bool Whole => whole;

        internal double Read()
        {
            var bytes = data.GetBytes().AsSpan(offset);
            return whole ? BinaryPrimitives.ReadInt32BigEndian(bytes) : BinaryPrimitives.ReadSingleBigEndian(bytes);
        }

        /// <summary>Refuses a value the slot cannot hold: not whole for an <c>i32</c>, or beyond its type's range.</summary>
        internal void Check(double value, string matchName)
        {
            if (whole && (value != Math.Floor(value) || value is < int.MinValue or > int.MaxValue))
                throw new ArgumentOutOfRangeException(nameof(value), $"'{matchName}' is kept as a whole number in its effect's data");
            if (!whole && float.IsInfinity((float)value))
                throw new ArgumentOutOfRangeException(nameof(value), $"'{matchName}' is kept as a 32-bit float in its effect's data");
        }

        // Written in place: the block keeps its length.
        internal void Write(double value)
        {
            var bytes = data.GetBytes();
            if (whole)
                BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(offset), (int)value);
            else
                BinaryPrimitives.WriteSingleBigEndian(bytes.AsSpan(offset), (float)value);
        }
    }
}
