using System.Globalization;

namespace AepSharp.Tests;

/// <summary>One thing a host read differently from what was expected. <see cref="Reason"/> says which check failed.</summary>
internal sealed record Mismatch(string CaseOrFile, string Comp, int Layer, string Path, string Expected, string Actual, string Reason)
{
    public override string ToString() => $"{CaseOrFile} | {Comp} layer {Layer} | {Path} | {Reason}: expected {Expected}, got {Actual}";
}

/// <summary>Compares what a host read (a <see cref="TrialDump"/>) with what a case expects.</summary>
internal static class TrialComparison
{
    /// <summary>The host name of a dump built from AepSharp's own model.</summary>
    public const string SelfHost = "aepsharp";

    private const string NotEvaluated = "AepSharp evaluates no expressions";

    /// <summary>Groups whose children dump.jsx addresses by 1-based index (D13), as AepSharp's lists are indexed.</summary>
    private static readonly HashSet<string> Repeatable =
    [
        "ADBE Effect Parade", "ADBE Mask Parade", "ADBE Text Animators", "ADBE Text Selectors",
        "ADBE Root Vectors Group", "ADBE Vectors Group",
    ];

    /// <summary>
    /// Every observation of <paramref name="c"/> the dump reads differently ("absent" when it lacks the path). An
    /// observation of key times in layer time needs <paramref name="edited"/>, the edited project, whose
    /// <see cref="AepLayer.ToCompositionTime"/> turns the expected times into the composition times a dump holds.
    /// A self dump's after-expression samples of a property with an enabled expression are skipped: AepSharp
    /// evaluates no expressions, so only a host answers them (R9, D10).
    /// </summary>
    public static IReadOnlyList<Mismatch> CompareCase(TrialCase c, TrialDump dump, AepProject? edited = null)
    {
        var found = new List<Mismatch>();
        var samples = 0;
        foreach (var o in c.Observations)
            new Check(c, o, dump, edited, found).Run(o.Kind == ObservationKind.SampleAt ? samples++ : -1);
        return found;
    }

    /// <summary>
    /// Compares what two dumps read for each of <paramref name="c"/>'s observations: the reference's reading becomes the
    /// expectation (key times in composition time, as dumps hold them) and <see cref="CompareCase"/> checks
    /// <paramref name="actual"/> against it within the observation's tolerance. A path the reference lacks is "absent".
    /// </summary>
    public static IReadOnlyList<Mismatch> CompareDumps(TrialCase c, TrialDump reference, TrialDump actual)
    {
        var found = new List<Mismatch>();
        var expected = new List<Observation>();
        var sample = 0;
        foreach (var o in c.Observations)
        {
            var reading = Read(o, reference, o.Kind == ObservationKind.SampleAt ? sample++ : -1);
            if (reading is null)
            {
                found.Add(new Mismatch(c.Id, o.Comp, o.Layer, o.Path, "a reading in the reference", "none", "absent"));
                // Samples are matched by position, so one the reference lacks keeps its place (expecting no value).
                if (o.Kind == ObservationKind.SampleAt) expected.Add(o with { Numbers = null });
            }
            else
                expected.Add(reading);
        }
        var kept = c with { Observations = expected };
        return [.. found, .. CompareCase(kept, actual)];
    }

