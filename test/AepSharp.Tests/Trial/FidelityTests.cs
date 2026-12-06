using System.Text.Json;
using Xunit.Abstractions;

namespace AepSharp.Tests;

/// <summary>How closely EffectCraft's script model matches the calls the trial probes make (R6, D7).</summary>
public class FidelityTests(ITestOutputHelper output)
{
    private static readonly string[] Calls =
        ["open", "walk", "valueAtTime-post", "valueAtTime-pre", "keyTime", "save", "render-frame", "write-file"];

    // After Effects writes the report to <output>.json; EffectCraft refuses file writes, so a run playing After Effects
    // stubs them out.
    private const string NoFileWrites = "File.prototype.open = File.prototype.write = File.prototype.close = function () { return true; };\n";

    // Which calls work is the finding, so it isn't asserted; that each is reported, with its error when it fails, is.
    // In After Effects a failed open leaves another project open: no later probe may run on it, least of all save.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AFailedOpenRunsNoOtherProbe()
    {
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        var script = TrialDumpRunner.Header("aftereffects", Path.GetFullPath(CorpusFile("keyframes.aep")), saved, [])
            + "app.open = function () { return null; };\n" + NoFileWrites + File.ReadAllText(Path.Combine("trial", "fidelity.jsx"));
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

    private static string FidelityScript(string host, string saved, string prelude) =>
        TrialDumpRunner.Header(host, Path.GetFullPath(CorpusFile("keyframes.aep")), saved, []) + prelude
        + File.ReadAllText(Path.Combine("trial", "fidelity.jsx"));

    // A project saved with queued jobs: the render probe renders its own frame only, and leaves the others as they were.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void TheRenderProbeRendersOnlyItsOwnItem()
    {
        const string queued = """
            (function (run) {
                app.run = function (id) {
                    var r = run.apply(app, arguments), i, p = app.project;
                    if (id === 'file.importAep') for (i = 1; i <= p.numItems; i++)
                        if (p.item(i) instanceof CompItem) { p.renderQueue.items.add(p.item(i)); break; }
                    return r;
                };
                var render = RenderQueue.prototype.render;
                RenderQueue.prototype.render = function () {
                    var n = 0, i; for (i = 1; i <= this.numItems; i++) if (this.item(i).render) n++;
                    writeLn('RENDERING ' + n);
                    return render.apply(this, arguments);
                };
                // The queue as the probe leaves it, once every probe has run.
                var w = writeLn;
                writeLn = function (t) {
                    if (String(t).indexOf('TRIALFIDELITY ') === 0) w('QUEUED ' + app.project.renderQueue.item(1).render + ' ' + app.project.renderQueue.numItems);
                    return w.apply(this, arguments);
                };
            })(app.run);

            """;
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        try
        {
            var stdout = EffectCraftCli.RunScript(FidelityScript("effectcraft", saved, queued), TimeSpan.FromSeconds(180));
            Assert.Contains("RENDERING 1", stdout);
            Assert.Contains("QUEUED true 1", stdout);   // the job is queued again, and the probe's own item is gone
            using var report = JsonDocument.Parse(stdout.Split('\n').Single(l => l.StartsWith("TRIALFIDELITY ", StringComparison.Ordinal))["TRIALFIDELITY ".Length..]);
            Assert.True(report.RootElement.GetProperty("render-frame").GetProperty("ok").GetBoolean(), report.RootElement.GetProperty("render-frame").ToString());
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(saved) + "*")) File.Delete(file);
        }
    }

    // A render that fails still leaves the queue as it was: the held job queued again, the probe's own item gone.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AFailedRenderStillRestoresTheQueue()
    {
        const string failing = """
            (function (run) {
                app.run = function (id) {
                    var r = run.apply(app, arguments), i, p = app.project;
                    if (id === 'file.importAep') for (i = 1; i <= p.numItems; i++)
                        if (p.item(i) instanceof CompItem) { p.renderQueue.items.add(p.item(i)); break; }
                    return r;
                };
                RenderQueue.prototype.render = function () { throw new Error('render boom'); };
                var w = writeLn;
                writeLn = function (t) {
                    if (String(t).indexOf('TRIALFIDELITY ') === 0) w('QUEUED ' + app.project.renderQueue.item(1).render + ' ' + app.project.renderQueue.numItems);
                    return w.apply(this, arguments);
                };
            })(app.run);

            """;
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        try
        {
            var stdout = EffectCraftCli.RunScript(FidelityScript("effectcraft", saved, failing), TimeSpan.FromSeconds(180));
            Assert.Contains("QUEUED true 1", stdout);
            using var report = JsonDocument.Parse(stdout.Split('\n').Single(l => l.StartsWith("TRIALFIDELITY ", StringComparison.Ordinal))["TRIALFIDELITY ".Length..]);
            Assert.Contains("render boom", report.RootElement.GetProperty("render-frame").GetProperty("error").GetString());
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(saved) + "*")) File.Delete(file);
        }
    }

    // Files left by an earlier run at the same output path never pass a save or a render that wrote nothing. EffectCraft
    // doesn't see files a script didn't make, so the prelude plays After Effects: the leftovers exist until removed.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void LeftoverFilesDoNotPassSaveOrRender()
    {
        const string writesNothing = """
            Project.prototype.save = function () { };
            RenderQueue.prototype.render = function () { };
            (function (d) {
                var left = {};
                left[TRIAL.output + '.aep'] = true;
                left[TRIAL.output + '_00000.png'] = true;
                Object.defineProperty(File.prototype, 'exists', { configurable: true,
                    get: function () { return left[this.fsName] === true || d.get.call(this); } });
                File.prototype.remove = function () { delete left[this.fsName]; return true; };
            })(Object.getOwnPropertyDescriptor(File.prototype, 'exists'));

            """;
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        try
        {
            var stdout = EffectCraftCli.RunScript(FidelityScript("effectcraft", saved, writesNothing), TimeSpan.FromSeconds(180));
            using var report = JsonDocument.Parse(stdout.Split('\n').Single(l => l.StartsWith("TRIALFIDELITY ", StringComparison.Ordinal))["TRIALFIDELITY ".Length..]);
            Assert.False(report.RootElement.GetProperty("save").GetProperty("ok").GetBoolean(), report.RootElement.GetProperty("save").ToString());
            Assert.False(report.RootElement.GetProperty("render-frame").GetProperty("ok").GetBoolean(), report.RootElement.GetProperty("render-frame").ToString());
        }
        finally
        {
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(saved) + "*")) File.Delete(file);
        }
    }

    // After Effects has no standard output: the report also goes to <output>.json, written and checked.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AfterEffectsWritesTheReportToAFile()
    {
        const string capture = "app.open = function () { return null; };\n"
            + "File.prototype.open = function () { return true; };\n"
            + "File.prototype.write = function (t) { writeLn('WROTE ' + this.fsName + ' ' + t); return true; };\n"
            + "File.prototype.close = function () { return true; };\n";
        var saved = Path.Combine(Path.GetTempPath(), $"trial-fidelity-{Guid.NewGuid():N}");
        var stdout = EffectCraftCli.RunScript(FidelityScript("aftereffects", saved, capture), TimeSpan.FromSeconds(60));
        var wrote = stdout.Split('\n').Single(l => l.StartsWith("WROTE ", StringComparison.Ordinal));
        Assert.Contains(Path.GetFileName(saved) + ".json {", wrote);
        Assert.Contains("\"open\":", wrote);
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
