namespace AepSharp.Tests;

public class LayerSwitchEditTests
{
    // Turns every layer's video switch the other way, saves, and checks that one bit of one byte per layer changed,
    // that the file reads back with every switch turned, and that turning them back gives the file byte for byte.
    // Returns the number of layers.
    private static int FlipEveryVideoSwitch(string file)
    {
        var project = AepProject.Open(file);
        var original = Saved(project);
        var layers = Layers(project).ToList();
        var before = layers.Select(l => l.VideoEnabled).ToList();

        foreach (var layer in layers)
            layer.SetVideoEnabled(!layer.VideoEnabled);
        var flipped = Saved(project);

        Assert.Equal(original.Length, flipped.Length);
        var changed = Enumerable.Range(0, original.Length).Where(i => original[i] != flipped[i]).ToList();
        Assert.Equal(layers.Count, changed.Count);
        Assert.All(changed, i => Assert.Equal(1, original[i] ^ flipped[i]));
        Assert.Equal(before.Select(v => !v), Layers(AepProject.FromStream(new MemoryStream(flipped))).Select(l => l.VideoEnabled));

        foreach (var layer in layers)
            layer.SetVideoEnabled(!layer.VideoEnabled);
        Assert.Equal(original, Saved(project));
        return layers.Count;
    }

    [Fact]
    public void EveryFixtureLayersVideoSwitchTurnsAlone()
    {
        var layers = Directory.GetFiles("data", "*.aep").Sum(FlipEveryVideoSwitch);
        Assert.True(layers > 20, $"only {layers} layers");
    }

    [SkippableFact]
    public void EveryCorpusLayersVideoSwitchTurnsAlone()
    {
        var layers = Directory.GetFiles(CorpusFolder(), "*.aep").Sum(FlipEveryVideoSwitch);
        Assert.True(layers > 500, $"only {layers} layers");
    }

    // The same over a private set of projects saved by After Effects (a folder of .aep files), when it is given.
    [SkippableFact]
    public void EveryPrivateLayersVideoSwitchTurnsAlone()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_PRIVATE_AEP not set");
        Assert.True(Directory.GetFiles(folder, "*.aep").Sum(FlipEveryVideoSwitch) > 0);
    }

    // Setting the switch it already has changes nothing.
    [Fact]
    public void SettingTheSameSwitchChangesNothing()
    {
        var project = AepProject.Open(Fixture("Layer-01.aep"));
        var original = Saved(project);

        foreach (var layer in Layers(project))
            layer.SetVideoEnabled(layer.VideoEnabled);

        Assert.Equal(original, Saved(project));
    }

    // An odd-length header keeps the pad byte it was read with: the switch is changed in place, not by replacing the
    // body, which would write a zero pad (or add one where the list had none).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnOddHeaderKeepsItsPad(bool enabled)
    {
        var header = new Rifx.RifxBlock { Type = "ldta", Data = new byte[161], Size = 161, PadByte = 0xA5 };
        var layer = new AepLayer { HeaderBlock = header };

        layer.SetVideoEnabled(enabled);

        Assert.Equal((byte)0xA5, header.PadByte);
        Assert.Equal(161u, header.Size);
        Assert.Equal(enabled ? 1 : 0, header.GetBytes()[39]);
    }

    // A project read from the XML form takes the edit and is saved as a binary .aep.
    [SkippableFact]
    public void AnAepxLayersVideoSwitchTurns()
    {
        var project = AepProject.Open(CorpusFile("aepx-pair.aepx"));
        var layer = Layers(project).First();
        var enabled = layer.VideoEnabled;

        layer.SetVideoEnabled(!enabled);

        Assert.Equal(!enabled, Layers(Reopen(project)).First().VideoEnabled);
    }

    [Fact]
    public void ALayerWithoutAHeaderIsRefused()
    {
        var layer = new AepLayer { Name = "Built" };

        Assert.Throws<InvalidOperationException>(() => layer.SetVideoEnabled(true));
        Assert.False(layer.VideoEnabled);
    }
}
