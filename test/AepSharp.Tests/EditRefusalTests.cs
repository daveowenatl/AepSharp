namespace AepSharp.Tests;

/// <summary>
/// The refusals every edit shares, judged in one place (<see cref="AepProperty.RefuseEdit"/>): an edit added later
/// cannot miss one, as a key's time once missed the reference refusal.
/// </summary>
public class EditRefusalTests
{
    private static (AepProject Project, AepLayer Owner, AepProperty Control) LayerControl()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var owner = Layers(project).Single(l => l.Effects.SelectMany(e => e.Properties).Any(IsLayerParameter));
        return (project, owner, owner.Effects.SelectMany(e => e.Properties).Single(IsLayerParameter));

        static bool IsLayerParameter(AepProperty p) => p.PropertyType == PropertyType.LayerSelect;
    }

    [Theory]
    [InlineData("Value")]
    [InlineData("Keys")]
    [InlineData("KeyValue")]
    [InlineData("KeyTime")]
    public void AReferenceRefusesEveryValueAndKeyEdit(string edit)
    {
        var (_, _, control) = LayerControl();
        var refused = Assert.Throws<InvalidOperationException>(() => control.RefuseEdit(Enum.Parse<AepProperty.Edit>(edit)));
        Assert.Contains("is a reference", refused.Message);
    }

    [Fact]
    public void AReferencesValueAndKeysCannotBeSet()
    {
        var (project, _, control) = LayerControl();
        var before = Saved(project);

        Assert.Throws<InvalidOperationException>(() => control.SetValue(1));
        Assert.Throws<InvalidOperationException>(() => control.AddKeyframe(0, 1));
        Assert.Equal(before, Saved(project));
    }

    // A layer parameter's choice is held by its value record; with keys it would be theirs, which this library does
    // not write. No file has such keys, so the test marks the parameter as keyed.
    [Fact]
    public void AKeyedLayerParameterRefusesALayer()
    {
        var (project, owner, control) = LayerControl();
        var before = Saved(project);
        control.KeyframeCount = 1;

        Assert.Contains("is animated", Assert.Throws<InvalidOperationException>(() => control.SetLayerReference(owner)).Message);
        Assert.Equal(before, Saved(project));
    }
}
