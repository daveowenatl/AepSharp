using AepSharp.EngineModel;
using AepSharp.Rifx;
using Xunit.Abstractions;

namespace AepSharp.Tests;

/// <summary>
/// The reader reads only what it names, so a setting a file stores and the reader skips fails nothing else. These
/// tests walk every scanned file's layer root groups and text style sheets and fail on one that is neither read
/// (by <see cref="AepLayer.RootGroupReaders"/>, <see cref="EngineTextExtractor.CharacterKeys"/> or
/// <see cref="EngineTextExtractor.ParagraphKeys"/>) nor on <see cref="KnownReadGaps"/>.
/// </summary>
public class ReaderCompletenessTests(ITestOutputHelper output)
{
    [Fact]
    public void GuardFindsNoUnlistedGap()
    {
        var scan = Scan();
        var problems = RootGroupProblems(scan.RootGroups)
            .Concat(TextKeyProblems("character", scan.CharacterValues, ReadKeys(EngineTextExtractor.CharacterKeys), KnownReadGaps.CharacterKeys))
            .Concat(TextKeyProblems("paragraph", scan.ParagraphValues, ReadKeys(EngineTextExtractor.ParagraphKeys), KnownReadGaps.ParagraphKeys))
            .Concat(scan.Unparsed)
            .ToList();
        Assert.True(problems.Count == 0, string.Join("\n", problems));
    }

    [Fact]
    public void KnownReadGapsListNothingTheReaderReads()
    {
        var read = AepLayer.RootGroupReaders.Select(r => r.MatchName).ToHashSet();
        var stale = KnownReadGaps.RootGroups.Keys.Where(read.Contains).Select(k => "root group " + k)
            .Concat(KnownReadGaps.CharacterKeys.Keys.Where(ReadKeys(EngineTextExtractor.CharacterKeys).Contains).Select(k => "character key " + k))
            .Concat(KnownReadGaps.ParagraphKeys.Keys.Where(ReadKeys(EngineTextExtractor.ParagraphKeys).Contains).Select(k => "paragraph key " + k))
            .ToList();
        Assert.True(stale.Count == 0, "now read, remove from KnownReadGaps: " + string.Join(", ", stale));
    }

    [SkippableFact]
    public void KnownReadGapsListOnlyWhatTheFilesStore()
    {
        // The list is written against the corpus: without it, an entry only the corpus stores would read as stale.
        CorpusFolder();
        var absent = Absent(Scan());
        Assert.True(absent.Count == 0, "no scanned file stores: " + string.Join(", ", absent));
    }

    [Fact]
    public void AnEntryOnlyThePrivateSetStoresIsStaleOnlyWhenThePrivateSetWasScanned()
    {
        var entry = KnownReadGaps.StoredOnlyByThePrivateSet.First();
        var empty = new ScanResult(new(), new(), new());

        Assert.DoesNotContain(entry, Absent(empty with { ScannedThePrivateSet = false }));
        Assert.Contains(entry, Absent(empty with { ScannedThePrivateSet = true }));
    }

    [Fact]
    public void AnEmptyOnlyGroupWithChildrenIsAGap()
    {
        var listed = KnownReadGaps.RootGroups.First(g => g.Value.EmptyOnly).Key;

        Assert.Empty(RootGroupProblems(new Dictionary<string, int> { [listed] = 0 }));
        Assert.Single(RootGroupProblems(new Dictionary<string, int> { [listed] = 2 }));
    }

    [Fact]
    public void ARootGroupNeitherReadNorListedIsAGap()
    {
        var problem = Assert.Single(RootGroupProblems(new Dictionary<string, int> { ["ADBE Not A Real Group"] = 0 }));
        Assert.Contains("ADBE Not A Real Group", problem);
    }

    [Fact]
    public void OnlyATextKeyWhoseValueChangesIsAGap()
    {
        var values = new Dictionary<string, HashSet<string>> { ["900"] = ["1"], ["901"] = ["1", "2"] };

        var problem = Assert.Single(TextKeyProblems("character", values, [], new Dictionary<string, string>()));
        Assert.Contains("901", problem);
    }

