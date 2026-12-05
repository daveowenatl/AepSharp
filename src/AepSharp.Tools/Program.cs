using System.ComponentModel;
using AepSharp;
using AepSharp.Rifx;
using Spectre.Console;
using Spectre.Console.Cli;

// aepdump — inspect an After Effects .aep file.
//   aepdump <file.aep>            pretty project tree (comps, layers, text copy)
//   aepdump tree <file.aep>       (same, explicit)
//   aepdump rifx <file.aep>       raw RIFX chunk tree with offsets/sizes
//   aepdump scene <file.aep>      compositions, layers, timing, transforms, keyframes, effects and text as JSON
//                  [--bake]         plus per-frame values of animated transform and effect properties
//                                   (format and versions: docs/scene-json.md)

return Cli.Run(args);

// ---------------------------------------------------------------------------

internal static class Cli
{
    internal static int Run(string[] args)
    {
        var app = new CommandApp<TreeCommand>();
        app.Configure(config =>
        {
            config.SetApplicationName("aepdump");
            config.AddCommand<TreeCommand>("tree")
                .WithDescription("Print the parsed project model (comps, layers, text copy) as a tree.");
            config.AddCommand<SceneCommand>("scene")
                .WithDescription("Print compositions, layers, timing, transforms, effects and text as JSON (for renderers and tooling).");
            config.AddCommand<RifxCommand>("rifx")
                .WithDescription("Print the raw RIFX chunk tree with absolute offsets and sizes.");
            // An unknown option is an error, not ignored: a mistyped --bake would otherwise give a renderer an
            // unbaked scene and exit 0.
            config.UseStrictParsing();
            config.SetExceptionHandler((exception, _) => ReportException(exception, ErrorConsole.Instance));
        });
        return app.Run(args);
    }

    // An exception no command handled. Spectre prints one to stdout by default, where it would land in a redirected
    // scene JSON; here it goes to stderr. A bad argument or a failed validation (CommandAppException) exits 1, as
    // a command's own errors do; anything else is a bug in aepdump, reported with its type and then in full (stack
    // trace and inner exceptions, for the bug report), and exits 2.
    internal static int ReportException(Exception exception, IAnsiConsole error)
    {
        if (exception is CommandAppException app)
        {
            if (app.Pretty is { } pretty)
                error.Write(pretty);
            else
                error.MarkupLineInterpolated($"[red]aepdump:[/] {app.Message}");
            return 1;
        }
        error.MarkupLineInterpolated($"[red]aepdump:[/] internal error ({exception.GetType().Name}): {exception.Message}");
        error.WriteLine(exception.ToString());
        return 2;
    }
}

/// <summary>Error messages belong on stderr so piped/captured stdout stays clean.</summary>
internal static class ErrorConsole
{
    public static readonly IAnsiConsole Instance = Create(Console.Error);

    // Spectre.Console wraps text at the console's width, which it takes as 80 columns where stderr is redirected; a
    // message split across lines (a long path among them) breaks anything that reads or greps stderr by line.
    private const int NoWrapWidth = 32_767;

    internal static IAnsiConsole Create(TextWriter writer)
    {
        var console = AnsiConsole.Create(new AnsiConsoleSettings { Out = new AnsiConsoleOutput(writer) });
        console.Profile.Width = NoWrapWidth;
        return console;
    }
}

/// <summary>
/// Reads the file a command is given, reporting on <c>error</c> the failures a user can cause: a missing file (a
/// directory counts as one), one that cannot be opened (locked, no permission), and one that is not an .aep or .aepx
/// file.
/// </summary>
internal static class InputFile
{
    public static bool TryRead<T>(string path, Func<string, T> read, IAnsiConsole error, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out T? result)
    {
        result = default;
        string? failure;
        if (!System.IO.File.Exists(path))
            failure = $"file not found: {path}";
        else
        {
            try
            {
                result = read(path)!;
                return true;
            }
            // EndOfStreamException is an IOException: a short file is unreadable data, not an I/O failure.
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException)
            {
                failure = $"not a readable .aep/.aepx file: {ex.Message}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure = $"cannot read {path}: {ex.Message}";
            }
        }
        error.MarkupLineInterpolated($"[red]aepdump:[/] {failure}");
        return false;
    }
}

