using System.Text.Json;
using Xunit.Abstractions;

namespace AepSharp.Tests;

/// <summary>How closely EffectCraft's script model matches the calls the trial probes make (R6, D7).</summary>
public class FidelityTests(ITestOutputHelper output)
{
    private static readonly string[] Calls =
        ["open", "walk", "valueAtTime-post", "valueAtTime-pre", "keyTime", "save", "render-frame", "write-file"];

    // Which calls work is the finding, so it isn't asserted; that each is reported, with its error when it fails, is.
    // In After Effects a failed open leaves another project open: no later probe may run on it, least of all save.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AFailedOpenRunsNoOtherProbe()
    {
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        var script = TrialDumpRunner.Header("aftereffects", Path.GetFullPath(CorpusFile("keyframes.aep")), saved, [])
            + "app.open = function () { return null; };\n" + File.ReadAllText(Path.Combine("trial", "fidelity.jsx"));
        var line = EffectCraftCli.RunScript(script, TimeSpan.FromSeconds(60)).Split('\n').Single(l => l.StartsWith("TRIALFIDELITY ", StringComparison.Ordinal));
        using var report = JsonDocument.Parse(line["TRIALFIDELITY ".Length..]);
        Assert.False(report.RootElement.GetProperty("open").GetProperty("ok").GetBoolean());
        foreach (var call in Calls.Skip(1))
        {
            var entry = report.RootElement.GetProperty(call);
            Assert.False(entry.GetProperty("ok").GetBoolean(), $"{call} ran after a failed open");
            Assert.Contains("open failed", entry.GetProperty("error").GetString());
        }
        Assert.False(File.Exists(saved + ".aep"));
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void FidelityReportCoversEveryCall()
    {
        var input = CorpusFile("keyframes.aep");
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        try
        {
            var script = TrialDumpRunner.Header("effectcraft", Path.GetFullPath(input), saved, [])
                + File.ReadAllText(Path.Combine("trial", "fidelity.jsx"));
            var stdout = EffectCraftCli.RunScript(script, TimeSpan.FromSeconds(180));
            var line = stdout.Split('\n').Single(l => l.StartsWith("TRIALFIDELITY ", StringComparison.Ordinal));
            using var report = JsonDocument.Parse(line["TRIALFIDELITY ".Length..]);
            foreach (var call in Calls)
            {
                Assert.True(report.RootElement.TryGetProperty(call, out var entry), $"no {call} in the report");
                var ok = entry.GetProperty("ok").GetBoolean();
                var error = entry.GetProperty("error");
                output.WriteLine($"{call}: {(ok ? "ok " + entry.GetProperty("value") : "fails: " + error)}");
                if (!ok) Assert.False(string.IsNullOrWhiteSpace(error.GetString()), $"{call} failed without an error");
            }
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(saved) + "*")) File.Delete(file);
        }
    }
}
