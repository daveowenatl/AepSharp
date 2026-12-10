using System.Collections.Concurrent;

namespace AepSharp.Tests;

/// <summary>
/// Cases from the EffectCraft test corpus (github.com/storytold/effectcraft-corpus, MIT OR
/// Apache-2.0): projects saved by After Effects 2026 with one change per composition. The
/// expected values are After Effects' own scripting read-back, as recorded in EffectCraft's
/// <c>crates/aep/tests/fixtures/CASES.md</c>, not AepSharp output. The files are not committed:
/// fetch them with <c>scripts/fetch-corpus.ps1</c> and point <c>AEPSHARP_CORPUS</c> at the
/// corpus's <c>aep</c> folder. Without it these tests skip.
/// </summary>
public class CorpusTests
{
    private static readonly ConcurrentDictionary<string, AepProject> Projects = new();

    private static AepItem Composition(string file, string name)
    {
        var path = CorpusFile(file);
        var project = Projects.GetOrAdd(file, _ => AepProject.Open(path));
        return project.Items.Values.Single(i => i.ItemType == ItemType.Composition && i.Name == name);
    }

    private static AepLayer LayerL(string file, string composition) =>
        Composition(file, composition).CompositionLayers.Single(l => l.Name == "L");

    private static void AssertValue(double[] expected, IReadOnlyList<double>? actual, double tolerance)
    {
        Assert.NotNull(actual);
        Assert.Equal(expected.Length, actual!.Count);
        for (var i = 0; i < expected.Length; i++)
            Assert.InRange(actual![i], expected[i] - tolerance, expected[i] + tolerance);
    }

    [SkippableFact]
    public void KeyframeLabelIsReadFromBitsSixToNine()
    {
        // 057: key 2 of Position given keyframe label 9 (Green).
        var keys = LayerL("keyframes.aep", "057-key-position-3key-label9-key2").FindTransformProperty("ADBE Position")!.Keyframes;

        Assert.Equal([0, 9, 0], keys.Select(k => k.Label));
    }

    [SkippableTheory]
    [InlineData("641-stretch-200-keys-position-1s-2s", 1.0, 2.0)]
    [InlineData("642-stretch-50-keys-position-1s-2s", 1.0, 2.0)]
    [InlineData("643-stretch-200-start-1-keys-position-2s-3s", 2.0, 3.0)]
    public void KeysOnAStretchedLayerLandAtTheirCompositionTimes(string composition, double first, double second)
    {
        // Position keys [100,100] and [500,300] added at the given composition times after the stretch.
        var layer = LayerL("keyframes.aep", composition);
        var keys = layer.FindTransformProperty("ADBE Position")!.Keyframes;

        Assert.Equal(first, layer.ToCompositionTime(keys[0].Time), 6);
        Assert.Equal(second, layer.ToCompositionTime(keys[1].Time), 6);
        AssertValue([300, 200, 0], layer.TransformValueAt("ADBE Position", (first + second) / 2), 1e-6);
        AssertValue([500, 300, 0], layer.TransformValueAt("ADBE Position", second), 1e-6);
    }

    [SkippableFact]
    public void AReversedLayerRunsItsKeyframesBackwards()
    {
        // 982: stretch -100, start 5; Opacity keys at comp 0 (100) and comp 4 (20). AE reads 80 at
        // comp 1 s and 40 at comp 3 s (the keys sit 0.00033 s off whole seconds, as in AE).
        var layer = LayerL("keyframes.aep", "982-layer-stretch-minus100-opacity-keys");

        AssertValue([0.80], layer.TransformValueAt("ADBE Opacity", 1), 1e-3);
        AssertValue([0.40], layer.TransformValueAt("ADBE Opacity", 3), 1e-3);
    }

    [SkippableFact]
    public void AnchorPointEaseSpeedsAreScaledToPixels()
    {
        // 597: Anchor Point [960,540] at 0 s (out speed 50 px/s, influence 40) to [1160,640] at 2 s
        // (in speed 30, influence 60). AE read-back at 0.5, 1 and 1.5 s.
        var layer = LayerL("keyframes.aep", "597-key-anchor-ease-out50-40-in30-60");
        var keys = layer.FindTransformProperty("ADBE Anchor Point")!.Keyframes;

        Assert.Equal(50, keys[0].OutEase[0].Speed, 6);
        Assert.Equal(30, keys[1].InEase[0].Speed, 6);
        AssertValue([1004.4121, 562.2061, 0], layer.TransformValueAt("ADBE Anchor Point", 0.5), 0.01);
        AssertValue([1084.8353, 602.4177, 0], layer.TransformValueAt("ADBE Anchor Point", 1.0), 0.01);
        AssertValue([1137.1339, 628.5670, 0], layer.TransformValueAt("ADBE Anchor Point", 1.5), 0.01);
    }

