namespace AepSharp;

/// <summary>
/// An After Effects version as packed in a project's 32-bit version word (bit 31 first): bits 25-24 and
/// 21-19 the major, 18-15 the minor, 14-11 the bug-fix, 10-8 the stage, 7-0 the build. Per EffectCraft's
/// aep-format.md §1 "Versions": <c>0f110e02</c> is 26.2.1 build 2, which is what After Effects 2026
/// reports for itself; the down-saved copies read 25.6.0 and 24.6.0.
/// <para>
/// That layout is verified only for words whose undecoded bits are those of every sample (31-26
/// <c>000011</c>, 23-22 <c>00</c>), i.e. After Effects 24 to 26. Older projects pack the word
/// differently (a 2020-era file stores <c>0b0006eb</c>); for such a word <see cref="IsKnownLayout"/> is
/// false, the fields are 0, and only <see cref="Word"/> is meaningful.
/// </para>
/// </summary>
public readonly record struct AeVersion
{
    /// <summary>The packed word as stored.</summary>
    public uint Word { get; init; }

    /// <summary>False when the word does not match the verified layout; the fields are then 0.</summary>
    public bool IsKnownLayout { get; init; }

    public int Major { get; init; }
    public int Minor { get; init; }
    public int BugFix { get; init; }

    /// <summary>The release stage (6 in every sample).</summary>
    public int Stage { get; init; }

    public int Build { get; init; }

    private const uint FixedMask = 0xFCC0_0000;
    private const uint FixedBits = 0x0C00_0000;

    public static AeVersion Decode(uint word) => (word & FixedMask) != FixedBits
        ? new AeVersion { Word = word }
        : new AeVersion
        {
            Word = word,
            IsKnownLayout = true,
            Major = (int)((word >> 24 & 0x3) << 3 | word >> 19 & 0x7),
            Minor = (int)(word >> 15 & 0xF),
            BugFix = (int)(word >> 11 & 0xF),
            Stage = (int)(word >> 8 & 0x7),
            Build = (int)(word & 0xFF),
        };

    /// <summary>For example <c>26.2.1x2</c>, as After Effects writes its own version; the hex word when the layout is unknown.</summary>
    public override string ToString() => IsKnownLayout ? $"{Major}.{Minor}.{BugFix}x{Build}" : $"0x{Word:x8}";
}
