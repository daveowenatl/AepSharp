namespace AepSharp.Tests;

public class DumpTests
{
    [Fact]
    public void SampleDumpParses()
    {
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        var layer = dump.Comps[0].Layers[0];
        Assert.Equal("Expression Controls", layer.Name);
        Assert.Equal(new[] { 100.0 }, layer.Prop("ADBE Transform Group/ADBE Opacity").Value);
        Assert.Equal(new[] { 0.0 }, layer.Prop("ADBE Effect Parade/#1/ADBE Checkbox Control-0001").Value);
    }

    // A non-finite number is written as null (JSON has no NaN): it reads back as NaN, and the rest of the dump still parses.
    [Fact]
    public void ANonFiniteNumberStillParses()
    {
        var json = File.ReadAllText(Fixture("trial/sample-dump.json"));
        var i = json.IndexOf("\"value\":[100]", StringComparison.Ordinal);
        var dump = TrialDump.Parse(json[..i] + "\"value\":[null]" + json[(i + "\"value\":[100]".Length)..]);
        var value = Assert.Single(dump.Comps.SelectMany(c => c.Layers).SelectMany(l => l.Props).First(p => p.Value is [var v] && double.IsNaN(v)).Value!);
        Assert.True(double.IsNaN(value));
        Assert.Equal("Expression Controls", dump.Comps[0].Layers[0].Name);
    }

