using System.Buffers.Binary;
using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>Adding and removing keyframes, which animates a static property or makes it static again.</summary>
public class KeyframeAddTests
{
    private static string Corpus(string file)
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var path = string.IsNullOrEmpty(folder) ? null : Path.Combine(folder, file);
        Skip.If(path is null || !File.Exists(path), "AEPSHARP_CORPUS not set");
        return path!;
    }

    private static byte[] Saved(AepProject project)
    {
        using var stream = new MemoryStream();
        project.Save(stream);
        return stream.ToArray();
    }

    private static AepProject Reopen(AepProject project) => AepProject.FromStream(new MemoryStream(Saved(project)));

    // Every property with a value record of every layer, in a stable order (a reopened project lines up).
    private static List<AepProperty> Valued(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .SelectMany(l => new[] { l.Transform, l.Text, l.Contents, l.TimeRemap }.Concat(l.Effects))
            .Where(p => p is not null).SelectMany(p => Flatten(p!)).Where(p => p.ValueList is not null).ToList();

    private static IEnumerable<AepProperty> Flatten(AepProperty property) =>
        new[] { property }.Concat(property.Properties.SelectMany(Flatten));

    private static AepProperty Named(AepProject project, string matchName, bool animated) =>
        Valued(project).First(p => p.MatchName == matchName && p.IsAnimated == animated && !p.DimensionsSeparated);

    private static byte[] Tdb4(AepProperty p) => p.ValueList!.FindByType("tdb4")!.GetBytes();

    private static uint[] Lhd3Words(AepProperty p)
    {
        var lhd3 = p.ValueList!.SublistFind("list")!.FindByType("lhd3")!.GetBytes();
        return Enumerable.Range(0, 13).Select(i => BinaryPrimitives.ReadUInt32BigEndian(lhd3.AsSpan(i * 4))).ToArray();
    }

    private static byte[] RecordOf(AepKeyframe key, AepProperty p)
    {
        var size = (int)Lhd3Words(p)[4];
        return key.Record!.GetBytes().AsSpan(key.RecordOffset, size).ToArray();
    }

    // A key After Effects stored exactly as AddKeyframe writes one: linear, no ease, label 0, the default flags.
    private static bool ShapedAsANewKey(AepProperty p, AepKeyframe key, byte[] record)
    {
        if (key.ValueOffset < 0)
            return false;
        var layout = KeyframeList.LayoutOf(key, p.IsSpatial);
        var expected = KeyframeList.NewRecord(layout, p.Dimensions, key.TimeUnits);
        if (expected.Length != record.Length)
            return false;
        var values = KeyframeList.ValueOffset(layout);
        record.AsSpan(values, p.Dimensions * 8).CopyTo(expected.AsSpan(values));
        if (layout != KeyRecordLayout.Plain)
            record.AsSpan(KeyframeDecoder.SpatialSegmentLengthOffset, 8).CopyTo(expected.AsSpan(KeyframeDecoder.SpatialSegmentLengthOffset));
        return expected.AsSpan().SequenceEqual(record);
    }

    // Takes every key of each property whose keys After Effects stored as AddKeyframe writes them out (the last one
    // making the property static), then adds them back: the project must come back byte for byte, but for the cached
    // segment lengths, which adding a key clears and After Effects fills in.
    private static int AssertRebuildsEveryKeyedRecord(string path)
    {
        var project = AepProject.Open(path);
        var candidates = Valued(project).Where(p => p.Keyframes.Count > 0 && p.MatchName != "ADBE Time Remapping"
            && !p.DimensionsSeparated && p.Keyframes.All(k => !k.Roving && ShapedAsANewKey(p, k, RecordOf(k, p)))).ToList();
        foreach (var key in candidates.SelectMany(p => p.Keyframes).Where(k => k.ValueOffset == KeyframeDecoder.SpatialValueOffset))
            key.Record!.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset, 8).Clear();
        var expected = Saved(project);

        foreach (var property in candidates)
        {
            var keys = property.Keyframes.Select(k => (k.Time, Value: k.Value!.ToArray())).ToList();
            foreach (var key in property.Keyframes.Reverse().ToList())
                property.RemoveKeyframe(key);
            Assert.False(property.IsAnimated);
            foreach (var (time, value) in keys)
                property.AddKeyframe(time, value);
        }

        Assert.Equal(expected, Saved(project));
        return candidates.Count;
    }

    [SkippableFact]
    public void EveryKeyedRecordShapedAsANewKeyIsRebuiltFromItsStaticValueByteForByte()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");

        var rebuilt = Directory.GetFiles(folder, "*.aep").Sum(AssertRebuildsEveryKeyedRecord);
        Assert.True(rebuilt >= 10, $"only {rebuilt} keyed properties rebuilt");
    }

    [SkippableFact]
    public void AKeyedShapeFillColourReadsItsValues()
    {
        // Its header's byte 7 says plain, but After Effects keys it in 152-byte colour records.
        var project = AepProject.Open(Corpus("shapes.aep"));
        var fill = Valued(project).First(p => p.MatchName == "ADBE Vector Fill Color" && p.Keyframes.Count > 0);

        Assert.All(fill.Keyframes, k => Assert.Equal(4, k.Value!.Count));
        Assert.Equal(KeyframeDecoder.SpatialValueOffset, fill.Keyframes[0].ValueOffset);
    }

    [SkippableFact]
    public void AnimatingAStaticOpacityWritesTheKeyedRecordAndReadsBack()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var opacity = Named(project, "ADBE Opacity", animated: false);
        var index = Valued(project).IndexOf(opacity);

        var late = opacity.AddKeyframe(1.5, 0.75);
        var early = opacity.AddKeyframe(0.5, 0.25);

        Assert.Equal([early, late], opacity.Keyframes);
        Assert.Null(opacity.Value);
        Assert.Equal(2, opacity.KeyframeCount);
        var tdb4 = Tdb4(opacity);
        Assert.Equal((0, 1, 0), (tdb4[5] & 1, tdb4[68], tdb4[79]));
        Assert.Equal([0, 0, 0, 1], opacity.ValueList!.FindByType("tdsb")!.GetBytes());
        Assert.Null(opacity.ValueList.FindByType("cdat"));
        Assert.Equal([0x00d00beeu, 0, 2, 1, 48, 4, 1, 4, 0, 0, 0, 0, 0], Lhd3Words(opacity));

        var reread = Valued(Reopen(project))[index];
        Assert.True(reread.IsAnimated);
        Assert.Equal([0.5, 1.5], reread.Keyframes.Select(k => k.Time));
        Assert.Equal([0.25, 0.75], reread.Keyframes.Select(k => k.Value![0]));
        Assert.All(reread.Keyframes, k => Assert.Equal((KeyframeInterpolation.Linear, KeyframeInterpolation.Linear), (k.InInterpolation, k.OutInterpolation)));
        Assert.Equal(0.5, reread.ValueAtTime(1.0)![0], 12);
    }

    [SkippableFact]
    public void AnimatingAStaticPositionWritesPointRecordsAndMovesInAStraightLine()
    {
        // Every Position of keyframes.aep is animated; this file's are static.
        var project = AepProject.Open(Corpus("layers-comps.aep"));
        var position = Named(project, "ADBE Position", animated: false);
        var index = Valued(project).IndexOf(position);

        position.AddKeyframe(0, 100, 200, 0);
        position.AddKeyframe(2, 300, 600, 0);

        var record = RecordOf(position.Keyframes[0], position);
        Assert.Equal(KeyframeDecoder.SpatialSize(3), record.Length);
        Assert.Equal(0x07, record[7]);
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32BigEndian(record.AsSpan(8)));
        var reread = Valued(Reopen(project))[index];
        Assert.Equal([100.0, 200, 0], reread.Keyframes[0].Value);
        Assert.Equal([300.0, 600, 0], reread.Keyframes[1].Value);
        Assert.Equal([200.0, 400, 0], reread.ValueAtTime(1.0)!.Select(v => Math.Round(v, 9)));
    }

    [SkippableFact]
    public void AnAnchorPointKeyIsAddedInPixels()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");
        var project = Directory.GetFiles(folder, "*.aep").Select(AepProject.Open)
            .First(p => Valued(p).Any(a => a.MatchName == "ADBE Anchor Point" && !a.IsAnimated && a.ValueScale is not null));
        var anchor = Valued(project).First(a => a.MatchName == "ADBE Anchor Point" && !a.IsAnimated && a.ValueScale is not null);
        var index = Valued(project).IndexOf(anchor);
        var (width, height) = (anchor.ValueScale![0], anchor.ValueScale[1]);

        anchor.AddKeyframe(1, width / 4, height / 2, 0);

        var record = RecordOf(anchor.Keyframes[0], anchor);
        Assert.Equal(0.25, BinaryPrimitives.ReadDoubleBigEndian(record.AsSpan(KeyframeDecoder.SpatialValueOffset)));
        Assert.Equal([width / 4, height / 2, 0], Valued(Reopen(project))[index].Keyframes[0].Value);
    }

    [SkippableFact]
    public void AnimatingAStaticShapeFillColourWritesColourRecords()
    {
        var project = AepProject.Open(Corpus("shapes.aep"));
        var fill = Named(project, "ADBE Vector Fill Color", animated: false);
        var index = Valued(project).IndexOf(fill);

        fill.AddKeyframe(1, 255, 10, 20, 30);

        var record = RecordOf(fill.Keyframes[0], fill);
        Assert.Equal(152, record.Length);
        Assert.Equal(0x01, record[7]);
        Assert.Equal(1, Tdb4(fill)[68]);
        Assert.Equal([255.0, 10, 20, 30], Valued(Reopen(project))[index].Keyframes[0].Value);
    }

    [Fact]
    public void ASliderAtItsDefaultIsAnimatedWithItsNewRecord()
    {
        var project = AepProject.Open(Path.Combine("data", "Property-01.aep"));
        static AepProperty Slider(AepProject p) =>
            p.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
                .SelectMany(l => l.Effects).SelectMany(e => e.Properties).First(p => p.MatchName == "ADBE Slider Control-0001");
        var slider = Slider(project);
        Assert.Null(slider.ValueList);

        slider.AddKeyframe(0, 10);
        slider.AddKeyframe(1, 20);

        var reread = Slider(Reopen(project));
        Assert.True(reread.IsAnimated);
        Assert.Equal([10.0, 20.0], reread.Keyframes.Select(k => k.Value![0]));
        Assert.Equal([0.0, 1.0], reread.Keyframes.Select(k => k.Time));
    }

    [SkippableFact]
    public void KeysReadBeforeAnInsertStayWritable()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var opacity = Named(project, "ADBE Opacity", animated: true);
        var index = Valued(project).IndexOf(opacity);
        var keys = opacity.Keyframes.ToList();
        var last = keys[^1];
        var between = (keys[0].Time + keys[1].Time) / 2;

        opacity.AddKeyframe(between, 0.5);
        opacity.AddKeyframe(keys[^1].Time + 1, 0.1);
        last.SetValue(0.9);

        var count = (uint)keys.Count + 2;
        var capacity = (count + 3) / 4 * 4;
        Assert.Equal(count, (uint)opacity.Keyframes.Count);
        Assert.Equal([0x00d00beeu, 0, count, capacity / 4, 48, capacity, 1, capacity, 0, 0, 0, 0, 0], Lhd3Words(opacity));
        var reread = Valued(Reopen(project))[index].Keyframes;
        Assert.Equal(0.5, reread[1].Value![0]);
        Assert.Equal(0.9, reread[^2].Value![0]);
        Assert.Equal(keys[0].Value, reread[0].Value);
        Assert.Equal(keys[1].Value, reread[2].Value);
    }

    [SkippableFact]
    public void RemovingASpatialKeyClearsTheSegmentThatNowSpansItsPlace()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var position = Valued(project).First(p => p.MatchName == "ADBE Position" && p.Keyframes.Count == 3 && !p.Keyframes.Any(k => k.Roving));
        var index = Valued(project).IndexOf(position);
        var (first, middle, last) = (position.Keyframes[0], position.Keyframes[1], position.Keyframes[2]);
        double SegmentLength(AepKeyframe key) =>
            BinaryPrimitives.ReadDoubleBigEndian(key.Record!.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset));
        Assert.NotEqual(0, SegmentLength(first));

        position.RemoveKeyframe(middle);

        Assert.Equal([first, last], position.Keyframes);
        Assert.Equal(0, SegmentLength(first));
        Assert.Equal((-1, (AepProperty?)null), (middle.Index, middle.Owner));
        Assert.Throws<InvalidOperationException>(() => middle.SetValue(middle.Value!.ToArray()));
        Assert.Throws<ArgumentException>(() => position.RemoveKeyframe(middle));
        var reread = Valued(Reopen(project))[index];
        Assert.Equal([first.Value, last.Value], reread.Keyframes.Select(k => k.Value));
        Assert.Equal([first.Time, last.Time], reread.Keyframes.Select(k => k.Time));
    }

    [SkippableFact]
    public void RemovingTheLastKeyMakesThePropertyStaticWithItsValue()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var opacity = Named(project, "ADBE Opacity", animated: true);
        var index = Valued(project).IndexOf(opacity);
        var keep = opacity.Keyframes[^1].Value!.ToArray();

        foreach (var key in opacity.Keyframes.ToList())
            opacity.RemoveKeyframe(key);

        Assert.False(opacity.IsAnimated);
        Assert.Equal(keep, opacity.Value);
        var tdb4 = Tdb4(opacity);
        Assert.Equal((1, 0, 0), (tdb4[5] & 1, tdb4[68], tdb4[79]));
        var reread = Valued(Reopen(project))[index];
        Assert.False(reread.IsAnimated);
        Assert.Equal(keep, reread.Value);

        // Static again, it takes a static value.
        opacity.SetValue(0.3);
        Assert.Equal([0.3], Valued(Reopen(project))[index].Value);
    }

    [SkippableFact]
    public void ARefusedEditLeavesTheProjectUnchanged()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var before = Saved(project);
        var opacity = Named(project, "ADBE Opacity", animated: true);
        var staticOpacity = Named(project, "ADBE Opacity", animated: false);
        var position = Named(project, "ADBE Position", animated: true);
        var remap = Valued(project).FirstOrDefault(p => p.MatchName == "ADBE Time Remapping" && !p.IsAnimated);

        Assert.Throws<ArgumentException>(() => opacity.AddKeyframe(opacity.Keyframes[0].Time, 0.5));
        Assert.Throws<ArgumentException>(() => staticOpacity.AddKeyframe(1, 0.5, 0.5));
        Assert.Throws<ArgumentException>(() => staticOpacity.AddKeyframe(1, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => staticOpacity.AddKeyframe(double.PositiveInfinity, 0.5));
        Assert.Throws<ArgumentOutOfRangeException>(() => staticOpacity.AddKeyframe(1e12, 0.5));
        Assert.Throws<ArgumentException>(() => position.AddKeyframe(position.Keyframes[0].Time + 0.01, 1, 2));
        Assert.Throws<ArgumentNullException>(() => staticOpacity.AddKeyframe(1, null!));
        Assert.Throws<ArgumentException>(() => staticOpacity.RemoveKeyframe(opacity.Keyframes[0]));
        Assert.Throws<ArgumentException>(() => opacity.RemoveKeyframe(AepKeyframe.Create(0, [1])));
        if (remap is not null)
            Assert.Throws<InvalidOperationException>(() => remap.AddKeyframe(0, 0));
        var transform = project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers).First().Transform!;
        Assert.Throws<InvalidOperationException>(() => transform.AddKeyframe(0, 1));

        Assert.Equal(before, Saved(project));
    }

    [Theory]
    [InlineData(PropertyType.LayerSelect)]
    [InlineData(PropertyType.Mask)]
    public void AReferenceParameterIsNotKeyed(PropertyType kind)
    {
        var property = new AepProperty { PropertyType = kind, ValueList = new RifxList { Identifier = "tdbs" }, Dimensions = 1 };
        Assert.Throws<InvalidOperationException>(() => property.AddKeyframe(0, 1));
    }

    [Fact]
    public void ASeparatedPositionIsNotKeyed()
    {
        var property = new AepProperty { MatchName = "ADBE Position", DimensionsSeparated = true, ValueList = new RifxList { Identifier = "tdbs" }, Dimensions = 3 };
        Assert.Throws<InvalidOperationException>(() => property.AddKeyframe(0, 1, 2, 3));
    }

    [Theory]
    [InlineData(1, 1, 4, 4)]
    [InlineData(4, 1, 4, 4)]
    [InlineData(5, 2, 8, 8)]
    [InlineData(20, 5, 20, 20)]
    public void TheKeyListHeaderCountsKeysInBlocksOfFour(int count, int blocks, int w5, int capacity)
    {
        var lhd3 = new byte[52];
        KeyframeList.PutCounts(lhd3, count, 48);
        uint Word(int i) => BinaryPrimitives.ReadUInt32BigEndian(lhd3.AsSpan(i * 4));
        Assert.Equal([(uint)count, (uint)blocks, 48u, (uint)w5, 0u, (uint)capacity], [Word(2), Word(3), Word(4), Word(5), Word(6), Word(7)]);
    }
}
