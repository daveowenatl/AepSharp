namespace AepSharp.Tests;

public class WholeFileTests
{
    // One EffectCraft run of every corpus file and every case, shared: the unused-entry check needs both.
    private static readonly Lazy<(IReadOnlyList<Mismatch> Files, IReadOnlyList<Mismatch> Cases)> Run = new(() =>
    {
        var known = KnownDisagreement.LoadAll();
        var files = Directory.GetFiles(CorpusFolder(), "*.aep").OrderBy(f => f).SelectMany(file =>
            TrialComparison.CompareWholeFile(Path.GetFileName(file), AepProject.Open(file), TrialDumpRunner.RunInEffectCraft(file, []), known))
            .ToList();
        var cases = TrialCatalogue.All.SelectMany(c =>
        {
            var project = AepProject.Open(CorpusFile(c.CorpusFile));
            c.Edit(project);
            var path = Path.Combine(Path.GetTempPath(), $"trial-{Guid.NewGuid():N}.aep");
            project.Save(path);
            try { return TrialComparison.CompareCase(c, TrialDumpRunner.RunInEffectCraft(path, TrialComparison.SamplesOf(c)), project); }
            finally { File.Delete(path); }
        }).ToList();
        return (files, cases);
    });

    private static void NeedHosts()
    {
        CorpusFolder();
        EffectCraftCli.Locate();
    }

    // One fact over every file, so an unset corpus skips cleanly. Every mismatch must be in the baseline exactly, and
    // every baseline line must still occur. AEPSHARP_TRIAL_REBASELINE=1 rewrites the baseline in scripts/trial instead.
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void UnchangedCorpusFilesMatchTheBaseline()
    {
        NeedHosts();
        var lines = Run.Value.Files.Select(m => m.ToString()).Order(StringComparer.Ordinal).ToList();
        if (Environment.GetEnvironmentVariable("AEPSHARP_TRIAL_REBASELINE") == "1")
        {
            // Rewriting the baseline checks nothing, so it never passes: review the diff, then run without the variable.
            File.WriteAllLines(EffectCraftBaseline.SourcePath(), lines);
            Assert.Fail($"rebaselined {lines.Count} lines to {EffectCraftBaseline.SourcePath()}; review the diff, then rerun without AEPSHARP_TRIAL_REBASELINE");
        }
        var (added, removed) = EffectCraftBaseline.Differences(lines, EffectCraftBaseline.Load());
        Assert.Empty(added);     // new mismatches, or ones that now occur more often
        Assert.Empty(removed);   // ones that no longer occur as often
    }

    // Every whole-file mismatch is explained by a known disagreement (a group or an exact entry).
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void EveryBaselineMismatchHasAReason()
    {
        NeedHosts();
        var known = KnownDisagreement.LoadAll();
        Assert.Empty(Run.Value.Files.Where(m => !known.Any(k => k.Matches(m))).Select(m => m.ToString()));
    }

    [Fact]
    public void AGroupEntrySuppressesNothing()
    {
        var group = new KnownDisagreement("Mask", null, "value", null, null, "r", "m");
        Assert.Single(TrialComparison.Suppress([MismatchAt("Mask", "1", "0.5")], [group]));
        Assert.True(group.Matches(MismatchAt("Mask", "1", "0.5")));
    }

    // An entry that matched nothing in the whole-file and case runs fails (R10, D11).
    [SkippableFact, Trait("Category", "EffectCraft")]
    public void EveryKnownDisagreementStillOccurs()
    {
        NeedHosts();
        Assert.Empty(TrialComparison.UnusedKnownDisagreements([.. Run.Value.Files, .. Run.Value.Cases], KnownDisagreement.LoadAll()));
    }

    [Fact]
    public void AnUnusedKnownDisagreementIsReported()
    {
        var used = new KnownDisagreement("^A$", null, "value", "1", "2", "r", "m");
        var unused = new KnownDisagreement("^B$", null, "value", "1", "2", "r", "m");
        Assert.Equal([unused], TrialComparison.UnusedKnownDisagreements([MismatchAt("A", "1", "2")], [used, unused]));
    }