    [Fact]
    public void AConfiguredPrivateSetWithNoFilesFails()
    {
        var missing = Path.Combine(Path.GetTempPath(), "aepsharp-no-such-folder-" + Guid.NewGuid());

        var error = Assert.Throws<InvalidOperationException>(() => PrivateFiles(missing));
        Assert.Contains(missing, error.Message);
        Assert.Empty(PrivateFiles(null));
    }

    [Fact]
    public void TheScanReadsEveryTextDocumentOfALayer()
    {
        // A layer whose Source Text is keyframed holds a document per key; a setting that changes only in a later one
        // is still stored, so the scan reads them all, not only the first the reader takes.
        var root = RifxReader.FromStream(File.OpenRead(Path.Combine("data", "Property-01.aep")));
        var single = ScanTrees([("Property-01.aep", root)]);
        var btds = Lists(root).First(l => l.Identifier == "btds");
        btds.Blocks.Add(new RifxBlock { Type = "LIST", Data = new RifxList { Identifier = "btdk", RawPayload = btds.SublistFind("btdk")!.RawPayload } });

        var doubled = ScanTrees([("Property-01.aep", root)]);

        Assert.True(single.CharacterSheets > 0);
        Assert.Equal(2 * single.CharacterSheets, doubled.CharacterSheets);
        Assert.Equal(2 * single.ParagraphSheets, doubled.ParagraphSheets);
    }

    [Fact]
    public void ATextDocumentThatCannotBeParsedIsAProblem()
    {
        // A document the scan cannot read hides its keys, so a scan that skipped it must not pass.
        var root = RifxReader.FromStream(File.OpenRead(Path.Combine("data", "Property-01.aep")));
        var btds = Lists(root).First(l => l.Identifier == "btds");
        btds.Blocks.Add(new RifxBlock { Type = "LIST", Data = new RifxList { Identifier = "btdk", RawPayload = [0xFF, 0x00, 0x01] } });

        var scan = ScanTrees([("broken.aep", root)]);

        var problem = Assert.Single(scan.Unparsed);
        Assert.Contains("broken.aep", problem);
    }

    [Fact]
    public void WithoutTheCorpusTheGuardScansTheTestDataAndThePrivateSet()
    {
        var sources = Sources(corpus: null, privateSet: null);

        var source = Assert.Single(sources);
        Assert.Equal("test data", source.Name);
        Assert.NotEmpty(source.Files);
    }

    private static IEnumerable<RifxList> Lists(RifxList list) =>
        list.Blocks.Select(b => b.Data).OfType<RifxList>().SelectMany(l => Lists(l).Prepend(l));

    /// <summary>The KnownReadGaps entries no scanned file stores; one only the private set stores counts only when it was scanned.</summary>
    private static List<string> Absent(ScanResult scan) =>
        KnownReadGaps.RootGroups.Keys.Where(k => !scan.RootGroups.ContainsKey(k)).Select(k => "root group " + k)
            .Concat(KnownReadGaps.CharacterKeys.Keys.Where(k => !scan.CharacterValues.ContainsKey(k)).Select(k => "character key " + k))
            .Concat(KnownReadGaps.ParagraphKeys.Keys.Where(k => !scan.ParagraphValues.ContainsKey(k)).Select(k => "paragraph key " + k))
            .Where(entry => scan.ScannedThePrivateSet || !KnownReadGaps.StoredOnlyByThePrivateSet.Contains(entry))
            .ToList();

    private static HashSet<string> ReadKeys<T>(IEnumerable<EngineTextExtractor.TextKey<T>> table) => table.Select(k => k.Key).ToHashSet();

    private static IEnumerable<string> RootGroupProblems(IReadOnlyDictionary<string, int> childCounts)
    {
        var read = AepLayer.RootGroupReaders.Select(r => r.MatchName).ToHashSet();
        foreach (var (name, children) in childCounts.OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (read.Contains(name))
                continue;
            if (!KnownReadGaps.RootGroups.TryGetValue(name, out var gap))
                yield return $"root group {name} is neither read nor on KnownReadGaps";
            else if (gap.EmptyOnly && children > 0)
                yield return $"root group {name} is listed as always empty but holds {children} properties";
        }
    }

