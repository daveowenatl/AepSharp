using System.Security.Cryptography;
using Xunit.Abstractions;

namespace AepSharp.Tests;

public class ArchivedResultTests(ITestOutputHelper output)
{
    public static TheoryData<string> ArchivedIds() => new(ArchivedResult.LoadAll().Select(a => $"{a.Host}/{a.CaseId}"));

    // No corpus, no EffectCraft (R14, D15).
    [Theory, MemberData(nameof(ArchivedIds))]
    public void ArchivedResultMatchesItsCase(string key)
    {
        var a = ArchivedResult.LoadAll().Single(x => $"{x.Host}/{x.CaseId}" == key);
        Assert.Empty(TrialComparison.Suppress(TrialComparison.CompareCase(TrialCatalogue.All.Single(x => x.Id == a.CaseId), a.Dump),
            KnownDisagreement.For(a.Host)));
    }

    // The known disagreements are EffectCraft's: an After Effects reading gets none of their excuses.
    [Fact]
    public void KnownDisagreementsExcuseOnlyEffectCraft()
    {
        Assert.Equal(KnownDisagreement.LoadAll().Count, KnownDisagreement.For("effectcraft").Count);
        Assert.Empty(KnownDisagreement.For("aftereffects"));
    }

    // Needs the corpus, never EffectCraft: AepSharp's current reading still agrees with the archived host's (R3, D4).
    [SkippableTheory, MemberData(nameof(ArchivedIds))]
    public void ArchivedResultStillMatches(string key)
    {
        var a = ArchivedResult.LoadAll().Single(x => $"{x.Host}/{x.CaseId}" == key);
        var c = TrialCatalogue.All.Single(x => x.Id == a.CaseId);
        var project = AepProject.Open(CorpusFile(c.CorpusFile));
        c.Edit(project);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Saved(project)));
        if (hash != a.InputSha256) output.WriteLine($"{key}: input differs from the archived one ({a.InputSha256[..12]} → {hash[..12]})");
        Assert.Empty(TrialComparison.CompareDumps(c, reference: a.Dump, actual: TrialComparison.SelfDump(Reopen(project), c)));
    }

    // A changed reading is reported, exactly: edit the archived dump's observed Opacity.
    [Fact]
    public void ADumpThatReadsAnotherValueIsReported()
    {
        var a = Archived("expression/add-on-opacity");
        var c = TrialCatalogue.All.Single(x => x.Id == a.CaseId);
        var sample = a.Dump.Samples[0];
        var changed = a.Dump with { Samples = [sample with { Value = [26] }, .. a.Dump.Samples.Skip(1)] };
        var mismatch = Assert.Single(TrialComparison.CompareDumps(c, reference: a.Dump, actual: changed));
        Assert.Equal(("sample-pre", "[25]", "[26]"), (mismatch.Reason, mismatch.Expected, mismatch.Actual));
    }

    // An archive has no project to convert layer-time key times with, so the dump's own start and stretch do it.
    [Fact]
    public void AnArchivedKeyTimeIsConvertedWithTheDumpsOwnLayerTiming()
    {
        var a = Archived("expression/add-on-opacity");
        var comp = a.Dump.Comps[0];
        var layer = comp.Layers[0];
        const string path = "ADBE Transform Group/ADBE Opacity";
        // Starts at 1 s, stretched 200%: layer times 0.5 and 1 fall at composition times 2 and 3.
        var props = layer.Props.Select(p => p.Path == path
            ? p with { NumKeys = 2, Keys = [new DumpKey(2, [0]), new DumpKey(3, [100])] } : p).ToList();
        var dump = a.Dump with { Comps = [comp with { Layers = [layer with { StartTime = 1, Stretch = 200, Props = props }] }] };
        var c = new TrialCase("t/keys", "none.aep", "t", _ => { }, [new(comp.Name, layer.Index, path, ObservationKind.KeyTimes, [0.5, 1])]);
        Assert.Empty(TrialComparison.CompareCase(c, dump));
        var moved = new TrialCase("t/keys", "none.aep", "t", _ => { }, [new(comp.Name, layer.Index, path, ObservationKind.KeyTimes, [0.5, 1.25])]);
        Assert.Equal("key-times", Assert.Single(TrialComparison.CompareCase(moved, dump)).Reason);
    }

    // Fixtures are chosen by host and case: an After Effects archive of the same case must not make them ambiguous.
    private static ArchivedResult Archived(string caseId) =>
        ArchivedResult.LoadAll().Single(x => x.Host == "effectcraft" && x.CaseId == caseId);

    private static (TrialCase Case, TrialDump Dump) OpacityArchive()
    {
        var a = Archived("expression/add-on-opacity");
        return (TrialCatalogue.All.Single(x => x.Id == a.CaseId), a.Dump);
    }

    // A reference that failed to read a property gives no expectation: the fallback it recorded is not a reading.
    [Fact]
    public void AReferenceReadErrorIsNoExpectation()
    {
        var (c, dump) = OpacityArchive();
        var at = c.Observations.First(o => o.Kind == ObservationKind.Expression);
        var comp = dump.Comps.Single(x => x.Name == at.Comp);
        var layer = comp.Layers.Single(l => l.Index == at.Layer);
        var broken = dump with
        {
            Comps = [.. dump.Comps.Select(x => x != comp ? x : x with { Layers = [.. x.Layers.Select(l => l != layer ? l
                : l with { Props = [.. l.Props.Select(p => p.Path == at.Path ? p with { Error = "expression: boom" } : p)] })] })],
        };
        // Every reading of that property (its expression and whether it's on) loses its expectation; samples carry their own errors.
        var onPath = TrialComparison.CompareDumps(c, reference: broken, actual: dump).Where(m => m.Path == at.Path).ToList();
        Assert.Equal(c.Observations.Count(o => o.Path == at.Path && o.Comp == at.Comp && o.Layer == at.Layer && o.Kind != ObservationKind.SampleAt), onPath.Count);
        Assert.All(onPath, m => Assert.Equal(("reference-host-error", true), (m.Reason, m.Actual.Contains("boom"))));
    }

    // A layer whose source the reference failed to read gives no expectation: its null is the fallback, not a reading.
    [Fact]
    public void AReferenceSourceReadErrorIsNoExpectation()
    {
        var (_, dump) = OpacityArchive();
        var comp = dump.Comps[0];
        var layer = comp.Layers[0];
        var c = new TrialCase("t/source", "none.aep", "t", _ => { }, [new(comp.Name, layer.Index, "", ObservationKind.LayerSource, Text: "x.png")]);
        var broken = dump with { Comps = [comp with { Layers = [layer with { Source = null, Error = "source: boom" }] }] };
        var read = dump with { Comps = [comp with { Layers = [layer with { Source = "x.png" }] }] };
        var m = Assert.Single(TrialComparison.CompareDumps(c, reference: broken, actual: read));
        Assert.Equal(("reference-host-error", true), (m.Reason, m.Actual.Contains("boom")));
        var none = dump with { Comps = [comp with { Layers = [layer with { Source = null }] }] };
        Assert.Empty(TrialComparison.CompareDumps(c, reference: none, actual: none)); // a source that reads as none is a reading
    }

    // A sample read at another time, or in the other expression mode, is not the observation's sample.
    [Fact]
    public void ASampleTakenAtAnotherTimeOrModeIsReported()
    {
        var (c, dump) = OpacityArchive();
        var s = dump.Samples[0];
        var late = dump with { Samples = [s with { Time = s.Time + 1 }, .. dump.Samples.Skip(1)] };
        Assert.Contains(TrialComparison.CompareCase(c, late), m => m.Reason == "sample-time");
        var other = dump with { Samples = [s with { Mode = s.Mode == "pre" ? "post" : "pre" }, .. dump.Samples.Skip(1)] };
        Assert.Contains(TrialComparison.CompareCase(c, other), m => m.Reason == "sample-mode");
    }

    // A read the host couldn't make is never taken for the fallback value it recorded in its place.
    [Fact]
    public void AHostReadErrorFailsTheObservation()
    {
        var (c, dump) = OpacityArchive();
        var at = c.Observations.First(o => o.Kind == ObservationKind.Expression);
        var comp = dump.Comps.Single(x => x.Name == at.Comp);
        var layer = comp.Layers.Single(l => l.Index == at.Layer);
        var broken = dump with
        {
            Comps = [.. dump.Comps.Select(x => x != comp ? x : x with { Layers = [.. x.Layers.Select(l => l != layer ? l
                : l with { Props = [.. l.Props.Select(p => p.Path == at.Path ? p with { Error = "expression: boom" } : p)] })] })],
        };
        Assert.Contains(TrialComparison.CompareCase(c, broken), m => m.Reason == "host-error" && m.Actual.Contains("boom"));
    }

    [Fact]
    public void AMarkerWithoutADurationStillParses()
    {
        var json = """{"host":"h","version":"1","losses":[],"items":[],"samples":[],"comps":[{"name":"c","width":1,"height":1,"layers":[],"markers":[{"time":1,"duration":null,"comment":"x"}]}]}""";
        Assert.Equal("x", Assert.Single(Assert.Single(TrialDump.Parse(json).Comps).Markers).Comment);
    }

    // Two compositions with the sample's name: the sample can't be addressed, on either side of a comparison.
    [Fact]
    public void ASampleInARepeatedCompositionNameIsUnaddressable()
    {
        var (c, dump) = OpacityArchive();
        var twice = dump with { Comps = [.. dump.Comps, dump.Comps[0]] };
        // Every observation is on that composition, the samples included: each one is unaddressable.
        Assert.Equal(c.Observations.Count, TrialComparison.CompareCase(c, twice).Count(m => m.Reason == "unaddressable"));
        Assert.Contains(TrialComparison.CompareDumps(c, reference: twice, actual: dump), m => m.Reason == "reference-unaddressable");
    }

    [Fact]
    public void ThereIsAnArchivedResult() => Assert.NotEmpty(ArchivedResult.LoadAll());
}
