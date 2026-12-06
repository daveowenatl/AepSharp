using System.Text.Json;

namespace AepSharp.Tests;

/// <summary>What <c>scripts/trial/phase3-capability.jsx</c> reports for one op.</summary>
/// <param name="AddedLosses">The export's losses beyond the unedited export's: what the change cost.</param>
internal sealed record CapabilityResult(string Op, bool Ok, string? Error, IReadOnlyList<string> BaselineLosses, IReadOnlyList<string> ExportLosses,
    IReadOnlyList<string>? AddedLosses = null);

/// <summary>Runs one phase 3 op through EffectCraft and reads its <c>TRIALCAP</c> line.</summary>
internal static class Phase3Capability
{
    private const string Prefix = "TRIALCAP ";
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Makes <paramref name="op"/> on <paramref name="comp"/> (empty: the first) and its 1-based layer (0: none).</summary>
    /// <param name="prelude">Script run before the op: a test's stand-in for host behaviour.</param>
    public static CapabilityResult Run(string input, string output, string baseline, string op, string comp, int layer, string prelude = "")
    {
        var header = TrialDumpRunner.Header("effectcraft", Path.GetFullPath(input), output, [],
            new Dictionary<string, object?> { ["baseline"] = baseline, ["op"] = op, ["comp"] = comp, ["layer"] = layer });
        var stdout = EffectCraftCli.RunScript(header + prelude + File.ReadAllText(Path.Combine("trial", "phase3-capability.jsx")), TimeSpan.FromSeconds(180));
        var line = stdout.Split('\n').FirstOrDefault(l => l.StartsWith(Prefix, StringComparison.Ordinal))
            ?? throw new InvalidOperationException("no TRIALCAP line; last 20 lines:\n" + string.Join('\n', stdout.Split('\n').TakeLast(20)));
        return JsonSerializer.Deserialize<CapabilityResult>(line[Prefix.Length..], Options)!;
    }

    /// <summary>Whether the op failed only for <paramref name="limitation"/>: every loss it added names it.</summary>
    public static bool OnlyLimitation(CapabilityResult result, string limitation) =>
        !result.Ok && result.AddedLosses is { Count: > 0 } added && added.All(l => l.Contains(limitation, StringComparison.Ordinal));
}
