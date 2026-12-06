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
            File.WriteAllLines(EffectCraftBaseline.SourcePath(), lines);
            return;
        }
        var baseline = EffectCraftBaseline.Load();
        Assert.Empty(lines.Except(baseline, StringComparer.Ordinal));   // new mismatches
        Assert.Empty(baseline.Except(lines, StringComparer.Ordinal));   // ones that no longer occur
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
