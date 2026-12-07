using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AepSharp.Tests;

/// <summary>Which clock a time is on: the layer's own, or the composition's.</summary>
internal enum TimeBasis { Layer, Composition }

/// <summary>A value as stored (before expressions) or as it plays (after them).</summary>
internal enum ExpressionMode { Pre, Post }

/// <summary>A value to read at a time: composition by name, layer by 1-based index, property by dump path.</summary>
internal sealed record TrialSample(string Comp, int Layer, string Path, double Time, TimeBasis Basis, ExpressionMode Mode);

internal sealed record DumpKey(double? Time, IReadOnlyList<double>? Value);

/// <summary>One property node; a group has no value. <see cref="Text"/> holds a text document's string.</summary>
internal sealed record DumpProp(string Path, string MatchName, IReadOnlyList<double>? Value, string? Text, int NumKeys,
    IReadOnlyList<DumpKey> Keys, string? Expression, bool ExpressionEnabled, bool Enabled, string? Error);

/// <summary>A marker; a time or duration the host leaves out is null.</summary>
internal sealed record DumpMarker(double? Time, double? Duration, string Comment);

internal sealed record DumpRun(int Start, int Length, string? Font, double? Size, IReadOnlyList<double>? Fill);

/// <summary>A text layer's string and style runs; <see cref="RunsSource"/> is "characters" or "document" (one run for the whole text).</summary>
internal sealed record DumpText(string String, string RunsSource, IReadOnlyList<DumpRun> Runs);

internal sealed record DumpLayer(int Index, string Name, bool Enabled, double? StartTime, double? Stretch,
    IReadOnlyList<DumpMarker> Markers, DumpText? Text, IReadOnlyList<DumpProp> Props, string? Error = null, string? Source = null)
{
    /// <summary>The property at <paramref name="path"/>; throws naming the path when the dump has none.</summary>
    public DumpProp Prop(string path) =>
        Props.FirstOrDefault(p => p.Path == path) ?? throw new KeyNotFoundException($"layer {Index} ({Name}) has no {path}");
}

internal sealed record DumpComp(string Name, int Width, int Height, IReadOnlyList<DumpMarker> Markers, IReadOnlyList<DumpLayer> Layers, string? Error = null);

/// <summary>An item; <see cref="Size"/> is footage's or a composition's width and height (absent from dumps before phase 1).</summary>
internal sealed record DumpItem(int Id, string Name, string Type, IReadOnlyList<double>? SolidColor, string? SourcePath, string? Error = null,
    IReadOnlyList<double>? Size = null);

/// <summary>A sample's answer; <see cref="DumpSample.Time"/> is in composition time, as the host read it.</summary>
internal sealed record DumpSample(string Comp, int Layer, string Path, double Time, string Mode, IReadOnlyList<double>? Value, string? Error);

