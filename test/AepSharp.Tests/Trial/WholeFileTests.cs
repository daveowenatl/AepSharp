namespace AepSharp.Tests;

public class WholeFileTests
{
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
