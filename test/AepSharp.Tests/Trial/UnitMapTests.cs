namespace AepSharp.Tests;

public class UnitMapTests
{
    public static TheoryData<string, PropertyType, double[], double[]> Rules() => new()
    {
        { "ADBE Transform Group/ADBE Opacity", PropertyType.OneD, [1], [100] },
        { "ADBE Transform Group/ADBE Scale", PropertyType.ThreeD, [1, 0.5, 1], [100, 50, 100] },
        { "ADBE Mask Parade/#1/ADBE Mask Opacity", PropertyType.OneD, [0.5], [50] },
        { "ADBE Effect Parade/#1/ADBE Color Control-0001", PropertyType.Color, [255, 255, 0, 0], [1, 0, 0, 1] },
        { "ADBE Effect Parade/#1/ADBE Point Control-0001", PropertyType.TwoD, [0.5, 0.25], [960, 270] },
        { "ADBE Transform Group/ADBE Anchor Point", PropertyType.ThreeD, [960, 540, 0], [960, 540, 0] },
        { "ADBE Transform Group/ADBE Rotate Z", PropertyType.OneD, [45], [45] },
    };

    [Theory, MemberData(nameof(Rules))]
    public void StoredValuesMapToPanelUnits(string path, PropertyType type, double[] stored, double[] panel) =>
        Assert.Equal(panel, UnitMap.ToPanel(path, type, stored, 1920, 1080)!.Select(v => Math.Round(v, 9)));

    // The fixture's effect values against what EffectCraft read from the same file (data/trial/sample-dump.json).
    [Theory]
    [InlineData(2, "ADBE Effect Parade/#3/ADBE Point Control-0001")]
    [InlineData(4, "ADBE Effect Parade/#5/ADBE Color Control-0001")]
    public void FixtureEffectValuesMapToWhatEffectCraftReads(int effect, string path)
    {
        var project = AepProject.Open(Fixture("Property-01.aep"));
        var comp = project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == "Comp 01");
        var layer = comp.CompositionLayers[0];
        var property = layer.Effects[effect].Properties[0];
        var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
        Assert.Equal(dump.Comps[0].Layers[0].Prop(path).Value, UnitMap.ToPanel(property, path, layer, project, comp));
    }
}
