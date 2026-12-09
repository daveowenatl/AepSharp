using System.Buffers.Binary;
using System.Text;
using AepSharp.Rifx;

namespace AepSharp;

public class AepProperty
{
    public string MatchName { get; internal set; } = "";
    public string Name { get; internal set; } = "";
    public string Label { get; internal set; } = "";
    public uint Index { get; internal set; }
    public PropertyType PropertyType { get; internal set; } = PropertyType.Custom;
    public IReadOnlyList<AepProperty> Properties => properties ??= PropertyList.AsReadOnly();
    private IReadOnlyList<AepProperty>? properties;
    // Filled by the parser; read-only outside, as the file is not rebuilt from it.
    internal List<AepProperty> PropertyList { get; } = new();
    public IReadOnlyList<string> SelectOptions { get; internal set; } = Array.Empty<string>();

    /// <summary>
    /// The property's static value as raw components (e.g. [x, y, z] for Position,
    /// one element for scalars like Opacity). Values are exposed in the units the file stores them in:
    /// percent-typed properties are fractions (100% = 1.0). The exception is the Anchor Point of a layer with a
    /// source, which the file stores as a fraction of the source's size and which is exposed in pixels.
    /// Null for groups, for properties without a static value, and for animated
    /// properties (use <see cref="Keyframes"/> and <see cref="ValueAtTime"/>).
    /// </summary>
    public IReadOnlyList<double>? Value { get; internal set; }

    /// <summary>
    /// Number of keyframes on the property, read from the keyframe list header
    /// (lhd3). Zero for static properties and groups. A property can carry a
    /// single keyframe, which After Effects still treats as animated.
    /// </summary>
    public int KeyframeCount { get; internal set; }

    /// <summary>True when the property has keyframes (its value varies over time).</summary>
    public bool IsAnimated => KeyframeCount > 0;

    /// <summary>Number of value components (e.g. 3 for Position, 1 for Opacity). Zero for groups.</summary>
    public int Dimensions { get; internal set; }

    /// <summary>
    /// True for spatial properties (Position, Anchor Point, effect points), whose
    /// keyframes carry spatial tangents and interpolate along a path.
    /// </summary>
    public bool IsSpatial { get; internal set; }

    /// <summary>
    /// Decoded keyframes in time order. Empty for static properties. Colour keyframes
    /// carry ARGB 0–255; keyframes whose kind has no numeric value (markers, shapes)
    /// have a null <see cref="AepKeyframe.Value"/>.
    /// </summary>
    public IReadOnlyList<AepKeyframe> Keyframes
    {
        get => keyframes;
        internal set
        {
            keyframes = value;
            for (var i = 0; i < value.Count; i++)
                value[i].Bind(this, i);
        }
    }

    private IReadOnlyList<AepKeyframe> keyframes = Array.Empty<AepKeyframe>();

    /// <summary>
    /// The property's expression source, or null if it has none. An enabled
    /// expression overrides the keyframed or static value at render time; this
    /// library does not evaluate expressions. Set it with <see cref="SetExpression"/>.
    /// </summary>
    public string? Expression { get; internal set; }

    /// <summary>True when <see cref="Expression"/> is present and not disabled; set it with <see cref="SetExpressionEnabled"/>.</summary>
    public bool ExpressionEnabled { get; internal set; }

    /// <summary>
    /// False when the property or group is switched off (e.g. a shape layer's Fill with its
    /// eye toggled off). Read from bit 0 of byte 3 of the tdsb block, per py-aep's TdsbChunk.
    /// </summary>
    public bool Enabled { get; internal set; } = true;

    /// <summary>Byte 3 of the tdsb block as stored (<see cref="Enabled"/> is its bit 0); null when there is none.</summary>
    internal byte? SwitchState { get; set; }

    /// <summary>True inside a layer's Layer Styles group, whose edits are refused until they are verified.</summary>
    internal bool InLayerStyles { get; set; }

    /// <summary>
    /// True when a separable property (a layer's Position) is split into X/Y/Z Position
    /// followers ("ADBE Position_0/_1/_2"), which then hold the values. Bit 3 of byte 2 of
    /// the tdsb block, per py-aep's TdsbChunk (not bit 1 of byte 3: that marks a record still at its default, which the
    /// Timeline hides among the modified properties, and is also set on the unseparated Position of an ambient or
    /// environment light).
    /// </summary>
    public bool DimensionsSeparated { get; internal set; }

    /// <summary>
    /// True when After Effects ignores this property's own value and keys: a Position whose dimensions are separated
    /// (X/Y/Z Position hold them), an X/Y/Z Position ("ADBE Position_0/_1/_2") while they are not (Position
    /// holds them), a property only a 3D layer uses (Z Position, Orientation, X and Y Rotation) on a 2D layer,
    /// which keeps it from when it was 3D, or the Opacity and Scale a camera or light stores (and an ambient light's
    /// Position), which it does not use. Its own value and keys have no effect on what After Effects renders:
    /// <see cref="SetValue"/>, <see cref="AddKeyframe"/>, <see cref="RemoveKeyframe"/> and a key's
    /// <see cref="AepKeyframe.SetValue"/> and <see cref="AepKeyframe.SetTime"/> refuse such a property, as an edit
    /// to it would save and change nothing, and so do <see cref="SetExpression"/> and <see cref="SetExpressionEnabled"/>.
    /// </summary>
    // The same methods refuse an effect's group markers, which are not parameters.
    public bool IsIgnored => DimensionsSeparated || UnusedFollower || UnusedOnTwoDLayer || UnusedByCameraOrLight;

    /// <summary>True for X/Y/Z Position of a Transform group whose Position is not separated.</summary>
    internal bool UnusedFollower { get; set; }

    /// <summary>True for a 3D-only Transform property (<see cref="AepLayer.ThreeDOnlyTransform"/>) of a 2D layer.</summary>
    internal bool UnusedOnTwoDLayer { get; set; }

    /// <summary>True for a Transform property a camera or light does not use (<see cref="AepLayer.UnusedByCameraOrLight"/>).</summary>
    internal bool UnusedByCameraOrLight { get; set; }

    /// <summary>
    /// For a layer-select effect parameter (e.g. Layer Control): the <see cref="AepLayer.Id"/>
    /// of the referenced layer in the same composition, or null when none is chosen or the
    /// property is not a layer reference. Read from the value's <c>tdpi</c> block.
    /// </summary>
    public uint? LayerReferenceId { get; internal set; }

    /// <summary>
    /// For a layer parameter of an effect, the layers of its composition: the layers it can name. This is the
    /// composition's own <see cref="AepItem.CompositionLayers"/> list, not a copy, so it follows any change to it.
    /// </summary>
    internal IReadOnlyList<AepLayer>? LayerScope { get; set; }

    // A mask parameter's stored choice, as the mask's id (tdli); resolved to an index into the layer's masks by
    // AepLayer once its masks are read. Null where the parameter keeps its default.
    internal uint? MaskReferenceId { get; set; }

    /// <summary>
    /// For a path property (a mask's <c>ADBE Mask Shape</c>, a shape group's <c>ADBE Vector Shape</c>):
    /// the static path, or null when the property holds none (an expression may build it; see
    /// <see cref="Expression"/>) or the property is not a path.
    /// </summary>
    public AepPath? Path { get; internal set; }

    /// <summary>The <c>tdbs</c> list the static value was read from; the chunk <see cref="SetValue"/> writes.</summary>
    internal RifxList? ValueList { get; set; }

    /// <summary>
    /// The <c>tdbs</c> list the metadata and any expression were read from: <see cref="ValueList"/> for a value, the
    /// one inside <c>btds</c> for Source Text and inside <c>om-s</c> for a path.
    /// </summary>
    internal RifxList? MetadataList { get; set; }

    /// <summary>True for a path (a mask's shape, a shape layer's Path): its value is a shape, not numbers.</summary>
    internal bool IsPathValue { get; set; }

    /// <summary>What a <c>tdsn</c> holds for a group, effect or mask left at its default name.</summary>
    internal const string DefaultNameMarker = "-_0_/-";

    /// <summary>The name a user gave, from a <c>tdsn</c> block; null when it is empty or the default name's marker.</summary>
    internal static string? UserName(RifxBlock? tdsn) =>
        tdsn?.ToAsciiString() is { Length: > 0 } name && name != DefaultNameMarker ? name : null;

    /// <summary>The owning layer's time base, which keys use when the property's own time scale (tdb4 @12) is 0.</summary>
    internal uint LayerTimeBase { get; set; }

    /// <summary>An effect parameter's definition (<c>pard</c>): its kind, default and slider range.</summary>
    internal RifxBlock? Definition { get; set; }

    /// <summary>The group (<c>tdgp</c>) whose value record this is or goes in: an effect parameter's effect's, or a
    /// mask property's mask's.</summary>
    internal RifxList? EffectValues { get; set; }

    /// <summary>The match names of the group's properties in order (an effect's <c>parT</c>, or a mask's), to place a
    /// new value record.</summary>
    internal IReadOnlyList<string>? EffectParameterOrder { get; set; }

