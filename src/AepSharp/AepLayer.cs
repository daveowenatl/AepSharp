using System.Buffers.Binary;
using System.Text;
using AepSharp.EngineModel;
using AepSharp.Rifx;

namespace AepSharp;

public class AepLayer
{
    public uint Index { get; internal set; }
    public string Name { get; internal set; } = "";

    /// <summary>The layer's own <c>Utf8</c> name chunk (empty when the layer shows its source's name).</summary>
    internal Rifx.RifxBlock? NameBlock { get; set; }

    /// <summary>
    /// Renames the layer in the project, to be written by <see cref="AepProject.Save(Stream)"/>. A layer showing its
    /// source's name gets a name of its own, and the copy of the name its header keeps is updated with it. Expressions
    /// that refer to the layer by name are not updated.
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty, or holds a NUL character or half of a surrogate
    /// pair.</exception>
    /// <exception cref="InvalidOperationException">The layer was read without a name chunk.</exception>
    public void Rename(string name)
    {
        AepItem.WriteName(NameBlock, name);
        WriteNameCopy(name);
        Name = name;
    }

    // The header keeps a copy of the layer's own name at bytes 64-95 (EffectCraft's aep-format.md, section 3.1): its
    // first 31 bytes and NUL padding, empty while the layer shows its source's name. Every layer of the corpus and of a
    // private set of 128 projects holds exactly that, names longer than 31 bytes included. None has a name outside
    // ASCII, so where After Effects cuts a longer one is not known: the copy stops before a character it cannot hold
    // whole.
    private const int NameCopyOffset = 64;
    private const int NameCopyLength = 32;

    private void WriteNameCopy(string name)
    {
        if (HeaderBlock?.GetBytes() is not { Length: >= NameCopyOffset + NameCopyLength } header)
            return;
        var bytes = Encoding.UTF8.GetBytes(name);
        var length = Math.Min(bytes.Length, NameCopyLength - 1);
        // Back off from a byte that continues a character the copy would cut.
        while (length < bytes.Length && length > 0 && (bytes[length] & 0xC0) == 0x80)
            length--;
        // In place, as the video switch is written: the header keeps its length and its pad byte.
        var copy = header.AsSpan(NameCopyOffset, NameCopyLength);
        copy.Clear();
        bytes.AsSpan(0, length).CopyTo(copy);
    }

    /// <summary>The layer's <c>ldta</c> header, which holds its switches.</summary>
    internal RifxBlock? HeaderBlock { get; set; }

    // The video switch (the eye in the Timeline): bit 0 of ldta byte 39 (EffectCraft's aep-format.md, section 3.1,
    // verified by a file saved with the switch off, which changes this byte alone).
    private const int VideoSwitchOffset = 39;
    private const byte VideoSwitchBit = 0x01;

    /// <summary>
    /// Turns the layer's video switch (the eye in the Timeline) on or off, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. A layer whose switch is off is not rendered, but it can still serve as
    /// a track matte or be read by expressions and effects. Only the switch changes: an enabled expression or a solo
    /// layer elsewhere in the composition still decides what is seen, and turning on a track matte's source shows it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The layer has no header that holds its switches (it was not read
    /// from a project).</exception>
    public void SetVideoEnabled(bool enabled)
    {
        if (HeaderBlock?.GetBytes() is not { Length: > VideoSwitchOffset } header)
            throw new InvalidOperationException($"'{Name}' has no header that holds its switches");
        // In place: the header keeps its length, so its pad byte (and a missing pad) must be kept too, which
        // RifxBlock.SetBytes would reset.
        header[VideoSwitchOffset] = (byte)(enabled
            ? header[VideoSwitchOffset] | VideoSwitchBit
            : header[VideoSwitchOffset] & ~VideoSwitchBit);
        VideoEnabled = enabled;
    }

    public uint SourceId { get; internal set; }

    /// <summary>The project the layer was read into.</summary>
    internal AepProject? Project { get; set; }

    /// <summary>The composition the layer belongs to.</summary>
    internal AepItem? Composition { get; set; }

    /// <summary>
    /// Shows another footage item or composition of the same project in the layer, as After Effects' Replace Layer
    /// Source does: the layer keeps its transform, effects, masks, switches, time remapping and timing. Its Anchor Point
    /// stays at the same fraction of its source (After Effects stores it that way), so in pixels it follows the new
    /// source's size; the aspect its effects' point parameters keep follows too. Collapse Transformations, which only a
    /// composition has, is turned off when footage replaces one. A layer showing its source's name shows the new one's;
    /// expressions that refer to the layer by its old name are not updated.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="item"/> is null.</exception>
    /// <exception cref="ArgumentException">The item is a folder, or belongs to another project.</exception>
    /// <exception cref="InvalidOperationException">The layer has no source (a text, shape, camera or light layer); the
    /// item is the layer's composition or contains it; or one of the two sources is audio only and the other has a
    /// picture.</exception>
    public void SetSource(AepItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.ItemType is not (ItemType.Footage or ItemType.Composition))
            throw new ArgumentException($"'{item.Name}' is a folder; a layer's source is footage or a composition", nameof(item));
        if (Project is null || !ReferenceEquals(item.Project, Project) || !Project.Items.TryGetValue(item.Id, out var known) || !ReferenceEquals(known, item))
            throw new ArgumentException($"'{item.Name}' belongs to another project", nameof(item));
        if (SourceId == 0 || !Project.Items.TryGetValue(SourceId, out var old))
            throw new InvalidOperationException($"'{Name}' has no source to replace: it is a text, shape, camera or light layer");
        if (HeaderBlock?.GetBytes() is not { Length: >= SourceIdOffset + 4 } header)
            throw new InvalidOperationException($"'{Name}' has no header that holds its source");
        if (item.ItemType == ItemType.Composition && Composition is { } own && Contains(item, own, []))
            throw new InvalidOperationException($"'{item.Name}' is, or contains, the composition '{own.Name}' the layer is in");
        if (HasPicture(old) != HasPicture(item))
            throw new InvalidOperationException($"'{old.Name}' and '{item.Name}' do not both have a picture: swapping an audio-only source and one with a picture is not supported");
        if (ReferenceEquals(item, old))
            return;

