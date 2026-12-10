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
    [SkippableFact]
    public void GuardFindsNoUnlistedGap()
    {
        var scan = Scan();
        var problems = RootGroupProblems(scan.RootGroups)
            .Concat(TextKeyProblems("character", scan.CharacterValues, ReadKeys(EngineTextExtractor.CharacterKeys), KnownReadGaps.CharacterKeys))
            .Concat(TextKeyProblems("paragraph", scan.ParagraphValues, ReadKeys(EngineTextExtractor.ParagraphKeys), KnownReadGaps.ParagraphKeys))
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
        var scan = Scan();
        var absent = KnownReadGaps.RootGroups.Keys.Where(k => !scan.RootGroups.ContainsKey(k)).Select(k => "root group " + k)
            .Concat(KnownReadGaps.CharacterKeys.Keys.Where(k => !scan.CharacterValues.ContainsKey(k)).Select(k => "character key " + k))
            .Concat(KnownReadGaps.ParagraphKeys.Keys.Where(k => !scan.ParagraphValues.ContainsKey(k)).Select(k => "paragraph key " + k))
            .ToList();
        Assert.True(absent.Count == 0, "no scanned file stores: " + string.Join(", ", absent));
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
        Dictionary<string, HashSet<string>> ParagraphValues);

    /// <summary>
    /// Every root group each layer holds (with its largest property count) and every value each character and paragraph
    /// style key stores, over the corpus, the test data and the private set when set. A key missing from a sheet adds
    /// no value: older After Effects versions lack keys newer ones write at a constant value (Property-01.aep lacks
    /// character keys 92, 95 and 96 and paragraph key 41), and that is not a setting that changes.
    /// </summary>
    private ScanResult Scan()
    {
        Skip.If(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AEPSHARP_CORPUS")), "AEPSHARP_CORPUS is not set");
        var sources = new (string Name, string[] Files)[]
        {
            ("corpus", Directory.GetFiles(CorpusFolder(), "*.aep")),
            ("test data", Directory.GetFiles("data", "*.aep")),
            ("private set", PrivateFiles(Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP"))),
        };
        foreach (var (name, files) in sources)
            output.WriteLine($"{name}: {files.Length} files");

        var result = new ScanResult(new(), new(), new());
        var characterSheets = new List<EngineDict>();
        var paragraphSheets = new List<EngineDict>();
        foreach (var file in sources.SelectMany(s => s.Files))
        {
            var project = AepProject.Open(file);
            foreach (var layer in LayerLists(project.Tree))
            {
                var (groups, _) = AepProperty.IndexedGroupToMap(layer.SublistMerge("tdgp"));
                foreach (var (name, group) in groups)
                {
                    var children = AepProperty.PairMatchNames(group).matchNames.Count;
                    result.RootGroups[name] = Math.Max(children, result.RootGroups.GetValueOrDefault(name));
                }
            }
            foreach (var layer in Layers(project).Where(l => l.TextDocumentList?.RawPayload is not null))
            {
                EngineValue root;
                try { root = EngineDataParser.Parse(layer.TextDocumentList!.RawPayload!); }
                catch (InvalidDataException) { continue; }
                characterSheets.AddRange(Sheets(root, EngineDataSchema.StyleRun));
                paragraphSheets.AddRange(Sheets(root, EngineDataSchema.ParagraphRun));
            }
        }
        Collect(characterSheets, result.CharacterValues);
        Collect(paragraphSheets, result.ParagraphValues);
        output.WriteLine($"{result.RootGroups.Count} root groups, {characterSheets.Count} character sheets, {paragraphSheets.Count} paragraph sheets");
        return result;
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
