using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// Builds the value record (<c>tdmn</c> + <c>LIST tdbs</c>) After Effects writes for an effect parameter once it is
/// changed from its default. A parameter at its default has no record; its value is the one in its <c>pard</c>.
/// </summary>
/// <remarks>
/// Ported from EffectCraft's exporter (<c>crates/aep/src/export/synth.rs</c> and <c>fxsynth.rs</c>,
/// github.com/storytold/effectcraft, MIT OR Apache-2.0). Every static record of a parameter type has the same bytes
/// apart from the time scale (<c>tdb4@12</c>), a point's layer aspect (<c>tdb4@24</c>) and a slider's range
/// (<c>tdum</c> / <c>tduM</c>, repeating the <c>pard</c>'s slider range); the tests rebuild every static record of
/// the corpus and compare it with After Effects' bytes.
/// </remarks>
internal static class EffectValueRecord
{
    // tdb4 bytes 8..11, by parameter kind (EffectCraft's synth::class).
    private const uint NumberClass = 0xffff_ffff;
    private const uint ChoiceClass = 0x0001_0004;
    private const uint ColorClass = 0x0002_ffff;
    private const uint SpatialClass = 0xffff_ffff;

    // Bytes 59 and 60 are constant per kind over every record of the corpus (EffectCraft leaves them zero, which
    // After Effects accepts); writing them makes a built record byte for byte After Effects' own.
    private readonly record struct Spec(byte Dims, byte Spatial, uint Class, bool Limits, byte B59, byte B60);

    // The pard control type (byte 15) of the kinds a value can be set on.
    private static Spec? SpecOf(byte code) => code switch
    {
        1 => new Spec(1, 0, NumberClass, Limits: true, 4, 4),       // integer slider
        2 => new Spec(1, 0, NumberClass, Limits: true, 4, 6),       // fixed slider
        10 => new Spec(1, 0, NumberClass, Limits: true, 8, 9),      // float slider
        3 => new Spec(1, 0, NumberClass, Limits: false, 4, 6),      // angle
        4 or 7 => new Spec(1, 0, ChoiceClass, Limits: false, 4, 4), // checkbox, popup
        5 => new Spec(4, 1, ColorClass, Limits: false, 1, 1),       // colour (ARGB)
        6 => new Spec(2, 3, SpatialClass, Limits: false, 4, 6),     // 2D point
        _ => null,
    };

    /// <summary>The length of a <c>pard</c> as After Effects writes it: all 1,179 of the corpus, of 16 control types.</summary>
    internal const int PardLength = 148;

    /// <summary>True when a record can be built for a parameter of this <c>pard</c>: a whole one (a truncated pard
    /// would give a slider the range 0..0 and leave a popup's default unwritten) of a kind this library writes.</summary>
    internal static bool Supports(byte[] pard) => pard.Length >= PardLength && SpecOf(pard[15]) is not null;

    /// <summary>The number of components a parameter of this <c>pard</c> stores.</summary>
    internal static int Components(byte[] pard) => SpecOf(pard[15])?.Dims ?? 0;

    /// <summary>
    /// The record for the parameter <paramref name="matchName"/> with the definition <paramref name="pard"/>,
    /// holding a zero value: the <c>tdmn</c> naming it and the <c>LIST tdbs</c>.
    /// </summary>
    /// <param name="displayName">The parameter's name as the Effect Controls show it (its <c>tdsn</c>).</param>
    /// <param name="timeScale">The layer's time scale, as the effect's other records hold it (<c>tdb4@12</c>).</param>
    /// <param name="aspect">The layer's width over its height; written on a point's record only.</param>
    internal static (RifxBlock name, RifxBlock record) Create(string matchName, string displayName, byte[] pard, uint timeScale, double aspect)
    {
        var spec = SpecOf(pard.Length >= 16 ? pard[15] : (byte)0)
            ?? throw new InvalidOperationException($"'{matchName}': no value record for this kind of parameter");
        return Build(matchName, displayName, spec, timeScale, aspect, spec.Limits ? SliderRange(pard) : null);
    }

    // A mask's feather, opacity and expansion, in the order After Effects keeps them after the mask's path. After
    // Effects stores one only once it differs from its default: a record like a slider's, with the panel's range, as
    // EffectCraft's exporter (crates/aep/src/export/masks.rs) writes them. Bytes 59 and 60 are After Effects' own:
    // constant over every one of these records of the corpus and of a private set of 128 projects.
    // Low and High are the panel's range; PanelUnits is how many of its units one unit of the value is (opacity is
    // stored as a fraction and shown as a percent).
    private static readonly (string MatchName, double[] Default, Spec Spec, double Low, double High, double PanelUnits)[] MaskProperties =
    [
        ("ADBE Mask Feather", [0, 0], new Spec(2, 0, NumberClass, Limits: true, 4, 6), 0, 32000, 1),
        ("ADBE Mask Opacity", [1], new Spec(1, 0, NumberClass, Limits: true, 4, 6), 0, 100, 100),
        ("ADBE Mask Offset", [0], new Spec(1, 0, NumberClass, Limits: true, 8, 9), -32000, 32000, 1),
    ];

    /// <summary>A mask's properties in the order After Effects keeps them: its path, then those a record is built for.</summary>
    internal static readonly string[] MaskOrder = ["ADBE Mask Shape", .. MaskProperties.Select(m => m.MatchName)];