internal sealed class TreeSettings : CommandSettings
{
    [CommandArgument(0, "<file>")]
    [Description("Path to the .aep file")]
    public string File { get; init; } = "";
}

internal sealed class TreeCommand : Command<TreeSettings>
{
    protected override int Execute(CommandContext context, TreeSettings settings, CancellationToken cancellation)
    {
        if (!InputFile.TryRead(settings.File, AepProject.Open, ErrorConsole.Instance, out var project))
            return 1;

        AnsiConsole.MarkupLineInterpolated(
            $"[bold]{Path.GetFileName(settings.File)}[/]  engine={project.ExpressionEngine}  depth={project.Depth}  items={project.Items.Count}");

        var tree = new Tree(ItemLabel(project.RootFolder));
        foreach (var child in project.RootFolder.FolderContents)
            AddItem(tree, child);
        AnsiConsole.Write(tree);
        return 0;
    }

    private static void AddItem(IHasTreeNodes parent, AepItem item)
    {
        var node = parent.AddNode(ItemLabel(item));
        if (item.ItemType == ItemType.Folder)
        {
            foreach (var child in item.FolderContents)
                AddItem(node, child);
        }
        else if (item.ItemType == ItemType.Composition)
        {
            foreach (var layer in item.CompositionLayers)
                AddLayer(node, layer);
        }
    }

    private static void AddLayer(IHasTreeNodes parent, AepLayer layer)
    {
        var node = parent.AddNode(LayerLabel(layer));
        foreach (var fx in layer.Effects)
            node.AddNode($"[grey]fx:[/] {Esc(Show(fx.Name))}");
    }

    private static string ItemLabel(AepItem item) => item.ItemType switch
    {
        ItemType.Folder => $"📁 {Esc(Show(item.Name))}  [grey]({item.FolderContents.Count})[/]",
        ItemType.Composition =>
            $"🎬 [green]{Esc(Show(item.Name))}[/]  [grey]{item.Width}x{item.Height}  {item.Framerate:0.###}fps  {item.DurationSeconds:0.###}s  ({item.CompositionLayers.Count} layers)[/]",
        ItemType.Footage =>
            $"🖼  [blue]{Esc(Show(item.Name))}[/]  [grey]{item.Width}x{item.Height}  type={item.FootageType}[/]",
        _ => Esc(Show(item.Name))
    };

    private static string LayerLabel(AepLayer layer)
    {
        var parts = new List<string>();
        if (layer.SourceId != 0) parts.Add($"[grey]← src={layer.SourceId}[/]");

        if (layer.SourceText is { } text)
            // A paragraph end is shown as \r: the console would otherwise start a new line inside the label.
            parts.Add(text.Length == 0 ? "[grey](empty text)[/]" : $"[yellow]\"{Esc(text.Replace("\r", "\\r"))}\"[/]");

        var flags = NonDefaultFlags(layer);
        if (flags.Count > 0) parts.Add($"[grey]{string.Join(",", flags)}[/]");

        var suffix = parts.Count > 0 ? "  " + string.Join("  ", parts) : "";
        return $"[grey]#{layer.Index}[/] {Esc(Show(layer.Name))}{suffix}";
    }