    private static IEnumerable<string> TextKeyProblems(string sheet, IReadOnlyDictionary<string, HashSet<string>> values, HashSet<string> read,
        IReadOnlyDictionary<string, string> listed) =>
        values.Where(v => v.Value.Count > 1 && !read.Contains(v.Key) && !listed.ContainsKey(v.Key))
            .OrderBy(v => v.Key, StringComparer.Ordinal)
            .Select(v => $"{sheet} key {v.Key} changes ({v.Value.Count} values) and is neither read nor on KnownReadGaps");

    /// <summary>
    /// The private set's projects: none when <paramref name="folder"/> is unset, and an error when it is set but holds
    /// no .aep, so a mistyped path can't pass having scanned nothing.
    /// </summary>
    internal static string[] PrivateFiles(string? folder)
    {
        if (string.IsNullOrEmpty(folder))
            return [];
        var files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.aep") : [];
        if (files.Length == 0)
            throw new InvalidOperationException($"AEPSHARP_PRIVATE_AEP is set to {folder} but it holds no .aep files");
        return files;
    }

    private sealed record ScanResult(
        Dictionary<string, int> RootGroups,
        Dictionary<string, HashSet<string>> CharacterValues,
        Dictionary<string, HashSet<string>> ParagraphValues)
    {
        public int CharacterSheets { get; init; }
        public int ParagraphSheets { get; init; }
        public bool ScannedThePrivateSet { get; init; }

        /// <summary>Each text document the scan could not parse, by file and layer; its keys went unchecked.</summary>
        public List<string> Unparsed { get; } = [];
    }

    /// <summary>
    /// The files to scan: the corpus when <paramref name="corpus"/> is set, the test data always, and the private set
    /// when <paramref name="privateSet"/> is set (see <see cref="PrivateFiles"/>). A source with no files is left out,
    /// so the private set can be checked on a machine without the corpus.
    /// </summary>
    private static (string Name, string[] Files)[] Sources(string? corpus, string? privateSet) =>
        new (string Name, string[] Files)[]
        {
            ("corpus", string.IsNullOrEmpty(corpus) ? [] : Directory.GetFiles(corpus, "*.aep")),
            ("test data", Directory.GetFiles("data", "*.aep")),
            ("private set", PrivateFiles(privateSet)),
        }.Where(s => s.Files.Length > 0).ToArray();