    /// <summary>The mask properties a record is built for, in order, each with a new copy of its default.</summary>
    internal static IEnumerable<(string MatchName, double[] Default)> MaskDefaults() =>
        MaskProperties.Select(m => (m.MatchName, m.Default.ToArray()));

    /// <summary>The number of components a mask property of this match name stores, or 0 when no record is built for it.</summary>
    internal static int MaskComponents(string matchName) => MaskSpec(matchName)?.Spec.Dims ?? 0;

    /// <summary>
    /// The range After Effects' panel allows a mask property of this match name, in the units of its value (opacity
    /// from 0 to 1), or null when no record is built for it.
    /// </summary>
    internal static (double Low, double High)? MaskValueRange(string matchName) =>
        MaskProperties.FirstOrDefault(m => m.MatchName == matchName) is { MatchName: not null } m
            ? (m.Low / m.PanelUnits, m.High / m.PanelUnits)
            : null;

    private static (Spec Spec, double Low, double High)? MaskSpec(string matchName) =>
        MaskProperties.FirstOrDefault(m => m.MatchName == matchName) is { MatchName: not null } m ? (m.Spec, m.Low, m.High) : null;

    /// <summary>
    /// The record of a mask's <paramref name="matchName"/> (feather, opacity or expansion), holding a zero value. A
    /// feather starts linked; <see cref="AepProperty"/> marks it unlinked when it is given two different values.
    /// </summary>
    internal static (RifxBlock name, RifxBlock record) CreateMask(string matchName, uint timeScale)
    {
        var (spec, low, high) = MaskSpec(matchName)
            ?? throw new InvalidOperationException($"'{matchName}': no value record for this mask property");
        return Build(matchName, "", spec, timeScale, 1, (low, high));
    }

    private static (RifxBlock name, RifxBlock record) Build(string matchName, string displayName, Spec spec, uint timeScale, double aspect, (double Low, double High)? limits)
    {
        var blocks = new List<RifxBlock>
        {
            Data("tdsb", [0, 0, 0, 1]),
            Data("tdsn", Utf8Chunk(displayName.Length == 0 ? AepProperty.DefaultNameMarker : displayName)),
            Data("tdb4", Tdb4(spec, timeScale, aspect)),
            Data("cdat", new byte[(spec.Spatial == 0 ? 40 : 24) * spec.Dims]),
        };
        if (limits is var (low, high))
        {
            blocks.Add(Data("tdum", Double(low)));
            blocks.Add(Data("tduM", Double(high)));
        }

        var name = new byte[40];
        Encoding.ASCII.GetBytes(matchName.AsSpan(0, Math.Min(39, matchName.Length)), name);
        var list = new RifxList { Identifier = "tdbs", Blocks = blocks };
        return (Data("tdmn", name), new RifxBlock { Type = "LIST", Data = list });
    }

    // The 124-byte property header (EffectCraft's synth::tdb4_layout, static form).
    private static byte[] Tdb4(Spec spec, uint timeScale, double aspect)
    {
        var b = new byte[124];
        b[0] = 0xdb;
        b[1] = 0x99;
        b[3] = spec.Dims;
        var byte5 = spec.Spatial switch { 0 => 0, 3 => 0x0e, _ => 0x06 };
        b[5] = (byte)(byte5 | 1);   // bit 0: static
        b[7] = spec.Spatial;
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(8), spec.Class);
        BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(12), timeScale);
        // 1e-4 on every kind but points, which hold another constant (all 28 point records of the corpus).
        BinaryPrimitives.WriteUInt64BigEndian(b.AsSpan(16), spec.Spatial == 3 ? 0x3D9B_7CDF_D9D7_BDBCUL : BitConverter.DoubleToUInt64Bits(1e-4));
        foreach (var at in new[] { 24, 32, 40, 48 })
            BinaryPrimitives.WriteDoubleBigEndian(b.AsSpan(at), 1.0);
        if (spec.Spatial == 3)
            BinaryPrimitives.WriteDoubleBigEndian(b.AsSpan(24), aspect);
        b[59] = spec.B59;
        b[60] = spec.B60;
        b[79] = (byte)(spec.Spatial != 0 ? 1 : 0);
        return b;
    }

    // A slider's range as its pard holds it: float f32 at 112 / 116; fixed (16.16) and integer i32 at 132 / 136.
    private static (double low, double high) SliderRange(byte[] pard)
    {
        return pard[15] switch
        {
            10 when pard.Length >= 120 => (BinaryPrimitives.ReadSingleBigEndian(pard.AsSpan(112)), BinaryPrimitives.ReadSingleBigEndian(pard.AsSpan(116))),
            2 when pard.Length >= 140 => (BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(132)) / 65536.0, BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(136)) / 65536.0),
            1 when pard.Length >= 140 => (BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(132)), BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(136))),
            _ => (0, 0),
        };
    }

    private static RifxBlock Data(string type, byte[] body) => new() { Type = type, Data = body, Size = (uint)body.Length };

    private static byte[] Double(double value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteDoubleBigEndian(bytes, value);
        return bytes;
    }

    // A nested Utf8 chunk (tdsn's body): the id, the length, the text and a pad to an even size.
    private static byte[] Utf8Chunk(string text)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var bytes = new byte[8 + body.Length + body.Length % 2];
        Encoding.ASCII.GetBytes("Utf8", bytes);
        BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(4), (uint)body.Length);
        body.CopyTo(bytes, 8);
        return bytes;
    }
}