    private static List<string> NonDefaultFlags(AepLayer layer)
    {
        var flags = new List<string>();
        if (layer.GuideEnabled) flags.Add("guide");
        if (layer.SoloEnabled) flags.Add("solo");
        if (layer.ThreeDEnabled) flags.Add("3D");
        if (layer.AdjustmentLayerEnabled) flags.Add("adjustment");
        if (layer.CollapseTransformEnabled) flags.Add("collapse");
        if (layer.ShyEnabled) flags.Add("shy");
        if (layer.LockEnabled) flags.Add("lock");
        if (layer.FrameBlendEnabled) flags.Add("frameBlend");
        if (layer.MotionBlurEnabled) flags.Add("motionBlur");
        if (!layer.VideoEnabled) flags.Add("hidden");
        if (!layer.AudioEnabled) flags.Add("muted");
        if (layer.Quality != LayerQuality.Best) flags.Add(layer.Quality.ToString().ToLowerInvariant());
        return flags;
    }

    private static string Esc(string s) => Markup.Escape(s);
    private static string Show(string s) => string.IsNullOrEmpty(s) ? "(unnamed)" : s;

}

// ---------------------------------------------------------------------------

internal sealed class RifxSettings : CommandSettings
{
    [CommandArgument(0, "<file>")]
    [Description("Path to the .aep file")]
    public string File { get; init; } = "";

    [CommandOption("-f|--format <FORMAT>")]
    [Description("Output format: text or json")]
    [DefaultValue("text")]
    public string Format { get; init; } = "text";

    [CommandOption("--no-preview")]
    [Description("Omit hex+ascii payload previews")]
    public bool NoPreview { get; init; }
}

internal sealed class RifxCommand : Command<RifxSettings>
{
    protected override ValidationResult Validate(CommandContext context, RifxSettings settings)
    {
        var fmt = settings.Format.ToLowerInvariant();
        if (fmt is not ("text" or "json"))
            return ValidationResult.Error($"unknown format '{settings.Format}' (expected text|json)");
        return ValidationResult.Success();
    }

    protected override int Execute(CommandContext context, RifxSettings settings, CancellationToken cancellation)
    {
        static RifxList Read(string path)
        {
            using var stream = System.IO.File.OpenRead(path);
            return AepProject.ReadTree(stream);
        }
        if (!InputFile.TryRead(settings.File, Read, ErrorConsole.Instance, out var root))
            return 1;

        var options = new RifxDump.Options { IncludePreview = !settings.NoPreview };
        var output = settings.Format.ToLowerInvariant() == "json"
            ? RifxDump.ToJson(root, options)
            : RifxDump.ToText(root, options);
        Console.Out.Write(output);
        Console.Out.Write('\n');
        return 0;
    }
}

// ---------------------------------------------------------------------------

internal sealed class SceneSettings : CommandSettings
{
    [CommandArgument(0, "<file>")]
    [Description("Path to the .aep file")]
    public string File { get; init; } = "";

    [CommandOption("--bake")]
    [Description("Also emit per-frame values for animated transform and effect properties over each layer's visible range")]
    public bool Bake { get; init; }
}

/// <summary>
/// Emits a renderer-oriented JSON view of the project: every composition with its
/// layers' timing (composition time), compositing (blend mode, track matte, stretch),
/// static transform values, animated properties, effect parameters, source item and
/// text layout and runs; plus footage with source paths. A transform value absent from the output
/// is at its After Effects default only when the layer's animated and expressions lists do not
/// name it: an animated property is left out of transform. A separated position is one [x, y, z]
/// with null for an animated dimension, whose keys are in the layer's animated list. The format
/// and its versions are described in docs/scene-json.md.
/// </summary>
internal sealed class SceneCommand : Command<SceneSettings>
{
    /// <summary>
    /// The scene format's version, written first as <c>schemaVersion</c>. It goes up when a renderer has to
    /// change to read the output: a field changes type or meaning, or is removed. A new optional field does not
    /// change it. The versions are listed in docs/scene-json.md.
    /// </summary>
    internal const int SchemaVersion = 2;

