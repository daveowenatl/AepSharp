using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// How a mask combines with the masks before it, as the <c>mkif</c> block codes it (u32 at 4; codes per
/// EffectCraft's aep-format.md §3.8, each verified against After Effects).
/// </summary>
public enum AepMaskMode
{
    None = 0,
    Add = 1,
    Subtract = 2,
    Intersect = 3,
    Lighten = 4,
    Darken = 5,
    Difference = 6,

    /// <summary>A code this library doesn't name; see <see cref="AepMask.ModeCode"/>.</summary>
    Unknown = 255,
}

/// <summary>
/// One mask of a layer: an <c>ADBE Mask Atom</c> of the layer's <c>ADBE Mask Parade</c>, with its
/// shape (<c>ADBE Mask Shape</c>), feather, opacity and expansion properties.
/// </summary>
public sealed class AepMask
{
    public string Name { get; internal set; } = "";

    public AepMaskMode Mode { get; internal set; } = AepMaskMode.Unknown;

    /// <summary>The raw mode code from <c>mkif</c>, kept for modes this library doesn't name.</summary>
    public uint ModeCode { get; internal set; }

    /// <summary>True when the mask is inverted (<c>mkif</c> byte 0).</summary>
    public bool Inverted { get; internal set; }

    /// <summary>
    /// The mask's id within its layer (<c>mkif</c> u32 at 8), assigned in creation order and kept when
    /// masks are reordered or deleted: what an effect's mask parameter stores to name it.
    /// </summary>
    public uint Id { get; internal set; }

    /// <summary>The mask's path; null when the shape property holds no static path.</summary>
    public AepPath? Path => Shape?.Path;

    /// <summary>The shape property itself (its expression and keyframe count, when any).</summary>
    public AepProperty? Shape => Find("ADBE Mask Shape");

    /// <summary>
    /// The mask's properties, as After Effects lists them under the mask: Mask Path (<c>ADBE Mask Shape</c>), Mask
    /// Feather (<c>ADBE Mask Feather</c>), Mask Opacity (<c>ADBE Mask Opacity</c>) and Mask Expansion
    /// (<c>ADBE Mask Offset</c>). Their values, keys and expressions are edited like any property's
    /// (<see cref="AepProperty.SetValue"/>, <see cref="AepProperty.AddKeyframe"/>), and <see cref="Feather"/>,
    /// <see cref="Opacity"/> and <see cref="Expansion"/> read them.
    /// </summary>
    public IReadOnlyList<AepProperty> Properties { get; internal set; } = Array.Empty<AepProperty>();

    /// <summary>Feather in pixels, horizontal and vertical; the static value of <c>ADBE Mask Feather</c>.</summary>
    public IReadOnlyList<double> Feather => Find("ADBE Mask Feather")?.Value is { Count: >= 2 } feather ? [feather[0], feather[1]] : [0, 0];

    /// <summary>Mask opacity as a fraction (1 = 100 %); the static value of <c>ADBE Mask Opacity</c>.</summary>
    public double Opacity => Find("ADBE Mask Opacity")?.Value is { Count: >= 1 } opacity ? opacity[0] : 1;

    /// <summary>Mask expansion in pixels (negative contracts); the static value of <c>ADBE Mask Offset</c>.</summary>
    public double Expansion => Find("ADBE Mask Offset")?.Value is { Count: >= 1 } expansion ? expansion[0] : 0;

    private AepProperty? Find(string matchName) => Properties.FirstOrDefault(p => p.MatchName == matchName);

    // The defaults of the feather, opacity and expansion a mask does not store: After Effects writes their records
    // only once they differ from the default, and SetValue, AddKeyframe and SetExpression add one.
    private static readonly (string MatchName, string Name, double[] Default)[] Defaults =
    [
        ("ADBE Mask Feather", "Mask Feather", [0, 0]),
        ("ADBE Mask Opacity", "Mask Opacity", [1]),
        ("ADBE Mask Offset", "Mask Expansion", [0]),
    ];

    // The stored properties, and in After Effects' order a property at its default for each one the mask lacks.
    private static List<AepProperty> WithDefaults(RifxList atom, IReadOnlyList<AepProperty> stored)
    {
        var properties = stored.ToList();
        foreach (var property in properties)
        {
            property.EffectValues = atom;
            property.EffectParameterOrder = EffectValueRecord.MaskOrder;
        }
        foreach (var (matchName, name, value) in Defaults)
        {
            if (properties.Any(p => p.MatchName == matchName))
                continue;
            var at = properties.FindIndex(p => IndexOf(p.MatchName) > IndexOf(matchName));
            properties.Insert(at < 0 ? properties.Count : at, new AepProperty
            {
                MatchName = matchName,
                Name = name,
                Value = value,
                Dimensions = value.Length,
                IsMaskDefault = true,
                EffectValues = atom,
                EffectParameterOrder = EffectValueRecord.MaskOrder,
            });
        }
        return properties;

        static int IndexOf(string matchName) => EffectValueRecord.MaskOrder.ToList().IndexOf(matchName) is var i and >= 0 ? i : int.MaxValue;
    }

    // The parade's tdgp holds, per mask: tdmn "ADBE Mask Atom", an mkif block, then the atom's
    // own tdgp with the shape, feather, opacity and expansion properties.
    internal static List<AepMask> ParseParade(RifxList paradeTdgp)
    {
        var masks = new List<AepMask>();
        AepMask? current = null;
        foreach (var block in paradeTdgp.Blocks)
        {
            if (block.Type == "tdmn" && block.ToAsciiString() == "ADBE Mask Atom")
            {
                current = new AepMask();
                masks.Add(current);
            }
            else if (current is not null && block.Type == "mkif")
            {
                var mkif = block.GetBytes();
                if (mkif.Length >= 1)
                    current.Inverted = mkif[0] != 0;
                if (mkif.Length >= 8)
                {
                    current.ModeCode = BinaryPrimitives.ReadUInt32BigEndian(mkif.AsSpan(4));
                    current.Mode = current.ModeCode <= (uint)AepMaskMode.Difference ? (AepMaskMode)current.ModeCode : AepMaskMode.Unknown;
                }
                if (mkif.Length >= 12)
                    current.Id = BinaryPrimitives.ReadUInt32BigEndian(mkif.AsSpan(8));
            }
            else if (current is not null && block.Type == "LIST" && block.Data is RifxList { Identifier: "tdgp" } atom)
            {
                if (AepProperty.UserName(atom.FindByType("tdsn")) is { } name)
                    current.Name = name;
                current.Properties = WithDefaults(atom, AepProperty.ParseFromList(atom, "ADBE Mask Atom").Properties);
                current = null;
            }
        }
        return masks;
    }
}