    [Fact]
    public void AFileComparedWithItsOwnReadingHasNoMismatches()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var self = TrialComparison.SelfDump(project, new TrialCase("t/self", "Property-01.aep", "t", _ => { }, []));
        Assert.Empty(TrialComparison.CompareWholeFile("Property-01.aep", project, self, []));
    }

    private static (AepProject Project, TrialDump Self) SelfOfProperty01()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        return (project, TrialComparison.SelfDump(project, new TrialCase("t/self", "Property-01.aep", "t", _ => { }, [])));
    }

    // A reader regression that drops a whole composition must show, not shrink coverage (R11, D12).
    [Fact]
    public void ACompositionTheHostReadsButAepSharpDoesNotIsReported()
    {
        var (project, self) = SelfOfProperty01();
        var dump = self with { Comps = [.. self.Comps, self.Comps[0] with { Name = "Only in the host" }] };
        var mismatch = Assert.Single(TrialComparison.CompareWholeFile("Property-01.aep", project, dump, []));
        Assert.Equal(("Only in the host", "missing-in-aepsharp"), (mismatch.Comp, mismatch.Reason));
    }

    // A file the host imports with losses is still compared; each loss is one line, so a changed loss list shows.
    [Fact]
    public void EachLossIsReportedOnce()
    {
        var (project, self) = SelfOfProperty01();
        var found = TrialComparison.CompareWholeFile("Property-01.aep", project, self with { Losses = ["effect A", "effect B"] }, []);
        Assert.Equal(["\"effect A\"", "\"effect B\""], found.Where(m => m.Reason == "host-loss").Select(m => m.Actual));
    }

    // Property-01's first layer stores no Opacity; the sample dump reads After Effects' default, 100.
    private static TrialDump WithOpacity(double opacity)
    {
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        var layer = dump.Comps[0].Layers[0];
        var props = layer.Props.Select(p => p.Path == "ADBE Transform Group/ADBE Opacity" ? p with { Value = [opacity] } : p).ToList();
        return dump with { Comps = [dump.Comps[0] with { Layers = [layer with { Props = props }, .. dump.Comps[0].Layers.Skip(1)] }, .. dump.Comps.Skip(1)] };
    }

    [Fact]
    public void AValueTheHostReadsButAepSharpDoesNotIsReported()
    {
        var found = TrialComparison.CompareWholeFile("Property-01.aep", AepProject.Open(Fixture("Property-01.aep")), WithOpacity(50), []);
        Assert.Contains(found, m => m.Reason == "missing-in-aepsharp" && m.Path == "ADBE Transform Group/ADBE Opacity" && m.Actual == "[50]");
    }

    [Fact]
    public void ADefaultTheFileLeavesOutIsNotReported()
    {
        var found = TrialComparison.CompareWholeFile("Property-01.aep", AepProject.Open(Fixture("Property-01.aep")), WithOpacity(100), []);
        Assert.DoesNotContain(found, m => m.Path == "ADBE Transform Group/ADBE Opacity");
    }

    private static TrialDump WithLayerProps(TrialDump dump, Func<IReadOnlyList<DumpProp>, IReadOnlyList<DumpProp>> change)
    {
        var layer = dump.Comps[0].Layers[0];
        return dump with { Comps = [dump.Comps[0] with { Layers = [layer with { Props = change(layer.Props) }, .. dump.Comps[0].Layers.Skip(1)] }, .. dump.Comps.Skip(1)] };
    }

    private static IReadOnlyList<Mismatch> CompareWithSample(TrialDump dump) =>
        TrialComparison.CompareWholeFile("Property-01.aep", AepProject.Open(Fixture("Property-01.aep")), dump, []);

    // A default is only a default when nothing moves it: an animated or expression-driven property AepSharp drops shows.
    [Fact]
    public void AnAnimatedHostPropertyIsNotTakenForAnOmittedDefault()
    {
        var keyed = WithLayerProps(WithOpacity(100), props => props.Select(p => p.Path == "ADBE Transform Group/ADBE Opacity"
            ? p with { NumKeys = 2, Keys = [new DumpKey(0, [100]), new DumpKey(1, [0])] } : p).ToList());
        Assert.Contains(CompareWithSample(keyed), m => m.Reason == "missing-in-aepsharp" && m.Path == "ADBE Transform Group/ADBE Opacity");
        var expression = WithLayerProps(WithOpacity(100), props => props.Select(p => p.Path == "ADBE Transform Group/ADBE Opacity"
            ? p with { Expression = "wiggle(1, 50)", ExpressionEnabled = true } : p).ToList());
        Assert.Contains(CompareWithSample(expression), m => m.Reason == "missing-in-aepsharp" && m.Path == "ADBE Transform Group/ADBE Opacity");
    }

    // A text document carries its string in Text, not Value; one AepSharp doesn't read must still show (R11, D12).
    [Fact]
    public void AHostTextAepSharpLacksIsReported()
    {
        const string path = "ADBE Text Properties/ADBE Text Document";
        var dump = WithLayerProps(WithOpacity(100), props =>
            [.. props, new DumpProp(path, "ADBE Text Document", null, "Hello", 0, [], null, false, true, null)]);
        var mismatch = Assert.Single(CompareWithSample(dump), m => m.Path == path);
        Assert.Equal(("missing-in-aepsharp", "\"Hello\""), (mismatch.Reason, mismatch.Actual));
    }

    // A shape or mask path carries keys but no value: one AepSharp drops must still show (R11, D12).
    [Fact]
    public void AnAnimatedHostPropertyWithoutAValueAepSharpLacksIsReported()
    {
        const string path = "ADBE Mask Parade/#9/ADBE Mask Shape";
        var dump = WithLayerProps(WithOpacity(100), props =>
            [.. props, new DumpProp(path, "ADBE Mask Shape", null, null, 2, [new DumpKey(0, null), new DumpKey(1, null)], null, false, true, null)]);
        var mismatch = Assert.Single(CompareWithSample(dump), m => m.Path == path);
        Assert.Equal(("missing-in-aepsharp", "2 keys"), (mismatch.Reason, mismatch.Actual));
    }

    // A layer's marker count compares both ways, whatever the host's ADBE Marker property holds.
    [Fact]
    public void AMarkerCountTheHostReadsDifferentlyIsReported()
    {
        static TrialDump Markers(int count)
        {
            var dump = WithOpacity(100);
            var layer = dump.Comps[0].Layers[0];
            var markers = Enumerable.Range(0, count).Select(k => new DumpMarker(k, 0, "m")).ToList();
            return dump with { Comps = [dump.Comps[0] with { Layers = [layer with { Markers = markers }, .. dump.Comps[0].Layers.Skip(1)] }, .. dump.Comps.Skip(1)] };
        }
        Assert.DoesNotContain(CompareWithSample(Markers(0)), m => m.Path == "ADBE Marker");
        var mismatch = Assert.Single(CompareWithSample(Markers(1)), m => m.Path == "ADBE Marker");
        Assert.Equal(("marker-count", "0 markers", "1 markers"), (mismatch.Reason, mismatch.Expected, mismatch.Actual));
    }

    // Markers only AepSharp reads: the host's empty marker property (no keys, no value) must not hide them.
    [SkippableFact]
    public void MarkersTheHostLacksAreReported()
    {
        var project = AepProject.Open(CorpusFile("markers.aep"));
        var self = TrialComparison.SelfDump(project, new TrialCase("t/self", "markers.aep", "t", _ => { }, []));
        var none = self with
        {
            Comps = [.. self.Comps.Select(c => c with { Layers = [.. c.Layers.Select(l => l with
            {
                Markers = [],
                Props = [.. l.Props.Where(p => p.Path != "ADBE Marker"), new DumpProp("ADBE Marker", "ADBE Marker", null, null, 0, [], null, false, true, null)],
            })] })],
        };
        var expected = self.Comps.Sum(c => c.Layers.Count(l => l.Markers.Count > 0));
        Assert.True(expected > 0);
        Assert.Equal(expected, TrialComparison.CompareWholeFile("markers.aep", project, none, []).Count(m => m.Reason == "marker-count"));
    }

    // Only a failed text read fails a text-runs observation: dump.jsx records those as "text...: ", joined by "; ".
    [Fact]
    public void OnlyATextReadErrorFailsTheTextRuns()
    {
        Assert.True(TrialComparison.TextReadFailed("text fillColor: no fill"));
        Assert.True(TrialComparison.TextReadFailed("enabled: x; text run: boom"));
        Assert.True(TrialComparison.TextReadFailed("text: gone"));
        Assert.False(TrialComparison.TextReadFailed("ADBE Transform Group: the text layer said no"));
        Assert.False(TrialComparison.TextReadFailed("startTime: context lost"));
        Assert.False(TrialComparison.TextReadFailed(null));
    }

    // A host text counts as read only when AepSharp reads the text, not merely the property's keys.
    [Fact]
    public void KeysWithoutTheTextDoNotCoverAHostText()
    {
        var theirs = new DumpProp("ADBE Text Properties/ADBE Text Document", "ADBE Text Document", null, "Hello", 2, [], null, false, true, null);
        Assert.False(TrialComparison.Covers(theirs with { Text = null }, theirs));
        Assert.True(TrialComparison.Covers(theirs, theirs));
        var shape = new DumpProp("p", "p", null, null, 2, [], null, false, true, null);
        Assert.True(TrialComparison.Covers(shape, shape));
        Assert.False(TrialComparison.Covers(null, shape));
    }

    // An exact entry naming a file suppresses that file's mismatch only.
    [Fact]
    public void AFileScopedEntrySuppressesOnlyItsFile()
    {
        var known = new KnownDisagreement("Mask", "a.aep", "value", "1", "2", "r", "m");
        Assert.Empty(TrialComparison.Suppress([new Mismatch("a.aep", "Comp", 1, "Mask", "1", "2", "value")], [known]));
        Assert.Single(TrialComparison.Suppress([new Mismatch("b.aep", "Comp", 1, "Mask", "1", "2", "value")], [known]));
    }

    [Fact]
    public void KeyListsOfDifferentLengthAreAMismatchNotACrash()
    {
        var mine = new DumpProp("p", "p", null, null, 1, [new DumpKey(0, [1]), new DumpKey(1, [2])], null, false, true, null);
        var theirs = mine with { Keys = [new DumpKey(0, [1])] };
        Assert.Equal("key-count", Assert.Single(TrialComparison.CompareKeys(mine, theirs)).Reason);
    }

    [Fact]
    public void AHostKeyValueAepSharpLacksIsReported()
    {
        var mine = new DumpProp("p", "p", null, null, 1, [new DumpKey(0, null)], null, false, true, null);
        var theirs = mine with { Keys = [new DumpKey(0, [5])] };
        Assert.Equal("missing-in-aepsharp", Assert.Single(TrialComparison.CompareKeys(mine, theirs)).Reason);
    }

    // A read the host couldn't make is listed with its error, never taken for the default it fell back to.
    [Fact]
    public void HostReadErrorsAreReported()
    {
        var dump = WithLayerProps(WithOpacity(100), props => props.Select(p => p.Path == "ADBE Transform Group/ADBE Opacity" ? p with { Error = "enabled: boom" } : p).ToList());
        dump = dump with
        {
            Items = [dump.Items[0] with { Error = "solidColor: item boom" }, .. dump.Items.Skip(1)],
            Comps = [dump.Comps[0] with { Error = "markers: comp boom", Layers = [dump.Comps[0].Layers[0] with { Error = "text: layer boom" }, .. dump.Comps[0].Layers.Skip(1)] }, .. dump.Comps.Skip(1)],
        };
        var errors = CompareWithSample(dump).Where(m => m.Reason == "host-error").Select(m => m.Actual).ToList();
        Assert.Equal(4, errors.Count);
        Assert.All(["enabled: boom", "item boom", "comp boom", "layer boom"], e => Assert.Contains(errors, a => a.Contains(e)));
    }

    [Fact]
    public void TheBaselineCountsRepeatedLines()
    {
        var (added, removed) = EffectCraftBaseline.Differences(["a", "a", "b"], ["a", "b", "b"]);
        Assert.Equal(["a"], added);
        Assert.Equal(["b"], removed);
    }

    [Fact]
    public void AMismatchStaysOnOneLine() =>
        Assert.DoesNotContain('\n', new Mismatch("f.aep", "comp\nname", 1, "path\rpart", "e", "a", "value").ToString().Replace("\r", "\n"));

    // A layer parameter whose stored id names no layer is not "none".
    [SkippableFact]
    public void ADanglingLayerReferenceIsNotNone()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        TrialCatalogue.Effect(project, "220-fx-layercontrol-to-layer1", 2, "ADBE Layer Control-0001").LayerReferenceId = 999_999;
        var self = TrialComparison.SelfDump(project, new TrialCase("t/self", "effects.aep", "t", _ => { }, []));
        var prop = self.Comps.Single(c => c.Name == "220-fx-layercontrol-to-layer1").Layers[1].Prop("ADBE Effect Parade/#1/ADBE Layer Control-0001");
        Assert.NotEqual([0.0], prop.Value);
    }

    private static Mismatch MismatchAt(string path, string expected, string actual) =>
        new("file.aep", "Comp", 1, path, expected, actual, "value");

    // Same path, different actual value: not suppressed (R10, D11).
    [Fact]
    public void AKnownDisagreementSuppressesOnlyItsExactMismatch()
    {
        var known = new KnownDisagreement("Mask", null, "value", "1", "0.25", "r", "m");
        Assert.Single(TrialComparison.Suppress([MismatchAt("Mask", "1", "0.5")], [known]));
        Assert.Empty(TrialComparison.Suppress([MismatchAt("Mask", "1", "0.25")], [known]));
    }

    [Fact]
    public void EveryKnownDisagreementNamesItsReasonAndMeasurement() =>
        Assert.All(KnownDisagreement.LoadAll(), k =>
        {
            Assert.False(string.IsNullOrWhiteSpace(k.Reason));
            Assert.False(string.IsNullOrWhiteSpace(k.Measurement));
        });
}