/// <summary>What a host (EffectCraft or After Effects) read from a project, as <c>scripts/trial/dump.jsx</c> reports it.</summary>
internal sealed record TrialDump(string Host, string Version, IReadOnlyList<string> Losses, IReadOnlyList<DumpItem> Items,
    IReadOnlyList<DumpComp> Comps, IReadOnlyList<DumpSample> Samples)
{
    /// <summary>The dump in dump.jsx's JSON shape, which <see cref="Parse"/> reads back.</summary>
    public string ToJson(bool indented = false) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["host"] = Host,
        ["version"] = Version,
        ["losses"] = Losses,
        ["items"] = Items.Select(i => WithError(new Dictionary<string, object?>
        {
            ["id"] = i.Id,
            ["name"] = i.Name,
            ["type"] = i.Type,
            ["solidColor"] = i.SolidColor,
            ["sourcePath"] = i.SourcePath,
            ["size"] = i.Size,
        }, i.Error)),
        ["comps"] = Comps.Select(c => WithError(new Dictionary<string, object?>
        {
            ["name"] = c.Name,
            ["width"] = c.Width,
            ["height"] = c.Height,
            ["markers"] = c.Markers.Select(MarkerJson),
            ["layers"] = c.Layers.Select(l => new Dictionary<string, object?>
            {
                ["index"] = l.Index,
                ["name"] = l.Name,
                ["enabled"] = l.Enabled,
                ["startTime"] = l.StartTime,
                ["stretch"] = l.Stretch,
                ["source"] = l.Source,
                ["error"] = l.Error,
                ["markers"] = l.Markers.Select(MarkerJson),
                ["text"] = l.Text is null ? null : new Dictionary<string, object?>
                {
                    ["string"] = l.Text.String,
                    ["runsSource"] = l.Text.RunsSource,
                    ["runs"] = l.Text.Runs.Select(r => new Dictionary<string, object?>
                    {
                        ["start"] = r.Start,
                        ["length"] = r.Length,
                        ["font"] = r.Font,
                        ["size"] = r.Size,
                        ["fill"] = r.Fill,
                    }),
                },
                ["props"] = l.Props.Select(p => WithError(new Dictionary<string, object?>
                {
                    ["path"] = p.Path,
                    ["matchName"] = p.MatchName,
                    ["value"] = (object?)p.Text ?? p.Value,
                    ["numKeys"] = p.NumKeys,
                    ["keys"] = p.Keys.Select(k => new Dictionary<string, object?> { ["time"] = k.Time, ["value"] = k.Value }),
                    ["expression"] = p.Expression,
                    ["expressionEnabled"] = p.ExpressionEnabled,
                    ["enabled"] = p.Enabled,
                }, p.Error)),
            }),
        }, c.Error)),
        ["samples"] = Samples.Select(x => WithError(new Dictionary<string, object?>
        {
            ["comp"] = x.Comp,
            ["layer"] = x.Layer,
            ["path"] = x.Path,
            ["time"] = x.Time,
            ["mode"] = x.Mode,
            ["value"] = x.Value,
        }, x.Error)),
    }, indented ? Indented : Compact);

    private static readonly JsonSerializerOptions Compact = new() { Converters = { new NonFiniteAsNull() } };
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, Converters = { new NonFiniteAsNull() } };

    /// <summary>Writes NaN and infinity as null, as dump.jsx does (JSON has neither); <see cref="Parse"/> reads null back as NaN.</summary>
    private sealed class NonFiniteAsNull : JsonConverter<double>
    {
        public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.Null ? double.NaN : reader.GetDouble();

        public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
        {
            if (double.IsFinite(value)) writer.WriteNumberValue(value);
            else writer.WriteNullValue();
        }
    }

    private static Dictionary<string, object?> MarkerJson(DumpMarker m) =>
        new() { ["time"] = m.Time, ["duration"] = m.Duration, ["comment"] = m.Comment };

    private static Dictionary<string, object?> WithError(Dictionary<string, object?> record, string? error)
    {
        if (error is not null) record["error"] = error;
        return record;
    }

    public static TrialDump Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        return new TrialDump(
            r.GetProperty("host").GetString()!,
            r.GetProperty("version").GetString() ?? "",
            r.GetProperty("losses").EnumerateArray().Select(e => e.GetString()!).ToList(),
            r.GetProperty("items").EnumerateArray().Select(ParseItem).ToList(),
            r.GetProperty("comps").EnumerateArray().Select(ParseComp).ToList(),
            r.GetProperty("samples").EnumerateArray().Select(ParseSample).ToList());
    }

    private static DumpItem ParseItem(JsonElement e) => new(
        e.GetProperty("id").GetInt32(), e.GetProperty("name").GetString()!, e.GetProperty("type").GetString() ?? "",
        Numbers(e.GetProperty("solidColor")), NullableString(e.GetProperty("sourcePath")), Error(e),
        e.TryGetProperty("size", out var size) ? Numbers(size) : null);

    private static DumpComp ParseComp(JsonElement e) => new(
        e.GetProperty("name").GetString()!, e.GetProperty("width").GetInt32(), e.GetProperty("height").GetInt32(),
        e.GetProperty("markers").EnumerateArray().Select(ParseMarker).ToList(),
        e.GetProperty("layers").EnumerateArray().Select(ParseLayer).ToList(), Error(e));

    private static string? Error(JsonElement e) => e.TryGetProperty("error", out var error) ? NullableString(error) : null;

    private static DumpMarker ParseMarker(JsonElement e) =>
        new(NullableDouble(e.GetProperty("time")), NullableDouble(e.GetProperty("duration")), e.GetProperty("comment").GetString() ?? "");

    private static DumpLayer ParseLayer(JsonElement e) => new(
        e.GetProperty("index").GetInt32(), e.GetProperty("name").GetString()!, e.GetProperty("enabled").GetBoolean(),
        NullableDouble(e.GetProperty("startTime")), NullableDouble(e.GetProperty("stretch")),
        e.GetProperty("markers").EnumerateArray().Select(ParseMarker).ToList(),
        e.GetProperty("text").ValueKind == JsonValueKind.Null ? null : ParseText(e.GetProperty("text")),
        e.GetProperty("props").EnumerateArray().Select(ParseProp).ToList(),
        e.TryGetProperty("error", out var error) ? NullableString(error) : null,
        e.TryGetProperty("source", out var source) ? NullableString(source) : null);

    private static DumpText ParseText(JsonElement e) => new(
        e.GetProperty("string").GetString()!, e.GetProperty("runsSource").GetString()!,
        e.GetProperty("runs").EnumerateArray().Select(r => new DumpRun(
            r.GetProperty("start").GetInt32(), r.GetProperty("length").GetInt32(), NullableString(r.GetProperty("font")),
            NullableDouble(r.GetProperty("size")), Numbers(r.GetProperty("fill")))).ToList());

    private static DumpProp ParseProp(JsonElement e)
    {
        var value = e.GetProperty("value");
        return new DumpProp(
            e.GetProperty("path").GetString()!, e.GetProperty("matchName").GetString()!,
            Numbers(value), value.ValueKind == JsonValueKind.String ? value.GetString() : null,
            e.GetProperty("numKeys").GetInt32(),
            e.GetProperty("keys").EnumerateArray().Select(k => new DumpKey(NullableDouble(k.GetProperty("time")), Numbers(k.GetProperty("value")))).ToList(),
            NullableString(e.GetProperty("expression")), e.GetProperty("expressionEnabled").GetBoolean(),
            e.GetProperty("enabled").GetBoolean(), e.TryGetProperty("error", out var error) ? error.GetString() : null);
    }

    private static DumpSample ParseSample(JsonElement e) => new(
        e.GetProperty("comp").GetString()!, e.GetProperty("layer").GetInt32(), e.GetProperty("path").GetString()!,
        e.GetProperty("time").GetDouble(), e.GetProperty("mode").GetString()!, Numbers(e.GetProperty("value")),
        e.TryGetProperty("error", out var error) ? error.GetString() : null);

    // The scripts write a non-finite number as null (JSON has none): it reads back as NaN.
    private static IReadOnlyList<double>? Numbers(JsonElement e) =>
        e.ValueKind == JsonValueKind.Array ? e.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.Null ? double.NaN : x.GetDouble()).ToList() : null;

    private static double? NullableDouble(JsonElement e) => e.ValueKind == JsonValueKind.Number ? e.GetDouble() : null;

    private static string? NullableString(JsonElement e) => e.ValueKind == JsonValueKind.String ? e.GetString() : null;
}

