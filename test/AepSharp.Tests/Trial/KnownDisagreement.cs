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

    /// <summary>The disagreements that excuse <paramref name="host"/>'s readings: every one is EffectCraft's.</summary>
    public static IReadOnlyList<KnownDisagreement> For(string host) => host == "effectcraft" ? LoadAll() : [];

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

    /// <summary>
    /// The lines one side holds more often than the other, each as many times as it is extra: the baseline is a
    /// multiset, so a mismatch that now occurs twice where it occurred once is a change.
    /// </summary>
    public static (IReadOnlyList<string> Added, IReadOnlyList<string> Removed) Differences(IReadOnlyList<string> lines, IReadOnlyList<string> baseline)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var line in lines) counts[line] = counts.GetValueOrDefault(line) + 1;
        foreach (var line in baseline) counts[line] = counts.GetValueOrDefault(line) - 1;
        var ordered = counts.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
        return (ordered.Where(x => x.Value > 0).SelectMany(x => Enumerable.Repeat(x.Key, x.Value)).ToList(),
                ordered.Where(x => x.Value < 0).SelectMany(x => Enumerable.Repeat(x.Key, -x.Value)).ToList());
    }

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