    /// <summary>The observation with what <paramref name="dump"/> reads for it as its expectation, or null when it reads nothing.</summary>
    private static Observation? Read(Observation o, TrialDump dump, int sample)
    {
        if (o.Kind == ObservationKind.SampleAt)
            return sample < dump.Samples.Count && dump.Samples[sample].Value is { } value ? o with { Numbers = value } : null;
        if (o.Kind is ObservationKind.ItemName or ObservationKind.ItemColor)
        {
            var items = dump.Items.Where(i => i.Name == o.Text).ToList();
            return items.Count != 1 ? null : o.Kind == ObservationKind.ItemName ? o : o with { Numbers = items[0].SolidColor };
        }
        var comp = dump.Comps.SingleOrDefault(x => x.Name == o.Comp);
        if (comp is null) return null;
        if (o.Kind == ObservationKind.MarkerComment && o.Layer == 0) return MarkerReading(comp.Markers);
        var layer = comp.Layers.FirstOrDefault(l => l.Index == o.Layer);
        if (layer is null) return null;
        switch (o.Kind)
        {
            case ObservationKind.LayerName: return o with { Text = layer.Name };
            case ObservationKind.LayerEnabled: return o with { Numbers = [layer.Enabled ? 1 : 0] };
            case ObservationKind.MarkerComment: return MarkerReading(layer.Markers);
            case ObservationKind.TextRuns:
                return layer.Text is null ? null : o with { Text = layer.Text.String, Numbers = layer.Text.Runs.Select(r => (double)r.Length).ToList() };
        }
        var prop = layer.Props.FirstOrDefault(p => p.Path == o.Path);
        if (prop is null) return null;
        return o.Kind switch
        {
            ObservationKind.Value => o.Text is not null ? o with { Text = prop.Text } : o with { Numbers = prop.Value },
            ObservationKind.LayerReference => o with { Numbers = prop.Value },
            ObservationKind.KeyTimes => o with { Numbers = prop.Keys.Select(k => k.Time ?? double.NaN).ToList(), Basis = TimeBasis.Composition },
            ObservationKind.KeyValues => o with { Numbers = prop.Keys.SelectMany(k => k.Value ?? []).ToList() },
            ObservationKind.Expression => o with { Text = prop.Expression },
            ObservationKind.ExpressionEnabled => o with { Numbers = [prop.ExpressionEnabled ? 1 : 0] },
            ObservationKind.PropertyEnabled => o with { Numbers = [prop.Enabled ? 1 : 0] },
            _ => throw new NotSupportedException($"{o.Kind} on a property"),
        };

        Observation? MarkerReading(IReadOnlyList<DumpMarker> markers)
        {
            var index = int.Parse(o.Path.TrimStart('#'), CultureInfo.InvariantCulture);
            return index >= 1 && index <= markers.Count ? o with { Text = markers[index - 1].Comment } : null;
        }
    }

    /// <summary>One sample per <see cref="ObservationKind.SampleAt"/> observation, in order.</summary>
    public static IReadOnlyList<TrialSample> SamplesOf(TrialCase c) =>
        c.Observations.Where(o => o.Kind == ObservationKind.SampleAt)
            .Select(o => new TrialSample(o.Comp, o.Layer, o.Path, o.SampleTime ?? throw new InvalidOperationException($"{c.Id}: a sample needs a time"), o.Basis, o.Mode))
            .ToList();

    /// <summary>The mismatches no exact known disagreement accounts for; a group entry (no values) never suppresses.</summary>
    public static IReadOnlyList<Mismatch> Suppress(IReadOnlyList<Mismatch> found, IReadOnlyList<KnownDisagreement> known) =>
        found.Where(m => !known.Any(k => k.IsExact && k.Matches(m))).ToList();

    /// <summary>
    /// What AepSharp itself reads from <paramref name="project"/>, as a dump: values through <see cref="UnitMap"/>, times
    /// in composition time, stretch in percent, a layer parameter as its target's 1-based index (0 for none). Samples
    /// are the case's; one after expressions on a property with an enabled expression carries no value.
    /// </summary>
    public static TrialDump SelfDump(AepProject project, TrialCase c) => SelfReading(project, SamplesOf(c)).Dump;