/// <summary>Runs <c>scripts/trial/dump.jsx</c> in a host and reads its answer.</summary>
internal static class TrialDumpRunner
{
    private const string Prefix = "TRIALDUMP ";

    /// <summary>The script header that sets <c>TRIAL</c>; every value is written by <see cref="JsonSerializer"/>, which is valid JavaScript.</summary>
    public static string Header(string host, string input, string? output, IReadOnlyList<TrialSample> samples,
        IReadOnlyDictionary<string, object?>? extra = null)
    {
        var trial = new Dictionary<string, object?>
        {
            ["host"] = host,
            ["input"] = input,
            ["output"] = output,
            ["samples"] = samples.Select(s => new Dictionary<string, object?>
            {
                ["comp"] = s.Comp,
                ["layer"] = s.Layer,
                ["path"] = s.Path,
                ["time"] = s.Time,
                ["mode"] = s.Mode == ExpressionMode.Pre ? "pre" : "post",
            }).ToList(),
        };
        if (extra is not null)
            foreach (var (key, value) in extra) trial[key] = value;
        return "var TRIAL = " + JsonSerializer.Serialize(trial) + ";\n";
    }

    /// <summary>
    /// Dumps <paramref name="aepPath"/> through EffectCraft. Samples on the layer's clock are converted to composition
    /// time with AepSharp's own <see cref="AepLayer.ToCompositionTime"/>, since the script model reads composition time.
    /// </summary>
    /// <param name="prelude">Script run before the dump: a test's stand-in for host behaviour EffectCraft lacks.</param>
    public static TrialDump RunInEffectCraft(string aepPath, IReadOnlyList<TrialSample> samples, bool hideJson = false, string prelude = "")
    {
        var dump = File.ReadAllText(Path.Combine("trial", "dump.jsx"));
        // EffectCraft's own host objects use the global JSON, so it is hidden from the dump's scope only.
        if (hideJson) dump = "(function (JSON) {\n" + dump + "\n})(undefined);\n";
        var script = Header("effectcraft", Path.GetFullPath(aepPath), null, ToCompositionTime(aepPath, samples)) + prelude + dump;
        return ParseOutput(EffectCraftCli.RunScript(script, TimeSpan.FromSeconds(120)));
    }

    /// <summary>The dump in a host's standard output; throws with the output's last 20 lines when there is none.</summary>
    public static TrialDump ParseOutput(string stdout)
    {
        var lines = stdout.Split('\n');
        var line = lines.FirstOrDefault(l => l.StartsWith(Prefix, StringComparison.Ordinal));
        if (line is null)
            throw new InvalidOperationException("no TRIALDUMP line; last 20 lines:\n" + string.Join('\n', lines.TakeLast(20)));
        return TrialDump.Parse(line[Prefix.Length..]);
    }

    private static IReadOnlyList<TrialSample> ToCompositionTime(string aepPath, IReadOnlyList<TrialSample> samples)
    {
        if (samples.All(s => s.Basis == TimeBasis.Composition)) return samples;
        var project = AepProject.Open(aepPath);
        return samples.Select(s => s.Basis == TimeBasis.Composition ? s : s with
        {
            Time = FindLayer(project, s.Comp, s.Layer).ToCompositionTime(s.Time),
            Basis = TimeBasis.Composition,
        }).ToList();
    }

    /// <summary>The layer at a 1-based index of the composition with this name.</summary>
    internal static AepLayer FindLayer(AepProject project, string comp, int layer)
    {
        var comps = project.Items.Values.Where(i => i.ItemType == ItemType.Composition && i.Name == comp).ToList();
        if (comps.Count != 1) throw new InvalidOperationException($"{comps.Count} compositions are named {comp}");
        return comps[0].CompositionLayers[layer - 1];
    }
}
