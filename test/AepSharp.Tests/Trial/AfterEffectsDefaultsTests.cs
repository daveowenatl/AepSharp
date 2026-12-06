namespace AepSharp.Tests;

public class AfterEffectsDefaultsTests
{
    private static (AepProject Project, AepItem Comp, AepLayer Layer) Fixture01()
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var comp = project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == "Comp 01");
        return (project, comp, comp.CompositionLayers[0]);
    }

    [Theory]
    [InlineData("ADBE Transform Group/ADBE Opacity", new double[] { 100 }, true)]
    [InlineData("ADBE Transform Group/ADBE Opacity", new double[] { 50 }, false)]
    [InlineData("ADBE Transform Group/ADBE Position", new double[] { 960, 540, 0 }, true)]
    [InlineData("ADBE Transform Group/ADBE Anchor Point", new double[] { 0, 0, 0 }, true)]   // a null: its upper-left corner
    [InlineData("ADBE Transform Group/ADBE Anchor Point", new double[] { 960, 540, 0 }, false)]
    [InlineData("ADBE Root Vectors Group/#1/ADBE Vector Transform Group/ADBE Vector Scale", new double[] { 100, 100 }, true)]
    [InlineData("ADBE Root Vectors Group/#1/ADBE Vectors Group/#2/ADBE Vector Fill Opacity", new double[] { 100 }, true)]
    [InlineData("ADBE Root Vectors Group/#1/ADBE Vectors Group/#2/ADBE Vector Fill Opacity", new double[] { 40 }, false)]
    [InlineData("ADBE Effect Parade/#1/ADBE Vector Fill Opacity", new double[] { 100 }, false)]   // only under shape contents
    [InlineData("ADBE Root Vectors Group/#1/ADBE Vectors Group/#3/ADBE Vector Stroke Width", new double[] { 2 }, true)]
    [InlineData("ADBE Text Properties/ADBE Text Animators/#1/ADBE Text Selectors/#1/ADBE Text Percent End", new double[] { 100 }, true)]
    [InlineData("ADBE Text Properties/ADBE Text Animators/#1/ADBE Text Selectors/#1/ADBE Text Percent End", new double[] { 50 }, false)]
    public void OnlyAfterEffectsOwnDefaultIsAccepted(string path, double[] value, bool isDefault)
    {
        var (project, comp, layer) = Fixture01();
        Assert.Equal(isDefault, AfterEffectsDefaults.IsDefault(path, value, layer, project, comp));
    }

    // A layer with a sized source: its anchor defaults to the source's centre (218's solid is 1920x1080).
    [SkippableTheory]
    [InlineData(new double[] { 960, 540, 0 }, true)]
    [InlineData(new double[] { 540, 960, 0 }, false)]
    [InlineData(new double[] { 0, 0, 0 }, false)]
    public void AnAnchorDefaultsToItsSourcesCentre(double[] value, bool isDefault)
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var comp = TrialCatalogue.Comp(project, "218-fx-point-111-222");
        Assert.Equal(isDefault, AfterEffectsDefaults.IsDefault("ADBE Transform Group/ADBE Anchor Point", value, comp.CompositionLayers[0], project, comp));
    }
}