    private ScanResult Scan()
    {
        var corpus = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        var sources = Sources(string.IsNullOrEmpty(corpus) ? null : CorpusFolder(), Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP"));
        foreach (var (name, files) in sources)
            output.WriteLine($"{name}: {files.Length} files");

        var result = ScanTrees(sources.SelectMany(s => s.Files).Select(file =>
        {
            using var stream = File.OpenRead(file);
            return (Path.GetFileName(file), RifxReader.FromStream(stream));
        }));
        result = result with { ScannedThePrivateSet = sources.Any(s => s.Name == "private set") };
        output.WriteLine($"{result.RootGroups.Count} root groups, {result.CharacterSheets} character sheets, {result.ParagraphSheets} paragraph sheets");
        return result;
    }

    /// <summary>
    /// Every root group each layer holds (with its largest property count) and every value each character and paragraph
    /// style key stores, in every text document of every layer (a keyframed Source Text holds one per key). A key
    /// missing from a sheet adds no value: older After Effects versions lack keys newer ones write at a constant value
    /// (Property-01.aep lacks character keys 92, 95 and 96 and paragraph key 41), and that is not a setting that changes.
    /// </summary>
    private static ScanResult ScanTrees(IEnumerable<(string File, RifxList Tree)> trees)
    {
        var result = new ScanResult(new(), new(), new());
        var characterSheets = new List<EngineDict>();
        var paragraphSheets = new List<EngineDict>();
        foreach (var (file, tree) in trees)
        {
            var layerIndex = 0;
            foreach (var layer in LayerLists(tree))
            {
                layerIndex++;
                var (groups, _) = AepProperty.IndexedGroupToMap(layer.SublistMerge("tdgp"));
                foreach (var (name, group) in groups)
                {
                    var children = AepProperty.PairMatchNames(group).matchNames.Count;
                    result.RootGroups[name] = Math.Max(children, result.RootGroups.GetValueOrDefault(name));
                }
                foreach (var payload in TextDocuments(layer))
                {
                    EngineValue root;
                    try { root = EngineDataParser.Parse(payload); }
                    catch (Exception e) when (e is InvalidDataException or EndOfStreamException)
                    {
                        result.Unparsed.Add($"{file}, layer {layerIndex}: a text document could not be parsed ({e.Message}), so its keys went unchecked");
                        continue;
                    }
                    characterSheets.AddRange(Sheets(root, EngineDataSchema.StyleRun));
                    paragraphSheets.AddRange(Sheets(root, EngineDataSchema.ParagraphRun));
                }
            }
        }
        Collect(characterSheets, result.CharacterValues);
        Collect(paragraphSheets, result.ParagraphValues);
        return result with { CharacterSheets = characterSheets.Count, ParagraphSheets = paragraphSheets.Count };
    }

    /// <summary>The payload of every <c>btdk</c> list under <paramref name="list"/>, as the reader finds its first.</summary>
    private static IEnumerable<byte[]> TextDocuments(RifxList list)
    {
        foreach (var block in list.Blocks)
        {
            if (block.Data is not RifxList sub)
                continue;
            if (sub.Identifier == "btdk" && sub.RawPayload is { } payload)
                yield return payload;
            else
                foreach (var nested in TextDocuments(sub))
                    yield return nested;
        }
    }

    private static IEnumerable<RifxList> LayerLists(RifxList list)
    {
        foreach (var block in list.Blocks)
        {
            if (block.Data is not RifxList sub)
                continue;
            if (sub.Identifier == "Layr")
                yield return sub;
            foreach (var layer in LayerLists(sub))
                yield return layer;
        }
    }

    /// <summary>Each span's sheet in every run's <paramref name="runKey"/> span list: /1/1[]/0/&lt;runKey&gt;/0[]/0/0/&lt;runKey&gt;.</summary>
    private static IEnumerable<EngineDict> Sheets(EngineValue root, string runKey)
    {
        if (root is not EngineDict top || top.Get(EngineDataSchema.Document) is not EngineDict document
            || document.Get(EngineDataSchema.RunArray) is not EngineArray runs)
            yield break;
        foreach (var run in runs.Items)
        {
            if (run is not EngineDict r || r.Get(EngineDataSchema.Entry) is not EngineDict inner
                || inner.Get(runKey) is not EngineDict spanRun || spanRun.Get(EngineDataSchema.Entry) is not EngineArray spans)
                continue;
            foreach (var span in spans.Items)
            {
                if (span is EngineDict s && s.Get(EngineDataSchema.Entry) is EngineDict holder
                    && holder.Get(EngineDataSchema.Entry) is EngineDict holder2 && holder2.Get(runKey) is EngineDict sheet)
                    yield return sheet;
            }
        }
    }

    private static void Collect(List<EngineDict> sheets, Dictionary<string, HashSet<string>> values)
    {
        var keys = sheets.SelectMany(s => s.Entries.Select(e => e.Key)).ToHashSet();
        foreach (var key in keys)
            values[key] = sheets.Select(s => s.Get(key)).OfType<EngineValue>().Select(Text).ToHashSet();
    }

    private static string Text(EngineValue value) => value switch
    {
        EngineDict d => "{" + string.Join(",", d.Entries.Select(e => e.Key + ":" + Text(e.Value))) + "}",
        EngineArray a => "[" + string.Join(",", a.Items.Select(Text)) + "]",
        EngineNumber n => n.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        EngineString s => "\"" + s.Value + "\"",
        EngineBoolean b => b.Value ? "true" : "false",
        EngineName name => "/" + name.Value,
        _ => value.GetType().Name,
    };
}