    /// <summary>
    /// Compares everything AepSharp reads from <paramref name="project"/> (static values, key counts, key times and
    /// key values, and a text document's string) with what the host read, both ways: a value the host reads where
    /// AepSharp has none is a <c>missing-in-aepsharp</c> mismatch, so a reader regression can't shrink coverage
    /// (R11, D12). Expected is AepSharp's reading, actual the host's. Properties After Effects ignores are skipped, and
    /// a file whose composition names repeat is reported as unaddressable rather than compared (D13).
    /// </summary>
    public static IReadOnlyList<Mismatch> CompareWholeFile(string file, AepProject project, TrialDump dump, IReadOnlyList<KnownDisagreement> known)
    {
        var (self, ignored) = SelfReading(project, []);
        var found = new List<Mismatch>();
        void Miss(string comp, int layer, string path, string expected, string actual, string reason) =>
            found.Add(new Mismatch(file, comp, layer, path, expected, actual, reason));

        foreach (var group in self.Comps.GroupBy(x => x.Name).Where(g => g.Count() > 1))
            Miss(group.Key, 0, "", "one composition named " + Quote(group.Key), $"{group.Count()}", "unaddressable");
        foreach (var comp in self.Comps.GroupBy(x => x.Name).Where(g => g.Count() == 1).Select(g => g.Single()))
        {
            var hosts = dump.Comps.Where(x => x.Name == comp.Name).ToList();
            if (hosts.Count != 1)
            {
                Miss(comp.Name, 0, "", "one composition named " + Quote(comp.Name), $"{hosts.Count}", hosts.Count == 0 ? "absent" : "unaddressable");
                continue;
            }
            if (hosts[0].Layers.Count != comp.Layers.Count)
                Miss(comp.Name, 0, "", $"{comp.Layers.Count} layers", $"{hosts[0].Layers.Count} layers", "layer-count");
            foreach (var layer in comp.Layers)
            {
                var host = hosts[0].Layers.FirstOrDefault(l => l.Index == layer.Index);
                if (host is null) continue;
                var hostProps = host.Props.GroupBy(p => p.Path).ToDictionary(g => g.Key, g => g.First());
                var selfProps = layer.Props.GroupBy(p => p.Path).ToDictionary(g => g.Key, g => g.First());
                foreach (var mine in selfProps.Values.Where(p => !ignored.Contains((comp.Name, layer.Index, p.Path))))
                {
                    void Here(string expected, string actual, string reason) => Miss(comp.Name, layer.Index, mine.Path, expected, actual, reason);
                    hostProps.TryGetValue(mine.Path, out var theirs);
                    if (mine.Value is not null)
                    {
                        if (theirs is null) Here(Format(mine.Value), "no such path", "absent");
                        else if (!Close(mine.Value, theirs.Value, 1e-4)) Here(Format(mine.Value), Format(theirs.Value), "value");
                    }
                    if (mine.Text is not null && mine.Text != theirs?.Text)
                        Here(Quote(mine.Text), theirs is null ? "no such path" : Quote(theirs.Text), theirs is null ? "absent" : "value");
                    if (mine.NumKeys == 0 && (theirs?.NumKeys ?? 0) == 0) continue;
                    if (theirs is null)
                    {
                        Here($"{mine.NumKeys} keys", "no such path", "absent");
                        continue;
                    }
                    if (mine.NumKeys != theirs.NumKeys)
                    {
                        Here($"{mine.NumKeys} keys", $"{theirs.NumKeys} keys", "key-count");
                        continue;
                    }
                    for (var k = 0; k < mine.Keys.Count; k++)
                    {
                        IReadOnlyList<double>? MyTime() => mine.Keys[k].Time is { } t ? [t] : null;
                        IReadOnlyList<double>? TheirTime() => theirs.Keys[k].Time is { } t ? [t] : null;
                        if (!Close(MyTime(), TheirTime(), 1e-4))
                            Here($"key {k + 1} at {Format(MyTime())}", $"key {k + 1} at {Format(TheirTime())}", "key-times");
                        if (mine.Keys[k].Value is not null && !Close(mine.Keys[k].Value, theirs.Keys[k].Value, 1e-4))
                            Here($"key {k + 1} {Format(mine.Keys[k].Value)}", $"key {k + 1} {Format(theirs.Keys[k].Value)}", "key-values");
                    }
                }
                var aepComp = TrialCatalogue.Comp(project, comp.Name);
                var aepLayer = aepComp.CompositionLayers[layer.Index - 1];
                foreach (var theirs in host.Props.Where(p => p.Value is not null))
                {
                    if (ignored.Contains((comp.Name, layer.Index, theirs.Path))) continue;
                    if (selfProps.TryGetValue(theirs.Path, out var mine) && (mine.Value is not null || mine.NumKeys > 0)) continue;
                    // A default the file leaves out: the host fills it in, AepSharp reports nothing (AfterEffectsDefaults).
                    if (mine is null && AfterEffectsDefaults.IsDefault(theirs.Path, theirs.Value!, aepLayer, project, aepComp)) continue;
                    Miss(comp.Name, layer.Index, theirs.Path, mine is null ? "no such path" : "no value", Format(theirs.Value), "missing-in-aepsharp");
                }
            }
        }
        // A composition only the host reads: a reader regression that drops one must show (R11, D12).
        foreach (var name in dump.Comps.Select(x => x.Name).Distinct().Where(n => self.Comps.All(x => x.Name != n)))
            Miss(name, 0, "", "no such composition", "one composition named " + Quote(name), "missing-in-aepsharp");
        // What the host imported with losses is still compared above; each loss is listed once, so a change shows.
        foreach (var loss in dump.Losses)
            Miss("", 0, "", "nothing lost", Quote(loss), "host-loss");
        return Suppress(found, known);
    }

