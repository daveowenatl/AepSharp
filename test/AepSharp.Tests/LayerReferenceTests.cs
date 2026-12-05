using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>Setting the layer a layer parameter names (a Layer Control, or an effect's layer such as Set Matte's).</summary>
public class LayerReferenceTests
{
    private static byte[] Saved(AepProject project)
    {
        using var stream = new MemoryStream();
        project.Save(stream);
        return stream.ToArray();
    }

    private static AepProject Reopen(AepProject project) => AepProject.FromStream(new MemoryStream(Saved(project)));

    // Every layer parameter with the composition it belongs to, in file order.
    private static List<(AepItem Composition, AepLayer Layer, AepProperty Parameter)> LayerParameters(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition)
            .SelectMany(c => c.CompositionLayers.SelectMany(l => l.Effects.SelectMany(e => e.Properties)
                .Where(p => p.PropertyType == PropertyType.LayerSelect).Select(p => (c, l, p))))
            .ToList();

    private static string? Corpus(string name)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, name);
        return path is not null && File.Exists(path) ? path : null;
    }

    [Fact]
    public void ALayerControlNamesAnotherLayerOrNone()
    {
        var project = AepProject.Open(Path.Combine("data", "Property-01.aep"));
        var original = Saved(project);
        var (composition, owner, control) = Assert.Single(LayerParameters(project));
        Assert.Equal(owner.Id, control.LayerReferenceId);
        var other = composition.CompositionLayers.First(l => l != owner);

        control.SetLayerReference(other);
        Assert.Equal(other.Id, control.LayerReferenceId);
        var (_, _, reread) = Assert.Single(LayerParameters(Reopen(project)));
        Assert.Equal(other.Id, reread.LayerReferenceId);

        control.SetLayerReference(null);
        Assert.Null(control.LayerReferenceId);
        Assert.Null(Assert.Single(LayerParameters(Reopen(project))).Parameter.LayerReferenceId);

        // Back to the owning layer, its default: the file After Effects wrote, byte for byte.
        control.SetLayerReference(owner);
        Assert.Equal(original, Saved(project));
    }

    [Fact]
    public void OnlyALayerOfTheSameCompositionAndOnlyALayerParameter()
    {
        var project = AepProject.Open(Path.Combine("data", "Property-01.aep"));
        var before = Saved(project);
        var (composition, owner, control) = Assert.Single(LayerParameters(project));
        var foreign = project.Items.Values.Where(i => i.ItemType == ItemType.Composition && i != composition)
            .SelectMany(c => c.CompositionLayers).FirstOrDefault()
            ?? AepProject.Open(Path.Combine("data", "Property-01.aep")).Items.Values
                .First(i => i.ItemType == ItemType.Composition).CompositionLayers[0];

        Assert.Throws<ArgumentException>(() => control.SetLayerReference(foreign));
        var unnumbered = composition.CompositionLayers.First(l => l != owner);
        var id = unnumbered.Id;
        unnumbered.Id = 0;
        Assert.Throws<ArgumentException>(() => control.SetLayerReference(unnumbered));
        unnumbered.Id = id;
        var slider = owner.Effects.SelectMany(e => e.Properties).First(p => p.PropertyType == PropertyType.OneD);
        Assert.Throws<InvalidOperationException>(() => slider.SetLayerReference(owner));
        Assert.Equal(owner.Id, control.LayerReferenceId);
        Assert.Equal(before, Saved(project));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AParameterWithoutAStoredReferenceIsRefused(bool removed)
    {
        var project = AepProject.Open(Path.Combine("data", "Property-01.aep"));
        var (_, owner, control) = Assert.Single(LayerParameters(project));
        var tdpi = control.ValueList!.FindByType("tdpi")!;
        if (removed)
            control.ValueList.Blocks.Remove(tdpi);
        else
            tdpi.SetBytes([0, 0]);
        var before = Saved(project);

        Assert.Throws<InvalidOperationException>(() => control.SetLayerReference(owner));
        Assert.Equal(before, Saved(project));
    }

    // After Effects stores the choice in the record's tdpi alone: effects.aep's three Layer Controls, set to their
    // own layer, another layer and None, hold the same record but for tdpi and the parameter's name. Every layer
    // parameter set to its own choice writes the file back unchanged, and a choice writes the layer's id, or 0.
    [SkippableFact]
    public void TheChoiceIsTheRecordsLayerIdAlone()
    {
        var path = Corpus("effects.aep");
        Skip.If(path is null, "AEPSHARP_CORPUS not set");
        var project = AepProject.Open(path);
        var original = Saved(project);
        var parameters = LayerParameters(project);

        foreach (var (composition, _, parameter) in parameters)
            parameter.SetLayerReference(composition.CompositionLayers.FirstOrDefault(l => l.Id == parameter.LayerReferenceId));
        Assert.Equal(original, Saved(project));

        var controls = parameters.Where(p => p.Parameter.MatchName.StartsWith("ADBE Layer Control")).ToList();
        Assert.Equal(["none", "other", "self"], controls.Select(c => c.Parameter.LayerReferenceId is null ? "none"
            : c.Parameter.LayerReferenceId == c.Layer.Id ? "self" : "other").Order());
        static IEnumerable<string> Record(AepProperty p) =>
            p.ValueList!.Blocks.Where(b => b.Type is not ("tdpi" or "tdsn")).Select(b => b.Type + Convert.ToHexString(b.GetBytes()));
        Assert.Single(controls.Select(c => string.Join(" ", Record(c.Parameter))).Distinct());

        foreach (var (composition, owner, control) in controls)
            foreach (var layer in new[] { owner, composition.CompositionLayers.FirstOrDefault(l => l != owner), null })
            {
                control.SetLayerReference(layer);
                var tdpi = control.ValueList!.FindByType("tdpi")!.GetBytes();
                Assert.Equal(layer?.Id ?? 0, System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(tdpi));
            }
    }
}