    private static readonly System.Text.Json.JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
    };

    protected override int Execute(CommandContext context, SceneSettings settings, CancellationToken cancellation)
    {
        if (!InputFile.TryRead(settings.File, AepProject.Open, ErrorConsole.Instance, out var project))
            return 1;

        Console.Out.Write(Render(project, Path.GetFileName(settings.File), settings.Bake));
        Console.Out.Write('\n');
        return 0;
    }

    /// <summary>The scene of <paramref name="project"/> as the JSON the command prints.</summary>
    internal static string Render(AepProject project, string fileName, bool bake)
    {
        var compositions = project.Items.Values
            .Where(i => i.ItemType == ItemType.Composition)
            .Select(c => new
            {
                c.Id,
                c.Name,
                c.Width,
                c.Height,
                c.Framerate,
                Duration = c.DurationSeconds,
                Layers = c.CompositionLayers.Select(l => Layer(project, c, l, bake)).ToList(),
            })
            .ToList();

        var footage = project.Items.Values
            .Where(i => i.ItemType == ItemType.Footage)
            .Select(f => new { f.Id, f.Name, f.Width, f.Height, Type = f.FootageType.ToString(), Duration = f.DurationSeconds, f.SourcePath, f.SolidColor })
            .ToList();

        return System.Text.Json.JsonSerializer.Serialize(
            new { SchemaVersion, File = fileName, Compositions = compositions, Footage = footage }, JsonOptions);
    }

    private static object Layer(AepProject project, AepItem composition, AepLayer layer, bool bake)
    {
        var source = layer.SourceId != 0 && project.Items.TryGetValue(layer.SourceId, out var item) ? item : null;
        return new
        {
            layer.Index,
            layer.Name,
            Source = source is null ? null : new { source.Id, source.Name, Kind = source.ItemType.ToString() },
            Type = layer.LayerType?.ToString(),
            Null = layer.NullLayer ? true : (bool?)null,
            ThreeD = layer.ThreeDEnabled ? true : (bool?)null,
            Adjustment = layer.AdjustmentLayerEnabled ? true : (bool?)null,
            CollapseTransform = layer.CollapseTransformEnabled ? true : (bool?)null,
            TimeRemap = layer.TimeRemapEnabled ? true : (bool?)null,
            EffectsEnabled = layer.EffectsEnabled ? (bool?)null : false,
            Masks = layer.MaskCount > 0 ? layer.MaskCount : (int?)null,
            TextAnimators = layer.TextAnimatorCount > 0 ? layer.TextAnimatorCount : (int?)null,
            Visible = layer.VideoEnabled,
            Audible = layer.AudioEnabled,
            MotionBlur = layer.MotionBlurEnabled ? true : (bool?)null,
            layer.GuideEnabled,
            In = layer.CompositionInPoint,
            Out = layer.CompositionOutPoint,
            OutUnclamped = Math.Abs(layer.UnclampedCompositionOutPoint - layer.CompositionOutPoint) > 1e-9 ? layer.UnclampedCompositionOutPoint : (double?)null,
            layer.StartTime,
            Stretch = layer.Stretch == 1.0 ? (double?)null : layer.Stretch,
            BlendingMode = layer.BlendingMode.ToString(),
            TrackMatte = layer.HasTrackMatte ? layer.TrackMatte.ToString() : null,
            TrackMatteLayerId = layer.HasTrackMatte ? layer.TrackMatteLayerId : null,
            IsTrackMatte = layer.IsTrackMatte ? true : (bool?)null,
            ParentLayerId = layer.ParentLayerId,
            layer.Id,
            Transform = new
            {
                Anchor = layer.AnchorPoint,
                Position = layer.PositionDimensionsSeparated ? SeparatedPosition(composition, layer) : (object?)layer.Position,
                layer.Scale,
                layer.Rotation,
                layer.Opacity,
            },
            Animated = AnimatedTransform(layer).Select(p => Animated(composition, layer, p, bake)).ToList() is { Count: > 0 } animated ? animated : null,
            Effects = layer.Effects.Count > 0 ? layer.Effects.Select(e => Effect(composition, layer, e, bake)).ToList() : null,
            Expressions = Expressions(layer) is { Count: > 0 } expressions ? expressions : null,
            Contents = layer.Contents is null ? null : ShapeTree(layer.Contents),
            Text = layer.SourceText is null ? null : new
            {
                Content = layer.SourceText,
                Justification = layer.TextJustification?.ToString(),
                BoxText = layer.IsBoxText,
                BoxSize = layer.TextBoxSize,
                BoxPosition = layer.TextBoxPosition,
                Runs = layer.TextRuns.Select(r => new { r.Text, Font = r.FontName, Size = r.FontSize, Fill = r.FillColor, Stroke = r.StrokeColor, r.Tracking, r.Leading, Caps = r.FontCaps is null or 0 ? null : r.FontCaps }).ToList(),
                Animators = TextAnimators(layer) is { Count: > 0 } animators ? animators : null,
            },
        };
    }

    // The animated Transform properties After Effects reads. It ignores (IsIgnored) the keys of a separated
    // Position, of X/Y/Z Position while Position is not separated, and of a 2D layer's 3D-only properties; the
    // X/Y/Z or Position keys it does use are listed in place of the ones it ignores.
    internal static IEnumerable<AepProperty> AnimatedTransform(AepLayer layer) =>
        layer.Transform?.Properties.Where(p => p.IsAnimated && !p.IsIgnored) ?? [];

    // A separated position's X/Y/Z as one [x, y, z]. An animated dimension is null: its keys are
    // in the layer's animated list, and no static value stands for it. A dimension neither stored
    // nor animated takes its default (the composition centre, z 0). Null when none is stored or
    // animated, so the whole position is at its default. Z counts as animated only on a 3D layer:
    // a 2D layer may keep Z keys from when it was 3D, and its z stays the stored value or 0.
    internal static double?[]? SeparatedPosition(AepItem composition, AepLayer layer)
    {
        var (x, y, z) = layer.SeparatedPosition;
        bool IsAnimatedDimension(int dimension) =>
            layer.FindTransformProperty($"ADBE Position_{dimension}") is { IsAnimated: true, IsIgnored: false };
        var animated = new[] { IsAnimatedDimension(0), IsAnimatedDimension(1), IsAnimatedDimension(2) };
        if (x is null && y is null && z is null && !animated.Any(a => a))
            return null;
        return
        [
            animated[0] ? null : x ?? composition.Width / 2.0,
            animated[1] ? null : y ?? composition.Height / 2.0,
            animated[2] ? null : z ?? 0,
        ];
    }

    // Effect parameter values are emitted as stored: sliders and angles as numbers,
    // checkboxes 0/1, popups as 1-based indices, colours ARGB 0-255, points as fractions
    // of the layer size. Layer references carry the referenced layer's id. The name is
    // the one expressions address the effect by: the user's rename when there is one.
    private static object Effect(AepItem composition, AepLayer layer, AepProperty effect, bool bake) => new
    {
        effect.MatchName,
        Name = string.IsNullOrEmpty(effect.Label) ? effect.Name : effect.Label,
        Parameters = effect.Properties.Select(p => new
        {
            p.Name,
            p.MatchName,
            p.Value,
            Layer = p.LayerReferenceId,
            Animated = p.IsAnimated ? Animated(composition, layer, p, bake) : null,
        }).ToList(),
    };

    // A shape layer's contents as stored: groups with their children, leaf properties with
    // their static value (stored units: percentages as fractions), animated and expression
    // flags, and the enabled switch when it's off.
    private static List<object> ShapeTree(AepProperty group) =>
        group.Properties.Select(p => (object)new
        {
            p.MatchName,
            Enabled = p.Enabled ? (bool?)null : false,
            Value = p.Properties.Count == 0 ? p.Value : null,
            Animated = p.IsAnimated ? true : (bool?)null,
            Expression = p.Expression is null ? null : (bool?)p.ExpressionEnabled,
            Children = p.Properties.Count > 0 ? ShapeTree(p) : null,
        }).ToList();

    // Text animators as stored: only the properties added to each animator are in the
    // file, so an animator whose properties sit at their defaults (or are driven by a
    // no-op expression) changes nothing.
    private static List<object> TextAnimators(AepLayer layer)
    {
        var group = layer.Text?.Properties.FirstOrDefault(p => p.MatchName == "ADBE Text Animators");
        return group?.Properties.Select(animator => (object)new
        {
            animator.Name,
            Selectors = animator.Properties.FirstOrDefault(p => p.MatchName == "ADBE Text Selectors")?.Properties.Count ?? 0,
            Properties = animator.Properties.FirstOrDefault(p => p.MatchName == "ADBE Text Animator Properties")?.Properties
                .Select(p => new { p.MatchName, p.Value, Animated = p.IsAnimated ? true : (bool?)null, Expression = p.Expression is null ? null : (bool?)p.ExpressionEnabled })
                .ToList(),
        }).ToList() ?? new List<object>();
    }

    // Every expression on the layer's transform, effect and text properties, with a
    // path of match names (e.g. "ADBE Transform Group/ADBE Opacity"). Expressions on
    // effect parameters also carry the effect's 1-based index, since a layer can hold
    // several effects of the same type.
    internal static List<object> Expressions(AepLayer layer)
    {
        var found = new List<object>();
        void Walk(AepProperty? property, string path, int? effectIndex)
        {
            // An expression on a property After Effects ignores is not evaluated.
            if (property is null || property.IsIgnored)
                return;
            var here = path.Length == 0 ? property.MatchName : $"{path}/{property.MatchName}";
            if (property.Expression is { } expression)
                found.Add(new { Property = here, Expression = expression, Enabled = property.ExpressionEnabled, Effect = effectIndex });
            foreach (var child in property.Properties)
                Walk(child, here, effectIndex);
        }
        Walk(layer.Transform, "", null);
        for (var i = 0; i < layer.Effects.Count; i++)
            Walk(layer.Effects[i], "ADBE Effect Parade", i + 1);
        Walk(layer.Text, "", null);
        Walk(layer.Contents, "", null);
        return found;
    }

    // Keyframe times are emitted in composition time. Baked values sample the
    // pre-expression value at each composition frame the layer is visible.
    private static object Animated(AepItem composition, AepLayer layer, AepProperty property, bool bake)
    {
        List<object>? frames = null;
        if (bake && composition.Framerate > 0)
        {
            frames = new List<object>();
            var first = Math.Max(0, (int)Math.Ceiling(layer.CompositionInPoint * composition.Framerate - 1e-6));
            var last = (int)Math.Floor(Math.Min(layer.CompositionOutPoint, composition.DurationSeconds) * composition.Framerate - 1e-6);
            for (var frame = first; frame <= last; frame++)
                frames.Add(new { Frame = frame, Value = property.ValueAtTime(layer.ToLayerTime(frame / composition.Framerate)) });
        }

        return new
        {
            property.MatchName,
            property.IsSpatial,
            Expression = property.ExpressionEnabled ? property.Expression : null,
            Keyframes = property.Keyframes.Select(k => new
            {
                Time = layer.ToCompositionTime(k.Time),
                k.Value,
                In = k.InInterpolation.ToString(),
                Out = k.OutInterpolation.ToString(),
                InEase = k.InEase.Select(e => new { e.Speed, e.Influence }),
                OutEase = k.OutEase.Select(e => new { e.Speed, e.Influence }),
                k.InSpatialTangent,
                k.OutSpatialTangent,
                TemporalAutoBezier = k.TemporalAutoBezier ? true : (bool?)null,
                SpatialAutoBezier = k.SpatialAutoBezier ? true : (bool?)null,
                Roving = k.Roving ? true : (bool?)null,
            }).ToList(),
            Frames = frames,
        };
    }

}