    /// <summary>The known disagreements that match none of <paramref name="found"/>: each must still occur (R10, D11).</summary>
    public static IReadOnlyList<KnownDisagreement> UnusedKnownDisagreements(IReadOnlyList<Mismatch> found, IReadOnlyList<KnownDisagreement> known) =>
        known.Where(k => !found.Any(k.Matches)).ToList();

    private static (TrialDump Dump, HashSet<(string Comp, int Layer, string Path)> Ignored) SelfReading(AepProject project, IReadOnlyList<TrialSample> wanted)
    {
        var ignored = new HashSet<(string Comp, int Layer, string Path)>();
        var found = new Dictionary<(string Comp, int Layer, string Path), (AepProperty Property, AepLayer Layer, AepItem Comp)>();
        var comps = new List<DumpComp>();
        foreach (var comp in project.Items.Values.Where(i => i.ItemType == ItemType.Composition))
        {
            var layers = new List<DumpLayer>();
            for (var i = 0; i < comp.CompositionLayers.Count; i++)
            {
                var layer = comp.CompositionLayers[i];
                var props = new List<DumpProp>();
                void Add(string path, AepProperty p)
                {
                    found.TryAdd((comp.Name, i + 1, path), (p, layer, comp));
                    if (p.IsIgnored) ignored.Add((comp.Name, i + 1, path));
                    props.Add(SelfProp(path, p, layer, project, comp));
                    for (var k = 0; k < p.Properties.Count; k++)
                        Add(path + "/" + (Repeatable.Contains(p.MatchName) ? $"#{k + 1}" : p.Properties[k].MatchName), p.Properties[k]);
                }
                if (layer.Transform is { } transform) Add(transform.MatchName, transform);
                for (var e = 0; e < layer.Effects.Count; e++) Add($"ADBE Effect Parade/#{e + 1}", layer.Effects[e]);
                for (var m = 0; m < layer.Masks.Count; m++)
                    foreach (var p in layer.Masks[m].Properties) Add($"ADBE Mask Parade/#{m + 1}/{p.MatchName}", p);
                if (layer.Text is { } text) Add(text.MatchName, text);
                if (layer.Contents is { } contents) Add(contents.MatchName, contents);
                if (layer.TimeRemap is { } remap) Add(remap.MatchName, remap);
                if (layer.CameraOptions is { } camera) Add(camera.MatchName, camera);
                if (layer.LightOptions is { } light) Add(light.MatchName, light);
                layers.Add(new DumpLayer(i + 1, layer.Name, layer.VideoEnabled, layer.StartTime, layer.Stretch * 100,
                    layer.Markers.Select(m => new DumpMarker(layer.ToCompositionTime(m.Time), m.Duration, m.Comment)).ToList(),
                    layer.SourceText is null ? null : SelfText(layer), props));
            }
            comps.Add(new DumpComp(comp.Name, comp.Width, comp.Height,
                comp.Markers.Select(m => new DumpMarker(m.Time, m.Duration, m.Comment)).ToList(), layers));
        }

        var samples = wanted.Select(s =>
        {
            if (!found.TryGetValue((s.Comp, s.Layer, s.Path), out var at))
                return new DumpSample(s.Comp, s.Layer, s.Path, s.Time, Mode(s.Mode), null, "absent");
            var layerTime = s.Basis == TimeBasis.Layer ? s.Time : at.Layer.ToLayerTime(s.Time);
            var time = at.Layer.ToCompositionTime(layerTime);
            if (s.Mode == ExpressionMode.Post && at.Property.Expression is not null && at.Property.ExpressionEnabled)
                return new DumpSample(s.Comp, s.Layer, s.Path, time, Mode(s.Mode), null, NotEvaluated);
            var (width, height) = UnitMap.LayerSize(at.Layer, project, at.Comp);
            var value = at.Property.ValueAtTime(layerTime);
            return new DumpSample(s.Comp, s.Layer, s.Path, time, Mode(s.Mode),
                value is null ? null : UnitMap.ToPanel(s.Path, at.Property.PropertyType, value, width, height), null);
        }).ToList();

        var items = project.Items.Values
            .Select(i => new DumpItem((int)i.Id, i.Name, i.ItemType.ToString(), i.SolidColor, i.SourcePath)).ToList();
        var version = typeof(AepProject).Assembly.GetName().Version?.ToString() ?? "";
        return (new TrialDump(SelfHost, version, [], items, comps, samples), ignored);
    }