        // In place, as the switches are written: the header keeps its length and pad byte.
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(SourceIdOffset), item.Id);
        if (old.ItemType == ItemType.Composition && item.ItemType == ItemType.Footage && header.Length > CollapseOffset)
        {
            header[CollapseOffset] &= unchecked((byte)~CollapseBit);
            CollapseTransformEnabled = false;
        }
        SourceId = item.Id;
        FollowSource(old.Width, old.Height, item);
    }

    private const int SourceIdOffset = 40;
    private const int CollapseOffset = 39;
    private const byte CollapseBit = 0x80;

    internal static bool HasPicture(AepItem item) => item.Width > 0 && item.Height > 0;

    // Whether the composition shows target, itself or through the compositions its layers show.
    private bool Contains(AepItem composition, AepItem target, HashSet<uint> seen)
    {
        if (ReferenceEquals(composition, target))
            return true;
        if (!seen.Add(composition.Id))
            return false;
        return composition.CompositionLayers.Any(l => l.SourceId != 0 && Project!.Items.TryGetValue(l.SourceId, out var s)
            && s.ItemType == ItemType.Composition && Contains(s, target, seen));
    }

    /// <summary>
    /// What follows a layer's source when it changes (another item, or the item's own source replaced): the anchor in
    /// pixels (its stored fraction stays), the aspect its effects' point records keep, the clamp to the source's
    /// duration, and the name of a layer that shows its source's.
    /// </summary>
    internal void FollowSource(double oldWidth, double oldHeight, AepItem source)
    {
        double width = source.Width, height = source.Height;
        if (width > 0 && height > 0)
        {
            if (oldWidth > 0 && oldHeight > 0 && (width != oldWidth || height != oldHeight))
                RescaleAnchorPoint(width / oldWidth, height / oldHeight, width, height);
            SetLayerAspect(width / height);
        }
        ClampSourceDuration = SourceClampDuration(this, source);
        if (string.IsNullOrEmpty(NameBlock?.ToAsciiString()))
            Name = source.Name;
    }

    // The in-memory anchor, in pixels of the old source, re-scaled to the new one (see DenormalizeAnchorPoint).
    private void RescaleAnchorPoint(double x, double y, double width, double height)
    {
        if (FindTransformProperty("ADBE Anchor Point") is not { ValueScale: not null } anchor)
            return;
        IReadOnlyList<double>? Scaled(IReadOnlyList<double>? v) =>
            v?.Select((c, i) => i == 0 ? c * x : i == 1 ? c * y : c).ToArray();
        anchor.Value = Scaled(anchor.Value);
        anchor.ValueScale = [width, height];
        foreach (var keyframe in anchor.Keyframes)
        {
            keyframe.Value = Scaled(keyframe.Value);
            keyframe.InSpatialTangent = Scaled(keyframe.InSpatialTangent);
            keyframe.OutSpatialTangent = Scaled(keyframe.OutSpatialTangent);
            keyframe.InEase = keyframe.InEase.Select(e => e with { Speed = e.Speed * y }).ToArray();
            keyframe.OutEase = keyframe.OutEase.Select(e => e with { Speed = e.Speed * y }).ToArray();
        }
    }

    /// <summary>What the layer's effect parameters, those inside groups included, read and write with: the layer's
    /// aspect (null when it has no size) and whether colours may go past 255.</summary>
    internal void SetEffectContext(double? aspect, bool overbrightColors)
    {
        foreach (var parameter in Descendants(Effects))
        {
            if (aspect is { } a)
                parameter.LayerAspect = a;
            parameter.OverbrightColors = overbrightColors;
        }
    }

    // A point parameter's record holds the layer's aspect (tdb4 @24, a double; EffectValueRecord): rewritten in place
    // when the source's aspect changes (D12).
    private void SetLayerAspect(double aspect)
    {
        foreach (var parameter in Descendants(Effects))
        {
            if (parameter.LayerAspect == aspect)
                continue;
            parameter.LayerAspect = aspect;
            if (parameter.ValueList?.FindByType("tdb4")?.GetBytes() is { Length: >= 32 } tdb4 && tdb4[7] == 3)
                BinaryPrimitives.WriteDoubleBigEndian(tdb4.AsSpan(24), aspect);
        }
    }

    private static IEnumerable<AepProperty> Descendants(IEnumerable<AepProperty> properties) =>
        properties.SelectMany(p => Descendants(p.Properties).Prepend(p));
    public LayerQuality Quality { get; internal set; }
    public LayerSamplingMode SamplingMode { get; internal set; }
    public LayerFrameBlendMode FrameBlendMode { get; internal set; }
    public bool GuideEnabled { get; internal set; }
    public bool SoloEnabled { get; internal set; }
    /// <summary>The layer's kind (text, shape, camera, light, …); null when the ldta block is too short to hold it.</summary>
    public LayerType? LayerType { get; internal set; }
    /// <summary>True for null object layers (AV layers with no rendered content).</summary>
    public bool NullLayer { get; internal set; }
    /// <summary>Number of masks on the layer.</summary>
    public int MaskCount { get; internal set; }

    /// <summary>The layer's masks in parade order, with their shapes, feather, opacity and expansion; empty when it has none.</summary>
    public IReadOnlyList<AepMask> Masks { get; internal set; } = Array.Empty<AepMask>();
    /// <summary>Number of text animators on a text layer.</summary>
    public int TextAnimatorCount { get; internal set; }
    public bool ThreeDEnabled { get; internal set; }
    public bool AdjustmentLayerEnabled { get; internal set; }
    public bool CollapseTransformEnabled { get; internal set; }
    public bool ShyEnabled { get; internal set; }
    public bool LockEnabled { get; internal set; }
    public bool FrameBlendEnabled { get; internal set; }
    public bool MotionBlurEnabled { get; internal set; }
    public bool EffectsEnabled { get; internal set; }
    public bool AudioEnabled { get; internal set; }
    public bool VideoEnabled { get; internal set; }
    public IReadOnlyList<AepProperty> Effects { get; internal set; } = Array.Empty<AepProperty>();
    public AepProperty? Text { get; internal set; }
    /// <summary>A shape layer's contents (the "ADBE Root Vectors Group" tree); null for other layers.</summary>
    public AepProperty? Contents { get; internal set; }

    /// <summary>
    /// When the layer starts in its parent composition, in seconds. Layer time zero
    /// maps to this composition time.
    /// </summary>
    public double StartTime { get; internal set; }

    /// <summary>
    /// The layer's in point in layer time (seconds after <see cref="StartTime"/>),
    /// as stored in the file. Add <see cref="StartTime"/> for composition time.
    /// </summary>
    public double InPoint { get; internal set; }

    /// <summary>
    /// The layer's out point in layer time (seconds after <see cref="StartTime"/>),
    /// as stored in the file. Add <see cref="StartTime"/> for composition time. May
    /// extend past the end of the composition or the layer source.
    /// </summary>
    public double OutPoint { get; internal set; }

    /// <summary>
    /// Time stretch as a factor (1.0 = 100%, 2.0 = 200% slower, negative = time-reversed),
    /// from the (s32 dividend at ldta byte 8, u32 divisor at byte 108) pair. A zero or
    /// missing stretch reads as 1.0, as After Effects treats it.
    /// </summary>
    public double Stretch { get; internal set; } = 1.0;

    /// <summary>
    /// Composition time the layer becomes visible: <c>StartTime + InPoint × Stretch</c>
    /// (the stored in/out points are in unstretched layer time), clamped as After Effects
    /// reports it — see <see cref="CompositionOutPoint"/>. For a time-reversed layer
    /// (negative stretch) the stretched in and out swap, so this is always the earlier of
    /// the two; py-aep reports them unswapped.
    /// </summary>
    public double CompositionInPoint => Math.Min(StretchedInPoint, StretchedOutPoint);

    /// <summary>
    /// Composition time the layer stops being visible: <c>StartTime + OutPoint × Stretch</c>.
    /// For a layer whose source is time-based (video, audio or a composition) with no
    /// time remapping and a positive stretch, After Effects clamps the in point to
    /// <see cref="StartTime"/> and the out point to <c>StartTime + source duration × Stretch</c>;
    /// the same clamp applies here when the layer was parsed as part of a project. Stills,
    /// solids and sourceless layers are not clamped.
    /// </summary>
    public double CompositionOutPoint => Math.Max(StretchedInPoint, StretchedOutPoint);

    /// <summary>
    /// The layer's out point as stored, before the clamp to its source's duration:
    /// <c>StartTime + OutPoint × Stretch</c> (the later of the stretched in and out for a
    /// time-reversed layer). After Effects re-applies the clamp against whatever the source
    /// is, so when footage is replaced with a longer file the layer plays up to this point.
    /// </summary>
    public double UnclampedCompositionOutPoint => Math.Max(StartTime + InPoint * Stretch, StartTime + OutPoint * Stretch);

    /// <summary>
    /// True when the layer has time remapping enabled (an animated "ADBE Time Remapping"
    /// property). The source is then not clamped to its duration.
    /// </summary>
    public bool TimeRemapEnabled { get; internal set; }

    /// <summary>
    /// The layer's Time Remap property ("ADBE Time Remapping"): source time in seconds as a
    /// function of layer time, with its keyframes and any expression. After Effects stores
    /// one on every layer that could be remapped, so it is present (value 0, unanimated)
    /// while time remapping is off; <see cref="TimeRemapEnabled"/> says whether it is on.
    /// Null for a layer with none.
    /// </summary>
    public AepProperty? TimeRemap { get; internal set; }

    // Duration of a time-based source, set by the project after all items are parsed;
    // null when After Effects would not clamp the layer's in/out to its source.
    internal double? ClampSourceDuration { get; set; }

    /// <summary>
    /// After Effects clamps a layer's in/out to a time-based source (footage with a
    /// duration, or a composition) unless time remapping is on or the layer is
    /// time-reversed. Stills and solids have zero duration. Rule per py-aep's
    /// AVLayer._should_clamp_times (MIT).
    /// </summary>
    internal static double? SourceClampDuration(AepLayer layer, AepItem source) =>
        source.ItemType is ItemType.Footage or ItemType.Composition
        && source.DurationSeconds > 0
        && !layer.TimeRemapEnabled
        && layer.Stretch >= 0
            ? source.DurationSeconds
            : null;

    private double StretchedInPoint => ClampSourceDuration is null
        ? StartTime + InPoint * Stretch
        : Math.Max(StartTime + InPoint * Stretch, StartTime);

    private double StretchedOutPoint => ClampSourceDuration is { } duration
        ? Math.Min(StartTime + OutPoint * Stretch, StartTime + duration * Stretch)
        : StartTime + OutPoint * Stretch;

    /// <summary>The layer's id, unique within the project (ldta u32 at offset 0).</summary>
    public uint Id { get; internal set; }

    /// <summary>
    /// Id (<see cref="Id"/>) of the layer's parent in the same composition, or null when
    /// the layer has no parent (ldta u32 at offset 132).
    /// </summary>
    public uint? ParentLayerId { get; internal set; }

    /// <summary>Blending mode. <see cref="BlendingMode.Normal"/> for layers without one (cameras, lights).</summary>
    public BlendingMode BlendingMode { get; internal set; }

    /// <summary>
    /// The track matte type as stored (<c>AVLayer.trackMatteType</c>). After Effects 2023+
    /// keeps the type when a layer's matte is removed, so a type other than
    /// <see cref="TrackMatteType.None"/> does not by itself mean the layer is matted: check
    /// <see cref="HasTrackMatte"/>.
    /// </summary>
    public TrackMatteType TrackMatte { get; internal set; }

    /// <summary>
    /// Id of the layer used as this layer's track matte, or null when it has none. In
    /// After Effects 2023+ files this is the stored matte layer (ldta u32 at offset 160);
    /// in older files, where the matte is always the layer directly above, it is that
    /// layer's id. Resolved once the whole composition is parsed.
    /// </summary>
    public uint? TrackMatteLayerId { get; internal set; }

    /// <summary>
    /// True when this layer is matted: it has a matte type and a matte layer
    /// (<c>AVLayer.hasTrackMatte</c>, with After Effects 2023+ semantics).
    /// </summary>
    public bool HasTrackMatte => TrackMatte != TrackMatteType.None && TrackMatteLayerId is not null;

    /// <summary>
    /// True when another layer in the composition uses this layer as its track matte
    /// (<c>AVLayer.isTrackMatte</c>). After Effects turns a matte layer's video switch off
    /// when it is chosen, but a matte whose switch is on again also renders as itself, so
    /// visibility still follows <see cref="VideoEnabled"/>.
    /// </summary>
    public bool IsTrackMatte { get; internal set; }

    // True when the ldta carries the After Effects 2023+ matte layer id field.
    internal bool StoresMatteLayerId { get; set; }

    /// <summary>True when "Preserve Underlying Transparency" is on.</summary>
    public bool PreserveTransparency { get; internal set; }

    /// <summary>
    /// The layer's Transform group ("ADBE Transform Group"), holding anchor point,
    /// position, scale, rotation and opacity. Null if the layer has none.
    /// </summary>
    public AepProperty? Transform { get; internal set; }

    // After Effects only stores a transform value that differs from its default, so
    // the accessors below return null for "default or animated". Defaults: anchor =
    // source centre (0,0 for text), position = composition centre, scale = 100%,
    // rotation = 0, opacity = 100%.

    /// <summary>Static anchor point [x, y, z] in layer pixels; null if animated or left at its default.</summary>
    public IReadOnlyList<double>? AnchorPoint => TransformValue("ADBE Anchor Point");

    /// <summary>
    /// Static position [x, y, z] in composition pixels; null if animated, left at its default,
    /// or separated into X/Y/Z Position (see <see cref="PositionDimensionsSeparated"/>).
    /// </summary>
    public IReadOnlyList<double>? Position => PositionDimensionsSeparated ? null : TransformValue("ADBE Position");

    /// <summary>True when Position is split into X Position, Y Position (and Z Position) properties.</summary>
    public bool PositionDimensionsSeparated => FindTransformProperty("ADBE Position")?.DimensionsSeparated ?? false;

    /// <summary>
    /// Static X, Y and Z Position of a layer whose position dimensions are separated, in
    /// composition pixels; each null if animated or left at its default (the composition
    /// centre for X and Y, 0 for Z). All three are null while Position is not separated:
    /// After Effects stores X/Y/Z Position on nearly every layer but ignores them then
    /// (<see cref="AepProperty.IsIgnored"/>).
    /// </summary>
    public (double? X, double? Y, double? Z) SeparatedPosition => !PositionDimensionsSeparated ? (null, null, null) : (
        TransformValue("ADBE Position_0") is [var x, ..] ? x : null,
        TransformValue("ADBE Position_1") is [var y, ..] ? y : null,
        TransformValue("ADBE Position_2") is [var z, ..] ? z : null);

    /// <summary>
    /// Static scale as fractions [x, y, z] (100% = 1.0); null if animated or left at its default.
    /// For 2D layers the z component is not meaningful.
    /// </summary>
    public IReadOnlyList<double>? Scale => TransformValue("ADBE Scale");

    /// <summary>Static 2D rotation in degrees; null if animated or left at its default.</summary>
    public double? Rotation => TransformValue("ADBE Rotate Z") is [var degrees, ..] ? degrees : null;

    /// <summary>Static opacity as a fraction (100% = 1.0); null if animated or left at its default.</summary>
    public double? Opacity => TransformValue("ADBE Opacity") is [var opacity, ..] ? opacity : null;

    /// <summary>
    /// A layer with a source (footage, solid or composition) stores its anchor point as a
    /// fraction of the source's size; source-less layers (text, shape, null) store pixels.
    /// Scales the stored value, keyframe values and spatial tangents to layer pixels, as
    /// py-aep (MIT) resolves them. Ease speeds are stored as pixels per second divided by
    /// the source height (EffectCraft's aep-format.md §3.5, verified on its case 597), so
    /// they scale by the height alone.
    /// </summary>
    internal void DenormalizeAnchorPoint(double width, double height)
    {
        if (FindTransformProperty("ADBE Anchor Point") is not { } anchor || width <= 0 || height <= 0)
            return;
        IReadOnlyList<double>? Scaled(IReadOnlyList<double>? v) =>
            v?.Select((c, i) => i == 0 ? c * width : i == 1 ? c * height : c).ToArray();
        anchor.Value = Scaled(anchor.Value);
        anchor.ValueScale = [width, height];
        foreach (var keyframe in anchor.Keyframes)
        {
            keyframe.Value = Scaled(keyframe.Value);
            keyframe.InSpatialTangent = Scaled(keyframe.InSpatialTangent);
            keyframe.OutSpatialTangent = Scaled(keyframe.OutSpatialTangent);
            keyframe.InEase = keyframe.InEase.Select(e => e with { Speed = e.Speed * height }).ToArray();
            keyframe.OutEase = keyframe.OutEase.Select(e => e with { Speed = e.Speed * height }).ToArray();
        }
    }

    /// <summary>A light layer's kind; null for other layers.</summary>
    public LightType? LightType { get; internal set; }

    /// <summary>
    /// A camera layer's <c>ADBE Camera Options Group</c> (Zoom, Depth of Field, Focus Distance, Aperture,
    /// Blur Level, in plain pixels and numbers); null for other layers. A property left at its default is
    /// not stored: Zoom 2666.67 for the 50 mm preset, Depth of Field off, Aperture 25.31, Blur Level 100.
    /// </summary>
    public AepProperty? CameraOptions { get; internal set; }

    /// <summary>
    /// A light layer's <c>ADBE Light Options Group</c> (Intensity in percent, Color as ARGB 0–255, Cone
    /// Angle, Cone Feather, Casts Shadows); null for other layers. A property left at its default is not
    /// stored: Intensity 100, white, Cone Angle 90, Cone Feather 50.
    /// </summary>
    public AepProperty? LightOptions { get; internal set; }

    /// <summary>
    /// The layer's <c>ADBE Layer Styles</c>: <c>ADBE Blend Options Group</c>, then one switch group per style, in
    /// After Effects' order (<c>dropShadow/enabled</c>, <c>innerShadow/enabled</c>, <c>outerGlow/enabled</c>,
    /// <c>innerGlow/enabled</c>, <c>bevelEmboss/enabled</c>, <c>chromeFX/enabled</c> = Satin, <c>solidFill/enabled</c> =
    /// Color Overlay, <c>gradientFill/enabled</c> = Gradient Overlay, <c>patternFill/enabled</c>, <c>frameFX/enabled</c>
    /// = Stroke), each holding that style's parameters (<c>dropShadow/opacity</c>). Null when the layer has none.
    /// </summary>
    /// <remarks>
    /// After Effects stores every style on every layer whether or not it is used: a switch group's
    /// <see cref="AepProperty.Enabled"/> is true only for a style that is applied and switched on, which is what After
    /// Effects draws. One not applied, or applied with its eye switched off, reads false. A parameter has a record only
    /// where it differs from After Effects' default, so an applied style at its defaults has none. Read from the
    /// EffectCraft corpus's After Effects 2026 saves (cases 950 to 988). The groups are read only: setting a value, a key
    /// or an expression on any of them throws <see cref="InvalidOperationException"/>.
    /// </remarks>
    public AepProperty? LayerStyles { get; internal set; }

    /// <summary>The switch groups of the styles After Effects draws on this layer (see <see cref="LayerStyles"/>).</summary>
    /// <remarks>
    /// A switch group stores 1 when its style is applied and on, 0 when applied with its eye off and 2 when not applied
    /// (EffectCraft corpus cases 950 to 988). Bit 1 is read as "not applied", so a 3, never sampled, is not listed.
    /// </remarks>
    public IEnumerable<AepProperty> AppliedLayerStyles =>
        LayerStyles?.Properties.Where(p => p.MatchName.EndsWith("/enabled", StringComparison.Ordinal) && (p.SwitchState & 3) == 1) ?? [];

    /// <summary>Finds a camera or light option by match name (e.g. <c>ADBE Camera Zoom</c>, <c>ADBE Light Intensity</c>).</summary>
    public AepProperty? FindOption(string matchName) =>
        (CameraOptions ?? LightOptions)?.Properties.FirstOrDefault(p => p.MatchName == matchName);

    /// <summary>The layer's markers in time order; times are layer time (see <see cref="ToCompositionTime"/>).</summary>
    public IReadOnlyList<AepMarker> Markers { get; internal set; } = Array.Empty<AepMarker>();

    /// <summary>Finds a property in the Transform group by match name.</summary>
    public AepProperty? FindTransformProperty(string matchName) =>
        Transform?.Properties.FirstOrDefault(p => p.MatchName == matchName);

    private IReadOnlyList<double>? TransformValue(string matchName) => FindTransformProperty(matchName)?.Value;

    /// <summary>
    /// A Transform property's pre-expression value at <paramref name="compositionTime"/>
    /// seconds of composition time, interpolating keyframes when the property is
    /// animated. Null when the property is absent or left at its default.
    /// </summary>
    public IReadOnlyList<double>? TransformValueAt(string matchName, double compositionTime) =>
        FindTransformProperty(matchName)?.ValueAtTime(ToLayerTime(compositionTime));

    /// <summary>
    /// Converts composition time to the layer's own time, the time base of its keyframes:
    /// <c>(compositionTime − StartTime) ÷ Stretch</c>. A reversed layer (negative stretch) runs
    /// its layer time backwards.
    /// </summary>
    public double ToLayerTime(double compositionTime) =>
        Stretch == 0 ? compositionTime - StartTime : (compositionTime - StartTime) / Stretch;

    /// <summary>Converts layer time (e.g. <see cref="AepKeyframe.Time"/>) to composition time: <c>StartTime + layerTime × Stretch</c>.</summary>
    public double ToCompositionTime(double layerTime) => StartTime + layerTime * (Stretch == 0 ? 1 : Stretch);

    /// <summary>
    /// The layer's on-screen text copy, decoded from the text-document EngineData
    /// blob. Null for non-text layers; "" when the text run is empty. Read
    /// structurally (all runs concatenated) with a heuristic fallback. Paragraphs end in <c>\r</c>; the closing
    /// <c>\r</c> After Effects ends the document with is left out, and trailing spaces, whitespace-only text and
    /// empty last paragraphs are kept (since 0.18.0; before, all trailing whitespace was trimmed). The text
    /// <see cref="SetSourceText"/> sets is read back as set, with its line breaks as <c>\r</c>. The fallback, used
    /// only for a document the structural reader cannot parse (none in the corpus), keeps trailing spaces too but
    /// reads whitespace-only text as "": it picks the last string with a visible character.
    /// </summary>
    public string? SourceText { get; internal set; }

    /// <summary>
    /// PostScript names of the fonts the text layer's document references, in order
    /// (e.g. "Heebo-ExtraBold"). Empty for non-text layers or when the EngineData
    /// could not be parsed structurally. Useful for knowing which fonts a template
    /// requires before rendering.
    /// </summary>
    public IReadOnlyList<string> Fonts { get; internal set; } = Array.Empty<string>();

    /// <summary>
    /// The text layer's copy split into styled runs (per-character StyleRun), each
    /// carrying its own font, size, and fill/stroke colour. One run for uniform text;
    /// several when the copy mixes styles. Empty for non-text layers or when the
    /// EngineData could not be parsed structurally.
    /// </summary>
    public IReadOnlyList<AepTextRun> TextRuns { get; internal set; } = Array.Empty<AepTextRun>();

    /// <summary>
    /// The text layer's paragraphs (per-paragraph ParagraphRun), in order, each with its own text and settings.
    /// Empty for non-text layers or when the EngineData could not be parsed structurally.
    /// </summary>
    public IReadOnlyList<AepTextParagraph> TextParagraphs { get; internal set; } = Array.Empty<AepTextParagraph>();

    /// <summary>
    /// The first paragraph's justification (<see cref="TextParagraphs"/>[0]'s), or null for non-text layers and
    /// documents that don't store one.
    /// </summary>
    public TextJustification? TextJustification { get; internal set; }

    /// <summary>True for box (paragraph) text; false for point text and non-text layers.</summary>
    public bool IsBoxText { get; internal set; }

    /// <summary>
    /// True when the text layer's lines run vertically (After Effects' <c>lineOrientation</c> other than horizontal);
    /// false for horizontal text and non-text layers.
    /// </summary>
    /// <remarks>
    /// Horizontal text stores no orientation; vertical right to left stores 2 (EffectCraft corpus case 575). Vertical
    /// left to right was not sampled, so any stored orientation other than 0 reads as vertical.
    /// </remarks>
    public bool IsVerticalText { get; internal set; }

    /// <summary>The <c>btdk</c> list holding the text document; null for non-text layers and for a document found
    /// only outside one.</summary>
    internal RifxList? TextDocumentList { get; set; }

    /// <summary>Why <see cref="SetSourceText"/> refuses the layer's document although it has one: the layer holds
    /// more than one, or its Source Text keeps a key list (keyed Source Text, of which no sample exists).</summary>
    internal string? TextDocumentRefusal { get; set; }

    /// <summary>
    /// Replaces the text layer's characters, to be written by <see cref="AepProject.Save(Stream)"/>, and keeps
    /// its font, size, colours and paragraph settings. A line break (<c>\r\n</c>, <c>\n</c> or <c>\r</c>) is
    /// stored as <c>\r</c>, which starts a new paragraph; paragraph <c>n</c> takes the settings of the old
    /// paragraph <c>n</c>, and paragraphs past the old ones take the last one's. A text with several styles keeps
    /// them: the unchanged start and end of the text keep their characters' styles, the changed middle takes the
    /// styles of the characters it replaces in order, and inserted text takes the style of the character before
    /// it (after it, at the start), as typing over a selection does; between two styles, the right side after a
    /// paragraph end, or after a symbol when the right character is of its kind (digit, letter, space), so
    /// <c>$250</c> set to <c>$1,250</c> keeps a superscript <c>$</c> alone. Manual kerning, which belongs
    /// to the old characters, is removed, and the line layout After Effects caches is cleared for it to lay
    /// the text out again. <see cref="SourceText"/>, <see cref="TextRuns"/> and the other text properties are
    /// read again from the new document. An enabled Source Text expression still decides the rendered text
    /// (replace or disable it with <see cref="AepProperty.SetExpression"/> or
    /// <see cref="AepProperty.SetExpressionEnabled"/> on the <c>ADBE Text Document</c> property under
    /// <see cref="Text"/>), and a Source Text exposed in the Essential Graphics panel keeps the panel's own stored value
    /// (<see cref="AepEssentialProperty"/>). The layer's name is not changed.
    /// </summary>
    /// <exception cref="ArgumentException">The text holds a control character other than a line break (a tab
    /// included: no document stores one to compare with), or half of a surrogate pair.</exception>
    /// <exception cref="InvalidOperationException">The layer holds no text document this library can rewrite
    /// or Source Text is animated (it keeps a key list, or the layer holds more than one text document).</exception>
    public void SetSourceText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (TextDocumentList is not { RawPayload: { } payload } list)
            throw new InvalidOperationException($"'{Name}' holds no text document this library can rewrite");
        if (TextDocumentRefusal is not null
            || Text?.Properties.FirstOrDefault(p => p.MatchName == "ADBE Text Document") is { } sourceText
            && (sourceText.KeyframeCount > 0 || sourceText.Keyframes.Count > 0))
            throw new InvalidOperationException(
                $"'{Name}' has Source Text keyframes ({TextDocumentRefusal ?? "keys are read"}); setting animated Source Text is not supported");
        var rewritten = TextDocumentEdit.ReplaceText(payload, text);
        list.RawPayload = rewritten;
        ApplyTextDocument(this, rewritten);
    }

    /// <summary>The text box [width, height] in layer pixels; null for point text and non-text layers.</summary>
    public IReadOnlyList<double>? TextBoxSize { get; internal set; }

    /// <summary>
    /// The text box's top-left corner [x, y] in layer pixels, relative to the layer's
    /// origin (the anchor of a text layer); null for point text and non-text layers.
    /// </summary>
    public IReadOnlyList<double>? TextBoxPosition { get; internal set; }

    /// <summary>
    /// Transform properties only a 3D layer uses. A 2D layer keeps them, with any keys and expression, from when it
    /// was 3D, and After Effects ignores them (<see cref="AepProperty.IsIgnored"/>).
    /// </summary>
    internal static readonly IReadOnlySet<string> ThreeDOnlyTransform =
        new HashSet<string> { "ADBE Position_2", "ADBE Orientation", "ADBE Rotate X", "ADBE Rotate Y" };

    /// <summary>
    /// Transform properties a camera or light stores but does not use: it has no opacity or scale. Every camera and
    /// light of the corpus and of a private set of 128 projects holds 1 and [1, 1, 1], never keyed or driven by an
    /// expression, and EffectCraft's survey of 839 files finds them with no effect (aep-format.md, tdsb). An ambient
    /// light also stores a Position it does not use: it lights every layer alike.
    /// </summary>
    internal static readonly IReadOnlySet<string> UnusedByCameraOrLight = new HashSet<string> { "ADBE Opacity", "ADBE Scale" };

    // An ambient light's Position, and its X/Y/Z Position should its dimensions be separated (a point light separated
    // and then made ambient keeps them).
    private static readonly IReadOnlySet<string> UnusedByAmbientLight =
        new HashSet<string> { "ADBE Position", "ADBE Position_0", "ADBE Position_1", "ADBE Position_2" };

    // Known by its type or, where the ldta block is too short to hold the type, by its camera or light options.
    private bool IsCameraOrLight =>
        LayerType is AepSharp.LayerType.Camera or AepSharp.LayerType.Light || CameraOptions is not null || LightOptions is not null;

    // Whether the layer is 3D. A camera or light is 3D whatever its 3D switch says (every one in the corpus has it
    // set, but its keys must not hang on that), known by its type or, where the ldta block is too short to hold the
    // type, by its camera or light options.
    private bool IsThreeD => ThreeDEnabled || IsCameraOrLight;

    // Marks the Transform properties After Effects ignores on this kind of layer: the 3D-only ones of a 2D layer, and
    // those a camera or light does not use. Called once the layer's 3D switch, type, options and Transform group
    // are read.
    internal void MarkUnusedTransform()
    {
        if (Transform is null)
            return;
        foreach (var property in Transform.Properties)
        {
            property.UnusedOnTwoDLayer = !IsThreeD && ThreeDOnlyTransform.Contains(property.MatchName);
            property.UnusedByCameraOrLight = IsCameraOrLight
                && (UnusedByCameraOrLight.Contains(property.MatchName)
                    || (LightType == AepSharp.LightType.Ambient && UnusedByAmbientLight.Contains(property.MatchName)));
        }
    }

    /// <summary>
    /// Every layer root property group <see cref="Parse"/> reads, with its reader, in reading order. Parse reads through
    /// this table, so it is the record of what is read: ReaderCompletenessTests fails on a root group a file holds that
    /// is neither here nor on its known-gaps list. A reader gets the layer, the group, the layer's list and the
    /// composition's time base.
    /// </summary>
    internal static readonly IReadOnlyList<(string MatchName, Action<AepLayer, RifxList, RifxList, uint> Read)> RootGroupReaders =
    [
        ("ADBE Effect Parade", (layer, group, _, _) =>
            layer.Effects = AepProperty.ParseFromList(group, "ADBE Effect Parade", layer.Project?.EffectDefinitions).Properties),
        // Each mask is an "ADBE Mask Atom" whose entries start with an mkif block before its property list, so count
        // the atoms by match name rather than as parsed groups.
        ("ADBE Mask Parade", (layer, group, _, _) =>
        {
            layer.MaskCount = AepProperty.PairMatchNames(group).matchNames.Count(n => n == "ADBE Mask Atom");
            layer.Masks = AepMask.ParseParade(group);
        }),
        ("ADBE Marker", (layer, _, head, timeBase) => layer.Markers = AepMarker.FromHolder(head, timeBase)),
        ("ADBE Camera Options Group", (layer, group, _, _) => layer.CameraOptions = AepProperty.ParseFromList(group, "ADBE Camera Options Group")),
        ("ADBE Light Options Group", (layer, group, _, _) => layer.LightOptions = AepProperty.ParseFromList(group, "ADBE Light Options Group")),
        ("ADBE Layer Styles", (layer, group, _, _) =>
        {
            layer.LayerStyles = AepProperty.ParseFromList(group, "ADBE Layer Styles");
            foreach (var style in Descendants([layer.LayerStyles]))
                style.InLayerStyles = true;
        }),
        ("ADBE Time Remapping", (layer, group, _, _) =>
        {
            layer.TimeRemap = AepProperty.ParseFromList(group, "ADBE Time Remapping");
            layer.TimeRemapEnabled = layer.TimeRemap.IsAnimated;
        }),
        ("ADBE Root Vectors Group", (layer, group, _, _) => layer.Contents = AepProperty.ParseFromList(group, "ADBE Root Vectors Group")),
        ("ADBE Transform Group", (layer, group, _, _) => layer.Transform = AepProperty.ParseFromList(group, "ADBE Transform Group")),
        ("ADBE Text Properties", (layer, group, head, _) =>
        {
            layer.Text = AepProperty.ParseFromList(group, "ADBE Text Properties");
            PopulateTextContent(layer, head);
            layer.TextAnimatorCount = layer.Text.Properties.FirstOrDefault(p => p.MatchName == "ADBE Text Animators")?.Properties.Count ?? 0;
        }),
    ];

    /// <param name="timeBase">
    /// The containing composition's internal timebase (units per second, cdta offset 8),
    /// used to convert keyframe times. Zero leaves keyframe times unresolved (NaN).
    /// </param>
    internal static AepLayer Parse(RifxList layerHead, AepProject project, uint timeBase = 0)
    {
        var layer = new AepLayer { Project = project };

        // ldta block — quality at offset 4, bit flags at offset 37-39, source ID at offset 40
        var ldtaBlock = layerHead.FindByType("ldta");
        if (ldtaBlock == null)
            throw new InvalidDataException("Missing ldta block in layer");
        var ldta = ldtaBlock.GetBytes();
        layer.HeaderBlock = ldtaBlock;

        layer.Id = BinaryPrimitives.ReadUInt32BigEndian(ldta);
        layer.Quality = (LayerQuality)BinaryPrimitives.ReadUInt16BigEndian(ldta.AsSpan(4));
        ReadCompositingFields(layer, ldta);

        // Times are (signed dividend, unsigned divisor) pairs: start at 12, in at 20,
        // out at 28. The divisor is the time base (frame rate × 1000 for comps).
        layer.StartTime = ReadTime(ldta, 12);
        layer.InPoint = ReadTime(ldta, 20);
        layer.OutPoint = ReadTime(ldta, 28);
        layer.SourceId = BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(40));

        // Bit flags from bytes at offsets 37, 38, 39
        byte bits0 = ldta[37];
        byte bits1 = ldta[38];
        byte bits2 = ldta[39];

        layer.SamplingMode = (LayerSamplingMode)((bits0 & (1 << 6)) >> 6);
        layer.FrameBlendMode = (LayerFrameBlendMode)((bits0 & (1 << 2)) >> 2);
        layer.GuideEnabled = ((bits0 & (1 << 1)) >> 1) == 1;
        layer.NullLayer = (bits1 & (1 << 7)) != 0;
        layer.SoloEnabled = ((bits1 & (1 << 3)) >> 3) == 1;
        layer.ThreeDEnabled = ((bits1 & (1 << 2)) >> 2) == 1;
        layer.AdjustmentLayerEnabled = ((bits1 & (1 << 1)) >> 1) == 1;
        layer.CollapseTransformEnabled = ((bits2 & (1 << 7)) >> 7) == 1;
        layer.ShyEnabled = ((bits2 & (1 << 6)) >> 6) == 1;
        layer.LockEnabled = ((bits2 & (1 << 5)) >> 5) == 1;
        layer.FrameBlendEnabled = ((bits2 & (1 << 4)) >> 4) == 1;
        layer.MotionBlurEnabled = ((bits2 & (1 << 3)) >> 3) == 1;
        layer.EffectsEnabled = ((bits2 & (1 << 2)) >> 2) == 1;
        layer.AudioEnabled = ((bits2 & (1 << 1)) >> 1) == 1;
        layer.VideoEnabled = (bits2 & 1) == 1;

        // Layer name
        var nameBlock = layerHead.FindByType("Utf8");
        layer.NameBlock = nameBlock;
        if (nameBlock != null)
            layer.Name = nameBlock.ToAsciiString();

        // Parse properties via tdgp groups
        var (rootTDGP, _) = AepProperty.IndexedGroupToMap(layerHead.SublistMerge("tdgp"));

        foreach (var (matchName, read) in RootGroupReaders)
        {
            if (rootTDGP.TryGetValue(matchName, out var group))
                read(layer, group, layerHead, timeBase);
        }

        // An effect's mask parameter stores the id of the mask it names; as a value it is that mask's 1-based index,
        // 0 for None, and null when the id names no mask on the layer.
        void ResolveMasks(IEnumerable<AepProperty> properties)
        {
            foreach (var property in properties)
            {
                if (property.MaskReferenceId is { } id)
                    property.Value = id == 0 ? [0] : layer.Masks.Select((m, i) => (m, i)).FirstOrDefault(x => x.m.Id == id) is { m: not null } found ? [found.i + 1] : null;
                ResolveMasks(property.Properties);
            }
        }
        ResolveMasks(layer.Effects);
        layer.MarkUnusedTransform();

        if (timeBase != 0)
        {
            foreach (var root in layer.Effects.Append(layer.Transform).Append(layer.Text).Append(layer.Contents).Append(layer.TimeRemap)
                         .Append(layer.CameraOptions).Append(layer.LightOptions).Append(layer.LayerStyles)
                         .Concat(layer.Masks.SelectMany(m => m.Properties)))
                AssignTimeBase(root, timeBase);
        }

        return layer;
    }

    // ldta layout past the name (bytes 96+), per py-aep's LdtaChunk (MIT): blending mode
    // u8 at 99, transfer flags at 103 (bit 0 preserve transparency, bit 1 dancing
    // dissolve), track matte type u8 at 107, stretch divisor u32 at 108 (dividend s32 at
    // 8), layer type u8 at 131, parent layer id u32 at 132, and — in files from After Effects 2023 on — the
    // matte layer id u32 at 160. Shorter (older or synthetic) ldta blocks keep defaults.
    private static void ReadCompositingFields(AepLayer layer, byte[] ldta)
    {
        if (ldta.Length >= 104)
        {
            layer.PreserveTransparency = (ldta[103] & 1) != 0;
            layer.BlendingMode = ToBlendingMode(ldta[99], dancingDissolve: (ldta[103] & (1 << 1)) != 0);
        }
        if (ldta.Length >= 108)
            layer.TrackMatte = ldta[107] <= (byte)TrackMatteType.LumaInverted ? (TrackMatteType)ldta[107] : TrackMatteType.None;
        if (ldta.Length >= 112)
        {
            var dividend = BinaryPrimitives.ReadInt32BigEndian(ldta.AsSpan(8));
            var divisor = BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(108));
            if (dividend != 0 && divisor != 0)
                layer.Stretch = (double)dividend / divisor;
        }
        if (ldta.Length >= 132)
            layer.LayerType = (LayerType)ldta[131];
        if (ldta.Length >= 136)
        {
            var parent = BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(132));
            layer.ParentLayerId = parent == 0 ? null : parent;
        }
        if (ldta.Length >= 140 && layer.LayerType == AepSharp.LayerType.Light
            && BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(136)) is var light and <= (uint)AepSharp.LightType.Ambient)
            layer.LightType = (AepSharp.LightType)light;
        if (ldta.Length >= 164)
        {
            var matte = BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(160));
            layer.StoresMatteLayerId = true;
            layer.TrackMatteLayerId = matte == 0 ? null : matte;
        }
    }

    /// <summary>Gives each layer parameter of the composition's effects the layers it can name: the same
    /// composition's. An effect's parameters are its direct children (from its parT).</summary>
    internal static void BindLayerParameters(IReadOnlyList<AepLayer> layers)
    {
        foreach (var parameter in layers.SelectMany(l => l.Effects).SelectMany(e => e.Properties))
            if (parameter.PropertyType == PropertyType.LayerSelect)
                parameter.LayerScope = layers;
    }

    /// <summary>
    /// Resolves track mattes across a composition's layers (in stacking order, top first),
    /// per <c>AVLayer.trackMatteLayer</c> / <c>isTrackMatte</c>. After Effects 2023+ stores
    /// the matte layer id; a zero id there means no matte even when a type is stored
    /// (<c>removeTrackMatte()</c> keeps the type). Older files have no id field and the
    /// matte of a layer with a type is the layer directly above.
    /// </summary>
    internal static void ResolveTrackMattes(IReadOnlyList<AepLayer> layers)
    {
        for (var i = 0; i < layers.Count; i++)
        {
            var layer = layers[i];
            if (!layer.StoresMatteLayerId && layer.TrackMatte != TrackMatteType.None && i > 0)
                layer.TrackMatteLayerId = layers[i - 1].Id;
        }

        var mattes = layers.Where(l => l.HasTrackMatte).Select(l => l.TrackMatteLayerId!.Value).ToHashSet();
        foreach (var layer in layers)
            layer.IsTrackMatte = mattes.Contains(layer.Id);
    }

    // The stored value is the After Effects SDK PF_Xfer transfer mode; mapping per
    // py-aep's _BLENDING_MODE_BINARY_MAP. 0 appears on cameras, lights and nulls.
    internal static BlendingMode ToBlendingMode(byte raw, bool dancingDissolve = false) => raw switch
    {
        3 => dancingDissolve ? BlendingMode.DancingDissolve : BlendingMode.Dissolve,
        4 => BlendingMode.Add,
        5 => BlendingMode.Multiply,
        6 => BlendingMode.Screen,
        7 => BlendingMode.Overlay,
        8 => BlendingMode.SoftLight,
        9 => BlendingMode.HardLight,
        10 => BlendingMode.Darken,
        11 => BlendingMode.Lighten,
        12 => BlendingMode.ClassicDifference,
        13 => BlendingMode.Hue,
        14 => BlendingMode.Saturation,
        15 => BlendingMode.Color,
        16 => BlendingMode.Luminosity,
        17 => BlendingMode.StencilAlpha,
        18 => BlendingMode.StencilLuma,
        19 => BlendingMode.SilhouetteAlpha,
        20 => BlendingMode.SilhouetteLuma,
        21 => BlendingMode.LuminescentPremul,
        22 => BlendingMode.AlphaAdd,
        23 => BlendingMode.ClassicColorDodge,
        24 => BlendingMode.ClassicColorBurn,
        25 => BlendingMode.Exclusion,
        26 => BlendingMode.Difference,
        27 => BlendingMode.ColorDodge,
        28 => BlendingMode.ColorBurn,
        29 => BlendingMode.LinearDodge,
        30 => BlendingMode.LinearBurn,
        31 => BlendingMode.LinearLight,
        32 => BlendingMode.VividLight,
        33 => BlendingMode.PinLight,
        34 => BlendingMode.HardMix,
        35 => BlendingMode.LighterColor,
        36 => BlendingMode.DarkerColor,
        37 => BlendingMode.Subtract,
        38 => BlendingMode.Divide,
        _ => BlendingMode.Normal,
    };

    private static void AssignTimeBase(AepProperty? property, uint timeBase)
    {
        if (property is null)
            return;
        // A property's own time scale (tdb4 @12) wins: it carries the layer's stretch.
        property.LayerTimeBase = timeBase;
        foreach (var keyframe in property.Keyframes)
        {
            if (keyframe.TimeBase == 0)
                keyframe.TimeBase = timeBase;
        }
        foreach (var child in property.Properties)
            AssignTimeBase(child, timeBase);
    }

    private static double ReadTime(byte[] ldta, int offset)
    {
        if (ldta.Length < offset + 8)
            return 0;
        var dividend = BinaryPrimitives.ReadInt32BigEndian(ldta.AsSpan(offset));
        var divisor = BinaryPrimitives.ReadUInt32BigEndian(ldta.AsSpan(offset + 4));
        return divisor == 0 ? 0 : (double)dividend / divisor;
    }

    /// <summary>
    /// Decodes the layer's text-document EngineData blob into <see cref="SourceText"/>,
    /// <see cref="Fonts"/>, and <see cref="TextRuns"/>. The blob is located via the
    /// "btdk" list's opaque payload (with an ANON-block fallback). Prefers the
    /// structural parse; falls back to the heuristic for text-only when a blob won't
    /// parse.
    /// </summary>
    private static void PopulateTextContent(AepLayer layer, RifxList layerHead)
    {
        var documents = new List<(RifxList Owner, RifxList Document)>();
        FindBtdkLists(layerHead, documents);
        layer.TextDocumentList = documents.Count > 0 ? documents[0].Document : null;
        if (documents.Count > 1)
            layer.TextDocumentRefusal = $"the layer holds {documents.Count} text documents";
        else if (documents.Count == 1 && documents[0].Owner.SublistFind("tdbs")?.SublistFind("list") is not null)
            layer.TextDocumentRefusal = "its Source Text holds a key list";
        var bytes = layer.TextDocumentList?.RawPayload ?? FindAnomalousEngineData(layerHead);
        if (bytes is not null)
            ApplyTextDocument(layer, bytes);
    }

    private static void ApplyTextDocument(AepLayer layer, byte[] bytes)
    {
        try
        {
            var document = EngineTextExtractor.Extract(EngineDataParser.Parse(bytes));
            if (document is not null)
            {
                layer.SourceText = document.Text;
                layer.Fonts = document.Fonts;
                layer.TextRuns = BuildTextRuns(document);
                layer.TextParagraphs = document.Paragraphs.Select(p => new AepTextParagraph
                {
                    Text = p.Text,
                    Justification = p.Justification,
                    FirstLineIndent = p.FirstLineIndent,
                    StartIndent = p.StartIndent,
                    EndIndent = p.EndIndent,
                    SpaceBefore = p.SpaceBefore,
                    SpaceAfter = p.SpaceAfter,
                    AutoLeadingFactor = p.AutoLeadingFactor,
                    LeadingType = p.LeadingType,
                    AutoHyphenate = p.AutoHyphenate,
                    HangingRoman = p.HangingRoman,
                    EveryLineComposer = p.EveryLineComposer,
                    Direction = p.Direction,
                    Composer = p.Composer,
                }).ToList();
                layer.TextJustification = layer.TextParagraphs.Count > 0 ? layer.TextParagraphs[0].Justification : null;
                layer.IsBoxText = document.IsBoxText;
                layer.IsVerticalText = document.LineOrientation is { } orientation && orientation != 0;
                layer.TextBoxSize = document.BoxSize;
                layer.TextBoxPosition = document.BoxPosition;
                return;
            }
        }
        catch (InvalidDataException)
        {
            // malformed EngineData — fall through to the tolerant heuristic
        }

        layer.SourceText = EngineData.ExtractDisplayText(bytes);
    }

    private static List<AepTextRun> BuildTextRuns(EngineModel.EngineTextDocument document)
    {
        var runs = new List<AepTextRun>(document.StyledRuns.Count);
        foreach (var run in document.StyledRuns)
        {
            string? fontName = null;
            if (run.FontIndex is { } i && i >= 0 && i < document.Fonts.Count)
                fontName = document.Fonts[i];

            runs.Add(new AepTextRun
            {
                Text = run.Text,
                FontName = fontName,
                FontSize = run.FontSize,
                FillColor = run.Fill,
                StrokeColor = run.Stroke,
                Tracking = run.Tracking,
                FontCaps = run.FontCaps,
                Leading = run.Leading,
                FauxBold = run.FauxBold,
                FauxItalic = run.FauxItalic,
                HorizontalScale = run.HorizontalScale,
                VerticalScale = run.VerticalScale,
                BaselineShift = run.BaselineShift,
                Kerning = run.Kerning,
                FontBaseline = run.FontBaseline,
                Ligatures = run.Ligatures,
                BaselineDirection = run.BaselineDirection,
                Tsume = run.Tsume,
                NoBreak = run.NoBreak,
                ApplyFill = run.ApplyFill,
                ApplyStroke = run.ApplyStroke,
                StrokeOverFill = run.StrokeOverFill,
                StrokeLineJoin = run.StrokeLineJoin,
                StrokeWidth = run.StrokeWidth,
                DigitSet = run.DigitSet,
            });
        }
        return runs;
    }

    /// <summary>
    /// The layer's text-document EngineData lives in the "btdk" list, whose raw payload the reader captures
    /// opaquely — a stable format anchor. Fallback (read only, never rewritten): an anomalous (ANON) block
    /// carrying the EngineData string signature, for variants where the blob sits outside a btdk list.
    /// </summary>
    private static void FindBtdkLists(RifxList list, List<(RifxList Owner, RifxList Document)> found)
    {
        foreach (var block in list.Blocks)
        {
            if (block.Data is not RifxList sub)
                continue;
            if (sub.Identifier == "btdk" && sub.RawPayload is not null)
                found.Add((list, sub));
            else
                FindBtdkLists(sub, found);
        }
    }

    private static byte[]? FindAnomalousEngineData(RifxList list)
    {
        foreach (var block in list.Blocks)
        {
            if (block.IsAnomalous && block.Data is byte[] bytes && HasEngineDataSignature(bytes))
                return bytes;
            if (block.Data is RifxList sub)
            {
                var found = FindAnomalousEngineData(sub);
                if (found != null)
                    return found;
            }
        }
        return null;
    }

    private static bool HasEngineDataSignature(byte[] bytes)
    {
        // The EngineData run strings begin with '(' + FE FF (UTF-16BE BOM).
        for (var i = 0; i + 2 < bytes.Length; i++)
            if (bytes[i] == 0x28 && bytes[i + 1] == 0xFE && bytes[i + 2] == 0xFF)
                return true;
        return false;
    }
}
