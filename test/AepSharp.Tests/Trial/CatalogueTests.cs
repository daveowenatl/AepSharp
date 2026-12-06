namespace AepSharp.Tests;

public class CatalogueTests
{
    public static TheoryData<string> CaseIds() => new(TrialCatalogue.All.Select(c => c.Id));

    // No EffectCraft: AepSharp reads its own edit back as the case expects.
    [SkippableTheory, MemberData(nameof(CaseIds))]
    public void AepSharpReadsBackEachCase(string id)
    {
        var c = TrialCatalogue.All.Single(x => x.Id == id);
        var project = AepProject.Open(CorpusFile(c.CorpusFile));
        c.Edit(project);
        var reopened = Reopen(project);
        Assert.Empty(TrialComparison.CompareCase(c, TrialComparison.SelfDump(reopened, c), reopened));
    }

    [SkippableTheory, MemberData(nameof(CaseIds)), Trait("Category", "EffectCraft")]
    public void EffectCraftReadsBackEachCase(string id)
    {
        var c = TrialCatalogue.All.Single(x => x.Id == id);
        var project = AepProject.Open(CorpusFile(c.CorpusFile));
        c.Edit(project);
        var path = Path.Combine(Path.GetTempPath(), $"trial-{Guid.NewGuid():N}.aep");
        project.Save(path);
        try
        {
            var dump = TrialDumpRunner.RunInEffectCraft(path, TrialComparison.SamplesOf(c));
            Assert.Empty(TrialComparison.Suppress(TrialComparison.CompareCase(c, dump, project), KnownDisagreement.LoadAll()));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void APathMissingFromTheDumpIsAMismatchNotAPass()
    {
        var c = new TrialCase("t/absent", "x.aep", "t", _ => { },
            [new Observation("Comp 01", 1, "ADBE Transform Group/ADBE Nope", ObservationKind.Value, [1])]);
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        Assert.Equal("absent", Assert.Single(TrialComparison.CompareCase(c, dump)).Reason);
    }

    [Fact]
    public void AValueOutsideItsToleranceIsAMismatch()
    {
        var c = new TrialCase("t/value", "x.aep", "t", _ => { },
            [new Observation("Comp 01", 1, "ADBE Transform Group/ADBE Opacity", ObservationKind.Value, [99.9])]);
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        var mismatch = Assert.Single(TrialComparison.CompareCase(c, dump));
        Assert.Equal(("value", "[99.9]", "[100]"), (mismatch.Reason, mismatch.Expected, mismatch.Actual));
    }

    [Fact]
    public void CaseIdsAreUnique() =>
        Assert.Equal(TrialCatalogue.All.Count, TrialCatalogue.All.Select(c => c.Id).Distinct().Count());
}