    [SkippableFact]
    public void ColourKeyframesCarryTheirValues()
    {
        // 210: Fill's Color keyed red at 0 s and [0, 0.5, 1] at 1 s (stored ARGB 0-255).
        var color = LayerL("keyframes.aep", "210-key-fill-color-2key-linear").Effects.Single(e => e.MatchName == "ADBE Fill")
            .Properties.Single(p => p.MatchName == "ADBE Fill-0002");

        Assert.False(color.IsSpatial);
        Assert.Equal(new double[] { 255, 255, 0, 0 }, color.Keyframes[0].Value);
        Assert.Equal(new double[] { 255, 0, 127.5, 255 }, color.Keyframes[1].Value);
        Assert.Null(color.Keyframes[0].OutSpatialTangent);
        AssertValue([255, 127.5, 63.75, 127.5], color.ValueAtTime(0.5), 1e-6);
    }

    [SkippableFact]
    public void EllipseMaskPathMatchesAfterEffectsReadBack()
    {
        // 232: an 800x400 ellipse centred on [960,540] in a 1920x1080 layer. AE's read-back of the path.
        var path = LayerL("masks.aep", "232-mask-ellipse").Masks.Single().Path!;
        var b = path.Bounds;
        double X(double x) => (b.Left + x * (b.Right - b.Left)) * 1920;
        double Y(double y) => (b.Top + y * (b.Bottom - b.Top)) * 1080;
        double Dx(double x) => x * (b.Right - b.Left) * 1920;
        double Dy(double y) => y * (b.Bottom - b.Top) * 1080;

        Assert.True(path.Closed);
        double[][] vertices = [[960, 340], [1360, 540], [960, 740], [560, 540]];
        double[][] ins = [[-220.913879394531, 0], [0, -110.456970214844], [220.913940429688, 0], [0, 110.456970214844]];
        double[][] outs = [[220.913940429688, 0], [0, 110.456970214844], [-220.913879394531, 0], [0, -110.456970214844]];
        for (var i = 0; i < 4; i++)
        {
            AssertValue(vertices[i], [X(path.Vertices[i].X), Y(path.Vertices[i].Y)], 0.01);
            AssertValue(ins[i], [Dx(path.InTangents[i].X), Dy(path.InTangents[i].Y)], 0.01);
            AssertValue(outs[i], [Dx(path.OutTangents[i].X), Dy(path.OutTangents[i].Y)], 0.01);
        }
    }

    [SkippableFact]
    public void ConformedClipReportsTheRateItPlaysAt()
    {
        // 645: clip.mp4 (25 fps, 25 frames) conformed to 30 fps in Interpret Footage; AE: duration 1 -> 0.8333 s.
        var layer = Composition("footage-precomp.aep", "645-footage-mp4-conform-30").CompositionLayers.Single(l => l.Name == "clip.mp4");
        var clip = Projects["footage-precomp.aep"].Items[layer.SourceId];

        Assert.Equal(30, clip.Framerate);
        Assert.Equal(25.0 / 30, clip.DurationSeconds, 9);
    }