    /// <summary>True when <see cref="Definition"/> is this effect's own, not borrowed from another instance.</summary>
    internal bool OwnsDefinition { get; set; }

    /// <summary>The layer's width over its height (its source's, or the comp's), which a point's record holds.</summary>
    internal double LayerAspect { get; set; } = 1;

    /// <summary>
    /// True in a project of 32 bits per channel, whose colour picker allows an effect colour beyond white (a channel
    /// above 255 in the units <see cref="Value"/> uses), so <see cref="CheckRange"/> caps a channel only below.
    /// </summary>
    internal bool OverbrightColors { get; set; }

    /// <summary>
    /// Where a parameter kept in its effect's data has its value (Levels' and Hue/Saturation's master values); null for
    /// every other property. <see cref="SetValue"/> writes there.
    /// </summary>
    internal EffectData.Slot? DataSlot { get; set; }

    /// <summary>A 3D layer's Orientation's <c>LIST otst</c>, which holds its values (see <see cref="Orientation"/>); null
    /// for every other property.</summary>
    internal RifxList? OrientationList { get; set; }

    /// <summary>Per-component factors from stored to exposed units (an anchor point's source size); null for 1.</summary>
    internal double[]? ValueScale { get; set; }

    /// <summary>
    /// Sets the property's static value in the project, in the units <see cref="Value"/> uses, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. Only a property that stores a static value can be set: not a group,
    /// an animated property (one with keyframes), or a mask or layer reference. An effect parameter left at its
    /// default has no stored value; setting a slider, angle, checkbox, popup, colour or 2D point adds the value
    /// record After Effects writes once it is changed (other kinds of parameter at their default are refused). The stored value is what After Effects shows when nothing overrides
    /// it: an enabled <see cref="Expression"/> still decides the rendered value. A property After Effects ignores
    /// (<see cref="IsIgnored"/>: a separated Position, or X/Y/Z Position while Position is not separated) is
    /// refused, as its own value would have no effect. A property exposed in the Essential Graphics panel also has
    /// the panel's own stored value (<see cref="AepEssentialProperty"/>), which this does not change.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property has no stored static value to replace (a group, an
    /// animated property, a layer or mask reference, an effect's group start or end marker, a parameter whose value
    /// After Effects keeps in its effect's data: Levels' input and output values and gamma, Hue/Saturation's master
    /// values), or After Effects ignores it (<see cref="IsIgnored"/>). The property is judged before the value: a
    /// property it refuses is refused whatever the value.</exception>
    /// <exception cref="ArgumentException">The number of components differs from <see cref="Value"/>'s, or a component is
    /// not a finite number.</exception>
    /// <exception cref="ArgumentOutOfRangeException">A component is outside the range After Effects allows the property: a
    /// mask's feather, opacity or expansion beyond its panel's range, an effect colour's channel outside 0 to 255 (below
    /// 0 in a project of 32 bits per channel), a checkbox other than 0 or 1, a popup choice that is not one of its
    /// items, or a slider's value outside its valid range or (an integer slider's) not whole.</exception>
    public void SetValue(params double[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        RefuseEdit(Edit.Value);
        ValueEncoding.CheckFinite(value, $"'{MatchName}'");
        if (OrientationList is { } otst)
        {
            ValueEncoding.CheckComponents(value, 3, $"'{MatchName}'");
            if (Orientation.Write(otst, value))
            {
                KeyframeList.MarkWritten(ValueList!);
                defaultMarkClearedByExpression = false;
            }
            Value = value.ToArray();
            return;
        }
        if (DataSlot is { } slot)
        {
            ValueEncoding.CheckComponents(value, 1, $"'{MatchName}'");
            CheckRange(value);
            slot.Check(value[0], MatchName);
            slot.Write(value[0]);
            // As stored: a Levels value is a 32-bit float, read back widened.
            Value = [slot.Read()];
            return;
        }
        var creates = ValueList is null && CanCreateEffectRecord();
        RefuseMaskDefaultWithoutTimeScale(creates);
        var components = creates ? CreatedComponents() : Value?.Count;
        if (components is null || (!creates && ValueList?.FindByType("cdat") is null))
            throw new InvalidOperationException($"'{MatchName}' stores no static value (a group, or a parameter at its default of a kind that cannot be set yet)");
        ValueEncoding.CheckComponents(value, components, $"'{MatchName}'");
        CheckRange(value);

        if (creates)
            CreateEffectRecord();
        var cdat = ValueList!.FindByType("cdat")!;
        var bytes = cdat.GetBytes().ToArray();
        // A changed value is no longer the default's (a value set back to its default stays written, as After
        // Effects saves 2,714 effect values equal to their default of a private set of 128 projects).
        if (ValueEncoding.WriteAll(bytes, value, ValueScale))
        {
            KeyframeList.MarkWritten(ValueList);
            defaultMarkClearedByExpression = false;
        }
        cdat.SetBytes(bytes);
        Value = value.ToArray();
        Dimensions = value.Length;
        MarkFeatherUnlinked(value);

        // A popup's choice is also its pard's default slot, as After Effects writes it; only in this effect's own
        // definitions (a borrowed copy belongs to another instance).
        if (PropertyType == PropertyType.Select && OwnsDefinition && Definition?.GetBytes() is { Length: >= 60 } pard)
        {
            var updated = pard.ToArray();
            BinaryPrimitives.WriteUInt32BigEndian(updated.AsSpan(56), (uint)Math.Round(value[0]));
            Definition.SetBytes(updated);
        }
    }

    /// <summary>
    /// Sets the layer a layer parameter names (a Layer Control, or an effect's layer such as Set Matte's Take Matte
    /// From Layer), to be written by <see cref="AepProject.Save(Stream)"/>: a layer of the parameter's own
    /// composition, or null for None. After Effects keeps the chosen layer's id in the parameter's value record,
    /// which every layer parameter has; the owning layer's own id is its default. An enabled
    /// <see cref="Expression"/> still decides the rendered value.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property is not a layer parameter, has keys (which would hold the
    /// choice instead), or has no stored layer reference to replace.</exception>
    /// <exception cref="ArgumentException">The layer is not a layer of the parameter's composition, or has no id (0,
    /// which would read back as None).</exception>
    public void SetLayerReference(AepLayer? layer)
    {
        if (PropertyType != PropertyType.LayerSelect)
            throw new InvalidOperationException($"'{MatchName}' is not a layer parameter");
        RefuseEdit(Edit.LayerReference);
        if (ValueList?.FindByType("tdpi") is not { } tdpi || tdpi.GetBytes() is not { Length: >= 4 } stored)
            throw new InvalidOperationException($"'{MatchName}' stores no layer reference");
        if (layer is not null && (LayerScope is null || !LayerScope.Any(l => ReferenceEquals(l, layer))))
            throw new ArgumentException($"'{layer.Name}' is not a layer of the composition '{MatchName}' belongs to", nameof(layer));
        if (layer is { Id: 0 })
            throw new ArgumentException($"'{layer.Name}' has no layer id; 0 would name no layer", nameof(layer));

        var bytes = stored.ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(bytes, layer?.Id ?? 0);
        if (!bytes.AsSpan().SequenceEqual(stored))
        {
            // A changed choice is no longer the default's, as a changed value is not.
            KeyframeList.MarkWritten(ValueList);
            defaultMarkClearedByExpression = false;
        }
        tdpi.SetBytes(bytes);
        LayerReferenceId = layer?.Id is { } id and not 0 ? id : null;
    }

    /// <summary>
    /// Sets the property's expression, to be written by <see cref="AepProject.Save(Stream)"/>: replaces the text of the
    /// expression it has, keeping it enabled or disabled, or adds one, enabled. Null removes the expression, and the
    /// stored value or keys decide the property again. An enabled expression decides the rendered value: on a text
    /// layer's Source Text (the <c>ADBE Text Document</c> property under <see cref="AepLayer.Text"/>) it overrides
    /// <see cref="AepLayer.SetSourceText"/>. An effect parameter left at its default gets the value record After
    /// Effects writes for it, holding its default, as it does when an expression is added. After Effects compiles the
    /// expression when it opens the project; this library does not check it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property holds no value an expression could drive (a group, an
    /// effect's group start or end marker, or a parameter at its default of a kind that cannot be set yet), it is a
    /// popup at a default the project does not store (its effect borrows its definitions from another instance of the
    /// effect: set its value first), After Effects keeps its value in its effect's data (Levels' input and output values
    /// and gamma, Hue/Saturation's master values), After Effects ignores it (<see cref="IsIgnored"/>), or it is a path
    /// without an expression (adding one to a path is not supported yet).</exception>
    /// <exception cref="ArgumentException">The expression is empty or only white space (pass null to remove it), or
    /// holds a NUL character or half of a surrogate pair.</exception>
    public void SetExpression(string? expression)
    {
        RefuseEdit(Edit.Expression);
        if (expression is null)
        {
            RemoveExpression();
            return;
        }
        if (string.IsNullOrWhiteSpace(expression))
            throw new ArgumentException("An expression cannot be empty or only white space; pass null to remove it", nameof(expression));
        var bytes = StoredText.Encode(expression, nameof(expression), "An expression");

        if (MetadataList?.FindByType("Utf8") is { } stored)
        {
            // A stored text of only white space reads as no expression: replacing it adds one, so it meets the rules
            // for adding, and its header must take the flags that say so.
            if (Expression is null)
            {
                if (IsPathValue)
                    throw new InvalidOperationException($"'{MatchName}' is a path; an expression cannot be added to it yet");
                if (Tdb4ForExpression() is null)
                    throw new InvalidOperationException($"The expression of '{MatchName}' is stored in a form this library cannot write");
            }
            stored.SetBytes(bytes);
            // A record with an expression is marked written, a replaced one too: a project saved before this was kept
            // may hold an expression whose record is still marked at its default. Only an expression added here puts
            // the mark back when it is removed.
            var cleared = KeyframeList.MarkWritten(MetadataList);
            if (Expression is null)
            {
                WriteExpressionFlags(present: true, disabled: false);
                defaultMarkClearedByExpression |= cleared;
                ExpressionEnabled = true;
            }
            Expression = expression;
            return;
        }

        // Adding: the text goes straight after the value (cdat) or the key list, before the slider range (tdum), and
        // tdb4@120 marks it, as every expression of the corpus and of a private set of 128 projects is stored.
        if (IsPathValue)
            throw new InvalidOperationException($"'{MatchName}' is a path; an expression cannot be added to it yet");
        var creates = MetadataList is null && CanCreateEffectRecord();
        RefuseMaskDefaultWithoutTimeScale(creates);
        if (!creates && (MetadataList is null || ExpressionSlot(MetadataList) < 0 || Tdb4ForExpression() is null))
            throw new InvalidOperationException($"'{MatchName}' holds no value an expression could drive (a group, or a parameter at its default of a kind that cannot be set yet)");
        // The new record must hold the default, so it must be known: a popup whose effect borrows its definitions
        // from another instance has only that instance's choice there (Value is null).
        if (creates && Value is null)
            throw new InvalidOperationException($"'{MatchName}' is at a default this project does not store (its effect's definitions belong to another instance); set its value first");

        // The new record holds the default, which the expression leaves in place.
        if (creates)
            CreateEffectRecord();
        var list = MetadataList!;
        list.Blocks.Insert(ExpressionSlot(list), new RifxBlock { Type = "Utf8", Data = bytes, Size = (uint)bytes.Length });
        WriteExpressionFlags(present: true, disabled: false);
        // Every record with an expression is marked written: all 8,914 of a private set of 128 projects.
        defaultMarkClearedByExpression |= KeyframeList.MarkWritten(list);
        Expression = expression;
        ExpressionEnabled = true;
    }

    /// <summary>
    /// Enables or disables the property's expression, as its switch in After Effects does, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. A disabled expression is kept but does not decide the rendered value: the
    /// stored value or keys do.
    /// </summary>
    /// <exception cref="InvalidOperationException">The property has no expression, or After Effects ignores it
    /// (<see cref="IsIgnored"/>).</exception>
    public void SetExpressionEnabled(bool enabled)
    {
        RefuseEdit(Edit.Expression);
        if (Expression is null || MetadataList?.FindByType("Utf8") is null || Tdb4ForExpression() is null)
            throw new InvalidOperationException($"'{MatchName}' has no expression to switch");
        WriteExpressionFlags(present: true, disabled: !enabled);
        ExpressionEnabled = enabled;
    }

    // True while the record's mark of a value at its default (tdsb) was cleared only by an added expression, not by a
    // new value or keys.
    private bool defaultMarkClearedByExpression;

    // A key's value or time changed, or a key removed: the record is no longer at its default, so removing an
    // expression added before leaves it written.
    internal void KeysChanged()
    {
        // The mark an expression clears: a path's is beside its value list, not in it.
        if (MetadataList is not null)
            KeyframeList.MarkWritten(MetadataList);
        defaultMarkClearedByExpression = false;
    }

    private void RemoveExpression()
    {
        if (MetadataList?.FindByType("Utf8") is not { } stored)
            return;
        if (Tdb4ForExpression() is null)
            throw new InvalidOperationException($"The expression of '{MatchName}' is stored in a form this library cannot remove");
        MetadataList.Blocks.Remove(stored);
        WriteExpressionFlags(present: false, disabled: false);
        // A record at its default that only an expression marked written is at its default again, as it was read.
        if (defaultMarkClearedByExpression)
            KeyframeList.MarkDefault(MetadataList);
        defaultMarkClearedByExpression = false;
        Expression = null;
        ExpressionEnabled = false;
    }

    // tdb4@120 is 1 exactly when the property has an expression, and bit 0 of tdb4@119 is set when it is disabled
    // (EffectCraft's R15, and every expression of the corpus and of a private set of 128 projects: 8,919, 49
    // disabled). Bytes 76 and 77, which EffectCraft also sets, take 0, 1 or 2 with and without an expression alike,
    // so they are left as they are.
    private const int ExpressionDisabledOffset = 119;
    private const int ExpressionPresentOffset = 120;

    private RifxBlock? Tdb4ForExpression() =>
        MetadataList?.FindByType("tdb4") is { Data: byte[] { Length: > ExpressionPresentOffset } } tdb4 ? tdb4 : null;

    // A removed expression leaves the switch clear, as on every property without one.
    private void WriteExpressionFlags(bool present, bool disabled)
    {
        var tdb4 = Tdb4ForExpression()!;
        var bytes = tdb4.GetBytes().ToArray();
        bytes[ExpressionPresentOffset] = present ? (byte)1 : (byte)0;
        bytes[ExpressionDisabledOffset] = disabled
            ? (byte)(bytes[ExpressionDisabledOffset] | 1)
            : (byte)(bytes[ExpressionDisabledOffset] & ~1);
        tdb4.SetBytes(bytes);
    }

    // Where an expression's Utf8 goes: after the value (cdat) or the key list; -1 when the list has neither.
    private static int ExpressionSlot(RifxList list)
    {
        var value = list.Blocks.FindLastIndex(b => b.Type == "cdat" || b.Data is RifxList { Identifier: "list" });
        return value < 0 ? -1 : value + 1;
    }

    /// <summary>True for a mask's feather, opacity or expansion left at its default, which has no record yet.</summary>
    internal bool IsMaskDefault { get; set; }

    // An effect parameter, or a mask's feather, opacity or expansion, at its default whose kind has a known record, in
    // a group whose other records give the layer's time scale.
    private bool CanCreateEffectRecord() =>
        (IsMaskDefault ? EffectValueRecord.MaskComponents(MatchName) > 0
            : Definition?.GetBytes() is { } pard && EffectValueRecord.Supports(pard))
        && EffectValues is not null && EffectParameterOrder is not null && SiblingTimeScale() is not null;

    // The number of components of the record CreateEffectRecord would build.
    private int CreatedComponents() =>
        IsMaskDefault ? EffectValueRecord.MaskComponents(MatchName) : EffectValueRecord.Components(Definition!.GetBytes());

    // The time scale (tdb4@12) the group's other records hold: the same for every record of a layer. A mask's path
    // keeps its record inside its om-s list.
    private uint? SiblingTimeScale() =>
        EffectValues?.Blocks
            .Select(b => b.Data as RifxList)
            .Select(list => list is { Identifier: "om-s" } path ? path.SublistFind("tdbs") : list)
            .Select(list => list is { Identifier: "tdbs" } ? list.FindByType("tdb4")?.GetBytes() : null)
            .FirstOrDefault(KeyframeDecoder.HoldsTimeScale) is { } tdb4
            ? KeyframeDecoder.TimeScale(tdb4)
            : null;

    // A mask's feather, opacity or expansion at its default takes its time scale from the mask's other records; a mask
    // with none (After Effects always stores a mask's path) leaves it unknown.
    private void RefuseMaskDefaultWithoutTimeScale(bool creates)
    {
        if (IsMaskDefault && !creates)
            throw new InvalidOperationException($"'{MatchName}' is at its default in a mask that stores no other record to take the time scale from");
    }

    // After Effects marks a feather whose horizontal and vertical values differ as unlinked (tdsb byte 2 bit 5: set on
    // all 16 such feathers of a private set of 128 projects, and on none of the 8 whose values are equal), so its
    // values are not scaled together. An edit that makes them differ marks it; one that makes them equal leaves the
    // mark, which the user may have chosen.
    internal void MarkFeatherUnlinked(IReadOnlyList<double> value)
    {
        if (MatchName != "ADBE Mask Feather" || value is not [var x, var y] || x == y
            || MetadataList?.FindByType("tdsb") is not { } tdsb || tdsb.GetBytes() is not { Length: >= 4 } flags || (flags[2] & 0x20) != 0)
            return;
        var marked = flags.ToArray();
        marked[2] |= 0x20;
        tdsb.SetBytes(marked);
    }

    // Inserts the record before the record of the next parameter (or the built-in group, or the group's end), where
    // After Effects keeps it, holding the default when it is known.
    private void CreateEffectRecord()
    {
        var group = EffectValues!;
        var order = EffectParameterOrder!;
        var (name, record) = IsMaskDefault
            ? EffectValueRecord.CreateMask(MatchName, SiblingTimeScale()!.Value)
            : EffectValueRecord.Create(MatchName, Name, Definition!.GetBytes(), SiblingTimeScale()!.Value, LayerAspect);

        var mine = IndexOf(order, MatchName);
        var at = group.Blocks.FindIndex(b =>
        {
            if (b.Type != "tdmn" || b.Data is not byte[] data)
                return false;
            var other = Encoding.ASCII.GetString(data).TrimEnd('\0');
            return other is "ADBE Effect Built In Params" or "ADBE Group End" || IndexOf(order, other) > mine;
        });
        if (at < 0)
            at = group.Blocks.Count;
        group.Blocks.InsertRange(at, [name, record]);
        var defaultValue = Value;
        ValueList = (RifxList)record.Data;
        IsMaskDefault = false;
        // The record's header as reading the file would decode it (components, spatial flag).
        DecodeValueMetadata(this, ValueList);
        if (defaultValue is not null && defaultValue.Count == Dimensions)
        {
            var cdat = ValueList.FindByType("cdat")!;
            var bytes = cdat.GetBytes().ToArray();
            ValueEncoding.WriteAll(bytes, defaultValue.ToArray(), ValueScale);
            cdat.SetBytes(bytes);
        }

        static int IndexOf(IReadOnlyList<string> names, string name)
        {
            for (var i = 0; i < names.Count; i++)
                if (names[i] == name)
                    return i;
            return -1;
        }
    }

    /// <summary>
    /// Adds a keyframe at <paramref name="time"/> seconds of layer time (as <see cref="AepKeyframe.Time"/> reads it),
    /// rounded to the property's time scale, holding <paramref name="value"/> in the units
    /// <see cref="AepKeyframe.Value"/> uses (an Anchor Point in pixels), to be written by
    /// <see cref="AepProject.Save(Stream)"/>. On a static property the key animates it: the static value is
    /// replaced by a key list, as After Effects does when its stopwatch is switched on. An effect parameter left at
    /// its default first gets its value record, as with <see cref="SetValue"/>. The new key is linear in and out
    /// with no ease (a point's spatial tangents automatic and zero), or hold on a checkbox or popup. The keys already read stay valid. Edits to one
    /// project are not safe from several threads at once.
    /// </summary>
    /// <returns>The new key, among <see cref="Keyframes"/> in time order.</returns>
    /// <exception cref="InvalidOperationException">The property holds no value this library can key: a group, an
    /// effect's group start or end marker, a path, a text document, a layer or mask reference, a property After Effects ignores (<see cref="IsIgnored"/>: a
    /// separated Position, or X/Y/Z Position while Position is not separated), a static Time Remapping (enabling the remap is not supported), keys of a record this library
    /// does not know or holding more than its decoded keys, a property already holding 65,535 keys (the most a key
    /// list holds), a parameter at its default of a kind that cannot be set yet, or a parameter whose value After
    /// Effects keeps in its effect's data (Levels' input and output values and gamma, Hue/Saturation's master
    /// values).</exception>
    /// <exception cref="ArgumentException">The number of components is not the property's, a component is not a
    /// finite number, or a key already sits at that time.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The time is not finite or does not fit the stored range, or a
    /// component is outside the range After Effects allows the property, as <see cref="SetValue"/> judges it.</exception>
    public AepKeyframe AddKeyframe(double time, params double[] value)
    {
        ArgumentNullException.ThrowIfNull(value);
        RefuseEdit(Edit.Keys);
        var creates = ValueList is null && Keyframes.Count == 0 && CanCreateEffectRecord();
        RefuseMaskDefaultWithoutTimeScale(creates);
        var components = creates ? CreatedComponents() : Dimensions;
        if (!creates && (ValueList is null || components <= 0))
            throw new InvalidOperationException($"'{MatchName}' stores no value that can be keyed");
        ValueEncoding.CheckComponents(value, components, $"'{MatchName}'");
        ValueEncoding.CheckFinite(value, $"'{MatchName}'");
        CheckRange(value);
        // The keys' own time base, which falls back to the layer's when tdb4 holds none (AepLayer.AssignTimeBase).
        var timeScale = creates ? (SiblingTimeScale()!.Value is var sibling and not 0 ? sibling : LayerTimeBase)
            : Keyframes.Count > 0 ? Keyframes[0].TimeBase
            : KeyframeDecoder.TimeScale(ValueList!.FindByType("tdb4")?.GetBytes()) is var own and not 0 ? own : LayerTimeBase;
        if (timeScale == 0)
            throw new InvalidOperationException($"The time scale of '{MatchName}' is unknown");
        var scaled = time * timeScale;
        if (!double.IsFinite(scaled) || Math.Round(scaled) is < int.MinValue or > int.MaxValue)
            throw new ArgumentOutOfRangeException(nameof(time), time, "The time does not fit a keyframe's stored range");
        var units = (int)Math.Round(scaled);

        KeyRecordLayout layout;
        byte[]? staticValue = null;
        if (Keyframes.Count > 0)
        {
            layout = WritableLayout();
            if (Keyframes.Count >= KeyframeList.MaxKeys)
                throw new InvalidOperationException($"'{MatchName}' already has {KeyframeList.MaxKeys} keyframes, the most a key list holds");
            if (Keyframes.Any(k => k.TimeUnits == units))
                throw new ArgumentException($"'{MatchName}' already has a keyframe at {time} s", nameof(time));
        }
        else
        {
            if (MatchName == "ADBE Time Remapping")
                throw new InvalidOperationException("Enabling time remapping is not supported");
            if (creates)
                CreateEffectRecord();
            var cdat = ValueList!.FindByType("cdat");
            // A key list beside the static value would be the one written to, not a new one.
            if (cdat is null || KeyframeCount > 0 || ValueList.SublistFind("list") is not null
                || ValueList.FindByType("tdb4")?.GetBytes() is not { Length: >= KeyframeList.Tdb4MinLength } tdb4
                || KeyframeList.LayoutOfStatic(cdat.GetBytes().Length, Dimensions, IsSpatial,
                    KeyframeDecoder.UsesSpatialRecord(tdb4, Dimensions)) is not { } staticLayout)
                throw new InvalidOperationException($"'{MatchName}' stores no static value of a kind this library can key");
            layout = staticLayout;
            staticValue = cdat.GetBytes();
            ValueList.Blocks[ValueList.Blocks.IndexOf(cdat)] = KeyframeList.NewList(KeyframeList.RecordSize(layout, Dimensions));
            KeyframeList.MarkAnimated(ValueList, animated: true, layout);
            defaultMarkClearedByExpression = false;
            Value = null;
        }

        var record = KeyframeList.NewRecord(layout, Dimensions, units, hold: PropertyType is PropertyType.Boolean or PropertyType.Select);
        // The key starts from the static value's stored bits, so a value passed as read keeps them.
        staticValue?.AsSpan(0, Dimensions * 8).CopyTo(record.AsSpan(KeyframeList.ValueOffset(layout)));
        ValueEncoding.WriteAll(record.AsSpan(KeyframeList.ValueOffset(layout)), value, ValueScale);
        var key = KeyframeDecoder.DecodeItem(record, Dimensions, layout != KeyRecordLayout.Plain, IsSpatial);
        key.TimeBase = timeScale;
        key.Value = value.ToArray();

        var keys = Keyframes.ToList();
        var at = keys.FindIndex(k => k.TimeUnits > units);
        if (at < 0)
            at = keys.Count;
        keys.Insert(at, key);
        WriteKeys(keys, layout, key, record);
        // The previous key's segment ends at the new key now.
        ClearSegmentLengths(at - 1, at);
        MarkFeatherUnlinked(value);
        return key;
    }

    /// <summary>
    /// Removes <paramref name="keyframe"/> from the property, to be written by <see cref="AepProject.Save(Stream)"/>.
    /// Removing the last key makes the property static again, holding that key's value, as After Effects does when
    /// its stopwatch is switched off. The removed key no longer belongs to the project and cannot be edited; the
    /// other keys stay valid. Edits to one project are not safe from several threads at once.
    /// </summary>
    /// <exception cref="ArgumentException">The key is not one of this property's keyframes.</exception>
    /// <exception cref="InvalidOperationException">The property's keys cannot be edited here (see
    /// <see cref="AddKeyframe"/>), or the key is Time Remapping's last (disabling the remap is not supported).</exception>
    public void RemoveKeyframe(AepKeyframe keyframe)
    {
        ArgumentNullException.ThrowIfNull(keyframe);
        var place = ReferenceEquals(keyframe.Owner, this) ? keyframe.Place() : -1;
        if (place < 0)
            throw new ArgumentException($"The keyframe is not one of the keyframes of '{MatchName}'", nameof(keyframe));
        RefuseEdit(Edit.Keys);
        var layout = WritableLayout();
        var keys = Keyframes.ToList();
        keys.RemoveAt(place);

        if (keys.Count > 0)
        {
            WriteKeys(keys, layout);
            KeysChanged();
            // The previous key's segment ends at the next key now.
            ClearSegmentLengths(place - 1, place - 1);
        }
        else
        {
            if (MatchName == "ADBE Time Remapping")
                throw new InvalidOperationException("Disabling time remapping is not supported");
            var list = ValueList!.Blocks.FindIndex(b => b.Data is RifxList { Identifier: "list" });
            var size = KeyframeList.RecordSize(layout, Dimensions);
            var cdat = KeyframeList.StaticValue(layout, Dimensions, keyframe.Record!.GetBytes().AsSpan(keyframe.RecordOffset, size));
            ValueList.Blocks[list] = new RifxBlock { Type = "cdat", Data = cdat, Size = (uint)cdat.Length };
            KeyframeList.MarkAnimated(ValueList, animated: false, layout);
            KeysChanged();
            Value = keyframe.Value!.ToArray();
            Keyframes = Array.Empty<AepKeyframe>();
            KeyframeCount = 0;
        }

        keyframe.Detach();
    }

    /// <summary>The edits <see cref="RefuseEdit"/> judges.</summary>
    internal enum Edit
    {
        /// <summary><see cref="SetValue"/>.</summary>
        Value,
        /// <summary><see cref="AddKeyframe"/> and <see cref="RemoveKeyframe"/>.</summary>
        Keys,
        /// <summary>A key's <see cref="AepKeyframe.SetValue"/> and <see cref="AepKeyframe.SetTime"/>. A key's time does
        /// not touch a reference, but a reference's keys are refused all the same: no file has any, and every edit
        /// refusing the same properties keeps the rules in one place.</summary>
        Key,
        /// <summary><see cref="SetLayerReference"/>, on a layer parameter.</summary>
        LayerReference,
        /// <summary><see cref="SetExpression"/> and <see cref="SetExpressionEnabled"/>: an expression is not a value, so
        /// it is open to references, keyed properties and paths alike.</summary>
        Expression,
    }

    // Every refusal that depends on what kind of property this is, for every edit, in one place: a new rule is added
    // here, not at each edit. The edits' own checks (their arguments, and whether the bytes are of a kind they can
    // write) stay with them and come after these, so a property is judged before the value given for it.
    internal void RefuseEdit(Edit edit)
    {
        // Layer styles keep values in their own encodings (colours 0 to 255 with alpha, Photoshop's blend mode menu) and
        // no edit of one has been checked against After Effects.
        if (InLayerStyles)
            throw new InvalidOperationException($"'{MatchName}' is a layer style setting; editing layer styles is not supported yet");
        var animated = KeyframeCount > 0 || Keyframes.Count > 0;
        if (edit == Edit.LayerReference)
        {
            // A layer parameter holds its choice in its value record; keys would hold it instead.
            if (animated)
                throw new InvalidOperationException($"'{MatchName}' is animated; its layer cannot be set");
            return;
        }
        RefuseIfKeptInEffectData(edit);
        if (edit == Edit.Expression)
        {
            RefuseIfGroupMarker();
            RefuseIfIgnored();
            return;
        }
        if (PropertyType is PropertyType.Mask or PropertyType.LayerSelect)
            throw new InvalidOperationException($"'{MatchName}' is a reference, not a value");
        RefuseIfGroupMarker();
        RefuseIfIgnored();
        // Orientation's keys hold no value: each is an otda of a list beside them, which a key edit would have to keep
        // in step.
        if (OrientationList is not null && edit is Edit.Keys or Edit.Key)
            throw new InvalidOperationException($"The keys of '{MatchName}' keep their values in a list of their own; editing them is not supported");
        if (edit == Edit.Value && animated)
            throw new InvalidOperationException($"'{MatchName}' is animated; set its keyframes instead");
        if (edit == Edit.Keys && (Path is not null || Keyframes.Any(k => k.Path is not null)))
            throw new InvalidOperationException($"'{MatchName}' is a path; its keys cannot be added or removed yet");
    }

    // A property After Effects ignores (IsIgnored): an edit to its value or keys would save without error and
    // change nothing.
    private void RefuseIfIgnored()
    {
        if (DimensionsSeparated)
            throw new InvalidOperationException($"'{MatchName}' has its dimensions separated: X/Y/Z Position hold its values");
        if (UnusedFollower)
            throw new InvalidOperationException($"'{MatchName}' is unused while Position's dimensions are not separated: Position holds the values");
        if (UnusedOnTwoDLayer)
            throw new InvalidOperationException($"'{MatchName}' is used only by a 3D layer, and this layer is 2D");
        if (UnusedByCameraOrLight)
            throw new InvalidOperationException($"'{MatchName}' is stored on a camera or light but has no effect on it");
    }

    // The start (pard type 13) or end (14) of an effect's parameter group. After Effects keeps a value record for some
    // of them, but they are not parameters: a value or key set on one would change nothing. Only a parameter
    // definition (pard) is a marker; a whole effect is also a group, and keeps the general refusal.
    private void RefuseIfGroupMarker()
    {
        if (Definition is not null && (PropertyType == PropertyType.Group || (ushort)PropertyType == GroupEndType))
            throw new InvalidOperationException($"'{MatchName}' marks a parameter group; it holds no value to set");
    }

    private const ushort GroupEndType = 0x0E;

    // Levels' Input Black, Input White, Gamma, Output Black and Output White, and Hue/Saturation's Master Hue,
    // Saturation and Lightness: After Effects keeps their values in the effect's data (EffectData), never in a value
    // record of their own, so a record written for one would change nothing. A value is written into the data; keys and
    // an expression, which would need a record, are refused. A record After Effects did write for one (which no file
    // has) is its own, and stays editable.
    private void RefuseIfKeptInEffectData(Edit edit)
    {
        if (Definition is null || ValueList is not null || MetadataList is not null || !EffectData.IsKeptInData(MatchName))
            return;
        if (DataSlot is null)
            throw new InvalidOperationException($"'{MatchName}' is kept in its effect's data, which this effect does not hold in a form this library reads: an edit to it would change nothing");
        if (edit != Edit.Value)
            throw new InvalidOperationException($"'{MatchName}' is kept in its effect's data, not in a value record of its own: only its value can be set, not keys or an expression");
    }

    /// <summary>
    /// Refuses a value outside the range After Effects allows the property: a mask's feather (0 to 32,000 pixels per
    /// component), opacity (0 to 1) or expansion (-32,000 to 32,000 pixels), as its panel allows them; an effect
    /// colour's channels (0 to 255, or from 0 in a project of 32 bits per channel); a checkbox other than 0 or 1; a popup
    /// choice that is not a whole number from 1 to its number of items, or that names one of its separators; a slider's
    /// value outside its valid range, or an integer slider's that is not a whole number.
    /// </summary>
    internal void CheckRange(double[] value)
    {
        if (ReferenceEquals(EffectParameterOrder, EffectValueRecord.MaskOrder)
            && EffectValueRecord.MaskValueRange(MatchName) is var (low, high)
            && value.Any(v => v < low || v > high))
            throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}' takes values from {low} to {high}");
        if (Definition?.GetBytes() is not { Length: >= 16 } pard)
            return;
        switch (PropertyType)
        {
            case PropertyType.Color when value.Any(v => v < 0 || (!OverbrightColors && v > 255)):
                throw new ArgumentOutOfRangeException(nameof(value), OverbrightColors
                    ? $"'{MatchName}' takes colour channels from 0"
                    : $"'{MatchName}' takes colour channels from 0 to 255 in a project of 8 or 16 bits per channel");
            case PropertyType.Boolean when value.Any(v => v is not (0 or 1)):
                throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}' is a checkbox: it takes 0 or 1");
            case PropertyType.Select:
                // The item count is the u16 at pard byte 60 (EffectCraft's aep-format.md, section 3.7), the popup's
                // own definition even where its names (pdnm) are missing.
                var count = pard.Length >= 62 ? BinaryPrimitives.ReadUInt16BigEndian(pard.AsSpan(60)) : SelectOptions.Count;
                if (value.Any(v => v != Math.Floor(v) || v < 1))
                    throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}' is a popup: it takes a whole number from 1");
                // A count the definition does not give is not checked.
                if (count > 0 && value.Any(v => v > count))
                    throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}' is a popup of {count} items: it takes a whole number from 1 to {count}");
                if (value.Any(v => v <= SelectOptions.Count && SelectOptions[(int)v - 1] == "(-"))
                    throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}': item {value[0]} is a separator, not a choice");
                break;
            case PropertyType.OneD when pard[15] == IntegerSliderType && value.Any(v => v != Math.Floor(v)):
                throw new ArgumentOutOfRangeException(nameof(value), $"'{MatchName}' is an integer slider: it takes whole numbers");
        }
        // A float slider's range is two f32s, which may not hold the decimal After Effects shows (Exposure's Gamma
        // Correction: 0.1 is 0.10000000149011612): the value is compared at that precision, so 0.1 is in range.
        if (ValidRange(pard) is var (min, max))
        {
            var asFloat = pard[15] == FloatSliderType;
            if (value.Any(v => (asFloat ? (float)v : v) is var compared && (compared < min || compared > max)))
                throw new ArgumentOutOfRangeException(nameof(value), asFloat
                    ? $"'{MatchName}' takes values from {(float)min} to {(float)max}"
                    : $"'{MatchName}' takes values from {min} to {max}");
        }
    }

    private const byte IntegerSliderType = 0x01;
    private const byte FixedSliderType = 0x02;
    private const byte FloatSliderType = 0x0A;

    /// <summary>
    /// A slider's valid range, the values its parameter accepts (wider than the range its slider covers), in the
    /// parameter's own stored scale: a float slider's as <c>f32</c> at <c>pard</c> 104 and 108; a fixed slider's as
    /// 16.16 and an integer slider's as <c>i32</c> at 124 and 128 (EffectCraft's aep-format.md, section 3.7, gives the
    /// maximum at 128; the minimum at 124 is its neighbour, 0 for most sliders and 1 for counts). Every static and
    /// keyed slider value of the corpus and a private set of 128 projects (11,937) lies within it.
    /// </summary>
    internal static (double Min, double Max)? ValidRange(byte[] pard)
    {
        if (pard.Length < 132)
            return null;
        (double, double) range = pard[15] switch
        {
            FloatSliderType => (BinaryPrimitives.ReadSingleBigEndian(pard.AsSpan(104)), BinaryPrimitives.ReadSingleBigEndian(pard.AsSpan(108))),
            FixedSliderType => (BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(124)) / 65536.0, BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(128)) / 65536.0),
            IntegerSliderType => (BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(124)), BinaryPrimitives.ReadInt32BigEndian(pard.AsSpan(128))),
            _ => (double.NaN, double.NaN),
        };
        // A range that is not one (no slider, or bytes this reading does not fit) is not checked.
        return range.Item1 <= range.Item2 ? range : null;
    }

    // The template of the property's keys, when all are writable records of one key list of the header's size.
    private KeyRecordLayout WritableLayout()
    {
        var first = Keyframes[0];
        var list = ValueList?.SublistFind("list");
        if (first.Layout is not { } layout || first.Record is not { } ldat || list?.FindByType("ldat") != ldat
            || list.FindByType("lhd3")?.GetBytes() is not { Length: >= KeyframeList.Lhd3MinLength } lhd3
            || ValueList!.FindByType("tdb4")?.GetBytes() is not { Length: >= KeyframeList.Tdb4MinLength }
            || Keyframes.Any(k => !ReferenceEquals(k.Record, ldat) || k.Layout != layout))
            throw new InvalidOperationException($"The keys of '{MatchName}' are of a record this library cannot write");
        var size = KeyframeList.RecordSize(layout, Dimensions);
        // Rewriting the list keeps only the decoded keys, so every stored byte must be one of them.
        if (!KeyframeList.HoldsExactly(lhd3, Keyframes.Count, size) || ldat.GetBytes().Length != Keyframes.Count * size)
            throw new InvalidOperationException($"The keys of '{MatchName}' are of a record this library cannot write");
        return layout;
    }

    // Writes the keys' records in order into the key list (taking a new key's from addedRecord), and the counts.
    private void WriteKeys(List<AepKeyframe> keys, KeyRecordLayout layout, AepKeyframe? added = null, byte[]? addedRecord = null)
    {
        var list = ValueList!.SublistFind("list")!;
        var ldat = list.FindByType("ldat")!;
        var size = KeyframeList.RecordSize(layout, Dimensions);
        var old = ldat.GetBytes();
        var bytes = new byte[keys.Count * size];
        for (var i = 0; i < keys.Count; i++)
        {
            var source = ReferenceEquals(keys[i], added) ? addedRecord : old.AsSpan(keys[i].RecordOffset, size);
            source.CopyTo(bytes.AsSpan(i * size));
        }
        ldat.SetBytes(bytes);
        for (var i = 0; i < keys.Count; i++)
            keys[i].Locate(ldat, i * size);

        var lhd3 = list.FindByType("lhd3")!;
        var header = lhd3.GetBytes().ToArray();
        KeyframeList.PutCounts(header, keys.Count, size);
        lhd3.SetBytes(header);
        Keyframes = keys;
        KeyframeCount = keys.Count;
    }

    /// <summary>
    /// Clears the cached lengths of the segments starting at keys <paramref name="first"/> to <paramref name="last"/>,
    /// whose ends moved, and of the segment just outside them past a neighbour with automatic spatial tangents: it
    /// takes its tangents from the keys on both sides, so its other segment changes shape too. A spatial record
    /// caches at 16 the length of the segment to the next key (EffectCraft's aep-format.md section 3.5); After
    /// Effects computes it by integration, so it cannot be matched to the bit, and 0 is what EffectCraft's exporter
    /// writes and After Effects reads back and fills in (aep-export.md R25, read-back y2). Plain records cache none.
    /// </summary>
    internal void ClearSegmentLengths(int first, int last)
    {
        var keys = Keyframes;
        AepKeyframe? At(int i) => i >= 0 && i < keys.Count ? keys[i] : null;
        void Clear(int i)
        {
            if (At(i) is { Record: { } record, HasSpatialRecord: true } key)
                record.GetBytes().AsSpan(key.RecordOffset + KeyframeDecoder.SpatialSegmentLengthOffset, 8).Clear();
        }

        for (var i = first; i <= last; i++)
            Clear(i);
        if (At(first) is { SpatialAutoBezier: true })
            Clear(first - 1);
        if (At(last + 1) is { SpatialAutoBezier: true })
            Clear(last + 1);
    }

    /// <summary>
    /// The property's pre-expression value at <paramref name="layerTime"/> seconds of
    /// layer time, interpolated from its keyframes (hold, linear, Bezier with temporal
    /// ease, spatial paths, auto-Bezier). Returns the static <see cref="Value"/> when
    /// the property is not animated, or null when neither is available.
    /// </summary>
    public IReadOnlyList<double>? ValueAtTime(double layerTime) =>
        Keyframes.Count == 0 ? Value
        : OrientationList is not null ? Orientation.ValueAtTime(layerTime, Keyframes)
        : KeyframeInterpolator.Interpolate(layerTime, Keyframes, IsSpatial);

    /// <summary>
    /// For a path property: the path at <paramref name="layerTime"/> seconds of layer time. Between two
    /// keys every point moves by the same eased progress (hold, linear or Bezier with the keys' temporal
    /// ease), blended in the absolute coordinates the paths' bounds are in; the result's
    /// <see cref="AepPath.Bounds"/> is the unit box, so its points are those coordinates. Returns the static
    /// <see cref="Path"/> when the property has no keys, and null when the keys' paths differ in vertex count.
    /// </summary>
    public AepPath? PathAtTime(double layerTime)
    {
        var keys = Keyframes;
        if (keys.Count == 0 || keys.Any(k => k.Path is null))
            return Path;
        if (keys.Count == 1 || layerTime <= keys[0].Time)
            return keys[0].Path;
        if (layerTime >= keys[^1].Time)
            return keys[^1].Path;

        var i = 0;
        while (keys[i + 1].Time < layerTime)
            i++;
        var (a, b) = (keys[i], keys[i + 1]);
        // A key's own path at its time, and the earlier key's through a hold: never a blend, which would
        // take the earlier key's Closed flag or fail on a change of vertex count.
        if (layerTime >= b.Time)
            return b.Path;
        if (a.OutInterpolation == KeyframeInterpolation.Hold)
            return a.Path;
        static AepKeyframe Scalar(AepKeyframe k, double value) => new()
        {
            TimeUnits = k.TimeUnits,
            TimeBase = k.TimeBase,
            InInterpolation = k.InInterpolation,
            OutInterpolation = k.OutInterpolation,
            InEase = k.InEase,
            OutEase = k.OutEase,
            Value = [value],
        };
        var progress = KeyframeInterpolator.Interpolate(layerTime, [Scalar(a, 0), Scalar(b, 1)], isSpatial: false)?[0] ?? 0;
        return AepPath.Blend(a.Path!, b.Path!, progress);
    }

    /// <param name="effectDefinitions">
    /// Project-level effect parameter definitions (the <c>EfdG</c> list), used when an
    /// effect instance omits its own <c>parT</c>. Null outside a project parse.
    /// </param>
    internal static AepProperty ParseFromList(RifxList propHead, string matchName, EffectDefinitions? effectDefinitions = null)
    {
        var prop = new AepProperty
        {
            MatchName = matchName,
            Name = matchName == "ADBE Effect Parade" ? "Effects" : matchName
        };

        if (propHead.FindByType("tdsb")?.GetBytes() is { Length: >= 4 } flags)
        {
            prop.Enabled = (flags[3] & 1) != 0;
            prop.SwitchState = flags[3];
            // The lock byte's bit 3, only meaningful on a separation leader (py-aep's TdsbChunk; After Effects reports
            // dimensionsSeparated exactly where it is set in py-aep's samples).
            prop.DimensionsSeparated = matchName == "ADBE Position" && (flags[2] & 8) != 0;
        }

        // Parse sub-properties from tdgp groups. Walk the (match name, list) pairs in
        // order rather than through a name-keyed map: an effect parade can hold several
        // instances of the same effect (e.g. three "ADBE Slider Control"s), and each must
        // keep its own list.
        var (subNames, subContents) = PairMatchNames(propHead);
        var subIndex = 0;
        for (int i = 0; i < subNames.Count && i < subContents.Count; i++)
        {
            if (subContents[i].Count == 0 || subContents[i][0] is not RifxList subData)
                continue;
            var subProp = ParseFromList(subData, subNames[i], effectDefinitions);
            subProp.Index = (uint)++subIndex;
            prop.PropertyList.Add(subProp);
        }

        // X/Y/Z Position are read only while their sibling Position's dimensions are separated. A Position at its
        // default is not stored (1,385 of the corpus's 5,025 groups holding X/Y/Z Position lack it, as they lack a
        // default Scale or Opacity); separation is a flag of its record, so a group without one is not separated.
        if (matchName == "ADBE Transform Group")
        {
            var separated = prop.Properties.FirstOrDefault(p => p.MatchName == "ADBE Position")?.DimensionsSeparated ?? false;
            foreach (var follower in prop.Properties)
                if (follower.MatchName.StartsWith("ADBE Position_", StringComparison.Ordinal))
                    follower.UnusedFollower = !separated;
        }

        // A property group (a shape group, Trim Paths, a mask atom) carries the name the user gave it in a
        // tdsn block; DefaultNameMarker marks a group left at its default name. Expressions address shape contents
        // by this name (content("Line")), so it is exposed as the Label, as an effect's is.
        if (propHead.Identifier == "tdgp" && UserName(propHead.FindByType("tdsn")) is { } groupName)
            prop.Label = groupName;

        // A tdbs list is a property's value container: tdb4 describes the value
        // (component count at u16 offset 2), cdat holds the static value as
        // big-endian doubles — the first <components> of them; the rest are
        // reserved slots. Animated properties carry keyframes instead of cdat.
        if (propHead.Identifier == "tdbs")
            DecodeValueList(prop, propHead);

        // A 3D layer's Orientation: its tdbs inside a LIST otst, its values in that list's otky.
        if (propHead.Identifier == "otst" && propHead.SublistFind("tdbs") is { } orientationTdbs)
        {
            DecodeValueList(prop, orientationTdbs);
            Orientation.Apply(prop, propHead);
        }

        // Source Text: a btds list wraps the text document's tdbs (metadata and any
        // expression) alongside the btdk EngineData.
        if (propHead.Identifier == "btds" && propHead.SublistFind("tdbs") is { } documentTdbs)
        {
            DecodeValueMetadata(prop, documentTdbs);
            prop.KeyframeCount = DecodeKeyframeCount(documentTdbs);
        }

        // A path (mask shape, shape layer Path): an om-s list wraps the property's tdbs
        // (metadata, keyframe count and any expression) beside an omks list holding one
        // shap per key (a single shap when the path is not keyed). Path is the first one;
        // keyed shaps are paired in order with the tdbs keys.
        if (propHead.Identifier == "om-s")
        {
            prop.IsPathValue = true;
            var shapes = propHead.SublistFind("omks")?.SublistFilter("shap").Select(AepPath.Decode).ToList() ?? [];
            prop.Path = shapes.FirstOrDefault();
            if (propHead.SublistFind("tdbs") is { } pathTdbs)
            {
                DecodeValueMetadata(prop, pathTdbs);
                prop.KeyframeCount = DecodeKeyframeCount(pathTdbs);
                if (prop.KeyframeCount > 0)
                    prop.Keyframes = KeyframeDecoder.DecodePath(pathTdbs, shapes);
            }
        }

        // Handle effect sub-properties (sspc identifier)
        if (propHead.Identifier == "sspc")
        {
            prop.PropertyType = PropertyType.Group;

            // User-defined effect name
            var fnamBlock = propHead.FindByType("fnam");
            if (fnamBlock != null)
                prop.Name = fnamBlock.ToAsciiString();

            // User-defined label from tdsn
            var tdgpBlock = propHead.SublistFind("tdgp");
            if (tdgpBlock != null)
            {
                // The fx switch is the value group's flags (sspc/tdgp/tdsb: 1 on, 0 switched off in
                // the Effect Controls), per EffectCraft's aep-format.md §3.7, verified on fx-switch.aep.
                if (tdgpBlock.FindByType("tdsb")?.GetBytes() is { Length: >= 4 } fxFlags)
                    prop.Enabled = (fxFlags[3] & 1) != 0;

                if (UserName(tdgpBlock.FindByType("tdsn")) is { } effectName)
                    prop.Label = effectName;
            }

            // Pseudo effects (Animation Presets, scripted controls) have an empty fnam; the
            // name shown in the Effect Controls panel is then the tdsn label.
            if (string.IsNullOrEmpty(prop.Name) && !string.IsNullOrEmpty(prop.Label))
                prop.Name = prop.Label;

            // Parse parT sub-properties. After Effects writes an empty parT for repeat
            // instances of an effect type; the definitions then come from the project's
            // EfdG list (or an earlier instance), as py-aep resolves them.
            var parTList = propHead.SublistMerge("parT");
            var borrowed = false;
            if (effectDefinitions is not null)
                parTList = effectDefinitions.Resolve(matchName, parTList, out borrowed);

            // Current parameter values live in the effect's tdgp as tdbs lists keyed by
            // parameter match name; a parameter left untouched has no tdbs and keeps the
            // last value recorded in its pard.
            var valueLists = tdgpBlock is null
                ? new Dictionary<string, RifxList>()
                : IndexedGroupToMap(tdgpBlock).map;

            var (subMatchNames, subPards) = PairMatchNames(parTList);
            for (int idx = 0; idx < subMatchNames.Count; idx++)
            {
                // Skip first pard entry (describes parent)
                if (idx == 0) continue;
                if (idx >= subPards.Count) break;
                var subProp = ParseFromBlocks(subPards[idx], subMatchNames[idx]);
                subProp.Index = (uint)idx;
                subProp.EffectValues = tdgpBlock;
                subProp.EffectParameterOrder = subMatchNames;
                subProp.OwnsDefinition = !borrowed;
                if (valueLists.TryGetValue(subMatchNames[idx], out var valueList) && valueList.Identifier == "tdbs")
                    ApplyStoredValue(subProp, valueList);
                else if (borrowed && subProp.PropertyType == PropertyType.Select)
                    // Choosing a popup item overwrites pard@56, so another instance's copy holds that
                    // instance's choice, not this one's default (EffectCraft's aep-format.md §3.7).
                    subProp.Value = null;
                prop.PropertyList.Add(subProp);
            }
            EffectData.Bind(prop, tdgpBlock);
        }

        return prop;
    }

    // Decodes a value container (tdbs) into the property: its static value or keys, their metadata and expression.
    // Layer properties and effect parameters both come through here, so a field decoded from a tdbs reaches both.
    private static void DecodeValueList(AepProperty prop, RifxList tdbs)
    {
        prop.Value = DecodeStaticValue(tdbs);
        prop.ValueList = tdbs;
        prop.KeyframeCount = DecodeKeyframeCount(tdbs);
        // The container alone states these: an effect parameter's pard default must not stand in for a tdb4 the
        // container lacks, or its keys would be decoded, and written, as a record no header vouches for.
        prop.Dimensions = 0;
        prop.IsSpatial = false;
        prop.Expression = null;
        prop.ExpressionEnabled = false;
        DecodeValueMetadata(prop, tdbs);
        prop.Keyframes = KeyframeDecoder.Decode(tdbs, prop.Dimensions, prop.IsSpatial);
    }

    // Puts an effect parameter's stored value (static cdat or keyframes, plus
    // expression and layer reference) over the pard-derived fallback.
    private static void ApplyStoredValue(AepProperty parameter, RifxList tdbs)
    {
        var pardValue = parameter.Value;
        DecodeValueList(parameter, tdbs);

        if (parameter.PropertyType == PropertyType.Mask)
        {
            // The mask's id is the reference (tdli, 0 for None, per py-aep); cdat holds only zeros. Without a tdli the
            // parameter keeps its pard default.
            parameter.Value = null;
            var tdli = tdbs.FindByType("tdli")?.GetBytes();
            if (tdli is { Length: >= 4 })
                parameter.MaskReferenceId = BinaryPrimitives.ReadUInt32BigEndian(tdli);
            else
                parameter.Value = pardValue;
        }

        if (parameter.PropertyType == PropertyType.LayerSelect)
        {
            // The layer id is the reference; cdat holds only zeros.
            parameter.Value = null;
            var tdpi = tdbs.FindByType("tdpi")?.GetBytes();
            if (tdpi is { Length: >= 4 } && BinaryPrimitives.ReadUInt32BigEndian(tdpi) is var layerId and not 0)
                parameter.LayerReferenceId = layerId;
        }
    }

    private static IReadOnlyList<double>? DecodeStaticValue(RifxList tdbs)
    {
        var tdb4 = tdbs.FindByType("tdb4")?.GetBytes();
        var cdat = tdbs.FindByType("cdat")?.GetBytes();
        if (tdb4 is null || tdb4.Length < 4 || cdat is null)
            return null;

        var components = BinaryPrimitives.ReadUInt16BigEndian(tdb4.AsSpan(2));
        // Clamp to the doubles actually present — a truncated cdat must not throw.
        var available = cdat.Length / 8;
        var count = Math.Min(components, available);
        if (count == 0)
            return null;

        var value = new double[count];
        for (var i = 0; i < count; i++)
            value[i] = BinaryPrimitives.ReadDoubleBigEndian(cdat.AsSpan(i * 8));
        return value;
    }

    // Animated properties carry a "list" LIST whose lhd3 header holds the keyframe
    // count as a big-endian u16 at offset 10, after a fixed prefix (00 D0 0B EE and
    // zeros), and each keyframe's byte size as a u16 at offset 18. Count × size equals
    // the ldat payload length for every animated property in a 181-file production
    // corpus. Layout per py-aep (MIT), which writes files After Effects accepts.
    private static int DecodeKeyframeCount(RifxList tdbs)
    {
        return KeyframeList.ReadCount(tdbs.SublistFind("list")?.FindByType("lhd3")?.GetBytes());
    }

    // tdb4 (property metadata): dimensions u16 at 2; spatial flag bit 3 of byte 5;
    // expression-disabled bit 0 of byte 119. The expression source itself is the
    // tdbs list's Utf8 block. Offsets per py-aep's Tdb4Chunk.
    private static void DecodeValueMetadata(AepProperty prop, RifxList tdbs)
    {
        prop.MetadataList = tdbs;
        var tdb4 = tdbs.FindByType("tdb4")?.GetBytes();
        if (tdb4 is { Length: >= 6 })
        {
            prop.Dimensions = BinaryPrimitives.ReadUInt16BigEndian(tdb4.AsSpan(2));
            prop.IsSpatial = (tdb4[5] & (1 << 3)) != 0;
        }

        var utf8 = tdbs.FindByType("Utf8");
        if (utf8 is not null)
        {
            var expression = utf8.ToAsciiString();
            if (!string.IsNullOrWhiteSpace(expression))
            {
                prop.Expression = expression;
                prop.ExpressionEnabled = tdb4 is not { Length: >= 120 } || (tdb4[119] & 1) == 0;
            }
        }
    }

    internal static AepProperty ParseFromBlocks(List<object> entries, string matchName)
    {
        var prop = new AepProperty
        {
            MatchName = matchName,
            Name = matchName
        };

        foreach (var entry in entries)
        {
            if (entry is RifxBlock block)
            {
                switch (block.Type)
                {
                    case "pdnm":
                        {
                            var strContent = block.ToAsciiString();
                            if (prop.PropertyType == PropertyType.Select)
                            {
                                prop.SelectOptions = Array.AsReadOnly(strContent.Split('|'));
                            }
                            else if (!string.IsNullOrEmpty(strContent))
                            {
                                prop.Name = strContent;
                            }
                            break;
                        }
                    case "pard":
                        {
                            var data = block.GetBytes();
                            prop.Definition = block;
                            // A header cut short is read as far as it goes, as DecodePardValue reads its body.
                            if (data.Length < 16)
                                break;
                            // Byte 15, as every reader of the pard takes it (byte 14 is 0 in all 1,179 of the corpus).
                            var typeValue = data[15];
                            // The integer (1) and float (10) sliders read as one-dimensional numbers, as the fixed slider (2) does.
                            prop.PropertyType = typeValue is 0x01 or 0x0a
                                ? PropertyType.OneD
                                : (PropertyType)typeValue;

                            // NUL-terminated: the rest of the 32-byte field can hold stale
                            // bytes ("Opacity\0olor").
                            var nameField = data.AsSpan(16, Math.Min(32, data.Length - 16));
                            var nameEnd = nameField.IndexOf((byte)0);
                            var pardName = Encoding.UTF8.GetString(nameEnd < 0 ? nameField : nameField[..nameEnd]);
                            if (!string.IsNullOrEmpty(pardName))
                                prop.Name = pardName;
                            prop.Value = DecodePardValue(data);
                            prop.Dimensions = prop.Value?.Count ?? 0;
                            break;
                        }
                }
            }
        }

        return prop;
    }

    // The pard block is a serialized AE SDK PF_ParamDef: a 56-byte header (control type
    // u8 at 15, name at 16..47) followed by a type-specific body whose first field is the
    // parameter's last value. Layouts per py-aep's PardChunk variants (MIT). Values are
    // returned in the units the parameter's cdat uses, so a parameter reads the same
    // whether or not After Effects wrote a tdbs for it:
    //   1 integer slider   s32 at 56
    //   2 fixed slider     s32 16.16 fixed point at 56
    //   3 angle            s32 16.16 fixed point at 56 (degrees)
    //   4 checkbox         u8 default at 60 (0/1); py-aep prefers it over the u32 last
    //                      value at 56, matching what After Effects scripting reports
    //   5 colour           u8 A,R,G,B at 56..59 (cdat stores ARGB 0-255)
    //   6 2D point         s32 x,y at 56/60 in 1/128ths of a 0-512 range; cdat stores
    //                      fractions of the layer size, so both are divided by 512
    //   7 popup            u32 at 56 (1-based option index)
    //  10 float slider     f64 at 56
    //  12 mask             s32 at 64: PF_PathDef's dephault (path_id, reserved0, dephault), the 1-based index
    //                      of the mask the popup starts on, 0 for None
    // Other control types (layer, group, 3D point, curves...) have no pard value.
    internal static IReadOnlyList<double>? DecodePardValue(byte[] data)
    {
        if (data.Length < 16)
            return null;
        var body = data.AsSpan(56 <= data.Length ? 56 : data.Length);
        return data[15] switch
        {
            1 when body.Length >= 4 => [BinaryPrimitives.ReadInt32BigEndian(body)],
            2 or 3 when body.Length >= 4 => [BinaryPrimitives.ReadInt32BigEndian(body) / 65536.0],
            4 when body.Length >= 5 => [body[4]],
            4 when body.Length >= 4 => [BinaryPrimitives.ReadUInt32BigEndian(body)],
            7 when body.Length >= 4 => [BinaryPrimitives.ReadUInt32BigEndian(body)],
            5 when body.Length >= 4 => [body[0], body[1], body[2], body[3]],
            6 when body.Length >= 8 =>
            [
                BinaryPrimitives.ReadInt32BigEndian(body) / 128.0 / 512.0,
                BinaryPrimitives.ReadInt32BigEndian(body[4..]) / 128.0 / 512.0,
            ],
            10 when body.Length >= 8 => [BinaryPrimitives.ReadDoubleBigEndian(body)],
            12 when body.Length >= 12 => [BinaryPrimitives.ReadInt32BigEndian(body[8..])],
            _ => null,
        };
    }

    internal static (List<string> matchNames, List<List<object>> data) PairMatchNames(RifxList head)
    {
        var matchNames = new List<string>();
        var datum = new List<List<object>>();

        if (head == null) return (matchNames, datum);

        int groupIdx = -1;
        bool skip = false;

        foreach (var block in head.Blocks)
        {
            if (block.Type == "tdmn")
            {
                var mn = Encoding.UTF8.GetString(((byte[])block.Data)).TrimEnd('\0');
                if (mn is "ADBE Group End" or "ADBE Effect Built In Params")
                {
                    skip = true;
                    continue;
                }
                matchNames.Add(mn);
                skip = false;
                groupIdx++;
            }
            else if (groupIdx >= 0 && !skip)
            {
                while (datum.Count <= groupIdx)
                    datum.Add(new List<object>());

                if (block.Data is RifxList list)
                    datum[groupIdx].Add(list);
                else
                    datum[groupIdx].Add(block);
            }
        }

        return (matchNames, datum);
    }

    internal static (Dictionary<string, RifxList> map, List<string> orderedNames) IndexedGroupToMap(RifxList tdgpHead)
    {
        var map = new Dictionary<string, RifxList>();
        var (matchNames, contents) = PairMatchNames(tdgpHead);
        var orderedNames = new List<string>();

        for (int i = 0; i < matchNames.Count; i++)
        {
            if (i < contents.Count && contents[i].Count > 0 && contents[i][0] is RifxList list)
            {
                map[matchNames[i]] = list;
                orderedNames.Add(matchNames[i]);
            }
        }

        return (map, orderedNames);
    }
}
