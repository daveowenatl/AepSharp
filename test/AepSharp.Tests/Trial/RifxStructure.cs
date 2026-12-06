using AepSharp.Rifx;

namespace AepSharp.Tests;

/// <summary>One chunk that differs between two files: only in one, or with other bytes.</summary>
internal sealed record StructureDifference(string ChunkPath, string Kind, string Detail);

/// <summary>
/// Compares two files' RIFX trees chunk by chunk (R5, D6): the safety net for phase 3's writers, which must change only
/// what they mean to. Chunks are matched by path, FourCC (a list by its identifier) and occurrence among their
/// siblings, so offsets and sizes don't count; leaf payloads compare byte for byte, and so does an opaque list's raw
/// payload (a <c>btdk</c> text document; O10).
/// </summary>
internal static class RifxStructure
{
    public static IReadOnlyList<StructureDifference> Diff(string a, string b)
    {
        RifxList Read(string path)
        {
            using var stream = File.OpenRead(path);
            return RifxReader.FromStream(stream);
        }
        var found = new List<StructureDifference>();
        Compare(Read(a), Read(b), "", found);
        return found;
    }

    /// <summary>The last chunk of a path without its occurrence: <c>LIST:Layr[2]/tdsn[0]</c> → <c>tdsn</c>.</summary>
    public static string LastChunk(string path)
    {
        var last = path[(path.LastIndexOf('/') + 1)..];
        var bracket = last.IndexOf('[');
        return bracket < 0 ? last : last[..bracket];
    }

    private static void Compare(RifxList a, RifxList b, string path, List<StructureDifference> found)
    {
        if (a.RawPayload is not null || b.RawPayload is not null)
        {
            Payload(a.RawPayload, b.RawPayload, path, found);
            return;
        }
        var left = Keyed(a);
        var right = Keyed(b);
        foreach (var (key, block) in left)
        {
            var at = path.Length == 0 ? key : path + "/" + key;
            if (!right.TryGetValue(key, out var other))
            {
                found.Add(new StructureDifference(at, "only-in-a", Describe(block)));
                continue;
            }
            switch (block.Data, other.Data)
            {
                case (RifxList x, RifxList y): Compare(x, y, at, found); break;
                case (byte[] x, byte[] y): Payload(x, y, at, found); break;
                default: found.Add(new StructureDifference(at, "payload", $"{Describe(block)} became {Describe(other)}")); break;
            }
        }
        foreach (var (key, block) in right.Where(r => !left.ContainsKey(r.Key)))
            found.Add(new StructureDifference(path.Length == 0 ? key : path + "/" + key, "only-in-b", Describe(block)));
    }

    private static void Payload(byte[]? a, byte[]? b, string path, List<StructureDifference> found)
    {
        if (a is null || b is null)
        {
            found.Add(new StructureDifference(path, "payload", a is null ? "a holds chunks, b raw bytes" : "a holds raw bytes, b chunks"));
            return;
        }
        if (a.AsSpan().SequenceEqual(b)) return;
        var first = 0;
        while (first < a.Length && first < b.Length && a[first] == b[first]) first++;
        found.Add(new StructureDifference(path, "payload", $"{a.Length} → {b.Length} bytes, first difference at byte {first}"));
    }

    /// <summary>The list's blocks keyed by FourCC (<c>LIST:id</c> for a list) and occurrence: <c>tdsn[0]</c>, <c>LIST:Layr[2]</c>.</summary>
    private static Dictionary<string, RifxBlock> Keyed(RifxList list)
    {
        var counts = new Dictionary<string, int>();
        var keyed = new Dictionary<string, RifxBlock>();
        foreach (var block in list.Blocks)
        {
            var name = block.Data is RifxList sub ? $"{block.Type}:{sub.Identifier}" : block.Type;
            var n = counts.GetValueOrDefault(name);
            counts[name] = n + 1;
            keyed[$"{name}[{n}]"] = block;
        }
        return keyed;
    }

    private static string Describe(RifxBlock block) =>
        block.Data is RifxList list ? $"list {list.Identifier} of {list.Blocks.Count} chunks" : $"{block.GetBytes().Length} bytes";
}