    [SkippableTheory]
    [InlineData("000-base", 0.0, 5.0, 1.0, false, 180.0, 0.0, 0.0)]
    [InlineData("035-comp-workarea-1-2", 1.0, 2.0, 1.0, false, 180.0, 0.0, 0.0)]
    [InlineData("037-comp-pixelaspect2", 0.0, 5.0, 2.0, false, 180.0, 0.0, 0.0)]
    [InlineData("325-comp-pixelaspect-0.9091", 0.0, 5.0, 10.0 / 11, false, 180.0, 0.0, 0.0)]
    [InlineData("038-comp-motionblur", 0.0, 5.0, 1.0, true, 180.0, 0.0, 0.0)]
    [InlineData("034-comp-shutter90", 0.0, 5.0, 1.0, false, 90.0, 0.0, 0.0)]
    [InlineData("326-comp-shutterphase-m90", 0.0, 5.0, 1.0, false, 180.0, -90.0, 0.0)]
    [InlineData("327-comp-displaystartframe-100", 0.0, 5.0, 1.0, false, 180.0, 0.0, 4.0)]
    public void CompositionSettingsMatchAfterEffects(string name, double workStart, double workDuration, double pixelAspect,
        bool motionBlur, double shutterAngle, double shutterPhase, double displayStart)
    {
        var comp = Composition("layers-comps.aep", name);

        Assert.Equal(workStart, comp.WorkAreaStart, 9);
        Assert.Equal(workDuration, comp.WorkAreaDuration, 9);
        Assert.Equal(pixelAspect, comp.PixelAspect, 12);
        Assert.Equal(motionBlur, comp.MotionBlurEnabled);
        Assert.Equal(shutterAngle, comp.ShutterAngle);
        Assert.Equal(shutterPhase, comp.ShutterPhase);
        Assert.Equal(displayStart, comp.DisplayStartTime, 9);
    }

    [SkippableTheory]
    [InlineData("015-layer-3d", "ADBE Escher", "Classic 3D")]
    [InlineData("039-comp-renderer-advanced3d", "ADBE Calder", "Advanced 3D")]
    public void RendererIsReadFromPrin(string name, string renderer, string rendererName)
    {
        var comp = Composition("3d.aep", name);

        Assert.Equal(renderer, comp.Renderer);
        Assert.Equal(rendererName, comp.RendererName);
    }

    [SkippableTheory]
    [InlineData("090-mask-rect", AepMaskMode.Add, false)]
    [InlineData("091-mask-rect-props", AepMaskMode.Subtract, true)]
    [InlineData("234-mask-mode-intersect", AepMaskMode.Intersect, false)]
    [InlineData("235-mask-mode-lighten", AepMaskMode.Lighten, false)]
    [InlineData("236-mask-mode-darken", AepMaskMode.Darken, false)]
    [InlineData("237-mask-mode-difference", AepMaskMode.Difference, false)]
    [InlineData("329-mask-ellipse-mode-none", AepMaskMode.None, false)]
    public void MaskModeAndInversionMatchAfterEffects(string name, AepMaskMode mode, bool inverted)
    {
        var mask = LayerL("masks.aep", name).Masks.Single();

        Assert.Equal(mode, mask.Mode);
        Assert.Equal(inverted, mask.Inverted);
    }

    // A mask's box is a fraction of the 1920x1080 source; map the first vertex to pixels.
    private static double[] FirstVertexInPixels(AepPath path)
    {
        var b = path.Bounds;
        var v = path.Vertices[0];
        return [(b.Left + v.X * (b.Right - b.Left)) * 1920, (b.Top + v.Y * (b.Bottom - b.Top)) * 1080];
    }

    [SkippableFact]
    public void KeyedMaskPathCarriesAPathPerKeyframe()
    {
        // 093: rect 400x200 at t=0 (first vertex [760,440]), rect 800x400 at t=1 ([560,340]), linear.
        var shape = LayerL("masks.aep", "093-mask-path-2keys").Masks.Single().Shape!;

        Assert.Equal([0.0, 1.0], shape.Keyframes.Select(k => Math.Round(k.Time, 9)));
        AssertValue([760, 440], FirstVertexInPixels(shape.Keyframes[0].Path!), 0.01);
        AssertValue([560, 340], FirstVertexInPixels(shape.Keyframes[1].Path!), 0.01);
        AssertValue([660, 390], FirstVertexInPixels(shape.PathAtTime(0.5)!), 0.01);
    }

    [SkippableTheory]
    [InlineData("599-key-mask-path-ease-infl75", 849.1606, 434.5803, 760.0, 390.0, 670.8394, 345.4197)]
    [InlineData("700-key-mask-path-ease-out20-in50", 803.9844, 411.9922, 727.6194, 373.8097, 676.9510, 348.4755)]
    public void EasedMaskPathMatchesAfterEffects(string name, double x05, double y05, double x10, double y10, double x15, double y15)
    {
        // Path keys 200x200 at 0 s and 600x400 at 2 s; AE's read-back of the first vertex at 0.5, 1 and 1.5 s.
        var shape = LayerL("masks.aep", name).Masks.Single().Shape!;

        AssertValue([x05, y05], FirstVertexInPixels(shape.PathAtTime(0.5)!), 0.01);
        AssertValue([x10, y10], FirstVertexInPixels(shape.PathAtTime(1.0)!), 0.01);
        AssertValue([x15, y15], FirstVertexInPixels(shape.PathAtTime(1.5)!), 0.01);
    }