    private static DumpProp SelfProp(string path, AepProperty p, AepLayer layer, AepProject project, AepItem comp)
    {
        var (width, height) = UnitMap.LayerSize(layer, project, comp);
        IReadOnlyList<double>? value;
        if (p.PropertyType == PropertyType.LayerSelect)
        {
            var target = p.LayerReferenceId is { } id ? comp.CompositionLayers.ToList().FindIndex(l => l.Id == id) + 1 : 0;
            value = [target];
        }
        else value = p.Value is null ? null : UnitMap.ToPanel(path, p.PropertyType, p.Value, width, height);
        var keys = p.Keyframes.Select(k => new DumpKey(layer.ToCompositionTime(k.Time),
            k.Value is null ? null : UnitMap.ToPanel(path, p.PropertyType, k.Value, width, height))).ToList();
        return new DumpProp(path, p.MatchName, value, p.MatchName == "ADBE Text Document" ? layer.SourceText : null,
            p.KeyframeCount, keys, p.Expression, p.ExpressionEnabled, p.Enabled, null);
    }

    private static DumpText SelfText(AepLayer layer)
    {
        var runs = new List<DumpRun>();
        var start = 0;
        foreach (var run in layer.TextRuns)
        {
            runs.Add(new DumpRun(start, run.Text.Length, run.FontName, run.FontSize, run.FillColor));
            start += run.Text.Length;
        }
        return new DumpText(layer.SourceText!, "characters", runs);
    }

    private static string Mode(ExpressionMode mode) => mode == ExpressionMode.Pre ? "pre" : "post";

    internal static bool Close(IReadOnlyList<double>? expected, IReadOnlyList<double>? actual, double tolerance) =>
        expected is null ? actual is null
        : actual is not null && expected.Count == actual.Count && expected.Zip(actual).All(x => Math.Abs(x.First - x.Second) <= tolerance);

    internal static string Format(IReadOnlyList<double>? numbers) =>
        numbers is null ? "none" : "[" + string.Join(", ", numbers.Select(n => n.ToString("R", CultureInfo.InvariantCulture))) + "]";

    /// <summary>Text in quotes, control characters escaped (\u000d), so a mismatch stays on one line.</summary>
    internal static string Quote(string? text) =>
        text is null ? "none" : "\"" + string.Concat(text.Select(ch => char.IsControl(ch) ? $"\\u{(int)ch:x4}" : ch.ToString())) + "\"";

    /// <summary>The comparison of one observation against a dump.</summary>
    private sealed class Check(TrialCase c, Observation o, TrialDump dump, AepProject? edited, List<Mismatch> found)
    {
        private void Miss(string reason, string expected, string actual) =>
            found.Add(new Mismatch(c.Id, o.Comp, o.Layer, o.Path, expected, actual, reason));

        private void Numbers(string reason, IReadOnlyList<double>? actual)
        {
            if (!Close(o.Numbers, actual, o.Tolerance)) Miss(reason, Format(o.Numbers), Format(actual));
        }

        private void Text(string reason, string? actual)
        {
            if (o.Text != actual) Miss(reason, Quote(o.Text), Quote(actual));
        }

