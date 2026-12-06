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

    [SkippableFact]
    public void EffectCraftDumpsAFixtureWithItsLosses()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), []);
        Assert.Contains(dump.Losses, l => l.Contains("ADBE Point3D Control"));
        Assert.Equal(7, dump.Comps[0].Layers[0].Props.Count(p => p.Path.StartsWith("ADBE Effect Parade/#") && p.Path.Count(c => c == '/') == 1));
    }

    [SkippableFact]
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
    [SkippableFact]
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

    [SkippableFact]
    public void DumpNeedsNoBuiltInJson()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], hideJson: true);
        Assert.Equal("Expression Controls", dump.Comps[0].Layers[0].Name);
    }

    // A property's dumped value is the stored one, before expressions: wiggle must not move it.
    [SkippableFact]
    public void TheDumpedValueIsBeforeExpressions()
    {
        var dump = TrialDumpRunner.RunInEffectCraft(CorpusFile("keyframes.aep"), []);
        var layer = dump.Comps.Single(c => c.Name == "060-expr-opacity-wiggle").Layers[0];
        Assert.Equal(new[] { 100.0 }, layer.Prop("ADBE Transform Group/ADBE Opacity").Value);
    }

    [SkippableFact]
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