    [SkippableFact]
    public void CompositionMarkersAreReadFromSecL()
    {
        // 509: two comp markers: 1 s "M1" label 2, and 2.5 s "M2" with duration 0.5.
        var markers = Composition("markers.aep", "509-marker-comp-two").Markers;

        Assert.Equal(2, markers.Count);
        Assert.Equal((1.0, "M1", 2, 0.0), (markers[0].Time, markers[0].Comment, markers[0].Label, markers[0].Duration));
        Assert.Equal((2.5, "M2", 0, 0.5), (markers[1].Time, markers[1].Comment, markers[1].Label, markers[1].Duration));
        Assert.Equal("CompMarker", Assert.Single(Composition("markers.aep", "122-marker-comp-1s").Markers).Comment);
    }

    [SkippableFact]
    public void LayerMarkerCarriesEveryString()
    {
        // 249: comment LM, duration 1 s, chapter Chap, URL, frame target _blank, cue point CueX (event cue).
        var marker = Assert.Single(LayerL("markers.aep", "249-marker-layer-full").Markers);

        Assert.Equal(1.0, marker.Time, 9);
        Assert.Equal(1.0, marker.Duration, 9);
        Assert.Equal(("LM", "Chap", "http://a.example/u", "_blank", "CueX"), (marker.Comment, marker.Chapter, marker.Url, marker.FrameTarget, marker.CuePointName));
        Assert.Equal(AepMarkerCueType.Event, marker.CueType);
        Assert.Empty(marker.Parameters);
    }

    [SkippableFact]
    public void LayerMarkerCueTypesLabelsAndParameters()
    {
        Assert.Equal(3, Assert.Single(LayerL("markers.aep", "347-marker-layer-label3").Markers).Label);
        Assert.Equal(AepMarkerCueType.Navigation, Assert.Single(LayerL("markers.aep", "348-marker-layer-navigation-cue").Markers).CueType);

        var cue = Assert.Single(LayerL("markers.aep", "349-marker-layer-event-cue-params").Markers);
        Assert.Equal(("CueE", AepMarkerCueType.Event), (cue.CuePointName, cue.CueType));
        Assert.Equal([new("speaker", "A"), new("n", "2")], cue.Parameters);
    }

    [SkippableFact]
    public void FractionalMarkerTimesAndDurationsAreExact()
    {
        // 510: layer marker at 0.52 s with duration 0.3 s.
        var marker = Assert.Single(LayerL("markers.aep", "510-marker-layer-0.52-dur0.3").Markers);

        Assert.Equal(0.52, marker.Time, 9);
        Assert.Equal(0.3, marker.Duration, 9);
    }

    private static AepLayer Named(string file, string composition, string layer) =>
        Composition(file, composition).CompositionLayers.Single(l => l.Name == layer);

    [SkippableFact]
    public void LightTypeAndOptionsMatchAfterEffects()
    {
        var point = Named("3d.aep", "252-light-point", "Light 1");
        Assert.Equal(LightType.Point, point.LightType);

        var spot = Named("3d.aep", "254-light-spot-intensity-50", "Light 1");
        Assert.Equal(LightType.Spot, spot.LightType);
        Assert.Equal(new[] { 50.0 }, spot.FindOption("ADBE Light Intensity")!.Value);

        Assert.Equal(new[] { 255.0, 255, 0, 0 }, Named("3d.aep", "343-light-spot-color-red", "Light 1").FindOption("ADBE Light Color")!.Value);
        Assert.Equal(new[] { 60.0 }, Named("3d.aep", "344-light-spot-coneangle-60", "Light 1").FindOption("ADBE Light Cone Angle")!.Value);
        Assert.Equal(new[] { 30.0 }, Named("3d.aep", "345-light-spot-conefeather-30", "Light 1").FindOption("ADBE Light Cone Feather 2")!.Value);
        Assert.Null(Named("3d.aep", "252-light-point", "Light 1").CameraOptions);
    }

