using System.Text;
using AepSharp.Rifx;

namespace AepSharp;

/// <summary>
/// Effect parameter definitions (<c>parT</c> lists) by effect match name. After Effects
/// stores a complete definition for every effect type used in a project in the root
/// <c>EfdG</c> list, and writes an empty <c>parT</c> on repeat instances of an effect;
/// those instances resolve their parameters from here: project definitions first, then any
/// instance in the project that carries a full <c>parT</c>. Files without an <c>EfdG</c> list
/// (Motion Graphics templates among them) need not keep the full list on the first instance in
/// parse order, so every instance is collected before any layer is parsed.
/// </summary>
internal sealed class EffectDefinitions
{
    private readonly Dictionary<string, RifxList> _byMatchName = new();

    internal static EffectDefinitions FromProject(RifxList root)
    {
        var definitions = new EffectDefinitions();
        if (root.SublistFind("EfdG") is { } efdg)
        {
            foreach (var efdf in efdg.SublistFilter("EfDf"))
            {
                var tdmn = efdf.FindByType("tdmn");
                var parT = efdf.SublistFind("sspc")?.SublistMerge("parT");
                if (tdmn?.Data is not byte[] nameBytes || parT is null || !HasParameters(parT))
                    continue;
                definitions._byMatchName.TryAdd(MatchName(nameBytes), parT);
            }
        }
        definitions.CollectInstances(root, depth: 0);
        return definitions;
    }

    // An effect instance is an sspc list following its match name (tdmn) in an Effect Parade.
    private void CollectInstances(RifxList list, int depth)
    {
        if (depth > 64)
            return;
        string? matchName = null;
        foreach (var block in list.Blocks)
        {
            if (block.Type == "tdmn" && block.Data is byte[] nameBytes)
            {
                matchName = MatchName(nameBytes);
                continue;
            }
            if (block.Data is not RifxList child)
                continue;
            if (child.Identifier == "sspc" && matchName is not null && child.SublistMerge("parT") is { } parT && HasParameters(parT))
                _byMatchName.TryAdd(matchName, parT);
            CollectInstances(child, depth + 1);
        }
    }

    private static string MatchName(byte[] bytes) => Encoding.UTF8.GetString(bytes).TrimEnd('\0');

    // An empty parT may still hold its parn (parameter count) block.
    private static bool HasParameters(RifxList parT) => parT.Blocks.Any(b => b.Type == "tdmn");

    /// <summary>
    /// Returns the instance's own <paramref name="parT"/> when it has one (remembering it
    /// for later instances), otherwise the known definition for the effect, if any.
    /// <paramref name="borrowed"/> is true when the definitions are another instance's copy.
    /// </summary>
    internal RifxList Resolve(string effectMatchName, RifxList parT, out bool borrowed)
    {
        borrowed = false;
        if (HasParameters(parT))
        {
            _byMatchName.TryAdd(effectMatchName, parT);
            return parT;
        }
        if (!_byMatchName.TryGetValue(effectMatchName, out var known))
            return parT;
        borrowed = true;
        return known;
    }
}
