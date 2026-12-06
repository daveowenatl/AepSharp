namespace AepSharp.Tests;

/// <summary>
/// Values outside the range After Effects allows a property are refused before anything is written.
/// </summary>
public class ValueRangeTests
{
    private static AepProperty Parameter(AepProject project, string matchName) =>
        Layers(project).SelectMany(l => l.Effects).SelectMany(Descendants).First(p => p.MatchName == matchName);

    private static AepProperty First(AepProject project, Func<AepProperty, bool> match) =>
        Layers(project).SelectMany(l => l.Effects).SelectMany(Descendants).First(match);

    // Refused, and nothing written.
    private static void AssertRefused<T>(AepProject project, Action edit) where T : Exception
    {
        var before = Saved(project);
        Assert.Throws<T>(edit);
        Assert.Equal(before, Saved(project));
    }

    [SkippableFact]
    public void ACheckboxTakesZeroOrOne()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var checkbox = First(project, p => p.Definition is not null && p.PropertyType == PropertyType.Boolean);

        AssertRefused<ArgumentOutOfRangeException>(project, () => checkbox.SetValue(0.5));
        AssertRefused<ArgumentOutOfRangeException>(project, () => checkbox.SetValue(2));
        AssertRefused<ArgumentOutOfRangeException>(project, () => checkbox.AddKeyframe(0, -1));
        checkbox.SetValue(1);
        Assert.Equal([1.0], checkbox.Value);
    }

    [SkippableFact]
    public void AColourTakesChannelsFromZeroTo255()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var colour = First(project, p => p.Definition is not null && p.PropertyType == PropertyType.Color);
        // As in a project of 8 or 16 bits per channel (this one has 32).
        colour.OverbrightColors = false;

        AssertRefused<ArgumentOutOfRangeException>(project, () => colour.SetValue(255, 256, 0, 0));
        AssertRefused<ArgumentOutOfRangeException>(project, () => colour.SetValue(255, 0, -1, 0));
        colour.SetValue(255, 0, 128, 255);
        Assert.Equal([255.0, 0, 128, 255], Parameter(Reopen(project), colour.MatchName).Value);
    }

    // A project of 32 bits per channel allows colours beyond white.
    [SkippableFact]
    public void AColourOfA32BitProjectTakesChannelsBeyond255()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var colour = First(project, p => p.Definition is not null && p.PropertyType == PropertyType.Color);
        Assert.Equal(BitsPerChannel.Bpc32, project.Depth);
        Assert.True(colour.OverbrightColors);

        AssertRefused<ArgumentOutOfRangeException>(project, () => colour.SetValue(255, -1, 0, 0));
        colour.SetValue(255, 400, 0, 0);
        Assert.Equal([255.0, 400, 0, 0], colour.Value);
    }

    [SkippableFact]
    public void APopupTakesAWholeItemNumberThatIsNotASeparator()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var channel = Parameter(project, "ADBE Invert-0001");
        var count = channel.SelectOptions.Count;
        var separator = channel.SelectOptions.ToList().IndexOf("(-") + 1;
        Assert.True(count > 1 && separator > 0);

        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(0));
        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(count + 1));
        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(1.5));
        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(separator));
        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.AddKeyframe(0, count + 1));
        channel.SetValue(count);
        Assert.Equal([(double)count], Parameter(Reopen(project), "ADBE Invert-0001").Value);
    }

    // A popup whose definition gives no item count is not checked against one.
    [SkippableFact]
    public void APopupWithoutAnItemCountIsNotCheckedAgainstOne()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var channel = Parameter(project, "ADBE Invert-0001");
        channel.Definition!.SetBytes(channel.Definition.GetBytes().AsSpan(0, 60).ToArray());
        channel.SelectOptions = [];

        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(1.5));
        AssertRefused<ArgumentOutOfRangeException>(project, () => channel.SetValue(0));
        channel.SetValue(40);
        Assert.Equal([40.0], channel.Value);
    }

    // The valid ranges EffectCraft's cases read back from After Effects: Gaussian Blur's Blurriness (a float slider)
    // 0 to 30,000; Fast Box Blur's Iterations (an integer slider) 1 to 50; Invert's Blend With Original (a fixed
    // slider, a percent) 0 to 100; Levels' Gamma 0 to 5, kept in the effect's data.
    [SkippableTheory]
    [InlineData("ADBE Gaussian Blur 2-0001", 0, 30000)]
    [InlineData("ADBE Box Blur2-0002", 1, 50)]
    [InlineData("ADBE Invert-0002", 0, 100)]
    [InlineData("ADBE Easy Levels2-0005", 0, 5)]
    public void ASliderTakesValuesInItsValidRange(string matchName, double min, double max)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var slider = Parameter(project, matchName);
        Assert.Equal((min, max), AepProperty.ValidRange(slider.Definition!.GetBytes()));

        AssertRefused<ArgumentOutOfRangeException>(project, () => slider.SetValue(min - 1));
        AssertRefused<ArgumentOutOfRangeException>(project, () => slider.SetValue(max + 1));
        // Levels' Gamma takes no keys at all.
        if (slider.DataSlot is null)
            AssertRefused<ArgumentOutOfRangeException>(project, () => slider.AddKeyframe(0, [max + 1]));
        slider.SetValue(max);
        Assert.Equal([max], Parameter(Reopen(project), matchName).Value);
    }

    // Exposure's Gamma Correction takes 0.1 to 10 (EffectCraft's case 389), its minimum stored as the f32 nearest 0.1,
    // which is a little more than 0.1.
    [SkippableFact]
    public void AFloatSlidersBoundIsComparedAtItsOwnPrecision()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var gamma = Parameter(project, "ADBE Exposure2-0005");
        Assert.Equal(((double)0.1f, 10.0), AepProperty.ValidRange(gamma.Definition!.GetBytes()));

        gamma.SetValue(0.1);
        gamma.SetValue(10);
        var refused = Assert.Throws<ArgumentOutOfRangeException>(() => gamma.SetValue(0.0999));
        Assert.Contains("from 0.1 to 10", refused.Message);
        Assert.Throws<ArgumentOutOfRangeException>(() => gamma.SetValue(10.001));
    }

    // Glow's A & B Midpoint, a fixed slider of a fraction: 0.01 to 0.99, stored in 16.16 as a little less and more.
    [SkippableFact]
    public void AFixedSlidersFractionalRangeIsChecked()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var midpoint = Parameter(project, "ADBE Glo2-0011");
        Assert.Equal((655 / 65536.0, 64881 / 65536.0), AepProperty.ValidRange(midpoint.Definition!.GetBytes()));

        AssertRefused<ArgumentOutOfRangeException>(project, () => midpoint.SetValue(0.005));
        AssertRefused<ArgumentOutOfRangeException>(project, () => midpoint.SetValue(0.995));
        midpoint.SetValue(0.01);
        midpoint.SetValue(0.99);
    }

    // A key's value is checked as the property's is: Tint's Amount to Tint, keyed, takes 0 to 100.
    [SkippableFact]
    public void AKeysValueIsCheckedAgainstTheRange()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        AepProperty Keyed(AepProject p) => Layers(p).SelectMany(l => l.Effects).SelectMany(e => e.Properties)
            .First(x => x.MatchName == "ADBE Tint-0003" && x.KeyframeCount > 0);
        var amount = Keyed(project);

        AssertRefused<ArgumentOutOfRangeException>(project, () => amount.Keyframes[0].SetValue(101));
        AssertRefused<ArgumentOutOfRangeException>(project, () => amount.Keyframes[0].SetValue(-1));
        amount.Keyframes[0].SetValue(100);
        Assert.Equal([100.0], Keyed(Reopen(project)).Keyframes[0].Value);
    }

    [SkippableFact]
    public void AnIntegerSliderTakesWholeNumbers()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var iterations = Parameter(project, "ADBE Box Blur2-0002");
        Assert.Equal(0x01, iterations.Definition!.GetBytes()[15]);

        AssertRefused<ArgumentOutOfRangeException>(project, () => iterations.SetValue(2.5));
        iterations.SetValue(4);
        Assert.Equal([4.0], Parameter(Reopen(project), "ADBE Box Blur2-0002").Value);
    }

    [SkippableFact]
    public void AMaskTakesThePanelsRange()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var mask = Layers(project).SelectMany(l => l.Masks).First();
        var feather = mask.Properties.Single(p => p.MatchName == "ADBE Mask Feather");
        var opacity = mask.Properties.Single(p => p.MatchName == "ADBE Mask Opacity");
        var expansion = mask.Properties.Single(p => p.MatchName == "ADBE Mask Offset");

        AssertRefused<ArgumentOutOfRangeException>(project, () => feather.SetValue(-1, 0));
        AssertRefused<ArgumentOutOfRangeException>(project, () => feather.SetValue(0, 32000.5));
        AssertRefused<ArgumentOutOfRangeException>(project, () => opacity.SetValue(1.01));
        AssertRefused<ArgumentOutOfRangeException>(project, () => expansion.SetValue(-32001));
        AssertRefused<ArgumentOutOfRangeException>(project, () => expansion.AddKeyframe(0, 32001));

        feather.SetValue(32000, 0);
        opacity.SetValue(0);
        expansion.SetValue(-32000);
        var reread = Layers(Reopen(project)).SelectMany(l => l.Masks).First();
        Assert.Equal([32000.0, 0], reread.Feather);
        Assert.Equal(0, reread.Opacity);
        Assert.Equal(-32000, reread.Expansion);
    }

    [SkippableFact]
    public void AKeysNewValueIsCheckedToo()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var feather = Layers(project).SelectMany(l => l.Masks).First().Properties.Single(p => p.MatchName == "ADBE Mask Feather");
        feather.AddKeyframe(0, 10, 10);
        var key = feather.Keyframes[0];

        AssertRefused<ArgumentOutOfRangeException>(project, () => key.SetValue(10, -10));
    }

    // Every value the corpus and the private set store, static or keyed, is within its range: a value passed back as
    // read is never refused.
    [SkippableFact]
    public void EveryStoredValueIsWithinItsRange()
    {
        var files = CorpusAndPrivateFiles();

        var checkedValues = 0;
        foreach (var file in files)
        {
            var project = AepProject.Open(file);
            var properties = Layers(project).SelectMany(l => l.Effects.SelectMany(Descendants).Concat(l.Masks.SelectMany(m => m.Properties)));
            foreach (var p in properties)
            {
                var values = p.Keyframes.Where(k => k.Value is not null).Select(k => k.Value!).ToList();
                if (p.ValueList is not null && p.KeyframeCount == 0 && p.Value is not null)
                    values.Add(p.Value);
                foreach (var value in values)
                    p.CheckRange(value.ToArray());
                checkedValues += values.Count;
            }
        }
        Assert.True(checkedValues > 100);
    }
}
