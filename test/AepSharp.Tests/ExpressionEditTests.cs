namespace AepSharp.Tests;

/// <summary>
/// <see cref="AepProperty.SetExpression"/> and <see cref="AepProperty.SetExpressionEnabled"/>. The strongest check is
/// the round trip: removing every expression of a project and adding it back, with its text and its switch, must give
/// the file After Effects wrote, byte for byte, which pins where the text goes and which header bytes mark it. A
/// folder of private projects named by <c>AEPSHARP_EXPRESSION_AEP</c>, if set, gets the same check.
/// </summary>
public class ExpressionEditTests
{
    // Every property of every layer that keeps value metadata: Transform, effects, masks, text (Source Text included),
    // shape contents, time remapping, camera and light options.
    private static IEnumerable<AepProperty> Properties(AepProject project) =>
        Layers(project).SelectMany(l =>
            new[] { l.Transform, l.Contents, l.Text, l.TimeRemap, l.CameraOptions, l.LightOptions }
                .Concat(l.Effects).Concat(l.Masks.Select(m => m.Shape))
                .Where(p => p is not null).SelectMany(p => SelfAndDescendants(p!)))
            .Where(p => p.MetadataList is not null);

    // Removes every expression and adds it back as it was; returns how many there were.
    private static int RoundTripEveryExpression(string file)
    {
        var project = AepProject.Open(file);
        var before = Saved(project);
        var withExpression = Properties(project).Where(p => p.Expression is not null)
            .Select(p => (Property: p, Text: p.Expression!, p.ExpressionEnabled)).ToList();

        foreach (var (property, _, _) in withExpression)
            property.SetExpression(null);
        var removed = Reopen(project);
        Assert.DoesNotContain(Properties(removed), p => p.Expression is not null);

        foreach (var (property, text, enabled) in withExpression)
        {
            property.SetExpression(text);
            if (!enabled)
                property.SetExpressionEnabled(false);
        }
        Assert.Equal(before, Saved(project));
        return withExpression.Count;
    }

    [SkippableFact]
    public void EveryExpressionRemovedAndAddedBackGivesTheFileAfterEffectsWrote()
    {
        var files = Directory.GetFiles(CorpusFolder(), "*.aep").Concat(Directory.GetFiles("data", "*.aep"));
        Assert.True(files.Sum(RoundTripEveryExpression) >= 5);
    }

    [SkippableFact]
    public void EveryExpressionOfThePrivateProjectsRoundTrips()
    {
        var folder = Environment.GetEnvironmentVariable("AEPSHARP_EXPRESSION_AEP");
        Skip.If(string.IsNullOrEmpty(folder) || !Directory.Exists(folder), "AEPSHARP_EXPRESSION_AEP not set");
        Assert.True(Directory.GetFiles(folder, "*.aep").Sum(RoundTripEveryExpression) > 0);
    }

    // Every property that can take an expression and has none: added, it reads back enabled; removed again, the file
    // is the one read.
    [SkippableFact]
    public void AnAddedExpressionReadsBackAndRemovingItRestoresTheFile()
    {
        var added = 0;
        foreach (var file in Directory.GetFiles(CorpusFolder(), "*.aep"))
        {
            var project = AepProject.Open(file);
            var before = Saved(project);
            var targets = Properties(project).Where(p => p.Expression is null && !p.IsIgnored && !p.IsPathValue
                && !(p.Definition is not null && p.PropertyType is PropertyType.Group or (PropertyType)0x0E)).ToList();
            foreach (var p in targets)
                p.SetExpression("value");
            added += targets.Count;

            var reread = Reopen(project);
            var got = Properties(reread).Where(p => p.Expression == "value" && p.ExpressionEnabled).GroupBy(p => p.MatchName).ToDictionary(g => g.Key, g => g.Count());
            var want = targets.GroupBy(p => p.MatchName).ToDictionary(g => g.Key, g => g.Count());
            if (want.Any(w => got.GetValueOrDefault(w.Key) != w.Value)) Assert.Fail(Path.GetFileName(file) + ": " + string.Join(" | ", want.Where(w => got.GetValueOrDefault(w.Key) != w.Value).Select(w => $"{w.Key} want {w.Value} got {got.GetValueOrDefault(w.Key)}")));

            foreach (var p in targets)
                p.SetExpression(null);
            Assert.Equal(before, Saved(project));
        }
        Assert.True(added > 1000);
    }

