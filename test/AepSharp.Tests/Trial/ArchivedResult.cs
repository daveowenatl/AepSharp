using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AepSharp.Tests;

/// <summary>
/// A host's reading of a case's edited file, kept as a fixture under <c>data/trial/archive/&lt;host&gt;/&lt;case-id&gt;.json</c>
/// so the comparison runs without the host (R14, D15). <see cref="InputSha256"/> is the edited file's hash; a later
/// AepSharp that writes other bytes only notes it, and the comparison decides (R3, D4). Phase 4 writes After Effects'
/// readings here in the same shape.
/// </summary>
internal sealed record ArchivedResult(string CaseId, string InputSha256, string Host, string Build, string Platform, TrialDump Dump)
{
    private static readonly string Folder = Path.Combine("data", "trial", "archive");

    public static IReadOnlyList<ArchivedResult> LoadAll() =>
        Directory.Exists(Folder)
            ? Directory.GetFiles(Folder, "*.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal).Select(Load).ToList()
            : [];

    private static ArchivedResult Load(string file)
    {
        var node = JsonNode.Parse(File.ReadAllText(file))!;
        return new ArchivedResult(
            (string)node["caseId"]!, (string)node["inputSha256"]!, (string)node["host"]!, (string)node["build"]!,
            (string)node["platform"]!, TrialDump.Parse(node["dump"]!.ToJsonString()));
    }

    /// <summary>
    /// Writes a reading of <paramref name="c"/> into the source tree's archive, keeping only the compositions and items
    /// the case observes (a whole corpus file's dump is hundreds of kilobytes).
    /// </summary>
    public static string Write(TrialCase c, byte[] input, TrialDump dump, string host, string build, string platform)
    {
        var comps = c.Observations.Select(o => o.Comp).ToHashSet();
        var items = c.Observations.Where(o => o.Kind is ObservationKind.ItemName or ObservationKind.ItemColor).Select(o => o.Text).ToHashSet();
        var kept = dump with
        {
            Comps = dump.Comps.Where(x => comps.Contains(x.Name)).ToList(),
            Items = dump.Items.Where(i => items.Contains(i.Name)).ToList(),
        };
        var record = new JsonObject
        {
            ["caseId"] = c.Id,
            ["inputSha256"] = Convert.ToHexStringLower(SHA256.HashData(input)),
            ["host"] = host,
            ["build"] = build,
            ["platform"] = platform,
            ["dump"] = JsonNode.Parse(kept.ToJson()),
        };
        var path = Path.Combine(Path.GetDirectoryName(EffectCraftBaseline.SourcePath())!, "..", "..", "test", "AepSharp.Tests",
            "data", "trial", "archive", host, c.Id + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, record.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
        return Path.GetFullPath(path);
    }
}
