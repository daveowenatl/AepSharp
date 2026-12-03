using AepSharp.Rifx;

namespace AepSharp;

public class AepProject
{
    public string ExpressionEngine { get; internal set; } = "";
    public BitsPerChannel Depth { get; internal set; }
    public AepItem RootFolder { get; internal set; } = null!;
    public Dictionary<uint, AepItem> Items { get; } = new();

    internal EffectDefinitions EffectDefinitions { get; private set; } = new();

    public static AepProject Open(string path)
    {
        using var stream = File.OpenRead(path);
        return FromStream(stream);
    }

    /// <summary>
    /// The version of After Effects the file is written for (<c>head</c> bytes 4 to 7): the saving version, or
    /// the older one a "Save a Copy As" targeted. Null when the file has no <c>head</c>.
    /// </summary>
    public AeVersion? FileVersion { get; internal set; }

    /// <summary>The version of After Effects that wrote the file (<c>svap</c>); a down-saved copy keeps the writer's. Null when absent.</summary>
    public AeVersion? SavedByVersion { get; internal set; }

    /// <summary>Reads a project from an <c>.aep</c> or an <c>.aepx</c> stream; the form is told from its first bytes.</summary>
    public static AepProject FromStream(Stream stream)
    {
        if (!stream.CanSeek)
        {
            var copy = new MemoryStream();
            stream.CopyTo(copy);
            copy.Position = 0;
            stream = copy;
        }
        var start = stream.Position;
        Span<byte> head = stackalloc byte[64];
        var n = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
        stream.Position = start;
        var root = AepxReader.LooksLikeXml(head[..n]) ? AepxReader.FromStream(stream) : RifxReader.FromStream(stream);
        try
        {
            return Parse(root);
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            // Model parsing reads fixed offsets inside block payloads (nhed, idta,
            // sspc, cdta, ldta). A structurally valid RIFX whose payloads are shorter
            // than those offsets must surface as the documented InvalidDataException,
            // not a raw out-of-range crash.
            throw new InvalidDataException("Malformed .aep: a block payload is shorter than its expected layout", ex);
        }
    }

    internal static AepProject Parse(RifxList root)
    {
        if (root.Identifier != "Egg!")
            throw new InvalidDataException($"Expected an After Effects project (RIFX form 'Egg!'), got '{root.Identifier}'");

        var project = new AepProject();

        if (root.FindByType("head")?.GetBytes() is { Length: >= 8 } headBytes)
            project.FileVersion = AeVersion.Decode(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(headBytes.AsSpan(4)));
        if (root.FindByType("svap")?.GetBytes() is { Length: >= 4 } svap)
            project.SavedByVersion = AeVersion.Decode(System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(svap));

        // Parse expression engine
        var exEnList = root.SublistFind("ExEn");
        if (exEnList != null)
        {
            project.ExpressionEngine = exEnList.Blocks[0].ToAsciiString();
        }

        // Parse project header (nhed block) — BPC at offset 15
        var nhedBlock = root.Find(b => b.Type == "nhed");
        if (nhedBlock == null)
            throw new InvalidDataException("Missing nhed block in project");
        var nhedData = nhedBlock.GetBytes();
        project.Depth = (BitsPerChannel)nhedData[15];

        project.EffectDefinitions = EffectDefinitions.FromProject(root);

        // Parse root folder
        var rootFolderList = root.SublistFind("Fold");
        if (rootFolderList == null)
            throw new InvalidDataException("Missing root Fold list in project");
        project.RootFolder = AepItem.Parse(rootFolderList, project, isRoot: true);

        // Layers without explicit names inherit from their source item
        foreach (var item in project.Items.Values)
        {
            if (item.ItemType == ItemType.Composition)
            {
                foreach (var layer in item.CompositionLayers)
                {
                    if (!project.Items.TryGetValue(layer.SourceId, out var source) || layer.SourceId == 0)
                        continue;
                    if (string.IsNullOrEmpty(layer.Name))
                        layer.Name = source.Name;

                    layer.ClampSourceDuration = AepLayer.SourceClampDuration(layer, source);
                    layer.DenormalizeAnchorPoint(source.Width, source.Height);
                }
            }
        }

        return project;
    }
}
