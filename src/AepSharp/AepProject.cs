using System.Collections.ObjectModel;
using AepSharp.Rifx;

namespace AepSharp;

public class AepProject
{
    public string ExpressionEngine { get; internal set; } = "";
    public BitsPerChannel Depth { get; internal set; }
    public AepItem RootFolder { get; internal set; } = null!;
    public IReadOnlyDictionary<uint, AepItem> Items => items ??= ItemTable.AsReadOnly();

    private ReadOnlyDictionary<uint, AepItem>? items;

    /// <summary>The items by id, which the parser fills; read-only to callers, as removing one would not change the file.</summary>
    internal Dictionary<uint, AepItem> ItemTable { get; } = new();

    internal EffectDefinitions EffectDefinitions { get; private set; } = new();

    /// <summary>The chunk tree the project was read from; edits write into it and <see cref="Save(Stream)"/> writes it out.</summary>
    internal RifxList Tree { get; private set; } = null!;

    /// <summary>
    /// Writes the project as a binary <c>.aep</c>: an <c>.aep</c> as read, byte for byte, apart from the edits made through
    /// the model's editing methods (the <c>Rename</c>, <c>Set</c>, <c>Add</c> and <c>Remove</c> methods of items, layers,
    /// properties, keyframes and markers), which write into the chunks they were read from. A project read from an <c>.aepx</c>
    /// is converted: its chunks as the XML reader built them (see <see cref="FromStream"/>). The project is written from
    /// the stream's position and the stream is not truncated, so give it an empty stream: writing over an existing file
    /// that is longer leaves its old tail after the project, which is read back as bytes after the project and written
    /// again by every later save. Open an existing file with <see cref="FileMode.Truncate"/>, or set its length to 0.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The project was not read from a file.</exception>
    public void Save(Stream output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (Tree is null)
            throw new InvalidOperationException("This project was not read from a file; there is nothing to write");
        RifxWriter.Write(Tree, output);
    }

    /// <summary>
    /// Writes the project to <paramref name="path"/> as a binary <c>.aep</c>. The bytes go to a temporary file
    /// beside it first, flushed to disk, so a failed save never leaves a half-written project (or damages the one it
    /// was opened from). A file it replaces keeps its permissions: its ACLs on Windows, its mode elsewhere (where the
    /// temporary file is owner-only until then). On Unix the replaced file's owner and group are not carried over: the
    /// saved file is a new file, owned by the saving user, with the group a new file in that folder gets (the user's
    /// group, or the folder's when it has the set-group-ID bit). To keep them, write the existing file through
    /// <see cref="Save(Stream)"/> instead, opened with <see cref="FileMode.Truncate"/>, without the protection the temporary
    /// file gives against a failed save.
    /// </summary>
    /// <exception cref="ArgumentException">The path is empty, or ends in <c>.aepx</c>: Save writes the binary form
    /// only.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="path"/> is null.</exception>
    /// <exception cref="InvalidOperationException">The project was not read from a file.</exception>
    public void Save(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        if (Tree is null)
            throw new InvalidOperationException("This project was not read from a file; there is nothing to write");
        if (Path.GetExtension(path).Equals(".aepx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Save writes a binary .aep; an .aepx name would make After Effects read it as XML", nameof(path));
        var full = Path.GetFullPath(path);
        var folder = Path.GetDirectoryName(full) ?? throw new ArgumentException("The path names no file", nameof(path));
        var temp = Path.Combine(folder, $".aepsharp-{Guid.NewGuid():N}.tmp");
        var replacing = File.Exists(full);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        // Replacing a file on Unix: keep the copy owner-only while it is written, then give it the file's own mode.
        if (replacing && !OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var stream = new FileStream(temp, options))
            {
                RifxWriter.Write(Tree, stream, RelativeCounts(full));
                stream.Flush(flushToDisk: true);
            }
            if (replacing)
            {
                // File.Replace keeps the replaced file's ACLs on Windows; elsewhere the mode is carried over.
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(full));
                File.Replace(temp, full, destinationBackupFileName: null);
            }
            else
                File.Move(temp, full);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    // The path records of replaced sources with the relative counts for a project saved at projectFile, for the written
    // file only: the tree keeps 0/0, which a save to a stream writes (D5).
    private Dictionary<RifxBlock, byte[]>? RelativeCounts(string projectFile)
    {
        Dictionary<RifxBlock, byte[]>? records = null;
        foreach (var item in Items.Values.Where(i => i.SourceReplaced && i.SourcePath is not null))
        {
            if (item.SourcePin?.SublistFind("Als2")?.FindByType("alas") is not { } alas)
                continue;
            var (toProject, toTarget) = Footage.FootageSource.RelativeCounts(projectFile, item.SourcePath!);
            records ??= new Dictionary<RifxBlock, byte[]>(ReferenceEqualityComparer.Instance);
            records[alas] = Footage.FootageSource.Alias(item.SourcePath!, toProject, toTarget);
        }
        return records;
    }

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

    /// <summary>
    /// Reads a project from an <c>.aep</c> or an <c>.aepx</c> stream; the form is told from its first bytes.
    /// The stream is read to its end (an <c>.aep</c>'s trailing XMP packet is kept, up to 16 MiB), so its
    /// position afterwards is unspecified. Malformed input throws <see cref="InvalidDataException"/> or
    /// <see cref="EndOfStreamException"/>.
    /// </summary>
    public static AepProject FromStream(Stream stream)
    {
        var root = ReadTree(stream);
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

    /// <summary>
    /// The chunk tree of an <c>.aep</c> or <c>.aepx</c> stream: a <c>RIFX</c> signature is the binary form,
    /// anything else is read as XML (whose reader detects the encoding, a byte order mark and leading white
    /// space itself). Only the four signature bytes are buffered; they are replayed in front of the rest.
    /// </summary>
    internal static RifxList ReadTree(Stream stream)
    {
        var signature = new byte[4];
        var n = stream.ReadAtLeast(signature, signature.Length, throwOnEndOfStream: false);
        var replayed = new PrefixedStream(signature.AsMemory(0, n), stream);
        return n == 4 && signature.AsSpan().SequenceEqual("RIFX"u8)
            ? RifxReader.FromStream(replayed)
            : AepxReader.FromStream(replayed);
    }

    // Read-only, forward-only: the bytes already taken from the stream, then the stream itself.
    private sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream inner) : Stream
    {
        private ReadOnlyMemory<byte> _prefix = prefix;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_prefix.IsEmpty)
                return inner.Read(buffer);
            var n = Math.Min(buffer.Length, _prefix.Length);
            _prefix.Span[..n].CopyTo(buffer);
            _prefix = _prefix[n..];
            return n;
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    internal static AepProject Parse(RifxList root)
    {
        if (root.Identifier != "Egg!")
            throw new InvalidDataException($"Expected an After Effects project (RIFX form 'Egg!'), got '{root.Identifier}'");

        var project = new AepProject { Tree = root };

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
                    // A point parameter's record holds the layer's aspect: its source's, or the comp's for a layer
                    // without one (text and shape layers, as their Anchor Point records hold it).
                    var (width, height) = project.Items.TryGetValue(layer.SourceId, out var sized) && layer.SourceId != 0 && sized.Width > 0 && sized.Height > 0
                        ? (sized.Width, sized.Height)
                        : (item.Width, item.Height);
                    foreach (var parameter in layer.Effects.SelectMany(e => e.Properties))
                    {
                        if (width > 0 && height > 0)
                            parameter.LayerAspect = (double)width / height;
                        parameter.OverbrightColors = project.Depth == BitsPerChannel.Bpc32;
                    }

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