    [SkippableFact]
    public void ReplacingTheTextKeepsTheSwitch()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var opacity = Opacity(project);
        opacity.SetExpression("50");
        opacity.SetExpressionEnabled(false);
        opacity.SetExpression("time * 10");

        static AepProperty Opacity(AepProject p) =>
            Layers(p).Select(l => l.Transform?.Properties.FirstOrDefault(q => q.MatchName == "ADBE Opacity" && !q.IsAnimated))
                .First(q => q is not null)!;
        var reread = Reopen(project);
        Assert.Equal("time * 10", Opacity(reread).Expression);
        Assert.False(Opacity(reread).ExpressionEnabled);

        Opacity(reread).SetExpressionEnabled(true);
        Assert.True(Opacity(Reopen(reread)).ExpressionEnabled);
        Assert.Equal("time * 10", Opacity(Reopen(reread)).Expression);
    }

    [SkippableFact]
    public void AKeyedPropertyKeepsItsKeys()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var keyed = Properties(project).First(p => p.Keyframes.Count >= 2 && !p.IsIgnored && !p.IsPathValue);
        string Keys(AepProperty p) => string.Join(";", p.Keyframes.Select(k => $"{k.Time}={string.Join(",", k.Value ?? [])}"));
        var keys = Keys(keyed);
        keyed.SetExpression("loopOut()");

        var reread = Properties(Reopen(project)).Single(p => p.Expression == "loopOut()");
        Assert.Equal(keys, Keys(reread));
    }

    [SkippableFact]
    public void SourceTextTakesAnExpressionThatOverridesItsText()
    {
        var project = AepProject.Open(CorpusFile("text.aep"));
        var layer = Layers(project).First(l => l.SourceText is not null);
        var document = SelfAndDescendants(layer.Text!).Single(p => p.MatchName == "ADBE Text Document");
        document.SetExpression("\"Sale ends \" + thisComp.layer(1).name");

        var reread = SelfAndDescendants(Layers(Reopen(project)).First(l => l.Id == layer.Id).Text!)
            .Single(p => p.MatchName == "ADBE Text Document");
        Assert.Equal("\"Sale ends \" + thisComp.layer(1).name", reread.Expression);
        Assert.True(reread.ExpressionEnabled);
        Assert.Equal(layer.SourceText, Layers(Reopen(project)).First(l => l.Id == layer.Id).SourceText);
    }

    // Every effect parameter at its default in the corpus: adding an expression adds the record After Effects writes,
    // holding the default, or is refused before anything changes. A popup whose effect borrows its definitions from
    // another instance has no default here (Value is null) and is refused, rather than written as 0.
    [SkippableFact]
    public void EveryParameterAtItsDefaultKeepsItsDefaultOrIsRefused()
    {
        int kept = 0, unknown = 0;
        foreach (var file in Directory.GetFiles(CorpusFolder(), "*.aep"))
        {
            var project = AepProject.Open(file);
            var atDefault = Layers(project).SelectMany(l => l.Effects.SelectMany(e => Descendants(e)).Select(p => (Layer: l, P: p)))
                .Where(x => x.P.Definition is not null && x.P.MetadataList is null).ToList();

            // First every parameter whose default is unknown: each is refused, and together they change nothing.
            var before = Saved(project);
            foreach (var (_, p) in atDefault.Where(x => x.P.Value is null && x.P.PropertyType == PropertyType.Select))
            {
                Assert.Contains("does not store", Assert.Throws<InvalidOperationException>(() => p.SetExpression("value")).Message);
                unknown++;
            }
            Assert.Equal(before, Saved(project));

            var defaults = new List<(string Layer, string MatchName, string Value)>();
            foreach (var (layer, p) in atDefault.Where(x => x.P.Value is not null))
            {
                try
                {
                    p.SetExpression("value");
                }
                catch (InvalidOperationException)
                {
                    continue;   // a kind of parameter no record can be built for yet
                }
                Assert.Equal("value", p.Expression);
                Assert.True(p.ExpressionEnabled);
                defaults.Add(($"{layer.Id}", p.MatchName, string.Join(",", p.Value!)));
            }

            var reread = Layers(Reopen(project)).SelectMany(l => l.Effects.SelectMany(e => Descendants(e))
                .Where(p => p.Expression == "value").Select(p => ($"{l.Id}", p.MatchName, string.Join(",", p.Value ?? [])))).ToList();
            Assert.Equal(defaults.OrderBy(d => d).ToList(), reread.OrderBy(d => d).ToList());
            kept += defaults.Count;
        }
        Assert.True(kept > 400 && unknown > 50, $"kept {kept}, unknown {unknown}");
    }

    // A removed expression leaves no trace: one added, disabled and removed gives the file read, and the model says so
    // at each step.
    [SkippableFact]
    public void RemovingADisabledExpressionLeavesNoTrace()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var before = Saved(project);
        var opacity = Properties(project).First(p => p.MatchName == "ADBE Opacity" && p.Expression is null && !p.IsIgnored);

        opacity.SetExpression("50");
        Assert.Equal(("50", true), (opacity.Expression, opacity.ExpressionEnabled));
        opacity.SetExpressionEnabled(false);
        Assert.Equal(("50", false), (opacity.Expression, opacity.ExpressionEnabled));
        opacity.SetExpression(null);
        Assert.Equal(((string?)null, false), (opacity.Expression, opacity.ExpressionEnabled));
        Assert.Equal(before, Saved(project));
    }

    // An effect parameter at its default has no value record: adding an expression adds the record After Effects
    // writes, holding the default.
    [SkippableFact]
    public void AParameterAtItsDefaultGetsItsRecord()
    {
        var project = AepProject.Open(CorpusFile("effects.aep"));
        var parameter = Layers(project).SelectMany(l => l.Effects).SelectMany(e => e.Properties)
            .First(p => p.MetadataList is null && p.PropertyType == PropertyType.OneD && p.Value is not null);
        var value = parameter.Value!.ToArray();
        parameter.SetExpression("value * 2");

        var reread = Layers(Reopen(project)).SelectMany(l => l.Effects).SelectMany(e => e.Properties)
            .Single(p => p.Expression == "value * 2");
        Assert.Equal(parameter.MatchName, reread.MatchName);
        Assert.Equal(value, reread.Value);
    }

    [SkippableFact]
    public void WhatCannotTakeAnExpressionIsRefusedAndLeavesTheFileUnchanged()
    {
        var project = AepProject.Open(CorpusFile("keyframes.aep"));
        var before = Saved(project);
        var transform = Layers(project).First(l => l.Transform is not null).Transform!;
        var opacity = Properties(project).First(p => p.MatchName == "ADBE Opacity" && p.Expression is null);

        Assert.Throws<InvalidOperationException>(() => transform.SetExpression("value"));
        Assert.Throws<InvalidOperationException>(() => opacity.SetExpressionEnabled(false));
        Assert.Throws<ArgumentException>(() => opacity.SetExpression(" \n"));
        Assert.Throws<ArgumentException>(() => opacity.SetExpression("a\0b"));
        Assert.Throws<ArgumentException>(() => opacity.SetExpression("value" + (char)0xD800));
        opacity.SetExpression(null);   // nothing to remove
        Assert.Equal(before, Saved(project));

        var effects = AepProject.Open(CorpusFile("effects.aep"));
        var unchanged = Saved(effects);
        var marker = Layers(effects).SelectMany(l => l.Effects).SelectMany(e => Descendants(e))
            .First(p => p.Definition is not null && (p.PropertyType == PropertyType.Group || (ushort)p.PropertyType == 14));
        Assert.Contains("marks a parameter group", Assert.Throws<InvalidOperationException>(() => marker.SetExpression("value")).Message);
        Assert.Equal(unchanged, Saved(effects));
    }

    [SkippableFact]
    public void AnIgnoredPropertyAndAPathAreRefused()
    {
        var project = AepProject.Open(CorpusFile("masks.aep"));
        var before = Saved(project);
        var ignored = Properties(project).First(p => p.IsIgnored);
        var path = Properties(project).First(p => p.IsPathValue && p.Expression is null);

        Assert.Throws<InvalidOperationException>(() => ignored.SetExpression("value"));
        Assert.Contains("is a path", Assert.Throws<InvalidOperationException>(() => path.SetExpression("value")).Message);
        Assert.Equal(before, Saved(project));
    }
}