    [SkippableFact]
    public void CameraOptionsMatchAfterEffects()
    {
        Assert.Equal(new[] { 2000.0 }, Named("3d.aep", "341-camera-zoom-2000", "Camera 1").FindOption("ADBE Camera Zoom")!.Value);

        var dof = Named("3d.aep", "342-camera-dof-800-30", "Camera 1");
        Assert.Equal(new[] { 1.0 }, dof.FindOption("ADBE Camera Depth of Field")!.Value);
        Assert.Equal(new[] { 800.0 }, dof.FindOption("ADBE Camera Focus Distance")!.Value);
        Assert.Equal(new[] { 30.0 }, dof.FindOption("ADBE Camera Aperture")!.Value);
        Assert.Null(dof.LightType);
        Assert.Null(dof.LightOptions);
    }

    [SkippableFact]
    public void EffectSwitchIsReadFromTheValueGroup()
    {
        // fx-switch.aep: two Gaussian Blurs on one layer, the first switched off in Effect Controls.
        var effects = LayerL("fx-switch.aep", "C").Effects;

        Assert.Equal([false, true], effects.Select(e => e.Enabled));
    }

    [SkippableFact]
    public void AppliedLayerStylesMatchAfterEffects()
    {
        // 951: all nine styles After Effects can add, applied to B at their defaults (Pattern Overlay has no command).
        Assert.Equal(["dropShadow", "innerShadow", "outerGlow", "innerGlow", "bevelEmboss", "chromeFX", "solidFill", "gradientFill", "frameFX"],
            Named("styles.aep", "951-styles-all-nine-defaults-on-B", "B").AppliedLayerStyles.Select(s => s.MatchName.Split('/')[0]));

        // Every layer stores every style; S has none applied.
        var plain = Named("styles.aep", "951-styles-all-nine-defaults-on-B", "S");
        Assert.Equal(10, plain.LayerStyles!.Properties.Count(p => p.MatchName.EndsWith("/enabled", StringComparison.Ordinal)));
        Assert.Empty(plain.AppliedLayerStyles);

        // 966: Drop Shadow alone, Opacity 75 -> 50 and Distance 5 -> 20 (After Effects' read-back).
        var shadow = Assert.Single(Named("styles.aep", "966-style-drop-shadow-opacity50-distance20", "B").AppliedLayerStyles);
        Assert.Equal("dropShadow/enabled", shadow.MatchName);
        Assert.Equal(new[] { 50.0 }, shadow.Properties.Single(p => p.MatchName == "dropShadow/opacity").Value);
        Assert.Equal(new[] { 20.0 }, shadow.Properties.Single(p => p.MatchName == "dropShadow/distance").Value);

        // 988: the same Drop Shadow with its eye switched off: listed by After Effects, not drawn.
        var off = Named("styles.aep", "988-style-drop-shadow-switched-off", "B");
        Assert.Empty(off.AppliedLayerStyles);
        Assert.False(off.LayerStyles!.Properties.Single(p => p.MatchName == "dropShadow/enabled").Enabled);

        // The switch values as stored: 1 applied and on, 0 eye off, 2 not applied. Blending Options stores 3 (bit 0 set)
        // on a layer with no style, which is why applied is not read from Enabled alone.
        Assert.Equal((byte)1, shadow.SwitchState);
        Assert.Equal((byte)0, off.LayerStyles.Properties.Single(p => p.MatchName == "dropShadow/enabled").SwitchState);
        Assert.Equal((byte)2, plain.LayerStyles.Properties.Single(p => p.MatchName == "dropShadow/enabled").SwitchState);
        Assert.Equal((byte)3, plain.LayerStyles.Properties.Single(p => p.MatchName == "ADBE Blend Options Group").SwitchState);
    }

    [SkippableFact]
    public void LayerStyleEditsAreRefused()
    {
        var layer = Named("styles.aep", "966-style-drop-shadow-opacity50-distance20", "B");
        var opacity = layer.LayerStyles!.Properties.Single(p => p.MatchName == "dropShadow/enabled")
            .Properties.Single(p => p.MatchName == "dropShadow/opacity");
        Assert.NotNull(opacity.ValueList);

        Assert.Throws<InvalidOperationException>(() => opacity.SetValue([60]));
        Assert.Throws<InvalidOperationException>(() => opacity.AddKeyframe(0, [60]));
        Assert.Throws<InvalidOperationException>(() => opacity.SetExpression("60"));
        Assert.Throws<InvalidOperationException>(() => opacity.SetExpressionEnabled(false));
        Assert.Equal(new[] { 50.0 }, opacity.Value);
    }

