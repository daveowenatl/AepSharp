using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using AepSharp.Rifx;

namespace AepSharp;

public class AepItem
{
    public string Name { get; internal set; } = "";

    /// <summary>The item's own <c>Utf8</c> name chunk (empty when footage shows its file name); null for the root folder.</summary>
    internal RifxBlock? NameBlock { get; set; }

    /// <summary>A solid's <c>opti</c> chunk, whose name field (bytes 26 to 281) is the solid's name.</summary>
    internal RifxBlock? SolidOptions { get; set; }

    /// <summary>The project the item was read into; its layers that show this item's name follow a rename.</summary>
    internal AepProject? Project { get; set; }

    // A solid's name field in opti: 255 bytes of UTF-8 and a NUL (EffectCraft's emit.rs, MAX_SOLID_NAME).
    private const int SolidNameOffset = 26;
    private const int SolidNameField = 256;

    /// <summary>
    /// Renames the item in the project, to be written by <see cref="AepProject.Save(Stream)"/>; layers that show the
    /// item's name follow. A solid's name must be ASCII (the encoding of its name field is unverified: readers disagree
    /// on UTF-8 and Latin-1) and is cut to the 255 characters the field holds. Unlike a rename in After
    /// Effects, expressions that refer to the item by name (<c>comp("…")</c>) are not updated.
    /// </summary>
    /// <exception cref="ArgumentException">The name is empty, holds a NUL character or half of a surrogate pair, or is
    /// not ASCII for a solid.</exception>
    /// <exception cref="InvalidOperationException">The item is the root folder or a placeholder, or was read without a
    /// name chunk.</exception>
    public void Rename(string name)
    {
        if (ItemType == ItemType.Footage && FootageType == FootageType.Placeholder)
            throw new InvalidOperationException("Renaming a placeholder is not supported: its name field's layout is unverified");
        if (ItemType == ItemType.Footage && FootageType == FootageType.Solid)
            name = WriteSolidName(name);
        else
            WriteName(NameBlock, name);

        Name = name;
        if (Project is null)
            return;
        foreach (var layer in Project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers))
        {
            if (layer.SourceId == Id && string.IsNullOrEmpty(layer.NameBlock?.ToAsciiString()))
                layer.Name = name;
        }
    }

    // Writes the name into the solid's opti field, cut at a character boundary to fit; returns the name as stored.
    private string WriteSolidName(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name.Contains('\0'))
            throw new ArgumentException("A name cannot hold a NUL character", nameof(name));
        if (!Ascii.IsValid(name))
            throw new ArgumentException("A solid's name must be ASCII: the encoding of its name field is unverified", nameof(name));
        if (SolidOptions?.GetBytes() is not { Length: >= SolidNameOffset + SolidNameField } opti)
            throw new InvalidOperationException("This solid has no name field to write");

        var stored = name.Length < SolidNameField ? name : name[..(SolidNameField - 1)];
        var bytes = opti.ToArray();
        bytes.AsSpan(SolidNameOffset, SolidNameField).Clear();
        Encoding.ASCII.GetBytes(stored, bytes.AsSpan(SolidNameOffset));
        SolidOptions.SetBytes(bytes);
        return stored;
    }

    // A solid's colour in opti: alpha at 10, then red, green and blue at 14, 18 and 22, each a big-endian f32 from 0 to
    // 1 (EffectCraft's aep-format.md, footage: red is 1, 1, 0, 0, verified on files After Effects saved). EffectCraft's
    // exporter writes a solid's colour only there, in files read back in After Effects.
    private const int SolidColorOffset = 14;

    /// <summary>
    /// Sets a solid's colour, red, green and blue from 0 to 1 as <see cref="SolidColor"/> reads them, to be written by
    /// <see cref="AepProject.Save(Stream)"/>. Every layer that shows the solid changes colour; the solid's name is not
    /// changed (After Effects does not rename "Red Solid 1" either). A null or adjustment layer is backed by a solid
    /// too but shows no colour. The file holds single-precision values, so
    /// <see cref="SolidColor"/> reads the nearest single after the edit.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">A component is not a number from 0 to 1.</exception>
    /// <exception cref="InvalidOperationException">The item is not a solid, or was read without a colour.</exception>
    public void SetSolidColor(double red, double green, double blue)
    {
        if (ItemType != ItemType.Footage || FootageType != FootageType.Solid)
            throw new InvalidOperationException($"'{Name}' is not a solid");
        if (SolidOptions?.GetBytes() is not { Length: >= SolidColorOffset + 12 } opti)
            throw new InvalidOperationException($"'{Name}' was read without a colour");
        double[] color = [red, green, blue];
        foreach (var (value, name) in color.Zip(new[] { nameof(red), nameof(green), nameof(blue) }))
            if (!(value is >= 0 and <= 1))
                throw new ArgumentOutOfRangeException(name, value, "A colour component is a number from 0 to 1");

        // In place, as the chunk keeps its length (and with it its pad byte).
        for (var i = 0; i < 3; i++)
            BinaryPrimitives.WriteSingleBigEndian(opti.AsSpan(SolidColorOffset + 4 * i), (float)color[i]);
        SolidColor = Array.AsReadOnly(color.Select(c => (double)(float)c).ToArray());
    }

    internal static void WriteName(RifxBlock? block, string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var bytes = StoredText.Encode(name, nameof(name), "A name");
        if (block is null)
            throw new InvalidOperationException("This object has no name chunk to write");
        block.SetBytes(bytes);
    }

    public uint Id { get; internal set; }
    public ItemType ItemType { get; internal set; }
    public IReadOnlyList<AepItem> FolderContents => folderContents ??= FolderList.AsReadOnly();
    private IReadOnlyList<AepItem>? folderContents;
    // Filled by the parser; read-only outside, as the file is not rebuilt from it.
    internal List<AepItem> FolderList { get; } = new();
    public ushort Width { get; internal set; }
    public ushort Height { get; internal set; }
    /// <summary>Frames per second; 0 when the file states none (a zero divisor).</summary>
    public double Framerate { get; internal set; }

    /// <summary>Length in seconds; 0 when the file states none (a zero divisor).</summary>
    public double DurationSeconds { get; internal set; }
    public FootageType FootageType { get; internal set; }

    /// <summary>
    /// Full path of a file-backed footage item's source as After Effects last saw it
    /// (e.g. <c>/Users/x/(Footage)/CTA.png</c>, or a Windows path for projects saved on
    /// Windows); for an image sequence, the containing folder. Read from the <c>alas</c>
    /// JSON record in the item's <c>Pin</c> / <c>Als2</c> list. Null for solids,
    /// placeholders, compositions and folders, and when the record is missing or
    /// not JSON (older binary aliases).
    /// </summary>
    public string? SourcePath { get; internal set; }

    /// <summary>A solid's colour as RGB 0-1; null for other items. Three big-endian f32s at 14 in the opti block, per py-aep's SoliOptiChunk.</summary>
    public IReadOnlyList<double>? SolidColor { get; internal set; }
    public IReadOnlyList<byte> BackgroundColor { get; internal set; } = Array.AsReadOnly(new byte[3]);
    public IReadOnlyList<AepLayer> CompositionLayers => compositionLayers ??= LayerList.AsReadOnly();
    private IReadOnlyList<AepLayer>? compositionLayers;
    // Filled by the parser; read-only outside, as the file is not rebuilt from it.
    internal List<AepLayer> LayerList { get; } = new();

    /// <summary>A composition's work area start in seconds (<c>cdta</c> 28/32); 0 for other items.</summary>
    public double WorkAreaStart { get; internal set; }

    /// <summary>
    /// A composition's work area duration in seconds (<c>cdta</c> 36/40 hold its end; an end of
    /// <c>0xFFFFFFFF</c> means the whole composition); 0 for other items.
    /// </summary>
    public double WorkAreaDuration { get; internal set; }

    /// <summary>A composition's pixel aspect ratio, stored as an exact fraction (<c>cdta</c> 144/148: D1/DV NTSC is 10/11); 1 for other items.</summary>
    public double PixelAspect { get; internal set; } = 1;

    /// <summary>A composition's motion blur switch (<c>cdta</c> 139, bit 3), which gates its layers' motion blur.</summary>
    public bool MotionBlurEnabled { get; internal set; }

    /// <summary>A composition's motion blur shutter angle in degrees (<c>cdta</c> u32 at 172); null when not stored.</summary>
    public double? ShutterAngle { get; internal set; }

    /// <summary>A composition's motion blur shutter phase in degrees (<c>cdta</c> i32 at 180); null when not stored.</summary>
    public double? ShutterPhase { get; internal set; }

    /// <summary>The time a composition's timeline starts counting from, in seconds (<c>cdta</c> 164/168); 0 by default.</summary>
    public double DisplayStartTime { get; internal set; }

    /// <summary>
    /// A composition's 3D renderer match name (<c>ADBE Escher</c> for Classic 3D, <c>ADBE Calder</c> for
    /// Advanced 3D), from its <c>PRin/prin</c> record; null when the composition stores none.
    /// </summary>
    public string? Renderer { get; internal set; }

    /// <summary>The renderer's display name (<c>Classic 3D</c>, <c>Advanced 3D</c>); null when the composition stores none.</summary>
    public string? RendererName { get; internal set; }

    /// <summary>A composition's markers in time order (times in composition time); empty for other items.</summary>
    public IReadOnlyList<AepMarker> Markers { get; internal set; } = Array.Empty<AepMarker>();

    /// <summary>
    /// The properties a composition publishes to its Essential Graphics panel, in panel order;
    /// empty for compositions that publish none and for other item kinds. Read from the newest
    /// of the item's <c>CIF3</c>, <c>CIF2</c> and <c>CIFO</c> lists (After Effects writes all
    /// three; the newest carries controls older panel formats can't express).
    /// </summary>
    public IReadOnlyList<AepEssentialProperty> EssentialProperties { get; internal set; } = Array.Empty<AepEssentialProperty>();

    internal static AepItem Parse(RifxList itemHead, AepProject project, bool isRoot = false)
    {
        var item = new AepItem { Project = project };

        if (isRoot)
        {
            item.Id = 0;
            item.Name = "root";
            item.ItemType = ItemType.Folder;
        }
        else
        {
            // Parse name
            var nameBlock = itemHead.FindByType("Utf8");
            item.NameBlock = nameBlock;
            if (nameBlock != null)
                item.Name = nameBlock.ToAsciiString();

            // Parse idta — type at offset 0 (uint16), ID at offset 16 (uint32)
            var idtaBlock = itemHead.FindByType("idta");
            if (idtaBlock == null)
                throw new InvalidDataException("Missing idta block in item");
            var idtaData = idtaBlock.GetBytes();
            var typeValue = BinaryPrimitives.ReadUInt16BigEndian(idtaData.AsSpan(0));
            item.Id = BinaryPrimitives.ReadUInt32BigEndian(idtaData.AsSpan(16));
            item.ItemType = typeValue switch
            {
                0x01 => ItemType.Folder,
                0x04 => ItemType.Composition,
                0x07 => ItemType.Footage,
                _ => throw new InvalidDataException($"Unknown item type: 0x{typeValue:X4}")
            };
        }

        switch (item.ItemType)
        {
            case ItemType.Folder:
                {
                    var childLists = new List<RifxList>();
                    childLists.AddRange(itemHead.SublistFilter("Item"));
                    var sfdr = itemHead.SublistMerge("Sfdr");
                    childLists.AddRange(sfdr.SublistFilter("Item"));
                    foreach (var childList in childLists)
                    {
                        var child = Parse(childList, project);
                        item.FolderList.Add(child);
                    }
                    break;
                }
            case ItemType.Footage:
                {
                    var pinList = itemHead.SublistFind("Pin ");
                    if (pinList == null)
                        throw new InvalidDataException("Missing Pin list in footage item");

                    var sspcBlock = pinList.FindByType("sspc");
                    if (sspcBlock == null)
                        throw new InvalidDataException("Missing sspc block in footage item");
                    var sspc = sspcBlock.GetBytes();
                    item.Width = (ushort)BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(30));
                    item.Height = (ushort)BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(34));
                    var secDividend = BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(38));
                    var secDivisor = BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(42));
                    item.DurationSeconds = Ratio(secDividend, secDivisor);
                    // The native frame rate: a whole part at 56 and a 1/65536 fraction at 60 (a
                    // placeholder's 123.4567 fps needs it, though EffectCraft reads 60 as bits per pixel
                    // on media). A clip conformed in Interpret Footage keeps these and the duration
                    // (native frames over the native rate) and stores the rate it plays at as a u32
                    // at 146, 0 when not conformed (EffectCraft's aep-format.md §3.3, case 645).
                    var fpsWhole = BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(56));
                    var fpsFrac = BinaryPrimitives.ReadUInt16BigEndian(sspc.AsSpan(60));
                    item.Framerate = fpsWhole + ((double)fpsFrac / (1 << 16));
                    if (sspc.Length >= 150 && BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(146)) is var conformed and > 0)
                    {
                        item.Framerate = conformed;
                        item.DurationSeconds = (double)secDividend / conformed;
                    }

                    item.SourcePath = ReadSourcePath(pinList);

                    var optiBlock = pinList.FindByType("opti");
                    item.SolidOptions = optiBlock;
                    if (optiBlock != null)
                    {
                        var optiData = optiBlock.GetBytes();
                        item.FootageType = (FootageType)BinaryPrimitives.ReadUInt16BigEndian(optiData.AsSpan(4));
                        switch (item.FootageType)
                        {
                            case FootageType.Solid:
                                {
                                    if (optiData.Length >= 26)
                                        item.SolidColor = [BinaryPrimitives.ReadSingleBigEndian(optiData.AsSpan(14)), BinaryPrimitives.ReadSingleBigEndian(optiData.AsSpan(18)), BinaryPrimitives.ReadSingleBigEndian(optiData.AsSpan(22))];
                                    // NUL-terminated: bytes after the terminator can be stale
                                    // leftovers of an earlier, longer name.
                                    var end = Math.Min(26 + 256, optiData.Length);
                                    item.Name = end > 26 ? NullTerminatedUtf8(optiData.AsSpan(26, end - 26)) : "";
                                    break;
                                }
                            case FootageType.Placeholder:
                                {
                                    item.Name = optiData.Length > 10 ? NullTerminatedUtf8(optiData.AsSpan(10)) : "";
                                    break;
                                }
                        }
                    }

                    // After Effects leaves the item name empty for file footage that was
                    // never renamed and shows the source file name instead — prefixed with
                    // the source layer for a single layer of a layered Illustrator/PDF or
                    // Photoshop file; an image sequence shows its numbered name, not its folder's.
                    if (string.IsNullOrEmpty(item.Name) && item.SourcePath is { Length: > 0 } path)
                    {
                        var opti = optiBlock?.GetBytes() ?? [];
                        var sourceLayer = item.FootageType switch
                        {
                            FootageType.Vector => VectorLayerName(opti),
                            FootageType.Photoshop => PhotoshopLayerName(opti),
                            _ => "",
                        };
                        var file = SequenceName(pinList, sspc, opti) ?? FileNameOf(path);
                        item.Name = sourceLayer.Length > 0 ? $"{sourceLayer}/{file}" : file;
                    }
                    break;
                }
            case ItemType.Composition:
                {
                    var cdtaBlock = itemHead.FindByType("cdta");
                    if (cdtaBlock == null)
                        throw new InvalidDataException("Missing cdta block in composition item");
                    var cdta = cdtaBlock.GetBytes();
                    var fpsDivisor = BinaryPrimitives.ReadUInt32BigEndian(cdta.AsSpan(4));
                    // Internal timebase (frame rate × 256 × time scale): also the units-per-second
                    // for keyframe and layer times in this composition.
                    var fpsDividend = BinaryPrimitives.ReadUInt32BigEndian(cdta.AsSpan(8));
                    item.Framerate = Ratio(fpsDividend, fpsDivisor);
                    var secDividend = BinaryPrimitives.ReadUInt32BigEndian(cdta.AsSpan(44));
                    var secDivisor = BinaryPrimitives.ReadUInt32BigEndian(cdta.AsSpan(48));
                    item.DurationSeconds = Ratio(secDividend, secDivisor);
                    item.BackgroundColor = Array.AsReadOnly(new[] { cdta[52], cdta[53], cdta[54] });
                    item.Width = BinaryPrimitives.ReadUInt16BigEndian(cdta.AsSpan(140));
                    item.Height = BinaryPrimitives.ReadUInt16BigEndian(cdta.AsSpan(142));
                    ReadCompositionSettings(item, cdta, fpsDividend);
                    if (itemHead.SublistFind("SecL") is { } secl)
                        item.Markers = AepMarker.FromHolder(secl, fpsDividend);
                    if (itemHead.SublistFind("PRin")?.FindByType("prin")?.GetBytes() is { Length: >= 84 } prin)
                    {
                        item.Renderer = NullTerminatedUtf8(prin.AsSpan(4, 32));
                        item.RendererName = NullTerminatedUtf8(prin.AsSpan(52, 32));
                    }

                    var essential = itemHead.SublistFind("CIF3") ?? itemHead.SublistFind("CIF2") ?? itemHead.SublistFind("CIFO");
                    if (essential is not null)
                        item.EssentialProperties = AepEssentialProperty.ParseAll(essential);

                    // Parse layers
                    var layerIndex = 0;
                    foreach (var layerList in itemHead.SublistFilter("Layr"))
                    {
                        layerIndex++;
                        var layer = AepLayer.Parse(layerList, project, fpsDividend);
                        layer.Index = (uint)layerIndex;
                        item.LayerList.Add(layer);
                    }
                    AepLayer.ResolveTrackMattes(item.CompositionLayers);
                    AepLayer.BindLayerParameters(item.CompositionLayers);
                    break;
                }
        }

        project.ItemTable[item.Id] = item;
        return item;
    }

    // cdta past the size fields, per EffectCraft's aep-format.md §3.2 (each verified against After
    // Effects' read-back): work area start and end as num/den pairs at 28/32 and 36/40 (end 0xFFFFFFFF
    // for the whole composition), motion blur bit 3 of 139, pixel aspect num/den at 144/148, display
    // start num/den at 164/168, shutter angle u32 at 172 and phase i32 at 180 (degrees). Shorter
    // (older or synthetic) cdta blocks keep the defaults.
    // A stored fraction; 0 for a zero divisor, which no file of the corpus holds (0/0 would read NaN and n/0
    // Infinity, which JSON refuses and a layer would take as its source's length).
    internal static double Ratio(uint dividend, uint divisor) => divisor == 0 ? 0 : (double)dividend / divisor;

    internal static void ReadCompositionSettings(AepItem item, byte[] cdta, uint timeBase)
    {
        static double Seconds(uint value, uint denominator, uint fallback) =>
            (double)value / (denominator != 0 ? denominator : fallback != 0 ? fallback : 1);
        uint U32(int offset) => BinaryPrimitives.ReadUInt32BigEndian(cdta.AsSpan(offset));

        if (cdta.Length >= 44)
        {
            item.WorkAreaStart = Seconds(U32(28), U32(32), timeBase);
            var end = U32(36);
            item.WorkAreaDuration = end == uint.MaxValue
                ? item.DurationSeconds - item.WorkAreaStart
                : Seconds(end, U32(40), timeBase) - item.WorkAreaStart;
        }
        if (cdta.Length >= 140)
            item.MotionBlurEnabled = (cdta[139] & 0x08) != 0;
        if (cdta.Length >= 152 && U32(148) != 0)
            item.PixelAspect = (double)U32(144) / U32(148);
        if (cdta.Length >= 172)
        {
            // Signed: a timeline can start before zero.
            var denominator = U32(168) != 0 ? U32(168) : timeBase != 0 ? timeBase : 1;
            item.DisplayStartTime = (double)BinaryPrimitives.ReadInt32BigEndian(cdta.AsSpan(164)) / denominator;
        }
        if (cdta.Length >= 184)
        {
            item.ShutterAngle = U32(172);
            item.ShutterPhase = BinaryPrimitives.ReadInt32BigEndian(cdta.AsSpan(180));
        }
    }

    // The alas payload is a UTF-8 JSON record in current After Effects versions, e.g.
    // {"ascendcount_base":2,"ascendcount_target":3,"fullpath":"/Users/x/CTA.png",
    //  "platform":2,"target_is_folder":false}. Layout per py-aep (MIT).
    private static string? ReadSourcePath(RifxList pinList)
    {
        var alas = pinList.SublistFind("Als2")?.FindByType("alas");
        if (alas?.Data is not byte[] bytes || bytes.Length == 0)
            return null;

        var span = bytes.AsSpan();
        var end = span.IndexOf((byte)0);
        if (end >= 0)
            span = span[..end];
        if (span.IsEmpty || span[0] != (byte)'{')
            return null;

        try
        {
            using var json = JsonDocument.Parse(span.ToArray());
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("fullpath", out var fullPath)
                && fullPath.ValueKind == JsonValueKind.String
                ? fullPath.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    // Vector ("TEXT") opti: the selected source layer name is a NUL-padded UTF-8 field of
    // 256 bytes at offset 0x44; empty for whole-document footage. Per py-aep's TextOptiChunk.
    private static string VectorLayerName(byte[] opti) =>
        opti.Length >= 0x44 + 256 ? NullTerminatedUtf8(opti.AsSpan(0x44, 256)) : "";

    // Photoshop ("8BPS") opti: the index of the layer an item shows as an i32 at 14 (-1 for the merged image), its
    // name as NUL-terminated UTF-8 at 344 (EffectCraft's aep-format.md §3.3, issue 3087).
    private const int PhotoshopLayerIndex = 14;
    private const int PhotoshopLayerNameOffset = 344;

    internal static string PhotoshopLayerName(byte[] opti) =>
        opti.Length > PhotoshopLayerNameOffset && BinaryPrimitives.ReadInt32BigEndian(opti.AsSpan(PhotoshopLayerIndex)) >= 0
            ? NullTerminatedUtf8(opti.AsSpan(PhotoshopLayerNameOffset))
            : "";

    // An image sequence's sspc: the first and last frame numbers and their digits as u32s at 172, 176 and 180 (0 digits
    // for a single file, 0xFFFFFFFF numbers for a listed sequence); its first file's name at opti 58.
    private const int SequenceFirst = 172;
    private const int SequenceLast = 176;
    private const int SequenceDigits = 180;
    private const int FirstFileName = 58;

    /// <summary>
    /// The name After Effects shows for an image sequence without one of its own: <c>prefix[first-last]suffix</c>, the
    /// numbers padded to the sequence's digits (<c>shot_[0101-0103].exr</c>); a sequence imported with Force alphabetical
    /// order, which lists its files instead of numbering them, takes its first file's. Null for anything else.
    /// </summary>
    /// <remarks>
    /// EffectCraft's aep-format.md §3.3: the prefix and suffix are the <c>Utf8</c> chunks between <c>Als2</c> and
    /// <c>opti</c> in <c>Pin</c>, an empty prefix not written, so a lone one is the prefix when the first file's name
    /// starts with it and the suffix when it ends with it; the list is a <c>LIST StVc</c> of a count and one
    /// <c>Utf8</c> per file.
    /// </remarks>
    internal static string? SequenceName(RifxList pin, byte[] sspc, byte[] opti)
    {
        if (pin.SublistFind("StVc") is { } list)
            return list.Blocks.FirstOrDefault(b => b.Type == "Utf8") is { } first
                && Encoding.UTF8.GetString(first.GetBytes()).TrimEnd('\0') is { Length: > 0 } name
                && name is not ("." or "..") && !name.Any(c => c is '/' or '\\' or ':' || char.IsControl(c))
                ? name
                : null;
        if (sspc.Length < SequenceDigits + 4 || BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(SequenceDigits)) is not (> 0 and var digits)
            || BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(SequenceFirst)) is var firstFrame && firstFrame == uint.MaxValue)
            return null;
        var lastFrame = BinaryPrimitives.ReadUInt32BigEndian(sspc.AsSpan(SequenceLast));

        var alias = pin.Blocks.FindIndex(b => b.Data is RifxList { Identifier: "Als2" });
        var options = pin.Blocks.FindIndex(b => b.Type == "opti");
        if (alias < 0 || options < alias)
            return null;
        var parts = pin.Blocks.Skip(alias + 1).Take(options - alias - 1).Where(b => b.Type == "Utf8")
            .Select(b => Encoding.UTF8.GetString(b.GetBytes()).TrimEnd('\0')).ToList();
        string prefix, suffix;
        switch (parts.Count)
        {
            case 2:
                (prefix, suffix) = (parts[0], parts[1]);
                break;
            case 1:
                var firstFile = opti.Length > FirstFileName ? NullTerminatedUtf8(opti.AsSpan(FirstFileName)) : "";
                if (firstFile.Length > 0 && firstFile.StartsWith(parts[0], StringComparison.Ordinal))
                    (prefix, suffix) = (parts[0], "");
                else if ((firstFile.Length > 0 && firstFile.EndsWith(parts[0], StringComparison.Ordinal)) || parts[0].StartsWith('.'))
                    (prefix, suffix) = ("", parts[0]);
                else
                    return null;
                break;
            default:
                return null;
        }
        var width = (int)Math.Min(digits, 16);
        return $"{prefix}[{firstFrame.ToString().PadLeft(width, '0')}-{lastFrame.ToString().PadLeft(width, '0')}]{suffix}";
    }

    private static string NullTerminatedUtf8(ReadOnlySpan<byte> bytes)
    {
        var end = bytes.IndexOf((byte)0);
        return Encoding.UTF8.GetString(end < 0 ? bytes : bytes[..end]);
    }

    // Splits on both separators: a project saved on Windows keeps backslash paths.
    private static string FileNameOf(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var slash = trimmed.LastIndexOfAny(['/', '\\']);
        return slash < 0 ? trimmed : trimmed[(slash + 1)..];
    }
}
