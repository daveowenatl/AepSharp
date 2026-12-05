namespace AepSharp.Tests;

/// <summary>
/// Essential Graphics tables. No committed fixture or corpus project has an Essential Graphics panel, so the panel's
/// controls are checked on a project named by <c>AEPSHARP_ESSENTIAL_AEP</c>, if set: what must hold for every
/// control of every panel, whatever the project.
/// </summary>
public class EssentialPropertyTests
{
    [Fact]
    public void ProjectsWithoutAPanelPublishNothing()
    {
        foreach (var file in Directory.GetFiles("data", "*.aep"))
            Assert.All(AepProject.Open(file).Items.Values, i => Assert.Empty(i.EssentialProperties));
    }

    [SkippableFact]
    public void EveryControlNamesALayerOfTheProjectAndDecodesForItsKind()
    {
        var path = Environment.GetEnvironmentVariable("AEPSHARP_ESSENTIAL_AEP");
        Skip.If(string.IsNullOrEmpty(path) || !File.Exists(path), "AEPSHARP_ESSENTIAL_AEP not set");
        var project = AepProject.Open(path);
        var panels = project.Items.Values.Where(i => i.EssentialProperties.Count > 0).ToList();
        Assert.NotEmpty(panels);
        var layers = project.Items.Values.SelectMany(i => i.CompositionLayers).ToList();

        foreach (var comp in panels)
            foreach (var control in comp.EssentialProperties)
            {
                Assert.NotEmpty(control.Name);
                Assert.Matches("^[0-9a-f-]{36}$", control.Guid);
                // The driven property may belong to a layer of a nested composition, not the panel's own.
                Assert.Contains(layers, l => l.Id == control.LayerId);
                switch (control.Kind)
                {
                    case EssentialPropertyKind.Slider:
                        Assert.Single(control.Value!);
                        Assert.NotNull(control.Default);
                        Assert.True(control.SliderMin <= control.SliderMax);
                        Assert.Equal("ADBE Effect Parade", control.Path[0].MatchName);
                        break;
                    case EssentialPropertyKind.Checkbox or EssentialPropertyKind.Dropdown:
                        Assert.Single(control.Value!);
                        Assert.Equal("ADBE Effect Parade", control.Path[0].MatchName);
                        break;
                    case EssentialPropertyKind.Color:
                        Assert.Equal(4, control.Value!.Count);
                        break;
                    case EssentialPropertyKind.Text:
                        Assert.Null(control.Value);
                        Assert.Equal(["ADBE Text Properties", "ADBE Text Document"], control.Path.Select(s => s.MatchName));
                        Assert.NotNull(control.FontName);
                        break;
                }
            }
    }
}