    [SkippableFact]
    public void VerticalTextIsReadFromTheTextFrame()
    {
        // 575: lineOrientation vertical right to left; 573 and 576 change only the baseline direction.
        Assert.True(Named("text.aep", "575-text-vertical-rtl", "T").IsVerticalText);
        Assert.False(Named("text.aep", "573-text-baselinedir-rotated", "T").IsVerticalText);
        Assert.False(Named("text.aep", "576-text-baselinedir-crossstream", "T").IsVerticalText);
        Assert.False(Named("text.aep", "526-text-point-HHHH-default", "T").IsVerticalText);
    }

    private static AepTextRun TextRun(string composition) => Assert.Single(Named("text.aep", composition, "T").TextRuns);

    [SkippableFact]
    public void CharacterSettingsMatchAfterEffects()
    {
        // 538 is the reference the 539-578 cases start from: After Effects' defaults with the baseline set to normal.
        var reference = TextRun("538-text-point-HHHH-normal-ref");
        Assert.False(reference.FauxBold);
        Assert.False(reference.FauxItalic);
        Assert.Equal(1.0, reference.HorizontalScale);
        Assert.Equal(1.0, reference.VerticalScale);
        Assert.Equal(0.0, reference.BaselineShift);
        Assert.Equal(TextKerning.Metrics, reference.Kerning);
        Assert.Equal(TextFontBaseline.Normal, reference.FontBaseline);
        Assert.False(reference.Ligatures);
        Assert.Equal(TextBaselineDirection.WithStream, reference.BaselineDirection);
        Assert.Equal(0.0, reference.Tsume);
        Assert.False(reference.NoBreak);
        Assert.True(reference.ApplyFill);
        Assert.False(reference.ApplyStroke);
        Assert.True(reference.StrokeOverFill);
        Assert.Equal(TextLineJoin.Miter, reference.StrokeLineJoin);
        Assert.Equal(1.0, reference.StrokeWidth);
        Assert.Equal(TextDigitSet.Default, reference.DigitSet);

        Assert.True(TextRun("335-text-point-fauxbold").FauxBold);
        Assert.True(TextRun("336-text-point-fauxitalic").FauxItalic);
        // A new text layer stores the superscript baseline (the corpus notes on 526); 528 sets subscript.
        Assert.Equal(TextFontBaseline.Superscript, TextRun("526-text-point-HHHH-default").FontBaseline);
        Assert.Equal(TextFontBaseline.Subscript, TextRun("528-text-point-HHHH-baseline-subscript").FontBaseline);
        Assert.Equal(0.9, TextRun("539-text-hscale-0.9").HorizontalScale);
        Assert.Equal(1.5, TextRun("540-text-vscale-1.5").VerticalScale);
        Assert.Equal(41.0, TextRun("541-text-baselineshift-41").BaselineShift);
        Assert.Equal(TextKerning.None, TextRun("542-text-autokern-none").Kerning);
        Assert.Equal(TextKerning.Optical, TextRun("543-text-autokern-optical").Kerning);
        Assert.True(TextRun("544-text-applystroke-on").ApplyStroke);
        Assert.Equal(5.0, TextRun("545-text-strokewidth-5").StrokeWidth);
        Assert.False(TextRun("546-text-applyfill-off").ApplyFill);
        Assert.Equal(TextLineJoin.Round, TextRun("548-text-linejoin-round").StrokeLineJoin);
        Assert.False(TextRun("550-text-strokeoverfill-off").StrokeOverFill);
        Assert.True(TextRun("552-text-nobreak-on").NoBreak);
        Assert.Equal(0.5, TextRun("553-text-tsume-0.5").Tsume);
        Assert.True(TextRun("555-text-ligature-on").Ligatures);
        Assert.Equal(TextDigitSet.Arabic, TextRun("571-text-digitset-arabic").DigitSet);
        Assert.Equal(TextDigitSet.Hindi, TextRun("578-text-digitset-hindi").DigitSet);
        Assert.Equal(TextBaselineDirection.VerticalRotated, TextRun("573-text-baselinedir-rotated").BaselineDirection);
        Assert.Equal(TextBaselineDirection.VerticalCrossStream, TextRun("576-text-baselinedir-crossstream").BaselineDirection);
    }

