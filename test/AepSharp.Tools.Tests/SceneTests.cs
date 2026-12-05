using System.Buffers.Binary;
using System.Text.Json;
using AepSharp.Rifx;

namespace AepSharp.Tools.Tests;

// The scene exporter over layers built in memory: neither the test data nor the corpus holds a layer whose Position
// record is stored, separated or not, so its Transform group is built here as After Effects stores one.
public class SceneTests
{
    // A Transform group with Position (when its tdsb flags are given), X/Y/Z Position, the 3D-only Orientation
    // and X/Y Rotation, and Z Rotation (a 2D layer's Rotation). The flags' byte 2 bit 3
    // says Position is separated; each property holds 1 in each of its dimensions, or X/Y/Z Position no value at
    // all (as when After Effects keeps only keys).
    private static AepLayer Layer(byte[]? positionFlags, bool followerValues = true, bool threeD = false, LayerType? type = null)
    {
        static RifxBlock Name(string matchName)
        {
            var bytes = new byte[40];
            System.Text.Encoding.ASCII.GetBytes(matchName).CopyTo(bytes, 0);
            return new RifxBlock { Type = "tdmn", Size = 40, Data = bytes };
        }
        static RifxBlock Holding(RifxList list) => new() { Type = "LIST", Data = list };
        static RifxList Tdbs(byte[] flags, int components, bool value = true)
        {
            var tdb4 = new byte[124];
            tdb4[0] = 0xDB;
            tdb4[1] = 0x99;
            BinaryPrimitives.WriteUInt16BigEndian(tdb4.AsSpan(2), (ushort)components);
            var cdat = new byte[components * 8];
            for (var i = 0; i < components; i++)
                BinaryPrimitives.WriteDoubleBigEndian(cdat.AsSpan(i * 8), 1);
            var tdbs = new RifxList
            {
                Identifier = "tdbs",
                Blocks =
                {
                    new RifxBlock { Type = "tdsb", Size = 4, Data = flags },
                    new RifxBlock { Type = "tdb4", Size = 124, Data = tdb4 },
                },
            };
            if (value)
                tdbs.Blocks.Add(new RifxBlock { Type = "cdat", Size = (uint)cdat.Length, Data = cdat });
            return tdbs;
        }

        var tdgp = new RifxList { Identifier = "tdgp" };
        if (positionFlags is not null)
            tdgp.Blocks.AddRange([Name("ADBE Position"), Holding(Tdbs(positionFlags, 3))]);
        tdgp.Blocks.AddRange([
            Name("ADBE Position_0"), Holding(Tdbs([0, 0, 0, 1], 1, followerValues)),
            Name("ADBE Position_1"), Holding(Tdbs([0, 0, 0, 1], 1, followerValues)),
            Name("ADBE Position_2"), Holding(Tdbs([0, 0, 0, 1], 1, followerValues)),
            Name("ADBE Orientation"), Holding(Tdbs([0, 0, 0, 1], 3)),
            Name("ADBE Rotate X"), Holding(Tdbs([0, 0, 0, 1], 1)),
            Name("ADBE Rotate Y"), Holding(Tdbs([0, 0, 0, 1], 1)),
            Name("ADBE Rotate Z"), Holding(Tdbs([0, 0, 0, 1], 1)),
            Name("ADBE Group End"),
        ]);
        var layer = new AepLayer { Transform = AepProperty.ParseFromList(tdgp, "ADBE Transform Group"), ThreeDEnabled = threeD, LayerType = type };
        layer.MarkThreeDOnlyTransform();
        return layer;
    }

    private static readonly byte[] Separated = [0, 0, 8, 3];
    private static readonly byte[] NotSeparated = [0, 0, 0, 1];

    private static AepProperty Find(AepLayer layer, string matchName) => layer.FindTransformProperty(matchName)!;

    private static readonly AepItem Composition = new() { Width = 1920, Height = 1080 };

    [Fact]
    public void AStaticSeparatedPositionIsWrittenWhole() =>
        Assert.Equal([1, 1, 1], SceneCommand.SeparatedPosition(Composition, Layer(Separated))!);

    // An animated dimension has no static value: it is null, not the composition centre, and its keys are listed.
    [Theory]
    [InlineData("ADBE Position_0", null, 1.0, 1.0)]
    [InlineData("ADBE Position_1", 1.0, null, 1.0)]
    [InlineData("ADBE Position_2", 1.0, 1.0, null)]
    public void AnAnimatedDimensionOfASeparatedPositionIsNull(string animated, double? x, double? y, double? z)
    {
        var layer = Layer(Separated, threeD: true);
        Find(layer, animated).KeyframeCount = 2;

        Assert.Equal([x, y, z], SceneCommand.SeparatedPosition(Composition, layer)!);
        Assert.Equal([animated], SceneCommand.AnimatedTransform(layer).Select(p => p.MatchName));
    }

    // With no static value stored, an animated dimension still makes a position: the others take their defaults.
    [Fact]
    public void AnAnimatedDimensionWithNoStoredValuesStillMakesAPosition()
    {
        var layer = Layer(Separated, followerValues: false);
        Assert.Null(SceneCommand.SeparatedPosition(Composition, layer));

        Find(layer, "ADBE Position_0").KeyframeCount = 2;

        Assert.Equal([null, 540, 0], SceneCommand.SeparatedPosition(Composition, layer)!);
    }

