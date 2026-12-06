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
        Assert.Empty(TrialComparison.CompareCase(TrialCatalogue.All.Single(x => x.Id == a.CaseId), a.Dump));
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
        var a = ArchivedResult.LoadAll().Single(x => x.CaseId == "expression/add-on-opacity");
        var c = TrialCatalogue.All.Single(x => x.Id == a.CaseId);
        var sample = a.Dump.Samples[0];
        var changed = a.Dump with { Samples = [sample with { Value = [26] }, .. a.Dump.Samples.Skip(1)] };
        var mismatch = Assert.Single(TrialComparison.CompareDumps(c, reference: a.Dump, actual: changed));
        Assert.Equal(("sample-pre", "[25]", "[26]"), (mismatch.Reason, mismatch.Expected, mismatch.Actual));
    }

    [Fact]
    public void ThereIsAnArchivedResult() => Assert.NotEmpty(ArchivedResult.LoadAll());
}