    [SkippableFact]
    public void EveryCorpusTextRunReadsEveryCharacterSetting()
    {
        // After Effects writes every character key in every run, so a null here is a stored value no member maps to
        // (an enum missing a verified value) or a setting read into the extractor but not copied to AepTextRun. Leading is
        // left out: it is computed, and rightly null for a run over paragraphs whose auto-leading factors differ (D14).
        var settings = typeof(AepTextRun).GetProperties()
            .Where(p => p.Name is not (nameof(AepTextRun.Text) or nameof(AepTextRun.FontName) or nameof(AepTextRun.Leading))).ToList();
        var runs = CorpusAndPrivateFiles().SelectMany(f => Layers(AepProject.Open(f))).SelectMany(l => l.TextRuns).ToList();

        Assert.NotEmpty(runs);
        var missing = runs.SelectMany(r => settings.Where(p => p.GetValue(r) is null).Select(p => p.Name)).Distinct().ToList();
        Assert.True(missing.Count == 0, "null on a corpus run: " + string.Join(", ", missing));
    }

    private static AepTextParagraph TextParagraph(string composition) => Assert.Single(Named("text.aep", composition, "T").TextParagraphs);

    [SkippableFact]
    public void ParagraphSettingsMatchAfterEffects()
    {
        var reference = TextParagraph("538-text-point-HHHH-normal-ref");
        Assert.Equal("HHHH", reference.Text);
        Assert.Equal(TextJustification.Left, reference.Justification);
        Assert.Equal(0.0, reference.FirstLineIndent);
        Assert.Equal(0.0, reference.StartIndent);
        Assert.Equal(0.0, reference.EndIndent);
        Assert.Equal(0.0, reference.SpaceBefore);
        Assert.Equal(0.0, reference.SpaceAfter);
        Assert.Equal(1.2, reference.AutoLeadingFactor);
        Assert.Equal(TextLeadingType.Roman, reference.LeadingType);
        Assert.True(reference.AutoHyphenate);
        Assert.False(reference.HangingRoman);
        Assert.False(reference.EveryLineComposer);
        Assert.Equal(TextDirection.LeftToRight, reference.Direction);
        Assert.Equal(TextComposer.UniversalType, reference.Composer);

        Assert.False(TextParagraph("556-text-autohyphenate-off").AutoHyphenate);
        Assert.True(TextParagraph("558-text-hangingroman-on").HangingRoman);
        Assert.True(TextParagraph("559-text-everyline-on").EveryLineComposer);
        Assert.Equal(20.0, TextParagraph("560-text-firstlineindent-20").FirstLineIndent);
        Assert.Equal(30.0, TextParagraph("561-text-startindent-30").StartIndent);
        Assert.Equal(40.0, TextParagraph("562-text-endindent-40").EndIndent);
        Assert.Equal(10.0, TextParagraph("563-text-spacebefore-10").SpaceBefore);
        Assert.Equal(12.0, TextParagraph("564-text-spaceafter-12").SpaceAfter);
        Assert.Equal(TextDirection.RightToLeft, TextParagraph("569-text-direction-rtl").Direction);
        Assert.Equal(TextLeadingType.Japanese, TextParagraph("572-text-leadingtype-japanese").LeadingType);
        // 733 changes only the composer key, by a byte edit, to py-aep's Latin CJK engine.
        Assert.Equal(TextComposer.LatinCjk, TextParagraph("733-text-box-byteedit-para35-0").Composer);

        var fullLeft = Named("text.aep", "565-text-justify-fullleft", "T");
        Assert.Equal(TextJustification.FullJustifyLastLineLeft, fullLeft.TextParagraphs[0].Justification);
        Assert.Equal(fullLeft.TextParagraphs[0].Justification, fullLeft.TextJustification);
    }

    [SkippableFact]
    public void EveryCorpusTextParagraphReadsEverySetting()
    {
        var settings = typeof(AepTextParagraph).GetProperties().Where(p => p.Name != nameof(AepTextParagraph.Text)).ToList();
        var paragraphs = CorpusAndPrivateFiles().SelectMany(f => Layers(AepProject.Open(f)))
            .SelectMany(l => l.TextParagraphs).ToList();

        Assert.NotEmpty(paragraphs);
        var missing = paragraphs.SelectMany(p => settings.Where(s => s.GetValue(p) is null).Select(s => s.Name)).Distinct().ToList();
        Assert.True(missing.Count == 0, "null on a corpus paragraph: " + string.Join(", ", missing));
    }
}
