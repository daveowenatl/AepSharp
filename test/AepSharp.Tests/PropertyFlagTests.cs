using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>
/// The property flags (<c>tdsb</c>): byte 2 bit 3 says a Position's dimensions are separated; byte 3 bit 1 is the
/// Timeline's hidden flag, set on a property that does not apply to its layer (py-aep's TdsbChunk, checked against
/// After Effects' <c>dimensionsSeparated</c> and <c>canSetExpression</c> in py-aep's samples).
/// </summary>
public class PropertyFlagTests
{
    private static string Corpus(string file)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, file);
        Skip.If(path is null || !File.Exists(path), "AEPSHARP_CORPUS not set");
        return path!;
    }

    private static AepProject Reopen(AepProject project)
    {
        using var output = new MemoryStream();
        project.Save(output);
        return AepProject.FromStream(new MemoryStream(output.ToArray()));
    }

    private static AepLayer Layer(AepProject project, string composition, string layer) =>
        project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == composition)
            .CompositionLayers.Single(l => l.Name == layer);

    // An ambient or environment light's Position does not apply, so After Effects hides it (tdsb 3); it is not
    // separated, and holds [0, 0, -1333.33] (EffectCraft's aep-format.md 3.4).
    [SkippableTheory]
    [InlineData("702-light-ambient-int50-color", "A")]
    [InlineData("704-light-environment-default", "E")]
    public void AHiddenPositionIsNotSeparated(string composition, string name)
    {
        var layer = Layer(AepProject.Open(Corpus("3d.aep")), composition, name);

        Assert.Equal([0, 0, 0, 3], layer.FindTransformProperty("ADBE Position")!.ValueList!.FindByType("tdsb")!.GetBytes());
        Assert.False(layer.PositionDimensionsSeparated);
        Assert.NotNull(layer.Position);
        Assert.Equal(-1333.33, layer.Position![2], 2);
    }

    // A separated leader as After Effects stores it (py-aep's transform_separated: 00 00 08 03), and the same flags
    // without the separation bit.
    [SkippableTheory]
    [InlineData(new byte[] { 0, 0, 8, 3 }, true)]
    [InlineData(new byte[] { 0, 0, 8, 1 }, true)]
    [InlineData(new byte[] { 0, 0, 0, 3 }, false)]
    public void SeparationIsReadFromTheLockByte(byte[] flags, bool separated)
    {
        var project = AepProject.Open(Corpus("3d.aep"));
        Layer(project, "702-light-ambient-int50-color", "A").FindTransformProperty("ADBE Position")!.ValueList!
            .FindByType("tdsb")!.SetBytes(flags);

        var layer = Layer(Reopen(project), "702-light-ambient-int50-color", "A");

        Assert.Equal(separated, layer.PositionDimensionsSeparated);
        Assert.Equal(separated, layer.Position is null);
    }

    // A property's value container with the given flags, holding the static value [1, 2, 3] (or its first components).
    private static RifxList Tdbs(byte[] flags, int components = 3)
    {
        var tdb4 = new byte[124];
        tdb4[0] = 0xDB;
        tdb4[1] = 0x99;
        BinaryPrimitives.WriteUInt16BigEndian(tdb4.AsSpan(2), (ushort)components);
        var cdat = new byte[components * 8];
        for (var i = 0; i < components; i++)
            BinaryPrimitives.WriteDoubleBigEndian(cdat.AsSpan(i * 8), i + 1);
        return new RifxList
        {
            Identifier = "tdbs",
            Blocks =
            {
                new RifxBlock { Type = "tdsb", Size = 4, Data = flags },
                new RifxBlock { Type = "tdb4", Size = 124, Data = tdb4 },
                new RifxBlock { Type = "cdat", Size = (uint)cdat.Length, Data = cdat },
            },
        };
    }

    // The flags as After Effects writes them: 00 00 08 03 on the separated Position of py-aep's transform_separated
    // and keyframe_separated_dimensions (both read back as dimensionsSeparated), 00 00 00 01 on the unseparated one
    // of transform_unseparated, 00 00 00 03 on an ambient light's hidden Position. Only a Position is a leader.
    [Theory]
    [InlineData(new byte[] { 0, 0, 8, 3 }, "ADBE Position", true)]
    [InlineData(new byte[] { 0, 0, 8, 1 }, "ADBE Position", true)]
    [InlineData(new byte[] { 0, 0, 0, 1 }, "ADBE Position", false)]
    [InlineData(new byte[] { 0, 0, 0, 3 }, "ADBE Position", false)]
    [InlineData(new byte[] { 0, 0, 8, 3 }, "ADBE Anchor Point", false)]
    public void SeparationIsReadFromByte2Bit3(byte[] flags, string matchName, bool separated)
    {
        var property = AepProperty.ParseFromList(Tdbs(flags), matchName);

        Assert.Equal(separated, property.DimensionsSeparated);
        Assert.True(property.Enabled);
        Assert.Equal([1, 2, 3], property.Value);
    }

    // After Effects reads a separated Position from X/Y/Z Position, so its own value would save and change nothing.
    [Fact]
    public void ASeparatedPositionsValueIsNotSet()
    {
        var tdbs = Tdbs([0, 0, 8, 3]);
        var property = AepProperty.ParseFromList(tdbs, "ADBE Position");
        var stored = tdbs.FindByType("cdat")!.GetBytes().ToArray();

        var refused = Assert.Throws<InvalidOperationException>(() => property.SetValue(4, 5, 6));
        Assert.Throws<InvalidOperationException>(() => property.SetValue(double.NaN, 5, 6));

        Assert.Contains("separated", refused.Message);
        Assert.Equal(stored, tdbs.FindByType("cdat")!.GetBytes());
        Assert.Equal([1, 2, 3], property.Value);
    }

    [Fact]
    public void AnUnseparatedPositionsValueIsSet()
    {
        var property = AepProperty.ParseFromList(Tdbs([0, 0, 0, 1]), "ADBE Position");

        property.SetValue(4, 5, 6);

        Assert.Equal([4, 5, 6], property.Value);
    }

    // The keys of a separated Position, which After Effects ignores: neither their values nor their times are edited.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASeparatedPositionsKeysAreNotEdited(bool separated)
    {
        const int size = KeyframeDecoder.SpatialValueOffset + 3 * 2 * 8;
        var ldat = new RifxBlock { Type = "ldat", Data = new byte[2 * size], Size = 2 * size };
        var keys = Enumerable.Range(0, 2).Select(i =>
        {
            var key = AepKeyframe.Create(i, [0, 0, 0]);
            key.Locate(ldat, i * size);
            key.Layout = KeyRecordLayout.Point;
            return key;
        }).ToList();
        var property = new AepProperty
        {
            MatchName = "ADBE Position",
            DimensionsSeparated = separated,
            Dimensions = 3,
            IsSpatial = true,
            ValueList = new RifxList { Identifier = "tdbs" },
            Keyframes = keys,
            KeyframeCount = 2,
        };
        var stored = ldat.GetBytes().ToArray();

        void SetValue() => keys[0].SetValue(1, 2, 3);
        void SetTime() => keys[1].SetTime(0.5);

        if (separated)
        {
            Assert.Throws<InvalidOperationException>(SetValue);
            Assert.Throws<InvalidOperationException>(SetTime);
            Assert.Equal(stored, ldat.GetBytes());
        }
        else
        {
            SetValue();
            SetTime();
            Assert.Equal([1, 2, 3], keys[0].Value);
            Assert.Equal(0.5, keys[1].Time);
        }
    }

    // A layer's Transform group: Position with the given flags (none: left at its default, so not stored), then
    // X and Y Position.
    private static AepProperty Transform(byte[]? positionFlags, string group = "ADBE Transform Group")
    {
        static RifxBlock Name(string matchName)
        {
            var bytes = new byte[40];
            System.Text.Encoding.ASCII.GetBytes(matchName).CopyTo(bytes, 0);
            return new RifxBlock { Type = "tdmn", Size = 40, Data = bytes };
        }
        static RifxBlock Holding(RifxList list) => new() { Type = "LIST", Data = list };

        var tdgp = new RifxList { Identifier = "tdgp" };
        if (positionFlags is not null)
            tdgp.Blocks.AddRange([Name("ADBE Position"), Holding(Tdbs(positionFlags))]);
        tdgp.Blocks.AddRange([
            Name("ADBE Position_0"), Holding(Tdbs([0, 0, 0, 1], 1)),
            Name("ADBE Position_1"), Holding(Tdbs([0, 0, 0, 1], 1)),
            Name("ADBE Group End"),
        ]);
        return AepProperty.ParseFromList(tdgp, group);
    }

    // After Effects reads X/Y/Z Position only while Position's dimensions are separated, and Position only while
    // they are not. A Position at its default is not stored, and a stored one says whether it is separated.
    [Theory]
    [InlineData(new byte[] { 0, 0, 8, 3 }, false)]
    [InlineData(new byte[] { 0, 0, 0, 1 }, true)]
    [InlineData(null, true)]
    public void XAndYPositionAreUsedOnlyWhilePositionIsSeparated(byte[]? positionFlags, bool followersIgnored)
    {
        var transform = Transform(positionFlags);

        Assert.All(transform.Properties.Where(p => p.MatchName.StartsWith("ADBE Position_")),
            follower => Assert.Equal(followersIgnored, follower.IsIgnored));
        if (transform.Properties.FirstOrDefault(p => p.MatchName == "ADBE Position") is { } position)
            Assert.Equal(!followersIgnored, position.IsIgnored);
    }

    // An edit to the X Position of a layer whose Position is not separated would save and change nothing.
    [Theory]
    [InlineData(new byte[] { 0, 0, 0, 1 })]
    [InlineData(null)]
    public void AnUnusedXPositionIsNotEdited(byte[]? positionFlags)
    {
        var x = Transform(positionFlags).Properties.Single(p => p.MatchName == "ADBE Position_0");
        var stored = x.ValueList!.FindByType("cdat")!.GetBytes().ToArray();

        var refused = Assert.Throws<InvalidOperationException>(() => x.SetValue(5));
        var keyRefused = Assert.Throws<InvalidOperationException>(() => x.AddKeyframe(0, 5));

        Assert.Contains("not separated", refused.Message);
        Assert.Contains("not separated", keyRefused.Message);
        Assert.Equal(stored, x.ValueList.FindByType("cdat")!.GetBytes());
        Assert.Same(x.ValueList.FindByType("cdat"), x.ValueList.Blocks[^1]);
    }

    // The keys of an X Position After Effects ignores: their values and times are not edited, nor are they removed.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnUnusedXPositionsKeysAreNotEdited(bool unused)
    {
        var size = KeyframeList.RecordSize(KeyRecordLayout.Plain, 1);
        var ldat = new RifxBlock { Type = "ldat", Data = new byte[2 * size], Size = (uint)(2 * size) };
        var keys = Enumerable.Range(0, 2).Select(i =>
        {
            var key = AepKeyframe.Create(i, [0]);
            key.Locate(ldat, i * size);
            key.Layout = KeyRecordLayout.Plain;
            return key;
        }).ToList();
        var x = new AepProperty
        {
            MatchName = "ADBE Position_0",
            UnusedFollower = unused,
            Dimensions = 1,
            ValueList = new RifxList { Identifier = "tdbs" },
            Keyframes = keys,
            KeyframeCount = 2,
        };
        var stored = ldat.GetBytes().ToArray();

        void SetValue() => keys[0].SetValue(5);
        void SetTime() => keys[1].SetTime(0.5);

        if (unused)
        {
            Assert.Contains("not separated", Assert.Throws<InvalidOperationException>(SetValue).Message);
            Assert.Contains("not separated", Assert.Throws<InvalidOperationException>(SetTime).Message);
            Assert.Contains("not separated", Assert.Throws<InvalidOperationException>(() => x.RemoveKeyframe(keys[0])).Message);
            Assert.Equal(stored, ldat.GetBytes());
            Assert.Equal(2, x.Keyframes.Count);
        }
        else
        {
            SetValue();
            SetTime();
            Assert.Equal([5], keys[0].Value);
            Assert.Equal(0.5, keys[1].Time);
        }
    }

    [Fact]
    public void TheXPositionOfASeparatedPositionIsEdited()
    {
        var x = Transform([0, 0, 8, 3]).Properties.Single(p => p.MatchName == "ADBE Position_0");

        x.SetValue(5);

        Assert.Equal([5], x.Value);
    }

    // Only a layer's Transform group holds X/Y/Z Position.
    [Fact]
    public void AnotherGroupsPropertiesAreNotTakenForXAndYPosition() =>
        Assert.All(Transform(null, "ADBE Effect Parade").Properties, p => Assert.False(p.IsIgnored));

    // SeparatedPosition reports X/Y/Z Position only while After Effects reads them: with Position separated. Not
    // separated, or with no Position stored, it reports none, though X and Y are stored (as 1 here).
    [Theory]
    [InlineData(new byte[] { 0, 0, 8, 3 }, true)]
    [InlineData(new byte[] { 0, 0, 0, 1 }, false)]
    [InlineData(null, false)]
    public void SeparatedPositionIsReportedOnlyWhileSeparated(byte[]? positionFlags, bool separated)
    {
        var layer = new AepLayer { Transform = Transform(positionFlags) };

        Assert.Equal(separated ? (1, 1, null) : (null, null, null), layer.SeparatedPosition);
    }

    // Every layer of the test data stores X and Y Position, and none is separated.
    [Fact]
    public void NoTestDataLayerReportsASeparatedPosition()
    {
        var layers = Directory.GetFiles("data", "*.aep").Select(AepProject.Open)
            .SelectMany(p => p.Items.Values.SelectMany(i => i.CompositionLayers)).ToList();

        Assert.Contains(layers, l => l.FindTransformProperty("ADBE Position_0")?.Value is { Count: > 0 });
        Assert.All(layers, l => Assert.Equal((null, null, null), l.SeparatedPosition));
    }
}
