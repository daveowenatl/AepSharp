global using static AepSharp.Tests.TestSupport;

namespace AepSharp.Tests;

/// <summary>
/// Helpers every test class shares: fixtures, the corpus, saving and reopening, and walking a project. The trial checks
/// (<c>Trial/</c>) also need <c>AEPSHARP_EFFECTCRAFT</c>, the path of the pinned EffectCraft CLI (<see cref="EffectCraftCli"/>).
/// </summary>
internal static class TestSupport
{
    /// <summary>A committed fixture in <c>data/</c>.</summary>
    public static string Fixture(string name) => Path.Combine("data", name);

    /// <summary>
    /// A file of the EffectCraft corpus (<c>AEPSHARP_CORPUS</c>, fetched by <c>scripts/fetch-corpus.ps1</c>). The test
    /// skips when the variable is not set, and fails when it is set but the file is missing: CI sets it, so a missing
    /// file must not pass as a skip.
    /// </summary>
    public static string CorpusFile(string file)
    {
        var path = Path.Combine(CorpusFolder(), file);
        Assert.True(File.Exists(path), $"AEPSHARP_CORPUS is set but has no {file}");
        return path;
    }

    /// <summary>The corpus folder: skips when <c>AEPSHARP_CORPUS</c> is not set, and fails when it names no folder.</summary>
    public static string CorpusFolder()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_CORPUS");
        Skip.If(string.IsNullOrEmpty(folder), "AEPSHARP_CORPUS not set");
        Assert.True(Directory.Exists(folder), $"AEPSHARP_CORPUS names no folder: {folder}");
        return folder!;
    }

    /// <summary>
    /// Every project of the corpus (<c>AEPSHARP_CORPUS</c>) and of a private set (<c>AEPSHARP_PRIVATE_AEP</c>) that is
    /// available: skips when neither is set.
    /// </summary>
    public static string[] CorpusAndPrivateFiles()
    {
        var files = new List<string>();
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AEPSHARP_CORPUS")))
            files.AddRange(Directory.GetFiles(CorpusFolder(), "*.aep"));
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_PRIVATE_AEP");
        if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))
            files.AddRange(Directory.GetFiles(folder, "*.aep"));
        Skip.If(files.Count == 0, "neither AEPSHARP_CORPUS nor AEPSHARP_PRIVATE_AEP is set");
        return files.ToArray();
    }

    /// <summary>The project as <see cref="AepProject.Save(Stream)"/> writes it.</summary>
    public static byte[] Saved(AepProject project)
    {
        using var stream = new MemoryStream();
        project.Save(stream);
        return stream.ToArray();
    }

    /// <summary>The project saved and read back.</summary>
    public static AepProject Reopen(AepProject project) => AepProject.FromStream(new MemoryStream(Saved(project)));

    /// <summary>Every layer of every composition, in file order.</summary>
    public static IEnumerable<AepLayer> Layers(AepProject project) =>
        project.Items.Values.Where(i => i.ItemType == ItemType.Composition).SelectMany(c => c.CompositionLayers);

    /// <summary>The properties under <paramref name="group"/>, depth first, without the group itself.</summary>
    public static IEnumerable<AepProperty> Descendants(AepProperty? group) =>
        group is null ? [] : group.Properties.SelectMany(p => Descendants(p).Prepend(p));

    /// <summary>The property and every property under it, depth first.</summary>
    public static IEnumerable<AepProperty> SelfAndDescendants(AepProperty property) =>
        Descendants(property).Prepend(property);
}
