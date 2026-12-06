using System.Text.Json;
using System.Text.RegularExpressions;

namespace AepSharp.Tests;

/// <summary>
/// A difference between AepSharp and EffectCraft that only After Effects can settle, listed in
/// <c>scripts/trial/known-disagreements.json</c>. It suppresses a mismatch only when the path matches
/// <see cref="PathPattern"/> (a regex), <see cref="File"/> (when set) equals the mismatch's file or case, and the
/// mismatch's reason, expected and actual values are exactly these; <see cref="Measurement"/> names the trial probe that
/// settles it (R10, D11).
/// </summary>
internal sealed record KnownDisagreement(string PathPattern, string? File, string MismatchReason, string Expected, string Actual,
    string Reason, string Measurement)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<KnownDisagreement> LoadAll() =>
        JsonSerializer.Deserialize<List<KnownDisagreement>>(
            System.IO.File.ReadAllText(Path.Combine("trial", "known-disagreements.json")), Options)!;

    public bool Matches(Mismatch m) =>
        Regex.IsMatch(m.Path, PathPattern)
        && (File is null || File == m.CaseOrFile)
        && MismatchReason == m.Reason && Expected == m.Expected && Actual == m.Actual;
}