    // Z keys on a 2D layer (left from when it was 3D) do not make z null: it keeps its stored value, or 0. With
    // nothing else stored, only the 3D layer's animated Z makes a position.
    [Theory]
    [InlineData(true, null)]
    [InlineData(false, 1.0)]
    public void ZIsAnimatedOnlyOnA3DLayer(bool threeD, double? z)
    {
        var layer = Layer(Separated, threeD: threeD);
        Find(layer, "ADBE Position_2").KeyframeCount = 2;
        Assert.Equal([1, 1, z], SceneCommand.SeparatedPosition(Composition, layer)!);

        var keysOnly = Layer(Separated, followerValues: false, threeD: threeD);
        Find(keysOnly, "ADBE Position_2").KeyframeCount = 2;
        if (threeD)
            Assert.Equal([960, 540, null], SceneCommand.SeparatedPosition(Composition, keysOnly)!);
        else
            Assert.Null(SceneCommand.SeparatedPosition(Composition, keysOnly));
    }

    // A 2D layer keeps Z Position, Orientation and X/Y Rotation, with their keys and expression, from when it was
    // 3D; After Effects ignores them, so they are listed only on a 3D layer.
    [Theory]
    [InlineData("ADBE Position_2", true)]
    [InlineData("ADBE Position_2", false)]
    [InlineData("ADBE Orientation", true)]
    [InlineData("ADBE Orientation", false)]
    [InlineData("ADBE Rotate X", true)]
    [InlineData("ADBE Rotate X", false)]
    [InlineData("ADBE Rotate Y", true)]
    [InlineData("ADBE Rotate Y", false)]
    public void A3DOnlyPropertyIsListedOnlyOnA3DLayer(string matchName, bool threeD) =>
        AssertListed(Layer(Separated, threeD: threeD), matchName, threeD);

    // A camera or light is 3D whatever its 3D switch says; Rotation (Z Rotation) and X/Y Position are a 2D
    // layer's own and stay listed.
    [Theory]
    [InlineData("ADBE Orientation", LayerType.Camera)]
    [InlineData("ADBE Rotate X", LayerType.Light)]
    [InlineData("ADBE Rotate Z", null)]
    [InlineData("ADBE Position_0", null)]
    [InlineData("ADBE Position_1", null)]
    public void ATransformPropertyAfterEffectsUsesOnTheLayerIsListed(string matchName, LayerType? type) =>
        AssertListed(Layer(Separated, type: type), matchName, listed: true);

    private static void AssertListed(AepLayer layer, string matchName, bool listed)
    {
        Find(layer, matchName).KeyframeCount = 2;
        Find(layer, matchName).Expression = "time";

        string[] expected = listed ? [matchName] : [];
        Assert.Equal(expected, SceneCommand.AnimatedTransform(layer).Select(p => p.MatchName));
        var json = JsonSerializer.Serialize(SceneCommand.Expressions(layer));
        Assert.Equal(expected.Select(m => $"ADBE Transform Group/{m}"),
            JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.GetProperty("Property").GetString()));
    }

    // A separated Position's own keys are ignored by After Effects, and so are X/Y Position's while it is not
    // separated: only the keys it plays are listed.
    [Theory]
    [InlineData(true, "ADBE Position_0")]
    [InlineData(false, "ADBE Position")]
    public void OnlyTheKeysAfterEffectsPlaysAreListed(bool separated, string listed)
    {
        var layer = Layer(separated ? Separated : NotSeparated);
        Find(layer, "ADBE Position").KeyframeCount = 2;
        Find(layer, "ADBE Position_0").KeyframeCount = 2;

        Assert.Equal([listed], SceneCommand.AnimatedTransform(layer).Select(p => p.MatchName));
    }

    // X/Y Position stored without a Position record: not separated, so ignored.
    [Fact]
    public void XAndYPositionWithoutAPositionAreNotListed()
    {
        var layer = Layer(null);
        Find(layer, "ADBE Position_0").KeyframeCount = 2;
        Find(layer, "ADBE Position_0").Expression = "time";

        Assert.Empty(SceneCommand.AnimatedTransform(layer));
        Assert.Empty(SceneCommand.Expressions(layer));
    }

    [Theory]
    [InlineData(true, "ADBE Transform Group/ADBE Position_0")]
    [InlineData(false, "ADBE Transform Group/ADBE Position")]
    public void OnlyTheExpressionsAfterEffectsEvaluatesAreListed(bool separated, string listed)
    {
        var layer = Layer(separated ? Separated : NotSeparated);
        Find(layer, "ADBE Position").Expression = "wiggle(1, 1)";
        Find(layer, "ADBE Position_0").Expression = "time";

        var json = JsonSerializer.Serialize(SceneCommand.Expressions(layer));

        Assert.Equal([listed], JsonDocument.Parse(json).RootElement.EnumerateArray().Select(e => e.GetProperty("Property").GetString()));
    }

    [Fact]
    public void TheSceneOfAProjectIsWritten()
    {
        var json = JsonDocument.Parse(SceneCommand.Render(AepProject.Open(Path.Combine("data", "Property-01.aep")), "Property-01.aep", bake: false));

        Assert.Equal("schemaVersion", json.RootElement.EnumerateObject().First().Name);
        Assert.Equal(2, json.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("Property-01.aep", json.RootElement.GetProperty("file").GetString());
        Assert.NotEmpty(json.RootElement.GetProperty("compositions").EnumerateArray().SelectMany(c => c.GetProperty("layers").EnumerateArray()));
    }
}
