namespace AepSharp.Tests;

/// <summary>
/// One case per edit on main, each on a composition of the EffectCraft corpus named for what it holds. Expected values
/// are literals in panel units; key times are layer time unless an observation says otherwise.
/// </summary>
internal static class TrialCatalogue
{
    private const string TransformPath = "ADBE Transform Group/";

    public static IReadOnlyList<TrialCase> All { get; } = Build();

    private static List<TrialCase> Build() =>
    [
        // ---- names ----
        new("rename/layer", "layers-comps.aep", "edit",
            p => Layer(p, "010-layer-name", 1).Rename("Renamed Layer"),
            [new("010-layer-name", 1, "", ObservationKind.LayerName, Text: "Renamed Layer")]),
        new("rename/item", "effects.aep", "edit",
            p => Item(p, "R").Rename("Renamed Solid"),
            [new("", 0, "", ObservationKind.ItemName, Text: "Renamed Solid")]),

        // ---- static values ----
        new("value/position", "layers-comps.aep", "edit",
            p => Transform(p, "040-static-position-100-200", 1, "ADBE Position").SetValue(300, 400, 0),
            [new("040-static-position-100-200", 1, TransformPath + "ADBE Position", ObservationKind.Value, [300, 400, 0])]),
        new("value/opacity", "layers-comps.aep", "edit",
            p => Transform(p, "043-static-opacity-25", 1, "ADBE Opacity").SetValue(0.75),
            [new("043-static-opacity-25", 1, TransformPath + "ADBE Opacity", ObservationKind.Value, [75])]),
        new("value/orientation", "3d.aep", "edit",
            p => Transform(p, "488-layer-3d-orientation-10-20-30", 1, "ADBE Orientation").SetValue(40, 50, 60),
            [new("488-layer-3d-orientation-10-20-30", 1, TransformPath + "ADBE Orientation", ObservationKind.Value, [40, 50, 60])]),
        new("value/effect-slider", "effects.aep", "edit",
            p => Effect(p, "071-fx-slider-value77", 1, "ADBE Slider Control-0001").SetValue(42),
            [new("071-fx-slider-value77", 1, "ADBE Effect Parade/#1/ADBE Slider Control-0001", ObservationKind.Value, [42])]),
        new("value/checkbox", "effects.aep", "edit",
            p => Effect(p, "217-fx-checkbox-on", 1, "ADBE Checkbox Control-0001").SetValue(0),
            [new("217-fx-checkbox-on", 1, "ADBE Effect Parade/#1/ADBE Checkbox Control-0001", ObservationKind.Value, [0])]),
        new("value/popup", "effects.aep", "edit",
            p => Effect(p, "444-fx-huesat-hue-90", 1, "ADBE HUE SATURATION-0002").SetValue(2),
            [new("444-fx-huesat-hue-90", 1, "ADBE Effect Parade/#1/ADBE HUE SATURATION-0002", ObservationKind.Value, [2])]),
        new("value/colour", "effects.aep", "edit",
            p => Effect(p, "073-fx-color-0.2-0.6-1", 1, "ADBE Color Control-0001").SetValue(255, 255, 0, 0),
            [new("073-fx-color-0.2-0.6-1", 1, "ADBE Effect Parade/#1/ADBE Color Control-0001", ObservationKind.Value, [1, 0, 0, 1])]),
        new("value/point", "effects.aep", "edit",   // a fraction of the 1920x1080 solid
            p => Effect(p, "218-fx-point-111-222", 1, "ADBE Point Control-0001").SetValue(0.5, 0.25),
            [new("218-fx-point-111-222", 1, "ADBE Effect Parade/#1/ADBE Point Control-0001", ObservationKind.Value, [960, 270])]),
        new("value/levels-input-black", "effects.aep", "edit",
            p => Effect(p, "512-fx-levels-inblack-0.1", 1, "ADBE Easy Levels2-0003").SetValue(0.2),
            [new("512-fx-levels-inblack-0.1", 1, "ADBE Effect Parade/#1/ADBE Easy Levels2-0003", ObservationKind.Value, [0.2])]),
        new("value/hue-saturation-hue", "effects.aep", "edit",
            p => Effect(p, "444-fx-huesat-hue-90", 1, "ADBE HUE SATURATION-0004").SetValue(45),
            [new("444-fx-huesat-hue-90", 1, "ADBE Effect Parade/#1/ADBE HUE SATURATION-0004", ObservationKind.Value, [45])]),

        // ---- keys (641: stretch 200; 642: stretch 50; 643: stretch 200 from 1 s; 982: stretch -100 from 5 s) ----
        new("keyframe/add", "keyframes.aep", "edit",
            p => Transform(p, "641-stretch-200-keys-position-1s-2s", 1, "ADBE Position").AddKeyframe(0.75, 300, 200, 0),
            [
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [0.5, 0.75, 1]),
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyValues,
                    [100, 100, 0, 300, 200, 0, 500, 300, 0]),
            ]),
        new("keyframe/remove", "keyframes.aep", "edit",
            p =>
            {
                var position = Transform(p, "641-stretch-200-keys-position-1s-2s", 1, "ADBE Position");
                position.RemoveKeyframe(position.Keyframes[0]);
            },
            [
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [1]),
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyValues, [500, 300, 0]),
            ]),
        new("keyframe/set-value", "keyframes.aep", "edit",
            p => Transform(p, "642-stretch-50-keys-position-1s-2s", 1, "ADBE Position").Keyframes[1].SetValue(700, 300, 0),
            [new("642-stretch-50-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyValues, [100, 100, 0, 700, 300, 0])]),
        new("keyframe/set-time-stretch-200", "keyframes.aep", "edit",
            p => Transform(p, "641-stretch-200-keys-position-1s-2s", 1, "ADBE Position").Keyframes[1].SetTime(1.5),
            [
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [0.5, 1.5]),
                new("641-stretch-200-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [1, 3],
                    Basis: TimeBasis.Composition),
            ]),
        new("keyframe/set-time-stretch-50", "keyframes.aep", "edit",
            p => Transform(p, "642-stretch-50-keys-position-1s-2s", 1, "ADBE Position").Keyframes[0].SetTime(1),
            [new("642-stretch-50-keys-position-1s-2s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [1, 4])]),
        new("keyframe/set-time-stretch-200-start-1", "keyframes.aep", "edit",
            p => Transform(p, "643-stretch-200-start-1-keys-position-2s-3s", 1, "ADBE Position").Keyframes[1].SetTime(2),
            [new("643-stretch-200-start-1-keys-position-2s-3s", 1, TransformPath + "ADBE Position", ObservationKind.KeyTimes, [0.5, 2])]),
        new("keyframe/set-time-stretch-minus-100", "keyframes.aep", "edit",
            p => Transform(p, "982-layer-stretch-minus100-opacity-keys", 1, "ADBE Opacity").Keyframes[0].SetTime(2),
            [new("982-layer-stretch-minus100-opacity-keys", 1, TransformPath + "ADBE Opacity", ObservationKind.KeyTimes, [2, 4.9996484375])]),

        // ---- layer parameters (220: layer 2 points at layer 1; 321: points at none) ----
        new("layer-reference/to-none", "effects.aep", "edit",
            p => Effect(p, "220-fx-layercontrol-to-layer1", 2, "ADBE Layer Control-0001").SetLayerReference(null),
            [new("220-fx-layercontrol-to-layer1", 2, "ADBE Effect Parade/#1/ADBE Layer Control-0001", ObservationKind.LayerReference, [0])]),
        new("layer-reference/to-a-layer", "effects.aep", "edit",
            p => Effect(p, "321-fx-layercontrol-none", 1, "ADBE Layer Control-0001").SetLayerReference(Layer(p, "321-fx-layercontrol-none", 1)),
            [new("321-fx-layercontrol-none", 1, "ADBE Effect Parade/#1/ADBE Layer Control-0001", ObservationKind.LayerReference, [1])]),

        // ---- text ----
        new("text/source-one-style", "text.aep", "edit",
            p => Layer(p, "113-text-Hello-size60-fillorange", 1).SetSourceText("Goodbye"),
            [new("113-text-Hello-size60-fillorange", 1, "", ObservationKind.TextRuns, [7], Text: "Goodbye")]),
        new("text/source-several-styles", "text.aep", "edit",   // H|el|lo: the replaced first letter keeps its style
            p => Layer(p, "248-text-range-fill-red-1-3", 1).SetSourceText("Jello"),
            [new("248-text-range-fill-red-1-3", 1, "", ObservationKind.TextRuns, [1, 2, 2], Text: "Jello")]),

        // ---- markers ----
        new("marker/layer-comment", "markers.aep", "edit",
            p => Layer(p, "123-marker-layer-1s", 1).Markers[0].SetComment("Edited layer marker"),
            [new("123-marker-layer-1s", 1, "#1", ObservationKind.MarkerComment, Text: "Edited layer marker")]),
        new("marker/comp-comment", "markers.aep", "edit",
            p => Comp(p, "122-marker-comp-1s").Markers[0].SetComment("Edited comp marker"),
            [new("122-marker-comp-1s", 0, "#1", ObservationKind.MarkerComment, Text: "Edited comp marker")]),

        // ---- expressions (043: Opacity 25%; 060: wiggle on Opacity 100%; 213: the same, disabled) ----
        new("expression/add-on-opacity", "layers-comps.aep", "edit",
            p => Transform(p, "043-static-opacity-25", 1, "ADBE Opacity").SetExpression("value * 0.5"),
            [
                new("043-static-opacity-25", 1, TransformPath + "ADBE Opacity", ObservationKind.Expression, Text: "value * 0.5"),
                new("043-static-opacity-25", 1, TransformPath + "ADBE Opacity", ObservationKind.ExpressionEnabled, [1]),
                new("043-static-opacity-25", 1, TransformPath + "ADBE Opacity", ObservationKind.SampleAt, [25], SampleTime: 0.5, Mode: ExpressionMode.Pre),
                new("043-static-opacity-25", 1, TransformPath + "ADBE Opacity", ObservationKind.SampleAt, [12.5], SampleTime: 0.5, Mode: ExpressionMode.Post),
            ]),
        new("expression/replace", "keyframes.aep", "edit",
            p => Transform(p, "060-expr-opacity-wiggle", 1, "ADBE Opacity").SetExpression("value / 2"),
            [
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.Expression, Text: "value / 2"),
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.SampleAt, [50], SampleTime: 0.5, Mode: ExpressionMode.Post),
            ]),
        new("expression/remove", "keyframes.aep", "edit",
            p => Transform(p, "060-expr-opacity-wiggle", 1, "ADBE Opacity").SetExpression(null),
            [
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.Expression),
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.SampleAt, [100], SampleTime: 0.5, Mode: ExpressionMode.Post),
            ]),
        new("expression/disable", "keyframes.aep", "edit",
            p => Transform(p, "060-expr-opacity-wiggle", 1, "ADBE Opacity").SetExpressionEnabled(false),
            [
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.ExpressionEnabled, [0]),
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.Expression, Text: "wiggle(1,10)"),
                new("060-expr-opacity-wiggle", 1, TransformPath + "ADBE Opacity", ObservationKind.SampleAt, [100], SampleTime: 0.5, Mode: ExpressionMode.Post),
            ]),
        new("expression/enable", "keyframes.aep", "edit",
            p => Transform(p, "213-expr-opacity-wiggle-disabled", 1, "ADBE Opacity").SetExpressionEnabled(true),
            [new("213-expr-opacity-wiggle-disabled", 1, TransformPath + "ADBE Opacity", ObservationKind.ExpressionEnabled, [1])]),

        // ---- switches and solids ----
        new("layer/video-off", "layers-comps.aep", "edit",
            p => Layer(p, "000-base", 1).SetVideoEnabled(false),
            [new("000-base", 1, "", ObservationKind.LayerEnabled, [0])]),
        new("solid/colour", "effects.aep", "edit",
            p => Item(p, "R").SetSolidColor(0.25, 0.5, 0.75),
            [new("", 0, "", ObservationKind.ItemColor, [0.25, 0.5, 0.75], Text: "R")]),

        // ---- masks (091: feather 20, opacity 50%, expansion 5) ----
        new("mask/feather", "masks.aep", "edit",
            p => Mask(p, "091-mask-rect-props", 1, 1, "ADBE Mask Feather").SetValue(30, 30),
            [new("091-mask-rect-props", 1, "ADBE Mask Parade/#1/ADBE Mask Feather", ObservationKind.Value, [30, 30])]),
        new("mask/opacity", "masks.aep", "edit",
            p => Mask(p, "091-mask-rect-props", 1, 1, "ADBE Mask Opacity").SetValue(0.25),
            [new("091-mask-rect-props", 1, "ADBE Mask Parade/#1/ADBE Mask Opacity", ObservationKind.Value, [25])]),
        new("mask/expansion", "masks.aep", "edit",
            p => Mask(p, "091-mask-rect-props", 1, 1, "ADBE Mask Offset").SetValue(10),
            [new("091-mask-rect-props", 1, "ADBE Mask Parade/#1/ADBE Mask Offset", ObservationKind.Value, [10])]),

        // ---- footage (650: still.tga 64x48 as layer 1; 645: clip.mp4 64x48, conformed, as layer 1; 212: S400 400x300,
        // anchor 100,50; normal: a 300x300 solid) ----
        new("footage/replace-still", "footage-precomp.aep", "edit",
            p => Item(p, "still.tga").ReplaceSource(Media(128, 24)),
            [
                new("", 0, Media(128, 24), ObservationKind.ItemSource, [128, 24], Text: Path.GetFileName(Media(128, 24))),
                new("650-footage-tga-still-as-layer", 1, "", ObservationKind.LayerName, Text: Path.GetFileName(Media(128, 24))),
            ]),
        new("footage/replace-movie-with-still", "footage-precomp.aep", "edit",
            p => Item(p, "clip.mp4").ReplaceSource(Media(96, 96)),
            [
                new("", 0, Media(96, 96), ObservationKind.ItemSource, [96, 96], Text: Path.GetFileName(Media(96, 96))),
                new("645-footage-mp4-conform-30", 1, "", ObservationKind.LayerSource, Text: Path.GetFileName(Media(96, 96))),
            ]),
        new("layer/set-source", "layers-comps.aep", "edit",
            p => Layer(p, "212-anchor-400x300-solid-100-50", 1).SetSource(Item(p, "normal")),
            [
                new("212-anchor-400x300-solid-100-50", 1, "", ObservationKind.LayerSource, Text: "normal"),
                new("212-anchor-400x300-solid-100-50", 1, TransformPath + "ADBE Anchor Point", ObservationKind.Value, [75, 50, 0]),
            ]),
    ];

    /// <summary>A gray RGB PNG of this size that any decoder opens, at a fixed path in the temporary folder for the
    /// footage cases; a different file left there (an earlier run's) is replaced.</summary>
    internal static string Media(int width, int height)
    {
        var path = Path.Combine(Path.GetTempPath(), "aepsharp-trial", $"replace-{width}x{height}.png");
        var png = Png(width, height);
        if (!File.Exists(path) || !File.ReadAllBytes(path).AsSpan().SequenceEqual(png))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, png);
        }
        return path;
    }

    // Signature, IHDR (8-bit RGB), one IDAT of unfiltered mid-gray rows, IEND; each chunk with its CRC.
    private static byte[] Png(int width, int height)
    {
        var ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr, (uint)width);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(ihdr.AsSpan(4), (uint)height);
        (ihdr[8], ihdr[9]) = (8, 2);
        var rows = new byte[height * (1 + width * 3)];
        for (var y = 0; y < height; y++)
            Array.Fill(rows, (byte)128, y * (1 + width * 3) + 1, width * 3); // filter byte 0, then the pixels
        using var deflated = new MemoryStream();
        using (var z = new System.IO.Compression.ZLibStream(deflated, System.IO.Compression.CompressionLevel.Optimal))
            z.Write(rows);
        return [137, 80, 78, 71, 13, 10, 26, 10, .. Chunk("IHDR", ihdr), .. Chunk("IDAT", deflated.ToArray()), .. Chunk("IEND", [])];
    }

    private static byte[] Chunk(string type, byte[] body)
    {
        var chunk = new byte[12 + body.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(chunk, (uint)body.Length);
        System.Text.Encoding.ASCII.GetBytes(type).CopyTo(chunk, 4);
        body.CopyTo(chunk, 8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + body.Length), Crc(chunk.AsSpan(4, 4 + body.Length)));
        return chunk;
    }

    // Built on first use: All, a static field initialised before this one, writes the footage PNGs.
    private static uint[] CrcTable => crcTable ??= [.. Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++)
            c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    })];

    private static uint[]? crcTable;

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return ~crc;
    }

    /// <summary>The only composition with this name.</summary>
    internal static AepItem Comp(AepProject project, string name) =>
        project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == name);

    /// <summary>The only item with this name.</summary>
    internal static AepItem Item(AepProject project, string name) => project.Items.Values.Single(i => i.Name == name);

    internal static AepLayer Layer(AepProject project, string comp, int layer) => Comp(project, comp).CompositionLayers[layer - 1];

    private static AepProperty Transform(AepProject project, string comp, int layer, string matchName) =>
        Layer(project, comp, layer).FindTransformProperty(matchName)
        ?? throw new InvalidOperationException($"{comp} layer {layer} stores no {matchName}");

    internal static AepProperty Effect(AepProject project, string comp, int layer, string matchName) =>
        Layer(project, comp, layer).Effects[0].Properties.Single(p => p.MatchName == matchName);

    private static AepProperty Mask(AepProject project, string comp, int layer, int mask, string matchName) =>
        Layer(project, comp, layer).Masks[mask - 1].Properties.Single(p => p.MatchName == matchName);
}
