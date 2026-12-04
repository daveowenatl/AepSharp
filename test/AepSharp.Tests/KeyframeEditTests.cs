using System.Buffers.Binary;

namespace AepSharp.Tests;

/// <summary>Changing the value and time of keyframes After Effects stored.</summary>
public class KeyframeEditTests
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

    // Every keyed property of every layer, in a stable order (so a reopened project lines up with the original).
    private static List<AepProperty> Keyed(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
            .SelectMany(l => new[] { l.Transform, l.Text, l.Contents, l.TimeRemap }.Concat(l.Effects).Concat(l.Masks.Select(m => m.Shape)))
            .Where(p => p is not null).SelectMany(p => Flatten(p!)).Where(p => p.Keyframes.Count > 0).ToList();

    private static IEnumerable<AepProperty> Flatten(AepProperty property) =>
        new[] { property }.Concat(property.Properties.SelectMany(Flatten));

    private static List<int> ChangedBytes(byte[] a, byte[] b)
    {
        Assert.Equal(a.Length, b.Length);
        return Enumerable.Range(0, a.Length).Where(i => a[i] != b[i]).ToList();
    }

    [SkippableFact]
    public void SettingEveryKeyToItsOwnValueAndTimeLeavesEveryFileUnchanged()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");

        var keys = 0;
        foreach (var path in Directory.GetFiles(folder, "*.aep"))
        {
            var original = File.ReadAllBytes(path);
            var project = AepProject.FromStream(new MemoryStream(original));
            foreach (var key in Keyed(project).SelectMany(p => p.Keyframes).Where(k => k.Record is not null))
            {
                if (key.Value is { } value)
                    key.SetValue(value.ToArray());
                if (!key.Roving && key.TimeBase > 0)
                    key.SetTime(key.Time);
                keys++;
            }
            Assert.True(original.AsSpan().SequenceEqual(Saved(project)), Path.GetFileName(path));
        }
        Assert.True(keys >= 80, $"only {keys} keys");
    }

    [SkippableFact]
    public void APlainKeysValueChangesOnlyItsValueBytesAndReadsBack()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var before = Saved(project);
        var opacity = Keyed(project).First(p => p.MatchName == "ADBE Opacity");
        var index = Keyed(project).IndexOf(opacity);

        opacity.Keyframes[1].SetValue(0.42);

        var changed = ChangedBytes(before, Saved(project));
        Assert.InRange(changed.Count, 1, 8);
        Assert.True(changed[^1] - changed[0] < 8);
        Assert.Equal([0.42], Keyed(Reopen(project))[index].Keyframes[1].Value);
    }

    [SkippableFact]
    public void AValueEditedInTheReadArrayIsStillWritten()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var opacity = Keyed(project).First(p => p.MatchName == "ADBE Opacity");
        var index = Keyed(project).IndexOf(opacity);
        var key = opacity.Keyframes[1];

        // The array behind Value, edited in place and passed back: the edit is not a no-op.
        if (key.Value is not double[] values)
            throw new SkipException("Value is not array-backed");
        values[0] = 0.25;
        key.SetValue(values);

        Assert.Equal([0.25], Keyed(Reopen(project))[index].Keyframes[1].Value);
    }

    [SkippableFact]
    public void AStaticValueEditedInTheReadArrayIsStillWritten()
    {
        static List<AepProperty> Opacities(AepProject p) =>
            p.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
                .Select(l => l.FindTransformProperty("ADBE Opacity")).OfType<AepProperty>()
                .Where(o => o.Keyframes.Count == 0 && o.Value is not null).ToList();
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var opacity = Opacities(project).First();
        var index = Opacities(project).IndexOf(opacity);

        if (opacity.Value is not double[] values)
            throw new SkipException("Value is not array-backed");
        values[0] = values[0] == 0.25 ? 0.5 : 0.25;
        var target = values[0];
        opacity.SetValue(values);

        Assert.Equal([target], Opacities(Reopen(project))[index].Value);
    }

    [SkippableFact]
    public void ABadValueIsRefusedAndWritesNothing()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var before = Saved(project);
        var key = Keyed(project).First(p => p.MatchName == "ADBE Opacity").Keyframes[1];

        Assert.Throws<ArgumentException>(() => key.SetValue(1, 2));
        Assert.Throws<ArgumentException>(() => key.SetValue(double.NaN));
        Assert.Throws<ArgumentException>(() => key.SetValue(double.PositiveInfinity));
        Assert.Throws<ArgumentNullException>(() => key.SetValue(null!));

        Assert.Equal(before, Saved(project));
    }

    [SkippableFact]
    public void ASpatialKeysValueReadsBackAndClearsTheSegmentLengthsAroundIt()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var position = Keyed(project).First(p => p.MatchName == "ADBE Position" && p.Keyframes.Count == 3 && !p.Keyframes.Any(k => k.Roving));
        var index = Keyed(project).IndexOf(position);
        var keys = position.Keyframes;
        double SegmentLength(AepKeyframe key) => BinaryPrimitives.ReadDoubleBigEndian(key.Record!.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset));
        Assert.NotEqual(0, SegmentLength(keys[0]));
        var next = SegmentLength(keys[2]);

        var target = keys[1].Value!.Select(v => v + 25).ToArray();
        keys[1].SetValue(target);

        Assert.Equal(0, SegmentLength(keys[0]));
        Assert.Equal(0, SegmentLength(keys[1]));
        Assert.Equal(next, SegmentLength(keys[2]));   // the segment after the next key does not touch this one
        Assert.Equal(target, Keyed(Reopen(project))[index].Keyframes[1].Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ASpatialEditClearsTheOuterSegmentsOnlyPastAutoBezierNeighbours(bool autoBezier)
    {
        // Five 2D spatial records, each caching a segment length of 1; key 2 is edited.
        const int size = KeyframeDecoder.SpatialValueOffset + 3 * 2 * 8;
        var ldat = new Rifx.RifxBlock { Type = "ldat", Data = new byte[5 * size], Size = 5 * size };
        var keys = Enumerable.Range(0, 5).Select(i =>
        {
            var key = AepKeyframe.Create(i, [0, 0]);
            key.Record = ldat;
            key.RecordOffset = i * size;
            key.ValueOffset = KeyframeDecoder.SpatialValueOffset;
            key.SpatialAutoBezier = autoBezier;
            BinaryPrimitives.WriteDoubleBigEndian(ldat.GetBytes().AsSpan(i * size + KeyframeDecoder.SpatialSegmentLengthOffset), 1);
            return key;
        }).ToList();
        _ = new AepProperty { Keyframes = keys };
        double SegmentLength(int i) => BinaryPrimitives.ReadDoubleBigEndian(ldat.GetBytes().AsSpan(i * size + KeyframeDecoder.SpatialSegmentLengthOffset));

        keys[2].SetValue(10, 20);

        // Segments 1 and 2 end or start at the edited key; segments 0 and 3 change shape only through the automatic
        // tangents of keys 1 and 3. The segment after the last key is never touched.
        double outer = autoBezier ? 0 : 1;
        Assert.Equal([outer, 0, 0, outer, 1], Enumerable.Range(0, 5).Select(SegmentLength));
    }

    [SkippableFact]
    public void AColourKeysValueClearsTheColourDistancesAroundIt()
    {
        double Distance(AepKeyframe key) => BinaryPrimitives.ReadDoubleBigEndian(key.Record!.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset));
        var project = AepProject.Open(Corpus("keyframes.aep"));
        // After Effects itself leaves some colour distances at 0; take a colour whose first segment has one.
        var colour = Keyed(project).First(p => p.Keyframes.Count >= 2 && p.Keyframes[0].Value?.Count == 4 && Distance(p.Keyframes[0]) != 0);
        var keys = colour.Keyframes;
        Assert.Equal(KeyframeDecoder.SpatialValueOffset, keys[1].ValueOffset);

        keys[1].SetValue(keys[1].Value!.Select(v => v == 255 ? 254 : v + 1).ToArray());

        Assert.Equal(0, Distance(keys[0]));
        Assert.Equal(0, Distance(keys[1]));
    }

    [SkippableFact]
    public void APlainMultiDimensionalKeyChangesOnlyItsValueBytesAndReadsBack()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var scale = Keyed(project).First(p => p.MatchName == "ADBE Scale");
        var index = Keyed(project).IndexOf(scale);
        var key = scale.Keyframes[0];
        Assert.Equal(KeyframeDecoder.PlainValueOffset, key.ValueOffset);
        var before = Saved(project);

        var target = key.Value!.Select(v => v + 0.07).ToArray();
        key.SetValue(target);

        // Only the value doubles change: they are the first Value.Count doubles of the record's payload.
        var changed = ChangedBytes(before, Saved(project));
        Assert.True(changed[^1] - changed[0] < 8 * target.Length);
        Assert.Equal(target, Keyed(Reopen(project))[index].Keyframes[0].Value);
    }

    [SkippableFact]
    public void AnAnchorPointKeyIsSetInPixels()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var anchor = Keyed(project).First(p => p.MatchName == "ADBE Anchor Point");
        var index = Keyed(project).IndexOf(anchor);
        var target = new[] { 123.0, 45.0, 0.0 }.Take(anchor.Keyframes[0].Value!.Count).ToArray();

        anchor.Keyframes[0].SetValue(target);

        var reread = Keyed(Reopen(project))[index].Keyframes[0].Value!;
        Assert.Equal(target, reread.Select(v => Math.Round(v, 9)));
    }

    [SkippableFact]
    public void AnAnchorPointComponentPassedBackAsReadKeepsItsStoredBits()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var anchor = Keyed(project).First(p => p.MatchName == "ADBE Anchor Point");
        var index = Keyed(project).IndexOf(anchor);
        var key = anchor.Keyframes[0];
        var height = key.Value![1] / BinaryPrimitives.ReadDoubleBigEndian(key.Record!.GetBytes().AsSpan(key.RecordOffset + key.ValueOffset + 8));

        // Store a fraction that scaling to pixels and back does not return.
        var fraction = Enumerable.Range(1, 1000).Select(n => n / 1001.0).First(f => f * height / height != f);
        var bytes = key.Record.GetBytes().ToArray();
        BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(key.RecordOffset + key.ValueOffset + 8), fraction);
        key.Record.SetBytes(bytes);
        project = Reopen(project);
        key = Keyed(project)[index].Keyframes[0];

        key.SetValue([key.Value![0] + 10, .. key.Value.Skip(1)]);

        Assert.Equal(fraction, BinaryPrimitives.ReadDoubleBigEndian(key.Record!.GetBytes().AsSpan(key.RecordOffset + key.ValueOffset + 8)));
    }

    [SkippableFact]
    public void AStaticAnchorPointComponentPassedBackAsReadKeepsItsStoredBits()
    {
        static List<AepProperty> Anchors(AepProject p) =>
            p.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers)
                .Select(l => l.FindTransformProperty("ADBE Anchor Point")).OfType<AepProperty>()
                .Where(a => a.Keyframes.Count == 0 && a.ValueScale is not null && a.ValueList?.FindByType("cdat") is not null).ToList();
        static double StoredY(AepProperty a) => BinaryPrimitives.ReadDoubleBigEndian(a.ValueList!.FindByType("cdat")!.GetBytes().AsSpan(8));

        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_CORPUS not set");
        var project = Directory.GetFiles(folder, "*.aep").Select(AepProject.Open)
            .First(p => Anchors(p).Any(a => a.Value![1] != 0 && StoredY(a) != 0));
        var anchor = Anchors(project).First(a => a.Value![1] != 0 && StoredY(a) != 0);
        var index = Anchors(project).IndexOf(anchor);
        var height = anchor.Value![1] / StoredY(anchor);

        var fraction = Enumerable.Range(1, 1000).Select(n => n / 1001.0).First(f => f * height / height != f);
        var cdat = anchor.ValueList!.FindByType("cdat")!;
        var bytes = cdat.GetBytes().ToArray();
        BinaryPrimitives.WriteDoubleBigEndian(bytes.AsSpan(8), fraction);
        cdat.SetBytes(bytes);
        anchor = Anchors(Reopen(project))[index];

        anchor.SetValue([anchor.Value![0] + 10, .. anchor.Value.Skip(1)]);

        Assert.Equal(fraction, StoredY(anchor));
    }

    [SkippableFact]
    public void AnEffectColourKeyReadsBack()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var colour = Keyed(project).First(p => p.Keyframes[0].Value?.Count == 4);
        var index = Keyed(project).IndexOf(colour);

        colour.Keyframes[0].SetValue(255, 10, 20, 30);

        Assert.Equal([255.0, 10, 20, 30], Keyed(Reopen(project))[index].Keyframes[0].Value);
    }

    [SkippableFact]
    public void AKeyMovesBetweenItsNeighboursAndNoFurther()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var position = Keyed(project).First(p => p.MatchName == "ADBE Position" && p.Keyframes.Count == 3 && !p.Keyframes.Any(k => k.Roving));
        var index = Keyed(project).IndexOf(position);
        var keys = position.Keyframes;
        var before = Saved(project);

        Assert.Throws<ArgumentOutOfRangeException>(() => keys[1].SetTime(keys[0].Time));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys[1].SetTime(keys[2].Time));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys[1].SetTime(keys[2].Time + 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys[1].SetTime(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => keys[^1].SetTime(1e12));
        Assert.Equal(before, Saved(project));

        var time = (keys[0].Time + keys[2].Time) / 3;
        keys[1].SetTime(time);

        // Only the key's s32 time changes.
        var changed = ChangedBytes(before, Saved(project));
        Assert.InRange(changed.Count, 1, 4);
        Assert.True(changed[^1] - changed[0] < 4);
        var moved = Keyed(Reopen(project))[index].Keyframes[1];
        Assert.Equal(Math.Round(time * moved.TimeBase), moved.TimeUnits);
    }

    [SkippableFact]
    public void ARovingKeysTimeIsRefused()
    {
        var project = AepProject.Open(Corpus("keyframes.aep"));
        var roving = Keyed(project).SelectMany(p => p.Keyframes).First(k => k.Roving);

        Assert.Throws<InvalidOperationException>(() => roving.SetTime(roving.Time));
    }

    [SkippableFact]
    public void APathKeyCanBeMovedButHasNoNumericValue()
    {
        var project = AepProject.Open(Corpus("masks.aep"));
        var shape = Keyed(project).First(p => p.Keyframes[0].Path is not null);
        var index = Keyed(project).IndexOf(shape);
        var last = shape.Keyframes[^1];
        var originalUnits = last.TimeUnits;

        Assert.Throws<InvalidOperationException>(() => last.SetValue(1));
        last.SetTime(last.Time + 0.5);

        var moved = Keyed(Reopen(project))[index].Keyframes[^1];
        Assert.Equal(originalUnits + (int)Math.Round(0.5 * last.TimeBase), moved.TimeUnits);
        Assert.NotNull(moved.Path);
    }

    [Theory]
    [InlineData(PropertyType.LayerSelect)]
    [InlineData(PropertyType.Mask)]
    public void AKeyOfAReferenceParameterIsRefusedAndWritesNothing(PropertyType kind)
    {
        // A keyed Layer or Mask menu, built as a decoded one would be: a plain one-dimensional record.
        var ldat = new Rifx.RifxBlock { Type = "ldat", Data = new byte[48], Size = 48 };
        var key = AepKeyframe.Create(0, [1]);
        key.Record = ldat;
        key.ValueOffset = KeyframeDecoder.PlainValueOffset;
        var property = new AepProperty { PropertyType = kind, Keyframes = [key] };

        Assert.Throws<InvalidOperationException>(() => key.SetValue(2));
        Assert.All(ldat.GetBytes(), b => Assert.Equal(0, b));
        Assert.Same(property, key.Owner);
    }

    [Fact]
    public void AKeyframeBuiltInCodeCannotBeWritten()
    {
        var key = AepKeyframe.Create(1, [0.5]);

        Assert.Throws<InvalidOperationException>(() => key.SetValue(1));
        Assert.Throws<InvalidOperationException>(() => key.SetTime(2));
    }
}