        public void Run(int sample)
        {
            if (o.Kind is ObservationKind.ItemName or ObservationKind.ItemColor)
            {
                var items = dump.Items.Where(i => i.Name == o.Text).ToList();
                if (items.Count != 1)
                    Miss(o.Kind == ObservationKind.ItemName ? "item-name" : "absent", $"one item named {Quote(o.Text)}", $"{items.Count}");
                else if (o.Kind == ObservationKind.ItemColor)
                    Numbers("item-color", items[0].SolidColor);
                return;
            }
            if (o.Kind == ObservationKind.SampleAt)
            {
                Sample(sample);
                return;
            }

            var comps = dump.Comps.Where(x => x.Name == o.Comp).ToList();
            if (comps.Count != 1)
            {
                Miss(comps.Count == 0 ? "absent" : "unaddressable", $"one composition named {Quote(o.Comp)}", $"{comps.Count}");
                return;
            }
            if (o.Kind == ObservationKind.MarkerComment && o.Layer == 0)
            {
                Marker(comps[0].Markers);
                return;
            }
            var layer = comps[0].Layers.FirstOrDefault(l => l.Index == o.Layer);
            if (layer is null)
            {
                Miss("absent", $"layer {o.Layer}", $"{comps[0].Layers.Count} layers");
                return;
            }

            switch (o.Kind)
            {
                case ObservationKind.LayerName: Text("layer-name", layer.Name); return;
                case ObservationKind.LayerEnabled: Numbers("layer-enabled", [layer.Enabled ? 1 : 0]); return;
                case ObservationKind.MarkerComment: Marker(layer.Markers); return;
                case ObservationKind.TextRuns: Runs(layer.Text); return;
            }

            var prop = layer.Props.FirstOrDefault(p => p.Path == o.Path);
            if (prop is null)
            {
                Miss("absent", o.Text is not null ? Quote(o.Text) : Format(o.Numbers), "no such path");
                return;
            }
            switch (o.Kind)
            {
                case ObservationKind.Value when o.Text is not null: Text("value", prop.Text); break;
                case ObservationKind.Value: Numbers("value", prop.Value); break;
                case ObservationKind.LayerReference: Numbers("layer-reference", prop.Value); break;
                case ObservationKind.KeyTimes: KeyTimes(layer, prop); break;
                case ObservationKind.KeyValues:
                    Numbers("key-values", prop.Keys.Any(k => k.Value is null) ? null : prop.Keys.SelectMany(k => k.Value!).ToList());
                    break;
                case ObservationKind.Expression: Text("expression", prop.Expression); break;
                case ObservationKind.ExpressionEnabled: Numbers("expression-enabled", [prop.ExpressionEnabled ? 1 : 0]); break;
                case ObservationKind.PropertyEnabled: Numbers("enabled", [prop.Enabled ? 1 : 0]); break;
                default: throw new NotSupportedException($"{c.Id}: {o.Kind} is not a property observation");
            }
        }

        private void KeyTimes(DumpLayer layer, DumpProp prop)
        {
            var actual = prop.Keys.Any(k => k.Time is null) ? null : prop.Keys.Select(k => k.Time!.Value).ToList();
            if (o.Basis == TimeBasis.Composition)
            {
                Numbers("key-times", actual);
                return;
            }
            // Live runs convert with the edited project (AepLayer.ToCompositionTime); an archived dump, which has no
            // project, with the layer's own start and stretch as the host read them.
            List<double> expected;
            if (edited is not null)
                expected = o.Numbers!.Select(TrialDumpRunner.FindLayer(edited, o.Comp, o.Layer).ToCompositionTime).ToList();
            else if (layer is { StartTime: { } start, Stretch: { } stretch })
                expected = o.Numbers!.Select(t => start + t * stretch / 100).ToList();
            else
            {
                Miss("absent", "the layer's start time and stretch", "none in the dump");
                return;
            }
            if (!Close(expected, actual, o.Tolerance))
                Miss("key-times", $"{Format(expected)} (layer time {Format(o.Numbers)})", Format(actual));
        }

        private void Marker(IReadOnlyList<DumpMarker> markers)
        {
            var index = int.Parse(o.Path.TrimStart('#'), CultureInfo.InvariantCulture);
            if (index < 1 || index > markers.Count)
                Miss("absent", $"marker {index}", $"{markers.Count} markers");
            else
                Text("marker-comment", markers[index - 1].Comment);
        }

        private void Runs(DumpText? text)
        {
            if (text is null)
            {
                Miss("absent", Quote(o.Text), "no text");
                return;
            }
            Text("text", text.String);
            var lengths = text.Runs.Select(r => (double)r.Length).ToList();
            if (!Close(o.Numbers, lengths, 0))
                Miss(text.RunsSource == "characters" ? "text-runs" : "runs-unavailable", Format(o.Numbers),
                    text.RunsSource == "characters" ? Format(lengths) : $"one {text.RunsSource} run {Format(lengths)}");
        }

        private void Sample(int index)
        {
            if (index >= dump.Samples.Count)
            {
                Miss("absent", Format(o.Numbers), $"{dump.Samples.Count} samples");
                return;
            }
            var s = dump.Samples[index];
            if (s.Path != o.Path || s.Comp != o.Comp || s.Layer != o.Layer)
                throw new InvalidOperationException($"{c.Id}: sample {index} is {s.Comp} {s.Layer} {s.Path}, not this observation's");
            if (dump.Host == SelfHost && s.Error == NotEvaluated) return;
            if (s.Error is not null && s.Value is null)
                Miss("sample", Format(o.Numbers), "error: " + s.Error);
            else
                Numbers(o.Mode == ExpressionMode.Pre ? "sample-pre" : "sample-post", s.Value);
        }
    }
}
