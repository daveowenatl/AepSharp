namespace AepSharp.Tests;

/// <summary>What an observation reads from a dump.</summary>
internal enum ObservationKind
{
    /// <summary>A property's static value (<see cref="Observation.Numbers"/>), or a text document's string (<see cref="Observation.Text"/>).</summary>
    Value,
    /// <summary>A property's key times, in the observation's <see cref="Observation.Basis"/>.</summary>
    KeyTimes,
    /// <summary>A property's key values, one key after another, flattened.</summary>
    KeyValues,
    /// <summary>A property's expression text; a null <see cref="Observation.Text"/> means none.</summary>
    Expression,
    /// <summary>Whether a property's expression is enabled: [1] or [0].</summary>
    ExpressionEnabled,
    /// <summary>Whether a property (an effect, say) is enabled: [1] or [0].</summary>
    PropertyEnabled,
    /// <summary>Whether a layer is enabled (its video switch): [1] or [0].</summary>
    LayerEnabled,
    /// <summary>A layer's name, in <see cref="Observation.Text"/>.</summary>
    LayerName,
    /// <summary>That exactly one project item is named <see cref="Observation.Text"/>.</summary>
    ItemName,
    /// <summary>A property's value at <see cref="Observation.SampleTime"/>, before or after expressions (<see cref="Observation.Mode"/>).</summary>
    SampleAt,
    /// <summary>The 1-based index of the layer a layer parameter points at: [index], or [0] for none.</summary>
    LayerReference,
    /// <summary>The solid colour (RGB 0–1) of the item named <see cref="Observation.Text"/>.</summary>
    ItemColor,
    /// <summary>A marker's comment (<see cref="Observation.Text"/>); <see cref="Observation.Path"/> is <c>#n</c>, and layer 0 means the composition's markers.</summary>
    MarkerComment,
    /// <summary>A text layer's string (<see cref="Observation.Text"/>) and its style runs' lengths (<see cref="Observation.Numbers"/>).</summary>
    TextRuns,
    /// <summary>The file (<see cref="Observation.Path"/>) and the width and height (<see cref="Observation.Numbers"/>) of the one
    /// item named <see cref="Observation.Text"/>.</summary>
    ItemSource,
    /// <summary>The name of the item a layer shows, in <see cref="Observation.Text"/>.</summary>
    LayerSource,
}

/// <summary>
/// One thing a case expects a host to read: composition by name, layer by 1-based index, property by dump path.
/// <see cref="Numbers"/> are in panel units (<see cref="UnitMap"/>); key and sample times in <see cref="Basis"/>.
/// </summary>
internal sealed record Observation(
    string Comp,
    int Layer,
    string Path,
    ObservationKind Kind,
    IReadOnlyList<double>? Numbers = null,
    string? Text = null,
    double? SampleTime = null,
    TimeBasis Basis = TimeBasis.Layer,
    ExpressionMode Mode = ExpressionMode.Post,
    double Tolerance = 1e-4);

/// <summary>
/// An edit AepSharp makes on a corpus file and what a host must read afterwards. <see cref="Feature"/> names the
/// trial phase it belongs to; <see cref="HighRisk"/> marks a case After Effects must also check by hand.
/// </summary>
internal sealed record TrialCase(
    string Id,
    string CorpusFile,
    string Feature,
    Action<AepProject> Edit,
    IReadOnlyList<Observation> Observations,
    bool HighRisk = false)
{
    public override string ToString() => Id;
}
