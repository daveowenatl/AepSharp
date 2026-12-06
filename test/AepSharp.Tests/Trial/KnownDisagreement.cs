using System.Text.Json;
using System.Text.RegularExpressions;

namespace AepSharp.Tests;

/// <summary>
/// A difference between AepSharp and EffectCraft that only After Effects can settle, listed in
/// <c>scripts/trial/known-disagreements.json</c>; <see cref="Measurement"/> names the trial probe that settles it.
/// An exact entry (with <see cref="Expected"/> and <see cref="Actual"/>) suppresses a case mismatch only when the path
/// matches <see cref="PathPattern"/> (a regex), <see cref="File"/> (when set) equals the mismatch's file or case, and the
/// reason and both values are exactly these (R10, D11). A group entry (no values) suppresses nothing: it gives the reason
/// for the whole-file mismatches it matches, each of which is listed exactly in <c>effectcraft-baseline.txt</c>.
/// </summary>
internal sealed record KnownDisagreement(string PathPattern, string? File, string MismatchReason, string? Expected, string? Actual,
    string Reason, string Measurement)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<KnownDisagreement> LoadAll() =>
        JsonSerializer.Deserialize<List<KnownDisagreement>>(
            System.IO.File.ReadAllText(Path.Combine("trial", "known-disagreements.json")), Options)!;

    /// <summary>Whether this entry names its values; one that doesn't is a group, giving a reason only.</summary>
    public bool IsExact => Expected is not null && Actual is not null;

    public bool Matches(Mismatch m) =>
        Regex.IsMatch(m.Path, PathPattern)
        && (File is null || File == m.CaseOrFile)
        && MismatchReason == m.Reason
        && (Expected is null || Expected == m.Expected) && (Actual is null || Actual == m.Actual);
}

/// <summary>
/// The whole-file mismatches between AepSharp and EffectCraft, one exact line each (<see cref="Mismatch.ToString"/>),
/// in <c>scripts/trial/effectcraft-baseline.txt</c>. Generated: run the EffectCraft tests with
/// <c>AEPSHARP_TRIAL_REBASELINE=1</c>, then review the diff; every line needs a group in known-disagreements.json.
/// </summary>
internal static class EffectCraftBaseline
{
    public static IReadOnlyList<string> Load() =>
        System.IO.File.ReadAllLines(Path.Combine("trial", "effectcraft-baseline.txt")).Where(l => l.Length > 0).ToList();

    /// <summary>The baseline in the source tree, found by walking up from the test output.</summary>
    public static string SourcePath()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "scripts", "trial");
            if (Directory.Exists(candidate)) return Path.Combine(candidate, "effectcraft-baseline.txt");
        }
        throw new DirectoryNotFoundException("no scripts/trial above " + AppContext.BaseDirectory);
    }
}