    // A NaN is written back as null, the form dump.jsx uses, so an archive with one is written and read again.
    [Fact]
    public void ANonFiniteNumberRoundTrips()
    {
        var json = File.ReadAllText(Fixture("trial/sample-dump.json"));
        var i = json.IndexOf("\"value\":[100]", StringComparison.Ordinal);
        var dump = TrialDump.Parse(json[..i] + "\"value\":[null]" + json[(i + "\"value\":[100]".Length)..]);
        var again = TrialDump.Parse(dump.ToJson());
        Assert.Contains(again.Comps.SelectMany(c => c.Layers).SelectMany(l => l.Props), p => p.Value is [var v] && double.IsNaN(v));
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void EffectCraftDumpsAFixtureWithItsLosses()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), []);
        Assert.Contains(dump.Losses, l => l.Contains("ADBE Point3D Control"));
        Assert.Equal(7, dump.Comps[0].Layers[0].Props.Count(p => p.Path.StartsWith("ADBE Effect Parade/#") && p.Path.Count(c => c == '/') == 1));
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void HeaderCarriesAWindowsPathIntact() =>
        Assert.Equal(@"C:\new\file.aep", EffectCraftCli.RunScript(
            TrialDumpRunner.Header("effectcraft", @"C:\new\file.aep", null, []) + "writeLn(TRIAL.input);", TimeSpan.FromSeconds(60)).Trim());

    [Fact]
    public void ParseOutputWithoutADumpLineNamesTheOutput()
    {
        var e = Assert.Throws<InvalidOperationException>(() => TrialDumpRunner.ParseOutput("hello\nworld"));
        Assert.Contains("last 20 lines", e.Message);
        Assert.Contains("world", e.Message);
    }

    // After Effects throws reading a text document's fill when it has none; one text layer must not stop the dump.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void ATextReadThatThrowsIsRecordedOnItsLayer()
    {
        const string fillThrows = "Object.defineProperty(TextDocument.prototype, 'fillColor', "
            + "{ get: function () { throw new Error('no fill'); }, configurable: true });\n";
        var dump = TrialDumpRunner.RunInEffectCraft(CorpusFile("text.aep"), [], prelude: fillThrows);
        var layer = dump.Comps.SelectMany(c => c.Layers).First(l => l.Text is not null);
        Assert.Contains("no fill", layer.Error);
        Assert.NotEmpty(layer.Text!.String);
        Assert.NotEmpty(layer.Props);
    }

    // One property that throws on access (After Effects can) is recorded on its layer; the rest of the project is dumped.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void APropertyThatThrowsIsRecordedOnItsLayer()
    {
        const string throwing = "(function (orig) { PropertyGroup.prototype.property = function (i) {"
            + " if (this.matchName === 'ADBE Transform Group' && i === 2) throw new Error('property boom');"
            + " return orig.apply(this, arguments); }; })(PropertyGroup.prototype.property);\n";
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], prelude: throwing);
        var layer = dump.Comps[0].Layers[0];
        Assert.Contains("property boom", layer.Error);
        Assert.Contains(layer.Props, p => p.Path.StartsWith("ADBE Effect Parade/#", StringComparison.Ordinal));
        Assert.All(dump.Comps, c => Assert.NotEmpty(c.Layers));
    }

    // After Effects numbers PropertyType 6812-6814, EffectCraft 6212-6214: the dump reads the host's own enum, so a
    // selector (an indexed group REPEATABLE doesn't list) is addressed by index on either host.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void IndexedGroupsAreFoundByTheHostsOwnPropertyTypes()
    {
        const string afterEffectsNumbers = "PropertyType = { PROPERTY: 6812, INDEXED_GROUP: 6813, NAMED_GROUP: 6814 };\n"
            + "(function (d) { Object.defineProperty(PropertyBase.prototype, 'propertyType', { configurable: true,"
            + " get: function () { var t = d.get.call(this); return t >= 6212 && t <= 6214 ? t + 600 : t; } }); })"
            + "(Object.getOwnPropertyDescriptor(PropertyBase.prototype, 'propertyType'));\n";
        var dump = TrialDumpRunner.RunInEffectCraft(CorpusFile("text.aep"), [], prelude: afterEffectsNumbers);
        var layer = dump.Comps.Single(c => c.Name == "114-text-animator-opacity").Layers[0];
        Assert.Contains(layer.Props, p => p.Path.Contains("/ADBE Text Selectors/#1/", StringComparison.Ordinal));
    }

    // An import report whose loss has no details (another EffectCraft build) is recorded, not fatal.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void ALossWithoutDetailsStillDumps()
    {
        const string odd = "(function (run) { app.run = function (id) { var r = run.apply(app, arguments);"
            + " if (id === 'file.importAep' && r && r.report && r.report.losses) r.report.losses.push({ kind: 'odd' }); return r; }; })(app.run);\n";
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], prelude: odd);
        Assert.NotEmpty(dump.Comps);
        Assert.Contains(dump.Losses, l => l.Contains("no details", StringComparison.Ordinal));
    }

    // A detail that isn't text (another build) is listed as text, so the dump still parses.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void ALossDetailOfAnotherShapeStillParses()
    {
        const string odd = "(function (run) { app.run = function (id) { var r = run.apply(app, arguments);"
            + " if (id === 'file.importAep' && r && r.report && r.report.losses) r.report.losses.push({ details: [{ code: 7 }] }); return r; }; })(app.run);\n";
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], prelude: odd);
        Assert.Contains(dump.Losses, l => l.Contains("another shape", StringComparison.Ordinal) && l.Contains("7", StringComparison.Ordinal));
    }

    private static string DumpScript(string host, string? output, string prelude) =>
        TrialDumpRunner.Header(host, Path.GetFullPath(Fixture("Property-01.aep")), output, []) + prelude
        + File.ReadAllText(Path.Combine("trial", "dump.jsx"));

    // In After Effects a failed open must stop the dump, not walk whichever project was already open.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AFailedOpenStopsTheDump()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            EffectCraftCli.RunScript(DumpScript("aftereffects", null, "app.open = function () { return null; };\n"), TimeSpan.FromSeconds(60)));
        Assert.Contains("did not open", e.Message);
    }

    // After Effects reports a failed write by returning false (EffectCraft throws instead, so a prelude plays After
    // Effects): the dump must fail, naming the path, not end as if it had written.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void AFailedOutputWriteFails()
    {
        var output = Path.Combine(Path.GetTempPath(), $"trial-dump-{Guid.NewGuid():N}.json");
        const string refusing = "File.prototype.open = function () { return false; };\n";
        var e = Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript(DumpScript("effectcraft", output, refusing), TimeSpan.FromSeconds(60)));
        Assert.Contains("could not write", e.Message);
        Assert.Contains(Path.GetFileName(output), e.Message);
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void DumpNeedsNoBuiltInJson()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], hideJson: true);
        Assert.Equal("Expression Controls", dump.Comps[0].Layers[0].Name);
    }

    // A property's dumped value is the stored one, before expressions: wiggle must not move it.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void TheDumpedValueIsBeforeExpressions()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(CorpusFile("keyframes.aep"), []);
        var layer = dump.Comps.Single(c => c.Name == "060-expr-opacity-wiggle").Layers[0];
        Assert.Equal(new[] { 100.0 }, layer.Prop("ADBE Transform Group/ADBE Opacity").Value);
    }

    [SkippableFact, Trait("Category", "EffectCraft")]
    public void EffectCraftSeparatesPreAndPostExpression()
    {
        // The first layer that stores an Opacity (a file keeps only non-default transform values; the fixtures have none).
        var project = AepProject.Open(CorpusFile("layers-comps.aep"));
        var comp = project.Items.Values.First(i => i.ItemType == ItemType.Composition
            && i.CompositionLayers.Any(l => l.FindTransformProperty("ADBE Opacity")?.Value is not null));
        var index = comp.CompositionLayers.ToList().FindIndex(l => l.FindTransformProperty("ADBE Opacity")?.Value is not null) + 1;
        var opacity = comp.CompositionLayers[index - 1].FindTransformProperty("ADBE Opacity")!;
        var percent = opacity.Value![0] * 100;
        opacity.SetExpression("value * 0.5");
        var path = Path.Combine(Path.GetTempPath(), $"trial-{Guid.NewGuid():N}.aep");
        project.Save(path);
        try
        {
            var dump = TrialDumpRunner.RunInEffectCraft(path,
            [
                new TrialSample(comp.Name, index, "ADBE Transform Group/ADBE Opacity", 0.5, TimeBasis.Layer, ExpressionMode.Pre),
                new TrialSample(comp.Name, index, "ADBE Transform Group/ADBE Opacity", 0.5, TimeBasis.Layer, ExpressionMode.Post),
            ]);
            Assert.Equal(percent, Assert.Single(dump.Samples[0].Value!), 6);
            Assert.Equal(percent * 0.5, Assert.Single(dump.Samples[1].Value!), 6);
        }
        finally { File.Delete(path); }
    }
}
