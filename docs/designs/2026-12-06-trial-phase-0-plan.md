# Trial phase 0: the checks that run without After Effects — implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One case catalogue, one dump script and one comparison that check AepSharp's edits through EffectCraft
today and through After Effects in the trial, plus a check of which phase 3 changes EffectCraft can make and export.

**Architecture:** Test-side only; no library change. A C# catalogue of edit cases lives in the test project. A
`.jsx` dump script, written against After Effects' object model, runs inside `effectcraft-cli script` (and, in phase 4,
inside After Effects) and prints JSON. A comparison maps AepSharp's stored units to the script model's panel units and
checks each case's observations, or a whole unedited file against a list of known disagreements.

**Tech Stack:** C# / .NET 10 test project, xUnit 2.9.3, Xunit.SkippableFact, System.Text.Json; ExtendScript-style
JavaScript; EffectCraft CLI 0.26.0.

**Spec:** `docs/designs/after-effects-trial-readiness.md` (Phase 0, decisions D1, D2, D6, D8, and the applied
outside-voice items).

## Global Constraints

- No change under `src/AepSharp/`. Everything is in `test/AepSharp.Tests/Trial/` and `scripts/trial/`.
- No new NuGet packages; JSON through `System.Text.Json`.
- EffectCraft is optional: every test that runs it uses `[SkippableFact]`/`[SkippableTheory]`, skips when
  `AEPSHARP_EFFECTCRAFT` (the CLI's full path) is unset, and fails when it is set but wrong, as `CorpusFolder()` does.
- Pin: EffectCraft CLI `0.26.0`; macOS universal binary SHA-256
  `294e2c1807fe523c801d0e56bc8e7b230f8ba2df2fa2ff734194ff9cc5edf75b`; Windows x64 (`effectcraft-cli.exe` from the
  portable zip) `1d65bc19c3a477963f2ece5fa7ef439280b17e9e96e8c49e9afae9261282d511`.
- EffectCraft imports with `app.run("file.importAep", {path, allowLosses: true})`; `app.open` refuses `.aep`, and a
  plain `importFile` refuses any file with an effect it can't render.
- In EffectCraft the dump writes one line to standard output, prefixed `TRIALDUMP `; scripts there can't write files
  (it enforces After Effects' "Allow Scripts to Write Files and Access Network" preference).
- Units: AepSharp reports stored units (`docs/editing.md:35-38`): Opacity and Scale as fractions (1 = 100%), Mask
  Opacity a fraction, effect colours ARGB 0–255, effect points a fraction of the layer size. The script model
  reports panel units: percent, colours RGBA 0–1, points in pixels.
- The dump script is ours, written against After Effects' scripting API. Nothing is copied from EffectCraft's source.
- Private templates never enter the repo: no dumps, names or values from them; counts only.
- Run the corpus locally with `pwsh scripts/fetch-corpus.ps1` and `AEPSHARP_CORPUS=<clone>/aep`.

## Review Focus

- **A corpus file EffectCraft imports with losses** (an effect it keeps without rendering): the comparison must
  still compare everything else, and report the loss list once per file, not fail the file.
- **A layer name that repeats in a composition:** observations address layers by 1-based index, never by name.
- **A property the dump can't reach** (After Effects hides it, or EffectCraft doesn't model it): a missing path in
  the dump is a mismatch named "absent", never a silent pass.
- **Keyframe times on a stretched or reversed layer:** a key observation states its time basis; layer time is the
  default and composition time is converted with `AepLayer.ToCompositionTime`.
- **A CLI that hangs** (a script error EffectCraft waits on): the runner kills it after 120 s and fails the case
  with the script's standard error.

---

### Task 1: The pin and the EffectCraft runner

**Files:**
- Create: `scripts/trial/effectcraft-pin.json`
- Create: `test/AepSharp.Tests/Trial/EffectCraftCli.cs`
- Test: `test/AepSharp.Tests/Trial/EffectCraftCliTests.cs`
- Modify: `test/AepSharp.Tests/AepSharp.Tests.csproj` (copy `../../scripts/trial/**` to the output as `trial/`)

**Interfaces:**
- Produces: `record EffectCraftPin(string Version, IReadOnlyDictionary<string, string> Sha256ByPlatform)`, with
  `static EffectCraftPin Load()` reading `trial/effectcraft-pin.json` from the test output, platform keys
  `"macos-universal"` and `"windows-x64"`.
- Produces: `static class EffectCraftCli` with `string Locate()` (delegates to an internal `Locate(string? variable)` that reads its argument, never the
  environment, so tests don't touch the cache (O7); skips when `AEPSHARP_EFFECTCRAFT` is unset; asserts
  the file exists; runs `Verify` once per test process through a static `Lazy`, caching a mismatch and throwing it
  to every caller (R7, D8)), `void Verify(string path, EffectCraftPin pin)` (throws
  `InvalidOperationException` naming the expected and actual value when `--version` isn't `effectcraft-cli <Version>`
  or the file's SHA-256 isn't the platform's; an internal overload `Verify(string path, EffectCraftPin pin, string
  platform)` takes the platform key, so its tests run on Linux CI with `"macos-universal"`; O7), and `string RunScript(string scriptText, TimeSpan timeout)` (writes the
  script to a temp `.jsx`, runs `effectcraft-cli script <file>`, returns stdout, throws with stderr on a non-zero
  exit or timeout, kills the process tree on timeout).

- [ ] **Step 1: Write the pin.** `effectcraft-pin.json` holds version `0.26.0`, `"macos-universal":
  "294e2c1807fe523c801d0e56bc8e7b230f8ba2df2fa2ff734194ff9cc5edf75b"` (the `effectcraft-cli-0.26.0-macos-universal.zip`
  release binary) and `"windows-x64": "1d65bc19c3a477963f2ece5fa7ef439280b17e9e96e8c49e9afae9261282d511"`
  (`effectcraft-cli.exe` in `effectcraft-0.26.0-windows-x64-portable.zip`), with a `"source"` line naming each asset.
- [ ] **Step 2: Write the failing tests**

```csharp
[Fact] public void PinLoadsVersionAndMacHash()
{
    var pin = EffectCraftPin.Load();
    Assert.Equal("0.26.0", pin.Version);
    Assert.Equal("294e2c1807fe523c801d0e56bc8e7b230f8ba2df2fa2ff734194ff9cc5edf75b", pin.Sha256ByPlatform["macos-universal"]);
}
[Fact] public void VerifyRefusesAFileWhoseHashDiffers()   // a temp file holding "not the cli"
    => Assert.Contains("SHA-256", Assert.Throws<InvalidOperationException>(() => EffectCraftCli.Verify(tempFile, pin)).Message);
[Fact] public void VerifyRefusesAWrongVersion()   // a temp script that prints "effectcraft-cli 0.25.0", pinned by its own hash
    => Assert.Contains("0.26.0", Assert.Throws<InvalidOperationException>(() => EffectCraftCli.Verify(fakeCli, pinWithFakeHash)).Message);
[Fact] public void LocateFailsWhenTheVariableNamesNoFile()   // AEPSHARP_EFFECTCRAFT=/nonexistent: a failure, not a skip
{
    var e = Record.Exception(() => EffectCraftCli.Locate());   // with the variable set to a missing path
    Assert.NotNull(e);
    Assert.IsNotType<SkipException>(e);
}
[SkippableFact] public void RunScriptReturnsWhatTheScriptWrites()
    => Assert.Equal("hello", EffectCraftCli.RunScript("writeLn('hello');", TimeSpan.FromSeconds(60)).Trim());
[SkippableFact] public void RunScriptTimesOutAHungScript()
    => Assert.Contains("timed out", Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript("while (true) {}", TimeSpan.FromSeconds(5))).Message);
[SkippableFact] public void RunScriptFailsWithTheScriptError()
    => Assert.Contains("boom", Assert.Throws<InvalidOperationException>(() => EffectCraftCli.RunScript("throw new Error('boom');", TimeSpan.FromSeconds(60))).Message);
```

- [ ] **Step 3: Run:** `dotnet test --filter FullyQualifiedName~EffectCraftCliTests`. Expected: FAIL (types missing).
- [ ] **Step 4: Implement** `EffectCraftPin` and `EffectCraftCli` as in Interfaces; `Verify` checks the hash before
  running `--version`, so a wrong file is never executed.
- [ ] **Step 5: Run** the same filter with `AEPSHARP_EFFECTCRAFT=$HOME/.local/bin/effectcraft-cli`. Expected: PASS (7).
- [ ] **Step 6: Commit** `test: pin EffectCraft 0.26.0 and run its scripts from tests`.

### Task 2: The dump script and its model

**Files:**
- Create: `scripts/trial/dump.jsx`
- Create: `test/AepSharp.Tests/Trial/TrialDump.cs`
- Create: `test/AepSharp.Tests/data/trial/sample-dump.json` (Step 5's output for `data/Property-01.aep`)
- Test: `test/AepSharp.Tests/Trial/DumpTests.cs`

**Interfaces:**
- Consumes: `EffectCraftCli.RunScript`.
- Produces: the dump script reads a global `TRIAL` set by a header that the caller prepends:
  `{ host: "effectcraft" | "aftereffects", input: "<path>", output: "<path>" | null, samples: [Sample...] }`, where
  `Sample = { comp: string, layer: int, path: string, time: number, mode: "pre" | "post" }`, `time` in composition
  time (C# converts a layer-time sample before sending it).
  It opens the input (`app.run("file.importAep", …)` in EffectCraft, `app.open(new File(input))` in After Effects),
  walks every composition, and emits JSON: `{ host, version, losses, items: [{ id, name, type, solidColor, sourcePath }], comps: [{ name,
  width, height, markers: [{ time, duration, comment }], layers: [{ markers, text: { string, runs: [{ start, length,
  font, size, fill }] } | null,
  index, name, enabled, props: [{ path, value, numKeys, keys: [{ time, value }], expression, expressionEnabled,
  enabled }] }] }], samples: [{ ...Sample, value }] }`. `path` is the match names from the layer down, joined by `/`
  (`ADBE Transform Group/ADBE Opacity`). Every child of a repeatable group (an indexed group in the script
  model: effects, masks, text animators, shape groups) is addressed by its 1-based index, as AepSharp's lists are
  indexed: `ADBE Effect Parade/#2/ADBE Slider Control-0001`, `ADBE Mask Parade/#2/ADBE Mask Opacity` (R12, D13). A
  file whose composition names repeat is reported as unaddressable instead of compared. Values are arrays of
  numbers, a string for text, or null. Each layer also carries `startTime` and `stretch`; key and sample times are
  written exactly as the script model reports them, in composition time, and C# converts them with
  `AepLayer.ToLayerTime`/`ToCompositionTime` (R4, D5); dump.jsx holds no time formula. Output: `writeLn("TRIALDUMP " + json)` when
  `output` is null, else the file.
- Produces: `Header` writes every value with `JsonSerializer.Serialize` (valid JavaScript), never by string
  concatenation, so Windows paths keep their backslashes; `static TrialDump ParseOutput(string stdout)` finds the
  `TRIALDUMP ` line.
- Produces: `enum TimeBasis { Layer, Composition }`, `enum ExpressionMode { Pre, Post }`,
  `record TrialSample(string Comp, int Layer, string Path, double Time, TimeBasis Basis, ExpressionMode Mode)`, and
  `record TrialDump(string Host, string Version, IReadOnlyList<string> Losses, IReadOnlyList<DumpComp> Comps, IReadOnlyList<DumpSample> Samples)`
  mirroring that JSON (`DumpComp`, `DumpLayer`, `DumpProp`, `DumpKey`, `DumpSample` likewise), and `static class TrialDumpRunner` with
  `static string Header(string host, string input, string? output, IReadOnlyList<TrialSample> samples)` and
  `static TrialDump RunInEffectCraft(string aepPath, IReadOnlyList<TrialSample> samples, bool hideJson = false)`
  (`hideJson` adds `JSON = undefined;` to the header; header + `dump.jsx` →
  `RunScript` with 120 s → parse the `TRIALDUMP ` line; no such line is an error naming stdout's last 20 lines).

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact] public void SampleDumpParses()
{
    var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
    var layer = dump.Comps[0].Layers[0];
    Assert.Equal("Expression Controls", layer.Name);
    Assert.Equal(new[] { 100.0 }, layer.Prop("ADBE Transform Group/ADBE Opacity").Value);
    Assert.Equal(new[] { 0.0 }, layer.Prop("ADBE Effect Parade/#1/ADBE Checkbox Control-0001").Value);
}
[SkippableFact] public void EffectCraftDumpsAFixtureWithItsLosses()
{
    var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), []);
    Assert.Contains(dump.Losses, l => l.Contains("ADBE Point3D Control"));
    Assert.Equal(7, dump.Comps[0].Layers[0].Props.Count(p => p.Path.StartsWith("ADBE Effect Parade/#") && p.Path.Count(c => c == '/') == 1));
}
[SkippableFact] public void HeaderCarriesAWindowsPathIntact()   // values go through JsonSerializer, so C:\new\file.aep keeps its backslashes
    => Assert.Equal(@"C:\new\file.aep", EffectCraftCli.RunScript(TrialDumpRunner.Header("effectcraft", @"C:\new\file.aep", null, []) + "writeLn(TRIAL.input);", TimeSpan.FromSeconds(60)).Trim());
[Fact] public void ParseOutputWithoutADumpLineNamesTheOutput()
    => Assert.Contains("last 20 lines", Assert.Throws<InvalidOperationException>(() => TrialDumpRunner.ParseOutput("hello\nworld")).Message);
[SkippableFact] public void DumpNeedsNoBuiltInJson()   // After Effects' ExtendScript has no JSON object (R1, D2)
{
    var dump = TrialDumpRunner.RunInEffectCraft(Fixture("Property-01.aep"), [], hideJson: true);
    Assert.Equal("Expression Controls", dump.Comps[0].Layers[0].Name);
}
[SkippableFact] public void EffectCraftSeparatesPreAndPostExpression()   // R9, D10
{
    // Property-01 with "value * 0.5" set on layer 1's Opacity through SetExpression, saved to a temp file
    var dump = TrialDumpRunner.RunInEffectCraft(withHalfOpacityExpression,
        [new TrialSample("Comp 01", 1, "ADBE Transform Group/ADBE Opacity", 0.5, TimeBasis.Layer, ExpressionMode.Pre),
         new TrialSample("Comp 01", 1, "ADBE Transform Group/ADBE Opacity", 0.5, TimeBasis.Layer, ExpressionMode.Post)]);
    Assert.Equal(new[] { 100.0 }, dump.Samples[0].Value);
    Assert.Equal(new[] { 50.0 }, dump.Samples[1].Value);
}
```

- [ ] **Step 2: Run:** `dotnet test --filter FullyQualifiedName~DumpTests`. Expected: FAIL.
- [ ] **Step 3: Write `dump.jsx`.** ES3 only (no `let`, arrow functions or `const`; After Effects' ExtendScript is
  ES3). It never calls `JSON`: it carries its own writer for strings (escaping `"`, `\`, control characters),
  numbers (NaN and Infinity as `null`), arrays, objects and null (R1, D2). Wrap every property read in try/catch and record `null` with an `error` field rather than stop. Losses come
  from the import report's `report.losses[*].details`; After Effects has none (empty array).
- [ ] **Step 4: Implement** `TrialDump`, `TrialDump.Parse`, `Layer.Prop(path)` (throws `KeyNotFoundException` naming
  the path) and `TrialDumpRunner`.
- [ ] **Step 5: Generate the fixture:** run the dump on `data/Property-01.aep` with no samples, save the JSON line
  (without the prefix) to `data/trial/sample-dump.json`.
- [ ] **Step 6: Run** the filter with `AEPSHARP_EFFECTCRAFT` set. Expected: PASS (6).
- [ ] **Step 7: Commit** `test: dump a project through EffectCraft's scripting model`.

### Task 3: The unit mapping

**Files:**
- Create: `test/AepSharp.Tests/Trial/UnitMap.cs`
- Test: `test/AepSharp.Tests/Trial/UnitMapTests.cs`

**Interfaces:**
- Produces: `static class UnitMap` with
  `static IReadOnlyList<double>? ToPanel(AepProperty property, string path, AepLayer layer, AepItem composition)`,
  returning the value as the script model reports it, or null when AepSharp has none.

- [ ] **Step 1: Write the failing test** (one `[Theory]` row per rule, values from the Global Constraints):

| Path ends with | Stored | Panel |
|---|---|---|
| `ADBE Opacity` | `[1]` | `[100]` |
| `ADBE Scale` | `[1, 0.5, 1]` | `[100, 50, 100]` |
| `ADBE Mask Opacity` | `[0.5]` | `[50]` |
| an effect colour (`PropertyType.Color`) | `[255, 255, 0, 0]` (ARGB) | `[1, 0, 0, 1]` (RGBA) |
| an effect 2D point (`PropertyType.TwoD` under the Effect Parade), layer 1920×1080 | `[0.5, 0.25]` | `[960, 270]` |
| `ADBE Anchor Point` on a layer with a source | `[960, 540, 0]` (already pixels) | `[960, 540, 0]` |
| `ADBE Rotate Z` | `[45]` | `[45]` |

  Build each row's property on a real fixture layer (`data/Property-01.aep`, `data/Layer-01.aep`) and compare the
  mapping of its stored value; for rows the fixtures lack, call the internal overload
  `ToPanel(string path, PropertyType type, IReadOnlyList<double> stored, double layerWidth, double layerHeight)` that
  the public one delegates to.
- [ ] **Step 2: Run:** `dotnet test --filter FullyQualifiedName~UnitMapTests`. Expected: FAIL.
- [ ] **Step 3: Implement** both overloads; any path no rule covers passes through unchanged (Task 5 adds rules as
  the whole-file run finds them).
- [ ] **Step 4: Run.** Expected: PASS (7).
- [ ] **Step 5: Commit** `test: map AepSharp's stored units to the script model's`.

### Task 4: The case catalogue and the case comparison

**Files:**
- Create: `test/AepSharp.Tests/Trial/TrialCase.cs` (`TrialCase`, `Observation`, enums)
- Create: `test/AepSharp.Tests/Trial/TrialCatalogue.cs`
- Create: `test/AepSharp.Tests/Trial/TrialComparison.cs`
- Test: `test/AepSharp.Tests/Trial/CatalogueTests.cs`

**Interfaces:**
- Consumes: `TrialDumpRunner`, `UnitMap`, `CorpusFile`, `Saved`.
- Produces:
  - `TimeBasis` and `ExpressionMode` from Task 2; `enum ObservationKind { Value, KeyTimes, KeyValues, Expression, ExpressionEnabled, PropertyEnabled, LayerEnabled, LayerName, ItemName, SampleAt, LayerReference, ItemColor, MarkerComment, TextRuns }` (the last three read the dump's `items`,
    `markers` and `text`; R8, D9)
    (`LayerReference`: the target layer's 1-based index, or none; the dump writes the script model's `value` of a
    layer parameter, and `SelfDump` resolves `LayerReferenceId` to that index; the `SetLayerReference` case observes
    both another layer and None; O8)`.
  - `record Observation(string Comp, int Layer, string Path, ObservationKind Kind, IReadOnlyList<double>? Numbers = null, string? Text = null, double? SampleTime = null, TimeBasis Basis = TimeBasis.Layer, ExpressionMode Mode = ExpressionMode.Post, double Tolerance = 1e-4)` —
    `Numbers` are in panel units (D8: every case states what it observes).
  - `record TrialCase(string Id, string CorpusFile, string Feature, Action<AepProject> Edit, IReadOnlyList<Observation> Observations, bool HighRisk = false)`.
  - `static class TrialCatalogue { static IReadOnlyList<TrialCase> All { get; } }`.
  - `record Mismatch(string CaseOrFile, string Comp, int Layer, string Path, string Expected, string Actual, string Reason)`;
    `static IReadOnlyList<Mismatch> TrialComparison.CompareCase(TrialCase c, TrialDump dump)` ("absent" when the
    path isn't in the dump).

- [ ] **Step 1: Write the catalogue.** One case per edit already on `main`, each on a corpus file and layer of the
  implementer's choice that `CASES.md` of the corpus describes, with expected values written out as literals:
  `Rename` (layer, item), `SetValue` (Position, Opacity, an effect slider, a checkbox, a popup, a colour, a 2D point,
  static Orientation, a Levels value, a Hue/Saturation value), `AddKeyframe`/`RemoveKeyframe`,
  key `SetValue`/`SetTime`, `SetLayerReference`, `SetSourceText` (one style and several), `AepMarker.SetComment`,
  `SetExpression` (add, replace, remove) and `SetExpressionEnabled`, `SetVideoEnabled`, `SetSolidColor`, mask
  feather/opacity/expansion. Key edits include rows on `keyframes.aep` comps 641, 642, 643 and 982 (stretch 200,
  stretch 50, stretch 200 with start 1, stretch −100 with start 5), each observing key times in layer time (R4, D5). Ids are `feature/what` (`expression/add-on-opacity`). Feature names match the plan's
  phases so later PRs add theirs (`footage/…`, `phase3/…`); `HighRisk` stays false for these. D8's After Effects
  twins and its three trap cases arrive with their features (phases 1 and 3); phase 0 provides the fields.
- [ ] **Step 2: Write the failing tests**

```csharp
public static TheoryData<string> CaseIds() => new(TrialCatalogue.All.Select(c => c.Id));

[SkippableTheory, MemberData(nameof(CaseIds))]   // no EffectCraft: AepSharp agrees with its own case
public void AepSharpReadsBackEachCase(string id)
{
    var c = TrialCatalogue.All.Single(x => x.Id == id);
    var project = AepProject.Open(CorpusFile(c.CorpusFile));
    c.Edit(project);
    Assert.Empty(TrialComparison.CompareCase(c, TrialComparison.SelfDump(Reopen(project), c)));
}
[SkippableTheory, MemberData(nameof(CaseIds)), Trait("Category", "EffectCraft")]
public void EffectCraftReadsBackEachCase(string id)
{
    var c = TrialCatalogue.All.Single(x => x.Id == id);
    var project = AepProject.Open(CorpusFile(c.CorpusFile));
    c.Edit(project);
    var path = Path.Combine(Path.GetTempPath(), $"trial-{Guid.NewGuid():N}.aep");
    project.Save(path);
    try { Assert.Empty(TrialComparison.CompareCase(c, TrialDumpRunner.RunInEffectCraft(path, TrialComparison.SamplesOf(c)))); }
    finally { File.Delete(path); }
}
[Fact] public void APathMissingFromTheDumpIsAMismatchNotAPass()
{
    var c = new TrialCase("t/absent", "x.aep", "t", _ => { },
        [new Observation("Comp 01", 1, "ADBE Transform Group/ADBE Nope", ObservationKind.Value, [1])]);
    var dump = TrialDump.Parse(File.ReadAllText(Fixture("trial/sample-dump.json")));
    Assert.Equal("absent", Assert.Single(TrialComparison.CompareCase(c, dump)).Reason);
}
[Fact] public void CaseIdsAreUnique() => Assert.Equal(TrialCatalogue.All.Count, TrialCatalogue.All.Select(c => c.Id).Distinct().Count());
```

- [ ] **Step 3: Run:** `dotnet test --filter FullyQualifiedName~CatalogueTests`. Expected: FAIL.
- [ ] **Step 4: Implement** `TrialComparison.CompareCase`, `SamplesOf(TrialCase)` (one `TrialSample` per
  `SampleAt` observation), and `SelfDump(AepProject, TrialCase)`, which builds a `TrialDump` from AepSharp's own
  model through `UnitMap` (so both tests share one comparison). AepSharp evaluates no expressions, so `SelfDump`
  answers `Pre` observations, and `Post` ones only where the property has no enabled expression; `CompareCase`
  skips the other `Post` observations for a self dump and compares them with host dumps only (R9, D10). Numbers compare within `Tolerance`; text exactly.
- [ ] **Step 5: Run** with `AEPSHARP_CORPUS` and `AEPSHARP_EFFECTCRAFT` set. Expected: PASS. A case EffectCraft reads
  differently is not "fixed" in the case: it goes to Task 5's known-disagreement list with its reason, and the test
  consults that list.
- [ ] **Step 6: Commit** `test: catalogue the edits on main and check them through EffectCraft`.

### Task 5: Whole-file comparison and known disagreements

**Files:**
- Create: `scripts/trial/known-disagreements.json`
- Modify: `test/AepSharp.Tests/Trial/TrialComparison.cs` (`CompareWholeFile`)
- Modify: `test/AepSharp.Tests/Trial/UnitMap.cs` (rules found here, each with a Task 3 row)
- Test: `test/AepSharp.Tests/Trial/WholeFileTests.cs`

**Interfaces:**
- Produces: `record KnownDisagreement(string PathPattern, string? File, string MismatchReason, string Expected, string Actual, string Reason, string Measurement)`
  loaded by `KnownDisagreement.LoadAll()`; `PathPattern` is a regex over `path`; it suppresses a mismatch only when
  path, file (if set), mismatch reason, expected and actual all match; `Measurement` names the trial probe that
  settles it (R10, D11). `static IReadOnlyList<Mismatch> TrialComparison.CompareWholeFile(string file, AepProject project, TrialDump dump, IReadOnlyList<KnownDisagreement> known)`
  compares every static value, key count, key time and key value AepSharp reads against the dump, and walks the
  dump too: a value-bearing path AepSharp doesn't read is a `missing-in-aepsharp` mismatch, so a reader regression
  can't shrink coverage (R11, D12); it drops matches
  of `known` through `static IReadOnlyList<Mismatch> TrialComparison.Suppress(IReadOnlyList<Mismatch> found, IReadOnlyList<KnownDisagreement> known)`
  (a pattern matches `Path`; a non-null `File` must also equal the file name), and skips properties `IsIgnored`.

- [ ] **Step 1: Write the failing test**

```csharp
[SkippableFact, Trait("Category", "EffectCraft")]   // one fact over every file, so an unset corpus skips cleanly
public void UnchangedCorpusFilesMatchEffectCraft()
{
    var known = KnownDisagreement.LoadAll();
    var mismatches = Directory.GetFiles(CorpusFolder(), "*.aep").SelectMany(file =>
        TrialComparison.CompareWholeFile(Path.GetFileName(file), AepProject.Open(file), TrialDumpRunner.RunInEffectCraft(file, []), known));
    Assert.Empty(mismatches);   // Assert.Empty prints every mismatch
}
[Fact] public void AKnownDisagreementSuppressesOnlyItsExactMismatch()   // same path, different actual value: not suppressed
    => Assert.Single(TrialComparison.Suppress([mismatchAt("Mask", expected: "1", actual: "0.5")],
        [new KnownDisagreement("Mask", null, "value", "1", "0.25", "r", "m")]));
[SkippableFact, Trait("Category", "EffectCraft")]
public void EveryKnownDisagreementStillOccurs()   // an entry that matched nothing in the whole-file run fails (R10, D11)
    => Assert.Empty(TrialComparison.UnusedKnownDisagreements(wholeCorpusRun));
[Fact] public void EveryKnownDisagreementNamesItsReasonAndMeasurement()
    => Assert.All(KnownDisagreement.LoadAll(), k => { Assert.False(string.IsNullOrWhiteSpace(k.Reason)); Assert.False(string.IsNullOrWhiteSpace(k.Measurement)); });
```

- [ ] **Step 2: Run** with both variables set. Expected: FAIL with mismatches listed.
- [ ] **Step 3: Triage every mismatch**, one of three ways, never by loosening the comparison:
  (a) a unit difference → a `UnitMap` rule plus a Task 3 row; (b) an AepSharp bug → stop and report it (it gets its
  own fix PR with the D6 safety net); (c) a real difference only After Effects can settle → a
  `known-disagreements.json` entry with its exact expected and actual values. The two disagreements already known
  (a mask's id when saved down to an older version; the meaning of two spatial key flag bits) are not fields the
  dump records, so they go on the trial plan's measurement list (`measure/mask-id-save-down`,
  `measure/spatial-flag-bits`), not in this file (R10, D11).
- [ ] **Step 4: Run.** Expected: PASS for every corpus file.
- [ ] **Step 5: Commit** `test: compare whole corpus files with EffectCraft, known disagreements listed`.

### Task 6: Archived results

**Files:**
- Create: `test/AepSharp.Tests/data/trial/archive/` with one archived EffectCraft result
- Create: `test/AepSharp.Tests/Trial/ArchivedResult.cs`
- Test: `test/AepSharp.Tests/Trial/ArchivedResultTests.cs`

**Interfaces:**
- Produces: `record ArchivedResult(string CaseId, string InputSha256, string Host, string Build, string Platform, TrialDump Dump)`,
  one JSON file per result under `data/trial/archive/<host>/<case-id>.json`, read by `ArchivedResult.LoadAll()`.
  Phase 4 writes After Effects results here in the same shape.

- [ ] **Step 1: Write the failing test**

```csharp
public static TheoryData<string> ArchivedIds() => new(ArchivedResult.LoadAll().Select(a => $"{a.Host}/{a.CaseId}"));

[Theory, MemberData(nameof(ArchivedIds))]   // no corpus, no EffectCraft (R14, D15)
public void ArchivedResultMatchesItsCase(string key)
{
    var a = ArchivedResult.LoadAll().Single(x => $"{x.Host}/{x.CaseId}" == key);
    Assert.Empty(TrialComparison.CompareCase(TrialCatalogue.All.Single(x => x.Id == a.CaseId), a.Dump));
}

[SkippableTheory, MemberData(nameof(ArchivedIds))]   // needs the corpus, never EffectCraft
public void ArchivedResultStillMatches(string key)
{
    var a = ArchivedResult.LoadAll().Single(x => $"{x.Host}/{x.CaseId}" == key);
    var c = TrialCatalogue.All.Single(x => x.Id == a.CaseId);
    var project = AepProject.Open(CorpusFile(c.CorpusFile));
    c.Edit(project);
    var hash = Convert.ToHexStringLower(SHA256.HashData(Saved(project)));
    if (hash != a.InputSha256) output.WriteLine($"{key}: input differs from the archived one ({a.InputSha256[..12]} → {hash[..12]})");
    Assert.Empty(TrialComparison.CompareDumps(c, reference: a.Dump, actual: TrialComparison.SelfDump(Reopen(project), c)));   // R3, D4
}
```

- [ ] **Step 2: Run:** `dotnet test --filter FullyQualifiedName~ArchivedResultTests`. Expected: FAIL.
- [ ] **Step 3: Implement** `ArchivedResult`, a helper `ArchivedResult.Write(TrialCase, byte[] input, TrialDump, string host)`,
  and `static IReadOnlyList<Mismatch> TrialComparison.CompareDumps(TrialCase c, TrialDump reference, TrialDump actual)`,
  which reads each observation's path and kind from both dumps and compares them within its tolerance (a path
  missing from either is "absent"). Archive one EffectCraft result (`expression/add-on-opacity`). The test class
  takes `ITestOutputHelper output` for the hash note (R3, D4).
- [ ] **Step 3b: Add the regression row:** a test that edits a copy of the archived dump's observed value and
  asserts `CompareDumps` reports exactly that mismatch.
- [ ] **Step 4: Run** with only `AEPSHARP_CORPUS` set (EffectCraft unset). Expected: PASS.
- [ ] **Step 5: Commit** `test: keep trial results as fixtures that run without EffectCraft`.

### Task 7: What EffectCraft can make for phase 3 (T2)

**Files:**
- Create: `scripts/trial/phase3-capability.jsx`
- Create: `test/AepSharp.Tests/Trial/RifxStructure.cs`
- Test: `test/AepSharp.Tests/Trial/Phase3CapabilityTests.cs`
- Test: `test/AepSharp.Tests/Trial/RifxStructureTests.cs`
- Modify: `docs/designs/after-effects-trial-readiness.md` (a result table under Phase 0)

**Interfaces:**
- Consumes: `EffectCraftCli.RunScript`, `TrialDumpRunner.Header` (host and input only).
- Produces: the script takes `TRIAL.op` and `TRIAL.output`, imports `TRIAL.input` with losses allowed, performs one
  change through the object model, runs `app.run("file.exportAep", {path: TRIAL.output, allowLosses: true})` and
  writes `TRIALCAP {op, ok, error, baselineLosses, exportLosses}`. The baseline is an unedited import-then-export of
  the same file; `ok` is true only when the export's loss `details` equal the baseline's as multisets, after a
  removal op drops the details naming the object it removed; any other difference fails the op with it (R2, D3;
  matching rule R13, D14).

- [ ] **Step 1: Write the test** — `[SkippableTheory, Trait("Category", "EffectCraft")]` over these ops, each on a
  corpus file of the implementer's choice (the effect ops on `effects.aep`, whose import loses 5 effects, so the
  loss comparison is exercised): `add-marker`, `remove-marker`, `add-hold-key-checkbox`,
  `add-hold-key-popup`, `remove-key`, `add-mask`, `remove-mask`, `add-effect` (Slider Control),
  `add-repeat-effect` (a second instance of an effect already on the layer, which exercises the shared-definition
  list), `remove-effect`, `add-solid-layer`, `add-null-layer`, `add-text-layer`, `add-footage-layer`,
  `remove-layer`, `add-composition`, `remove-composition`. Assert the export succeeded and AepSharp opens it and sees
  the change (one more marker, one fewer layer, and so on).
- [ ] **Step 2: Run.** Expected: FAIL until the script exists.
- [ ] **Step 3: Write `phase3-capability.jsx`**; an op EffectCraft can't do reports `ok: false` with its error,
  and the test for that op is marked `Skip` with the reason (not deleted), so the table stays visible in test output.
- [ ] **Step 3b: The structure diff (R5, D6).** `static IReadOnlyList<StructureDifference> RifxStructure.Diff(string a, string b)`
  with `record StructureDifference(string ChunkPath, string Kind, string Detail)` (`Kind`: `only-in-a`, `only-in-b`,
  `payload`), walking both files' RIFX trees (the reader `RifxDump` uses) by chunk path and FourCC, comparing leaf
  payloads byte for byte (an opaque list's `RawPayload` counts as a payload, so `btdk` text documents are
  compared; O10) and ignoring offsets and sizes. An extra test diffs a corpus file with its `SetSourceText` edit and
  finds exactly the `btdk` change. Tests: a file diffed with itself has no differences; a copy
  with one payload byte changed has exactly one `payload` difference at the right path; and
  (`[SkippableFact, Trait("Category", "EffectCraft")]`) an unedited `masks.aep` diffed with EffectCraft's
  import-then-export of it, whose differences are printed and recorded in the trial plan as the exporter's baseline.
- [ ] **Step 4: Run, then record** each op's result in the trial plan's Phase 0 section: exported, or "built against
  the corpus's own records" for each op that isn't (the D2 fallback).
- [ ] **Step 5: Commit** `test: check which phase 3 changes EffectCraft can make and export`.

### Task 8: How closely EffectCraft's script model matches the trial probes (R6, D7)

**Files:**
- Create: `scripts/trial/fidelity.jsx`
- Test: `test/AepSharp.Tests/Trial/FidelityTests.cs`
- Modify: `docs/designs/after-effects-trial-readiness.md` (a table under Phase 0)

**Interfaces:**
- Consumes: `EffectCraftCli.RunScript`, `TrialDumpRunner.Header`.
- Produces: `fidelity.jsx` writes `TRIALFIDELITY {call: {ok, error, value}}` for each of: `open` (the host's way),
  `walk`, `valueAtTime-post`, `valueAtTime-pre`, `keyTime`, `save` (`app.project.save(new File(path))`),
  `render-frame` (one frame through `app.project.renderQueue`), `write-file`.

- [ ] **Step 1: Write the test** — `[SkippableFact, Trait("Category", "EffectCraft")] FidelityReportCoversEveryCall`
  runs the script on `keyframes.aep` and asserts the report has all eight calls, each with `ok` set and, when false,
  a non-empty `error`. It does not assert which calls work: that is the finding.
- [ ] **Step 2: Run.** Expected: FAIL until the script exists.
- [ ] **Step 3: Write `fidelity.jsx`** (ES3, own JSON writer from Task 2).
- [ ] **Step 4: Run, then record** the table in the trial plan with the verdict: "rehearse the whole trial against
  EffectCraft" if open, walk, both `valueAtTime` modes, `keyTime` and save work, else "rehearse the probes' parsing
  only", naming the calls that failed.
- [ ] **Step 5: Commit** `test: check which trial probe calls EffectCraft supports`.

### Task 9: Close phase 0

**Files:**
- Modify: `docs/designs/after-effects-trial-readiness.md` (phase 0 status)
- Modify: `test/AepSharp.Tests/TestSupport.cs` (one doc line naming `AEPSHARP_EFFECTCRAFT`)

- [ ] **Step 1: Run the whole suite** on this Mac with `AEPSHARP_CORPUS` and `AEPSHARP_EFFECTCRAFT` set:
  `dotnet test`. Expected: all pass; record the count.
- [ ] **Step 2: Run it on Windows** with the pinned CLI, the corpus and `AEPSHARP_PRIVATE_AEP`. Expected: all pass;
  record counts only.
- [ ] **Step 3:** mark Phase 0's gate met in the trial plan with both counts, and open the PR
  `test: trial phase 0, checks that run without After Effects`.

---

## Engineering review

Target: this plan (`docs/designs/2026-12-06-trial-phase-0-plan.md`), reviewed 2026-12-06 at `main` 272c757 against
its spec, `docs/designs/after-effects-trial-readiness.md` (Phase 0). The plan above is the original, unchanged except
for amendments recorded below.

### Scope record

feature answers: none proposed (no cuts or deferrals); structure: A, Original arrangement (D1, 2026-12-06);
accepted scope: the eight tasks as written, ~23 files; pending remedies: F1–F6.

Scope Challenge result: scope accepted as-is.

### Probes run for this review

- EffectCraft 0.26.0 `script`: a plain `importFile` refuses any file with an effect it can't render;
  `app.run("file.importAep", {path, allowLosses: true})` imports and returns the losses. Scripts can't write files
  ("Allow Scripts to Write Files and Access Network" is enforced). `writeLn` goes to standard output.
- One script run, import included: 0.11 s [measured: `time`, Property-01.aep].
- Corpus at 9726227 (16 `.aep`): import losses in two files only, `effects.aep` (5 effects) and `text.aep`
  (4 text attributes, every text layer kept); layer counts and order are unchanged by a loss [measured: dry-run
  import report per file; text.aep layer listing].
- `file.exportAep` without `allowLosses` refuses a project whose import lost anything: "exporting would lose effects:
  1 … nothing was written" [measured: Property-01.aep].
- The Windows portable zip of the v0.26.0 release contains `effectcraft-cli.exe`, SHA-256
  `1d65bc19c3a477963f2ece5fa7ef439280b17e9e96e8c49e9afae9261282d511` [measured: release asset].

### Findings (Scope Challenge)

1. F1 [CRITICAL] (confidence: 8/10) Task 2, "Output: `writeLn("TRIALDUMP " + json)`" and "ES3 only" — After
   Effects' ExtendScript is ES3 and has no built-in `JSON` object (scripts bundle json2.js); EffectCraft has one, so
   a dump built and tested only in EffectCraft can fail on trial day 1. Reviewer: Claude (in-session).
2. F2 [CRITICAL] (confidence: 9/10) Task 7, "runs `app.run("file.exportAep", {path: TRIAL.output})` (losses not
   allowed)" — the export probe above refuses every file whose import lost something, so `add-effect`,
   `add-repeat-effect` and `remove-effect` on `effects.aep` fail for a reason unrelated to the op. Reviewer: Claude.
3. F3 [INFORMATIONAL] (confidence: 8/10) Task 6, `ArchivedResultStillMatches` — it asserts the current save's
   SHA-256 equals the archived one, then compares the case's literal expectations with the archived dump. The
   second check never runs AepSharp code, and the first fails on any later change to the writer's bytes. After
   Effects archives can't be regenerated once the trial ends, so the spec's "keeps testing after the trial ends"
   (spec Phase 0, Archived results) is lost at the first writer fix. Reviewer: Claude.
4. F4 [INFORMATIONAL] (confidence: 8/10) Task 2, "key times are layer time" — the script model's `keyTime` works
   in composition time (probe: `keyframes.aep` comp `982-layer-stretch-minus100-opacity-keys`, stretch −100, start
   5, first Opacity key at 4.0003515625 s); the plan doesn't say where the conversion happens, and a stretched or
   reversed layer would compare wrong. Reviewer: Claude. (Raised from 6/10 after the probe.)
5. F5 [INFORMATIONAL] (confidence: 9/10) spec Phase 0, "EffectCraft's writer as a reference for structure … We
   compare chunk layout and record contents" — no task builds this. Reviewer: Claude.
6. F6 [INFORMATIONAL] (confidence: 9/10) spec Phase 0, "Check how closely `effectcraft-cli script` matches
   ExtendScript … (`valueAtTime`, saving, rendering a frame)" — no task does this. Reviewer: Claude.
7. F7 factual correction, no question: Task 1 Step 1's fallback assumed Windows had no release CLI; it has one
   (probe above). Task 1 now pins `"windows-x64": "1d65bc19…d511"` and drops the source-build fallback, matching the
   spec's "both machines use the 0.26.0 release binary". The spec's Phase 0 still names `importFile` as the way to
   load an `.aep`; the plan's Global Constraints already use `app.run("file.importAep", …)`.

### Section 1: Architecture

Design twice. Shape A (the plan): a `.jsx` dump that runs inside the host's script model, with C# owning units,
time conversion and comparison. Shape B: C# drives EffectCraft's engine commands (`effectcraft-cli exec`, its MCP
`doc_inspect`) and reads its project JSON directly, with no script. B is a smaller surface in EffectCraft but has no
equivalent in After Effects, so the trial would need a second reader; A hides both hosts behind one script and one
JSON shape. Pick: A (D1 of the trial plan; one dump for both programs).

Red flags: none open. Units live only in `UnitMap` and time conversion only in AepSharp (R4); the header is the
one wire contract between C# and the script and is written by one method (`TrialDumpRunner.Header`).

1. A1 [INFORMATIONAL] (confidence: 8/10) Task 2 Interfaces, "a header that the caller prepends" — paths written
   into JavaScript by concatenation break on Windows (`C:\new\file.aep` holds `\n`). Task 9 runs the suite on
   Windows, so a header that survives Windows paths is required proof of an approved contract: added to Task 2
   without a question (`HeaderCarriesAWindowsPathIntact`).

Dispositions: A1 accepted as required proof of the approved Windows run (Task 9 Step 2).

### Section 2: Code quality

No issues found. Shared-code check: `RifxStructure` reuses `RifxDump`'s reader (R5); `SelfDump` reuses `UnitMap`;
no extraction is proposed.

Dispositions: none.

### Section 3: Tests

Framework: xUnit 2.9.3 with Xunit.SkippableFact (`test/AepSharp.Tests/AepSharp.Tests.csproj`).

```
CODE PATHS                                               USER FLOWS
[+] EffectCraftCli (Task 1)                              [+] Run phase 0 on a Mac with EffectCraft
  ├── Locate: unset → skip        [★★ TESTED] (skips)       ├── [★★★ TESTED] catalogue cases — CatalogueTests
  ├── Locate: set, missing → fail [★★★ TESTED] added        └── [★★★ TESTED] whole corpus — WholeFileTests
  ├── Verify: wrong hash          [★★★ TESTED]           [+] Run with only the corpus (CI-like)
  ├── Verify: wrong version       [★★★ TESTED] added        └── [★★★ TESTED] archived results — ArchivedResultTests
  └── RunScript: ok / error / hang [★★★ TESTED]          [+] Run on Windows
[+] TrialDumpRunner (Task 2)                                └── [★★ TESTED] Windows path in header — added
  ├── Header: Windows path        [★★★ TESTED] added     [+] Error states
  ├── ParseOutput: no dump line   [★★★ TESTED] added        ├── [★★★ TESTED] hung script → killed, stderr shown
  ├── lossy import → losses list  [★★ TESTED]               └── [★★★ TESTED] path absent from dump → "absent"
  └── no JSON built-in            [★★★ TESTED] (R1)
[+] UnitMap (Task 3)              [★★★ TESTED] 7 rows
[+] TrialComparison (Tasks 4–6)
  ├── CompareCase / absent        [★★★ TESTED]
  ├── Suppress known              [★★★ TESTED] added
  ├── CompareDumps                [★★★ TESTED] (R3 row)
  └── stretched/reversed keys     [★★★ TESTED] (R4 rows)
[+] phase3-capability / RifxStructure / fidelity (Tasks 7–8)
  ├── new loss on export → fail   [★★ TESTED] (effects.aep rows)
  └── diff self / one byte / EC   [★★★ TESTED]

COVERAGE: 19/19 paths with a ★★ or better test after the additions (100%)  |  GAPS: 0
```

Gaps found and closed as required proof of behaviour the plan already specifies (no question needed): wrong
version, a set-but-missing `AEPSHARP_EFFECTCRAFT`, output without a dump line, a Windows path in the header, and
`Suppress` dropping only matching paths. No LLM or eval scope. Tests made obsolete: none.

Dispositions: all five additions accepted as required proof.

### Section 4: Performance

1. P1 [INFORMATIONAL] (confidence: 9/10) Task 1, "`Locate()` … calls `Verify`" — `Verify` hashes the 245 MB CLI
   on every call (0.55 s measured with `shasum -a 256`); with one call per case and per corpus file (~60 calls in
   phase 0, more each phase), that is ~30 s of hashing per run, growing with the catalogue.

Other paths: one script run with import takes 0.11 s [measured]; the whole-file pass is 16 files [measured].

Dispositions: P1 accepted (R7, D8: once per test run).

### Outside voice

Codex (`gpt-6.2-astra`, plan-review role, effort high) completed: `OUTSIDE_STATUS: completed provider=codex
host=claude`, `VERDICT: FINDINGS`, 10 findings (O1–O10, numbered as Codex numbered them). Its full output was shown
in the session. Each claim about existing code was checked: `AepItem.cs:139` (`SolidColor` is on the item),
`AepProperty.cs:67-69` ("this library does not evaluate expressions"), `RifxReader.cs:81-85` (opaque lists keep a
`RawPayload` and no child blocks), `ci.yml:16` (`runs-on: ubuntu-latest`), `CorpusTests.cs:193` (After Effects'
keyed-mask values).

Corrections applied without a question (each is required for a contract already approved, and changes no
approved behaviour):
- O7: Task 1's unit tests run on Linux CI, which has no pinned binary. `Verify` gains an internal overload taking
  the platform key, which the tests use (`"macos-universal"`); `Locate(string? variable)` reads its argument, not the
  process environment, and the missing-file test calls it without touching the `Lazy` cache (R7).
- O8: a layer reference has no numeric value (`AepProperty.cs:309`, `LayerReferenceId`). `ObservationKind` gains
  `LayerReference`: the dump writes the target layer's index (`property.value` in the script model), `SelfDump`
  resolves `LayerReferenceId` to the composition index, and the `SetLayerReference` case observes both another layer
  and None.
- O10: R5's "payloads compared byte for byte" must include opaque lists. `RifxStructure.Diff` compares a list's
  `RawPayload` as a payload, and Task 7 adds a test that diffs a `SetSourceText` edit and finds the `btdk` change.

Choices O1–O6 and O9 follow as R8–R14.

## Decision ledger

### R1: The dump's JSON output in After Effects
Finding: F1, CRITICAL, 8/10, Task 2 Step 3 and Interfaces ("Output: `writeLn("TRIALDUMP " + json)`"), Claude
Plan baseline: original proposal: `dump.jsx` is ES3 and emits JSON, method unspecified; tested only in EffectCraft
Runtime evidence: EffectCraft has `JSON` (probe: `typeof JSON` = object). After Effects' lack of `JSON` is unverified here (no After Effects on this machine).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R1 JSON writer | unspecified, pending | dump.jsx carries its own ES3 writer; a test runs the dump in EffectCraft with `JSON` removed and parses the output | relies on `JSON.stringify`; fixed on trial day 1 if After Effects lacks it |
| Arrangement | D1: Original | unchanged | unchanged |
| R2–R6 | pending | pending | pending |

Question D2:
D2 — How should the dump write JSON so it runs in After Effects too? (Task 2, dump.jsx)

ELI10: The dump script turns everything it reads into JSON. EffectCraft's script engine has a built-in JSON writer, but After Effects' ExtendScript is a 1999-era JavaScript without one; scripts for it ship their own. If the dump leans on the built-in, every test passes in EffectCraft and the first run in the trial fails.

Stakes: trial day 1 is the costliest day to find this; fixing it there spends paid trial time.

Recommendation: A, because the writer is ~40 lines of plain ES3 and a test that removes `JSON` proves the dump never uses the built-in, which the trial can't afford to discover.

Pros / cons:
A ✅ proven before the trial ✅ no third-party code ❌ ~40 more lines in dump.jsx
B ✅ less code now ❌ likely failure on trial day 1 ❌ the fix is untested when it ships

Net: A costs CC ~15 min (human ~2 h) and removes a likely day-1 failure.

Completeness: A 10/10, B 4/10.
Header: JSON writer
Options:
A) Own ES3 writer (recommended)
dump.jsx carries its own small ES3 JSON writer (strings, numbers, arrays, objects, null; NaN and Infinity written as null). A test in DumpTests runs the dump in EffectCraft with `JSON` removed in the header and checks the output parses. Human ~2h / CC ~15min; low risk; one more function to maintain.
B) Use JSON.stringify
Keep the plan as written: the dump calls JSON.stringify. No extra work now; if After Effects lacks JSON, the first trial run fails and the fix is written and tested during the trial.

State: approved
Actual answer: A) Own ES3 writer (D2, 2026-12-06)
Accepted scope: dump.jsx carries its own ES3 JSON writer (strings, numbers, arrays, objects, null; NaN and Infinity as null); DumpTests gains a test that runs the dump in EffectCraft with `JSON` removed in the header and parses the output.
History: none

### R2: Exporting from a project whose import lost something
Finding: F2, CRITICAL, 9/10, Task 7 Interfaces ("runs `app.run("file.exportAep", {path: TRIAL.output})` (losses not allowed)"), Claude
Plan baseline: original proposal: strict export after a lossy import; ops on corpus files of the implementer's choice
Runtime evidence: strict export after a lossy import of Property-01.aep refuses: "exporting would lose effects: 1 … nothing was written". `effects.aep` loses 5 effects on import; `text.aep` 4 text attributes; the other 14 corpus files none.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R2 export rule | strict export, pending | export with `allowLosses`; the op passes only if the export report's losses equal the import report's (no new loss) | strict export; every op runs on a corpus file with no import loss (effect ops on `fx-switch.aep`, not `effects.aep`) |
| R1 JSON writer | approved (D2): own ES3 writer | unchanged | unchanged |
| R3–R6 | pending | pending | pending |

Question D3:
D3 — How should the phase 3 check export when EffectCraft couldn't import everything? (Task 7)

ELI10: Task 7 asks EffectCraft to make each phase 3 change and save it as an `.aep`. EffectCraft won't save a project it imported with anything missing unless told to, and two corpus files (effects.aep, text.aep) always import with something missing. So an "add an effect" check on effects.aep would fail because of an unrelated effect, not because EffectCraft can't add one.

Stakes: a wrong "EffectCraft can't do this" sends a phase 3 feature to the weaker fallback (built against the corpus's own records) for no reason.

Recommendation: A, because comparing the export's losses with the import's checks exactly what we want (the change itself exported cleanly) and works on any file, including the effect-heavy ones phase 3 needs.

Pros / cons:
A ✅ works on every file ✅ also catches a change that EffectCraft exports with a loss ❌ a little more script logic
B ✅ simplest ❌ effect ops can't use effects.aep, the corpus file built for effects ❌ breaks again when a pack file has an unsupported effect

Net: A costs CC ~10 min more than B and keeps the check meaningful on real files.

Completeness: A 10/10, B 7/10.
Header: Export rule
Options:
A) Compare loss reports (recommended)
phase3-capability.jsx imports with allowLosses, performs the op, exports with allowLosses, and reports ok only when the export's loss list equals the import's (by category and count); a new loss fails the op with its detail. Human ~1h / CC ~10min; low risk.
B) Loss-free files only
Keep the strict export and run every op on a corpus file whose import loses nothing (effect ops move to fx-switch.aep). Human ~15min / CC ~3min; effects.aep stays out of the check, and any future lossy file fails it.

State: approved
Actual answer: A) Compare loss reports (D3, 2026-12-06)
Accepted scope: phase3-capability.jsx imports with allowLosses, performs the op, exports with allowLosses, and reports ok only when the export's loss list equals the import's by category and count; a new loss fails the op with its detail.
History: D14 (R13) replaced the matching rule "by category and count" with "loss details as multisets against an unedited round-trip"; the allowLosses export stands.

### R3: What an archived result checks
Finding: F3, INFORMATIONAL, 8/10, Task 6 `ArchivedResultStillMatches` (asserts `a.InputSha256` equals the current save's hash, then `CompareCase(c, a.Dump)`), Claude
Plan baseline: original proposal: the current edit must save byte-identical to the archived input, and the case's literal expectations are compared with the archived dump
Runtime evidence: `CompareCase(c, a.Dump)` reads only the case and the dump, so no AepSharp code runs after the hash check (plan Task 6 Step 1). The corpus stays out of the repo (`scripts/fetch-corpus.ps1:7-8`), so archived inputs can't be committed.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R3 archive check | hash must match; expectations vs dump, pending | the case's edit runs on the pinned corpus file now; AepSharp's own reading of its output (`SelfDump`) is compared with the archived dump on the case's observed paths; a different input hash is printed, not a failure | as planned |
| R1 JSON writer | approved (D2) | unchanged | unchanged |
| R2 export rule | approved (D3) | unchanged | unchanged |
| R4–R6 | pending | pending | pending |

Question D4:
D4 — What should an archived After Effects result check once the trial is over? (Task 6)

ELI10: During the trial we save what After Effects read from each edited file. Afterwards, the archived results are meant to keep testing AepSharp for free. As planned, the test first demands that AepSharp still writes the exact same bytes (any later writer fix breaks that, and the results can't be remade without After Effects), and then checks the case's own expected numbers against the archive, which never runs AepSharp at all.

Stakes: the trial's results are the only After Effects evidence we'll have; as planned they stop working at the first writer change.

Recommendation: A, because comparing AepSharp's current reading with what After Effects read is the regression the archive exists to catch, and it survives byte changes that don't change meaning.

Pros / cons:
A ✅ tests current AepSharp against After Effects' reading ✅ survives harmless byte changes ❌ a changed hash only warns, so a meaningful change on an unobserved path goes unnoticed
B ✅ strict about the input ❌ dead after the first writer change ❌ the comparison never exercises AepSharp

Net: A is the same effort as B (CC ~5 min of difference) and keeps the trial's evidence useful.

Completeness: A 9/10, B 3/10.
Header: Archive check
Options:
A) Compare current reading (recommended)
ArchivedResultStillMatches runs the case's edit on the pinned corpus file, builds SelfDump of the reopened result, and compares it with the archived dump on the case's observed paths; a different input hash is written to the test output, not a failure. Human ~1h / CC ~10min; low risk.
B) Keep the hash gate
As planned: fail on any input hash change ("regenerate the archive"), then compare the case's literal expectations with the archived dump. No extra work; After Effects archives stop testing at the first writer change.

State: approved
Actual answer: A) Compare current reading (D4, 2026-12-06)
Accepted scope: ArchivedResultStillMatches runs the case's edit on the pinned corpus file, builds SelfDump of the reopened result and compares it with the archived dump on the case's observed paths; a different input hash is written to the test output, not a failure.
History: none

### R4: Where composition time becomes layer time
Finding: F4, INFORMATIONAL, 8/10, Task 2 Interfaces ("key times are layer time") and Observation `Basis = TimeBasis.Layer`, Claude
Plan baseline: original proposal: the dump emits key times in layer time; samples carry a basis; the conversion's owner is unspecified
Runtime evidence: EffectCraft `keyTime` returns composition time (982-layer-stretch-minus100-opacity-keys: stretch −100, start 5, key 1 at 4.0003515625 s). AepSharp has `AepLayer.ToCompositionTime` and `ToLayerTime` (`src/AepSharp/AepLayer.cs:372-376`). The corpus has stretched, offset and reversed layers with keys (`keyframes.aep` 641, 642, 643, 982).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R4 time conversion | unspecified, pending | the dump writes raw composition times and each layer's `startTime` and `stretch`; C# converts with `AepLayer.ToLayerTime`/`ToCompositionTime`, and sends samples in composition time; catalogue rows on 641, 642, 643 and 982 | dump.jsx converts to layer time itself (a second copy of the formula, in ES3); same catalogue rows |
| R1–R3 | approved (D2, D3, D4) | unchanged | unchanged |
| R5–R6 | pending | pending | pending |

Question D5:
D5 — Where should composition time be turned into layer time? (Task 2 and Task 4)

ELI10: After Effects' scripts report a key's time on the composition's clock; AepSharp stores it on the layer's own clock, which differs when the layer starts late, is slowed down or plays backwards. Something has to convert. The plan says the dump outputs layer time but not who converts or how.

Stakes: without a fixed owner, keys on stretched or reversed layers mismatch, or worse, two copies of the formula drift and agree with each other wrongly.

Recommendation: A, because AepSharp already owns and tests that formula, so the dump stays a plain reporter and the formula lives in one place.

Pros / cons:
A ✅ one formula, already tested ✅ the dump records raw facts, which also helps when After Effects disagrees ❌ the dump carries two more numbers per layer
B ✅ dump output reads in layer time ❌ a second copy of the formula in ES3 ❌ a bug in it hides inside the thing we compare against

Net: same effort (CC ~10 min); A avoids a duplicated formula.

Completeness: A 10/10, B 7/10.
Header: Time basis
Options:
A) Convert in C# (recommended)
dump.jsx writes key and sample times exactly as the script model reports them (composition time) plus each layer's startTime and stretch; C# converts with AepLayer.ToLayerTime/ToCompositionTime and sends samples in composition time. Task 4 adds catalogue rows on keyframes.aep 641, 642, 643 and 982 (stretched, offset, reversed). Human ~1h / CC ~10min; low risk.
B) Convert in the dump
dump.jsx converts to layer time with its own ES3 copy of the formula; C# takes layer time as given. Same catalogue rows. Human ~1h / CC ~10min; the formula exists twice.

State: approved
Actual answer: A) Convert in C# (D5, 2026-12-06)
Accepted scope: dump.jsx writes key and sample times as the script model reports them (composition time) plus each layer's startTime and stretch; C# converts with AepLayer.ToLayerTime/ToCompositionTime and sends samples in composition time; Task 4 adds catalogue rows on keyframes.aep 641, 642, 643 and 982.
History: none

### R5: EffectCraft's export as a reference for structure
Finding: F5, INFORMATIONAL, 9/10, spec Phase 0 ("EffectCraft's writer as a reference for structure … We compare chunk layout and record contents, and every difference gets explained"); no task in this plan, Claude
Plan baseline: original proposal: not included (Task 7 exports from EffectCraft but compares nothing with AepSharp's output)
Runtime evidence: `test/AepSharp.Tests/RifxDump.cs` already renders a RIFX tree with every chunk's FourCC, size and offset (internal, used by snapshot tests). Task 7's exports exist only once Task 7 runs; AepSharp can't make phase 3 changes yet, so there is nothing of ours to compare until phase 3.
Comparison grid:

| Candidate | Current | A Include | B Defer |
|---|---|---|---|
| R5 structure comparison | not in plan | Task 7 adds `RifxStructure.Diff(string a, string b)`: chunk-tree diff by path and FourCC, record payloads compared byte for byte, offsets ignored; tested by diffing an unedited corpus file with EffectCraft's import-then-export of it and listing the differences in the trial plan | each phase 3 feature plan builds the comparison when it first has an AepSharp change to compare |
| R1–R4 | approved (D2–D5) | unchanged | unchanged |
| R6 | pending | pending | pending |

Question D6:
D6 — Should phase 0 build the comparison of chunk layout between EffectCraft's export and AepSharp's output? (spec Phase 0; missing from this plan)

ELI10: The trial plan says that for phase 3 (adding records), we'll have EffectCraft make the same change, export it, and compare the file's chunk layout and record contents with what AepSharp writes. This plan never builds that comparison. AepSharp can't add records yet, so the comparison would first be tested on an unedited file round-tripped through EffectCraft.

Stakes: if it waits, the first phase 3 PR builds the tool and the feature at once, under the D6 re-proof rule that makes every phase 3 PR heavy.

Recommendation: Include, because the RIFX dump it needs already exists, the round-trip baseline is useful on its own (it lists what EffectCraft's exporter changes before any edit, which every later diff must subtract), and phase 3 then starts with a tested tool.

Pros / cons:
Include ✅ phase 3 starts with a tested tool and a known baseline ❌ ~1 more task in phase 0 (CC ~30 min)
Defer ✅ phase 0 finishes sooner ❌ the first phase 3 PR carries the tool too ❌ no baseline of EffectCraft's own export changes until then

Net: Include costs CC ~30 min (human ~1 d) now and removes it from the first phase 3 PR.

These options differ in kind (whole-candidate scope), so no completeness score.
Header: Structure diff
Options:
A) Include in phase 0 (recommended)
Task 7 adds RifxStructure.Diff(a, b) over RifxDump's tree (chunk path and FourCC, payload bytes, offsets ignored), tested by diffing an unedited corpus file with EffectCraft's import-then-export of it; the differences are listed in the trial plan as the baseline. Human ~1d / CC ~30min.
B) Defer to phase 3
Leave it out of phase 0; the first phase 3 feature plan builds the comparison when AepSharp has a change to compare. No phase 0 work; the spec's phase 0 item moves to phase 3.

State: approved
Actual answer: A) Include in phase 0 (D6, 2026-12-06)
Accepted scope: Task 7 adds RifxStructure.Diff(a, b) over RifxDump's tree (chunk path and FourCC, payload bytes, offsets ignored), tested by diffing an unedited corpus file with EffectCraft's import-then-export of it; the differences are listed in the trial plan as the baseline.
History: none

### R6: How closely EffectCraft's script model matches ExtendScript for the trial probes
Finding: F6, INFORMATIONAL, 9/10, spec Phase 0 ("Check how closely `effectcraft-cli script` matches ExtendScript for the rest of what the trial probes use (`valueAtTime`, saving, rendering a frame) … If it's close, phase 4 rehearses the whole trial against it"); no task in this plan, Claude
Plan baseline: original proposal: not included
Runtime evidence: confirmed so far: project walk, `valueAtTime(t, preExpression)`, `keyTime`, `writeLn`; scripts can't write files; `app.open` refuses `.aep`. Saving from a script (`app.project.save(File)`) and rendering a frame are untested.
Comparison grid:

| Candidate | Current | A Include | B Defer |
|---|---|---|---|
| R6 fidelity check | not in plan | Task 8 (new, before close-out): `scripts/trial/fidelity.jsx` calls each API the phase 4 probes use (open, walk, `valueAtTime` pre and post, `keyTime`, `app.project.save(File)`, render one frame through the render queue, write a file) and reports which ones work; the table goes in the trial plan with the verdict "rehearse whole trial" or "rehearse parsing only" | phase 4's plan runs the same check when it writes the probes |
| R1–R5 | approved (D2–D6) | unchanged | unchanged |

Question D7:
D7 — Should phase 0 check which of the trial's script calls EffectCraft supports? (spec Phase 0; missing from this plan)

ELI10: The trial's probes will open a file, read values at given times, save, and render a frame inside After Effects. If EffectCraft supports those same calls, we can rehearse the whole trial against it beforehand; if not, we rehearse only the parts that read the output. The trial plan asks phase 0 to find out. This plan forgot to.

Stakes: the answer decides how phase 4 is planned; without it, phase 4 starts with a guess.

Recommendation: Include, because it's a one-script probe (CC ~15 min) whose answer shapes phase 4, and two of its calls (saving, file writing) already showed differences from After Effects today.

Pros / cons:
Include ✅ phase 4 is planned on facts ✅ cheap ❌ one more task in phase 0
Defer ✅ phase 0 is shorter ❌ phase 4's plan starts from a guess about rehearsal

Net: Include costs CC ~15 min (human ~2 h).

These options differ in kind (whole-candidate scope), so no completeness score.
Header: Fidelity check
Options:
A) Include in phase 0 (recommended)
New task before close-out: scripts/trial/fidelity.jsx calls open, walk, valueAtTime pre and post, keyTime, app.project.save(File), a one-frame render through the render queue, and a file write, and reports which work; the table and the verdict (rehearse the whole trial, or parsing only) go in the trial plan. Human ~2h / CC ~15min.
B) Defer to phase 4
Leave it out of phase 0; phase 4's plan runs the check when it writes the probes. No phase 0 work.

State: approved
Actual answer: A) Include in phase 0 (D7, 2026-12-06)
Accepted scope: new Task 8 before close-out: scripts/trial/fidelity.jsx calls open, walk, valueAtTime pre and post, keyTime, app.project.save(File), a one-frame render through the render queue and a file write, and reports which work; the table and the verdict (rehearse the whole trial, or parsing only) go in the trial plan.
History: none

### R7: How often the CLI's hash is checked
Finding: P1, INFORMATIONAL, 9/10, Task 1 Interfaces ("`string Locate()` (… calls `Verify`)"), Claude
Plan baseline: original proposal: every `Locate()` call hashes the binary
Runtime evidence: 245,058,896 bytes; `shasum -a 256` 0.55 s [measured]
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R7 hash frequency | every call, pending | once per test run (a static `Lazy` in `EffectCraftCli`; a mismatch is cached and rethrown to every caller) | every call, as planned |
| R1–R6 | approved (D2–D7) | unchanged | unchanged |

Question D8:
D8 — How often should the tests check the EffectCraft binary's hash? (Task 1)

ELI10: Before running EffectCraft, the tests check that the program file is exactly the pinned 0.26.0 release by hashing it. The file is 245 MB and hashing takes about half a second. As planned, that happens before every one of ~60 EffectCraft runs, so about 30 seconds of every test run is spent re-checking the same file.

Stakes: slower local runs, growing with every case added; no correctness difference, since the file can't change mid-run in practice.

Recommendation: A, because one check per run gives the same protection (the pin exists to catch a different binary between machines or upgrades, not mid-run) for a fraction of the time.

Pros / cons:
A ✅ ~30 s saved per run, more as the catalogue grows ❌ a binary swapped mid-run isn't caught until the next run
B ✅ re-checks every call ❌ ~30 s per run and growing

Net: A costs CC ~2 min.

Completeness: A 10/10, B 10/10 (same protection against the risk the pin targets).
Header: Hash check
Options:
A) Once per test run (recommended)
EffectCraftCli verifies the binary once per test process through a static Lazy; a mismatch is cached and thrown to every caller. Human ~15min / CC ~2min; no new risk.
B) Every call
Keep the plan: hash before every Locate(). No work; ~0.55 s per EffectCraft call.

State: approved
Actual answer: A) Once per test run (D8, 2026-12-06)
Accepted scope: EffectCraftCli verifies the binary once per test process through a static Lazy; a mismatch is cached and thrown to every caller.
History: none

### R8: Observations for item colour, markers and text styles
Finding: O1, High, Codex; verified: `SolidColor` is on `AepItem` (`AepItem.cs:139`); markers are on items and layers; the dump in Task 2 has comps, layers and properties only
Plan baseline: original proposal: the dump records compositions, layers and property values; the catalogue includes `SetSolidColor`, `AepMarker.SetComment` and `SetSourceText` with several styles
Runtime evidence: the existing style test changes "Hello" to "Help" and checks the `p` takes the last run's style (`SourceTextEditTests.cs:263`); nothing in the dump could see that
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R8 | as planned, pending | the dump adds `items` (id, name, type, solid colour, source path), composition and layer `markers` (time, duration, comment), and each text layer's `text` (string and style runs: start, length, font, size, fill); `ObservationKind` gains `ItemColor`, `MarkerComment`, `TextRuns`; the three cases use them | the three cases stay with no observation they can use | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D9:
D9 — What should the dump record so solid colours, marker comments and text styles can be checked? (Task 2, Task 4)

ELI10: The catalogue includes edits to a solid's colour, a marker's comment, and the styles of a multi-style text. The dump only records compositions, layers and property values, so it can't see any of those three. As planned, those cases would have nothing to compare, or would pass while the edit is broken.

Stakes: these are edits PrixRender-style templates use; the trial is the only chance to see After Effects read them, and the dump format is frozen once the trial starts.

Recommendation: A, because the three cases are already in scope and can't be checked otherwise, and adding them now means the trial captures them.

Pros / cons:
A ✅ every catalogued edit has something to observe ✅ the trial captures text styles ❌ CC ~30 min more in Task 2
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R8 outside
Options:
A) Dump items, markers, text runs (recommended)
Task 2's dump adds items (id, name, type, solid colour, source path), composition and layer markers (time, duration, comment) and each text layer's string and style runs (start, length, font, size, fill); ObservationKind gains ItemColor, MarkerComment and TextRuns, used by the SetSolidColor, SetComment and SetSourceText cases. Human ~1d / CC ~30min.
B) Keep as planned
No change: the three cases stay with no observation they can use.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Dump items, markers, text runs (D9, 2026-12-06)
Accepted scope: Task 2's dump adds items (id, name, type, solid colour, source path), composition and layer markers (time, duration, comment) and each text layer's string and style runs (start, length, font, size, fill); ObservationKind gains ItemColor, MarkerComment and TextRuns, used by the SetSolidColor, SetComment and SetSourceText cases.
History: none

### R9: Post-expression values in AepSharp's own read-back
Finding: O2, High, Codex; verified: "this library does not evaluate expressions" (`AepProperty.cs:67-69`)
Plan baseline: original proposal: `Observation.Mode` defaults to `Post`; every case runs through `SelfDump`; the sample test reads a constant Opacity
Runtime evidence: AepSharp can't produce a post-expression value; the sample test can't tell pre from post
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R9 | as planned, pending | `SelfDump` answers only `Pre` observations, and `Post` ones only when the property has no enabled expression; other `Post` observations are compared with host dumps only; a case with an expression on Opacity (`value * 0.5`) observes pre 100 and post 50 | self-checks keep comparing post-expression values AepSharp can't compute | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D10:
D10 — How should cases that look at a value after its expression be checked? (Task 2, Task 4)

ELI10: Expressions change a property's value when the file plays. After Effects can report the value with or without the expression; AepSharp only knows the value without it. As planned, every case defaults to the value after expressions, and AepSharp's own check pretends it can produce that. The sample test reads an Opacity with no expression, so it can't tell the two apart.

Stakes: an expression case could pass in AepSharp's self-check while being wrong, and the trial's expression evidence would never be tested.

Recommendation: A, because it makes each check ask only what that reader can answer, and the pre/post case proves the dump really separates the two.

Pros / cons:
A ✅ self-checks stop claiming what AepSharp can't know ✅ proves the dump's pre/post switch ❌ one more case
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R9 outside
Options:
A) Split pre and post (recommended)
SelfDump answers Pre observations, and Post ones only where the property has no enabled expression; other Post observations are compared with host dumps only. Task 2's sample test uses a case with an Opacity expression (value * 0.5) and asserts pre 100, post 50. Human ~2h / CC ~15min.
B) Keep as planned
No change: self-checks keep comparing post-expression values AepSharp can't compute.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Split pre and post (D10, 2026-12-06)
Accepted scope: SelfDump answers Pre observations, and Post ones only where the property has no enabled expression; other Post observations are compared with host dumps only. Task 2's sample test uses a case with an Opacity expression (value * 0.5) and asserts pre 100, post 50.
History: none

### R10: How narrowly a known disagreement matches
Finding: O3, High, Codex
Plan baseline: original proposal: an entry is a path regex with an optional file name, a reason and a measurement
Runtime evidence: the two seeded disagreements (mask id when saved down, spatial key flag bits) aren't fields the dump records, so as written they would match nothing or, broadened, hide real mismatches
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R10 | as planned, pending | an entry names the path pattern, the mismatch reason and the expected and actual values it explains; it suppresses only an exact match; an entry that matched nothing in a run fails the test; the two seeded items move to the trial plan's measurement list, since the dump can't observe them | entries keep matching by path pattern alone | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D11:
D11 — How exactly should a known disagreement have to match before it silences a mismatch? (Task 5)

ELI10: The whole-file check lists disagreements we already know about so they don't fail the run. As planned, an entry matches any mismatch whose path fits a pattern. One entry for a mask quirk could then hide a missing mask or a wrong opacity at the same path. The two disagreements we already know about aren't even things the dump records.

Stakes: a broad entry silently hides the regressions this check exists to find.

Recommendation: A, because an exception should explain one specific difference and prove it still occurs, and the two seeded items belong on the trial's measurement list instead.

Pros / cons:
A ✅ an entry can't hide unrelated failures ✅ stale entries surface ❌ entries take longer to write
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R10 outside
Options:
A) Exact match, fail unused (recommended)
A known disagreement names its path pattern, mismatch reason, and the expected and actual values it explains; it suppresses only an exact match, and an entry that matched nothing fails the test. The two seeded items (mask id on save-down, spatial key flag bits) move to the trial plan's measurement list. Human ~2h / CC ~15min.
B) Keep as planned
No change: entries keep matching by path pattern alone.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Exact match, fail unused (D11, 2026-12-06)
Accepted scope: A known disagreement names its path pattern, mismatch reason, and the expected and actual values it explains; it suppresses only an exact match, and an entry that matched nothing fails the test. The two seeded items (mask id on save-down, spatial key flag bits) move to the trial plan's measurement list.
History: none

### R11: Who defines the whole-file inventory
Finding: O4, High, Codex; verified: After Effects' own values for keyed mask paths sit in `CorpusTests.cs:186-196`
Plan baseline: original proposal: compare every value AepSharp reads with the dump
Runtime evidence: a reader regression that stops reading a property removes its comparisons
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R11 | as planned, pending | the comparison runs both ways: every value-bearing path in the dump must also be read by AepSharp (a miss is `missing-in-aepsharp`), so the host defines the inventory as well | only AepSharp's list drives the comparison | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D12:
D12 — Should the whole-file check also fail when AepSharp stops reading something the dump has? (Task 5)

ELI10: The whole-file check compares what AepSharp reads with what EffectCraft reads. As planned, it starts from AepSharp's list, so if AepSharp silently stops reading a property, that property simply drops out and the check still passes.

Stakes: the check that proves the unit mapping would miss exactly the regressions that hide data.

Recommendation: A, because checking both directions costs one loop and makes the dump, not the code under test, decide what must be covered.

Pros / cons:
A ✅ a reader regression can't shrink coverage ❌ the first run will list properties AepSharp doesn't model, each to triage
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R11 outside
Options:
A) Compare both ways (recommended)
CompareWholeFile also walks the dump: every value-bearing path it has must be read by AepSharp too, or it is a missing-in-aepsharp mismatch (triaged like the rest in Task 5 Step 3). Human ~2h / CC ~15min; first run adds triage.
B) Keep as planned
No change: only AepSharp's list drives the comparison.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Compare both ways (D12, 2026-12-06)
Accepted scope: CompareWholeFile also walks the dump: every value-bearing path it has must be read by AepSharp too, or it is a missing-in-aepsharp mismatch (triaged like the rest in Task 5 Step 3).
History: none

### R12: Unambiguous addresses
Finding: O5, High, Codex
Plan baseline: original proposal: compositions by name, layers by index, effects by `#index`, every other path by match names
Runtime evidence: two masks on one layer share `ADBE Mask Parade/ADBE Mask Atom/…`; nothing stops two compositions sharing a name
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R12 | as planned, pending | every child of a repeatable group (masks, effects, text animators, shape groups) is addressed by `#index`, as effects already are; a file whose composition names repeat is reported as unaddressable rather than compared | masks and compositions keep name-only addresses | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D13:
D13 — How should the dump address masks and compositions so each address means one thing? (Task 2)

ELI10: Each value in the dump has an address. Effects get a number (#1, #2), but masks don't: two masks on one layer would have the same address, so a check could read the first mask twice and miss an edit to the second. Two compositions with the same name have the same problem.

Stakes: an edit to the second of two masks, or in the second of two same-named comps, could pass unchecked.

Recommendation: A, because numbering every repeatable group the way effects already are is one rule, and refusing repeated comp names keeps addresses honest without inventing ids.

Pros / cons:
A ✅ every address resolves to one thing ✅ one rule for all repeatable groups ❌ a file with repeated comp names is skipped, not compared
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R12 outside
Options:
A) Index repeatable groups (recommended)
Every child of a repeatable group (masks, effects, text animators, shape groups) is addressed by #index, as effects already are; a file whose composition names repeat is reported as unaddressable instead of compared. Human ~2h / CC ~15min.
B) Keep as planned
No change: masks and compositions keep name-only addresses.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Index repeatable groups (D13, 2026-12-06)
Accepted scope: Every child of a repeatable group (masks, effects, text animators, shape groups) is addressed by #index, as effects already are; a file whose composition names repeat is reported as unaddressable instead of compared.
History: none

### R13: What counts as a new loss in the phase 3 check
Finding: O6, High, Codex
Plan baseline: approved (D3): ok only when the export's losses equal the import's by category and count
Runtime evidence: a removal can lower the count legitimately; a swap of one lost effect for another keeps the count
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R13 | ok only when the export's losses equal the import's by category and count, pending | compare loss details (the report's `details` strings) as multisets against an unedited round-trip of the same file (import then export with `allowLosses`); a removal op drops the details naming the removed object; any other difference fails | keep D3's category-and-count rule | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D14:
D14 — Should the phase 3 check compare loss details instead of counts? (Task 7; reopens D3's matching rule only)

ELI10: D3 decided the phase 3 check exports with losses allowed and fails on a new loss, judged by category and count. Counts can mislead: removing the one effect EffectCraft couldn't import lowers the count and fails a good export, and losing a different effect of the same kind keeps the count and passes a bad one. EffectCraft's report names each lost item, so we can compare names instead.

Stakes: a wrong verdict on what EffectCraft can make decides which phase 3 features get the weaker fallback.

Recommendation: A, because comparing named details against an unedited round-trip measures exactly what the edit added, and keeps D3's approach.

Pros / cons:
A ✅ right verdict for removals and same-kind swaps ❌ slightly more script logic
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R13 outside
Options:
A) Compare loss details (recommended)
Keep D3's allowLosses export, but compare the report's details strings as multisets against an unedited import-then-export of the same file; a removal op drops the details naming the removed object; any other difference fails. Human ~1h / CC ~10min.
B) Keep as planned
No change: keep D3's category-and-count rule.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Compare loss details (D14, 2026-12-06)
Accepted scope: Keep D3's allowLosses export, but compare the report's details strings as multisets against an unedited import-then-export of the same file; a removal op drops the details naming the removed object; any other difference fails.
History: none

### R14: Archived results without the corpus
Finding: O9, Medium, Codex; verified: `CorpusFile` skips when `AEPSHARP_CORPUS` is unset (`TestSupport.cs:16-21`); CI sets it (`ci.yml:31-38`)
Plan baseline: approved (D4): ArchivedResultStillMatches needs the corpus and compares SelfDump with the archived dump
Runtime evidence: without the corpus, nothing checks the archive at all; CI always has the corpus
Comparison grid:

| Choice | Current | A Apply | B Keep | C Investigate | D Defer |
|---|---|---|---|---|---|
| R14 | ArchivedResultStillMatches needs the corpus and compares SelfDump with the archived dump, pending | add `ArchivedResultMatchesItsCase`, run with no corpus: `CompareCase(c, a.Dump)` checks the archived host reading against the case's expectations; D4's corpus-backed test stays | only the corpus-backed test checks archives | no change; before Task 2 starts, a bounded check (≤30 min) of the finding against EffectCraft, then this question again | this proposal stays unresolved; the plan proceeds unchanged |
| R1–R7 | approved (D2–D8) | unchanged | unchanged | unchanged | unchanged |
| Other R8–R14 | pending | pending | pending | pending | pending |

Question D15:
D15 — Should an archived result also be checked against its case when the corpus isn't available? (Task 6)

ELI10: D4's archive test needs the corpus to rerun the edit. Without it (a fresh clone with no corpus fetched), nothing checks the archives at all, not even whether After Effects' reading still matches what the case expects. CI always has the corpus, so this only affects local runs.

Stakes: small: CI keeps checking; a local run without the corpus checks nothing about the archive.

Recommendation: A, because the extra check is three lines and catches a catalogue change that contradicts After Effects' recorded reading on any machine.

Pros / cons:
A ✅ a catalogue edit that contradicts After Effects fails everywhere ❌ one more test
B ✅ no work ❌ the gap stays
C ✅ more evidence first ❌ delays the answer
D ✅ unblocks the plan ❌ leaves the item open as an unresolved decision

Net: A is the complete fix; the others leave the gap.

Completeness: A 10/10, B 5/10, C 5/10, D 5/10.
Header: R14 outside
Options:
A) Add the no-corpus check (recommended)
Add ArchivedResultMatchesItsCase, which needs no corpus: CompareCase(c, archived dump) checks the archived host reading against the case's expectations. D4's corpus-backed test stays. Human ~30min / CC ~5min.
B) Keep as planned
No change: only the corpus-backed test checks archives.
C) Investigate first
No change now; spend at most 30 minutes checking the finding against EffectCraft before Task 2, then ask again.
D) Defer this change
Leave this proposal unresolved; the plan proceeds unchanged and the item is listed as an unresolved decision.

State: approved
Actual answer: A) Add the no-corpus check (D15, 2026-12-06)
Accepted scope: Add ArchivedResultMatchesItsCase, which needs no corpus: CompareCase(c, archived dump) checks the archived host reading against the case's expectations. D4's corpus-backed test stays.
History: none

### TODOS.md updates

None proposed: the repo has no `TODOS.md`, and every finding was settled in this plan or lies in a later phase's
existing task (trial plan T3–T7).

Approval readiness: PASS — R1 (D2), R2 (D3, rule revised by D14), R3 (D4), R4 (D5), R5 (D6), R6 (D7), R7 (D8),
R8 (D9), R9 (D10), R10 (D11), R11 (D12), R12 (D13), R13 (D14), R14 (D15); structure D1; A1, the five Section 3
proofs and O7, O8, O10 as required proof of approved contracts.

### Reality rows

Premise table (unverified=1):

| Premise | Claim | Receipt | Verdict |
|---|---|---|---|
| CLI version | `effectcraft-cli --version` prints `effectcraft-cli 0.26.0` | probe this review | true |
| Mac hash | `294e2c18…f75b` | `shasum -a 256 ~/.local/bin/effectcraft-cli` | true |
| Windows CLI | the portable zip holds `effectcraft-cli.exe`, `1d65bc19…d511` | release asset, hashed | true |
| Script import | `app.run("file.importAep", {allowLosses})` loads `.aep`; `importFile` refuses lossy files | probes 5–6 | true |
| Script output | `writeLn` reaches stdout; file writes refused | probe 4 | true |
| Key times | `keyTime` returns composition time | probe on keyframes.aep 982 | true |
| Lossy corpus | 2 of 16 files lose on import; layers kept | dry-run per file; text.aep listing | true |
| Strict export | refuses after a lossy import | probe 7 | true |
| After Effects JSON | ExtendScript has no `JSON` | not checkable without After Effects | unverified (handled by R1) |
| No expression evaluation | AepSharp doesn't evaluate expressions | `src/AepSharp/AepProperty.cs:67-69` | true |

- REALITY: premise-table pass 10 premises, 1 unverified (After Effects' JSON, covered by R1's test) docs/designs/2026-12-06-trial-phase-0-plan.md:470
- REALITY: already-done pass no trial files on origin/main since 2026-12-01; only TestSupport.cs history (#43, #50) test/AepSharp.Tests/TestSupport.cs:1
- REALITY: surface-check pass `script`, `commands`, `exec`, `--version`, `file.importAep` and `file.exportAep` params checked against `effectcraft-cli --help` and `commands --json` docs/designs/2026-12-06-trial-phase-0-plan.md:25
- REALITY: binding-decisions pass trial plan D1–D9 honoured; the spec's "release binary on both machines" restored by F7 docs/designs/after-effects-trial-readiness.md:1
- REALITY: numbers pass 0.11 s per script run [measured] docs/designs/2026-12-06-trial-phase-0-plan.md:510
- REALITY: numbers pass 16 corpus files, 2 lossy [measured] docs/designs/2026-12-06-trial-phase-0-plan.md:511
- REALITY: numbers pass 0.55 s per hash of a 245 MB binary [measured] docs/designs/2026-12-06-trial-phase-0-plan.md:608-609
- REALITY: numbers pass effort figures [estimated] docs/designs/2026-12-06-trial-phase-0-plan.md:442
- REALITY: deferred-asks pass no linked issue docs/designs/after-effects-trial-readiness.md:1
- REALITY: pr-count pass one PR (no ship-policy; Task 9 opens it) docs/designs/2026-12-06-trial-phase-0-plan.md:442

### NOT in scope

- D8's After Effects twins and the three trap cases: built with their features in phases 1 and 3; phase 0 provides
  the fields.
- The Windows re-proof script (trial plan T3) and the phase 4 driver and pack (T4, T5): later phases.
- The two seeded disagreements (mask id on save-down, spatial key flag bits): trial measurements, since the dump
  can't observe them (R10).

### What already exists

- `TestSupport.CorpusFile`/`CorpusFolder` (skip-or-fail pattern) — reused for `AEPSHARP_EFFECTCRAFT`.
- `scripts/fetch-corpus.ps1` (pinned corpus) — reused as the pin's model.
- `RifxDump` (internal RIFX tree) — reused by `RifxStructure.Diff` (R5).
- `AepLayer.ToLayerTime`/`ToCompositionTime` — the one time formula (R4).
- `Reopen`, `Saved` test helpers — used by the catalogue and archive tests.

### Flow

```
TrialCase.Edit ─► AepProject.Save(temp) ─► effectcraft-cli script (header + dump.jsx) ─► TRIALDUMP line
      │                                                                                     │
      └─► Reopen ─► SelfDump (UnitMap, Pre only) ─┐                               TrialDump.ParseOutput
                                                   ├─► CompareCase / CompareDumps ◄────────┘
archive/<host>/<case>.json ───────────────────────┘          │
                                                             ▼
                                       Suppress(known disagreements: exact, unused fails)
```

### Failure modes

| Path | Realistic failure | Covered by | Visible? |
|---|---|---|---|
| CLI run | script hangs | 120 s kill, `RunScriptTimesOutAHungScript` | clear error |
| CLI run | wrong binary on one machine | `Verify` once per run | clear error |
| Dump | After Effects lacks `JSON` | own writer, `DumpNeedsNoBuiltInJson` | prevented |
| Dump | Windows path in header | `HeaderCarriesAWindowsPathIntact` | prevented |
| Comparison | path missing from dump | "absent" mismatch | clear error |
| Comparison | reader stops reading a property | both-ways walk (R11) | clear error |
| Known list | entry hides a regression | exact match (R10) | clear error |
| Archive | writer bytes change | hash note, comparison continues (R3) | warning |
| Phase 3 check | unrelated import loss | baseline round-trip (R13) | clear verdict |

Critical gaps: 0.

### Worktree parallelization strategy

| Step | Modules touched | Depends on |
|---|---|---|
| Tasks 1–2 (pin, runner, dump) | test/Trial, scripts/trial | — |
| Task 3 (unit map) | test/Trial | — |
| Tasks 4–6 (catalogue, comparisons, archive) | test/Trial, scripts/trial | 1–3 |
| Task 7 (phase 3 check, structure diff) | test/Trial, scripts/trial | 1–2 |
| Task 8 (fidelity) | scripts/trial, docs | 1–2 |
| Task 9 (close) | docs | all |

Lane A: 1–2 → 4–6. Lane B: 3 (joins A at 4). After 1–2, Lane C: 7 → 8. Execution: Lane A and B together, then
C beside 4–6, then 9. Conflict flag: `test/AepSharp.Tests/AepSharp.Tests.csproj` (Task 1 only) and the trial plan
doc (Tasks 7, 8, 9) — sequence the doc edits.

## Implementation Tasks
Synthesized from this review's findings. Each task derives from a specific finding above. Run with Claude Code or
Codex; checkbox as you ship.

- [ ] **T1 (P1, human: ~4d / CC: ~3h)** — phase 0 — Build the pin, runner, dump, unit map, catalogue, comparisons and archive (Tasks 1–6, amended)
  - Surfaced by: trial plan T1; this review F1, F3, F4, F7, A1, P1, O1–O5, O7–O9 (R1, R3, R4, R7–R12, R14)
  - Files: test/AepSharp.Tests/Trial/, scripts/trial/, test/AepSharp.Tests/AepSharp.Tests.csproj
  - Verify: `dotnet test --filter Category=EffectCraft` (the trial tests share the `AepSharp.Tests` namespace, so a namespace filter matches none) with AEPSHARP_CORPUS and AEPSHARP_EFFECTCRAFT set
- [ ] **T2 (P1, human: ~1.5d / CC: ~45min)** — phase 0 — Check what EffectCraft can make for phase 3, with the structure diff (Task 7)
  - Surfaced by: trial plan T2; this review F2, F5, O6, O10 (R2, R5, R13)
  - Files: scripts/trial/phase3-capability.jsx, test/AepSharp.Tests/Trial/RifxStructure.cs, docs/designs/after-effects-trial-readiness.md
  - Verify: `dotnet test --filter Category=EffectCraft`; result table in the trial plan
- [ ] **T3 (P1, human: ~2h / CC: ~15min)** — phase 0 — Check which trial probe calls EffectCraft supports (Task 8)
  - Surfaced by: F6 (R6, D7)
  - Files: scripts/trial/fidelity.jsx, test/AepSharp.Tests/Trial/FidelityTests.cs, docs/designs/after-effects-trial-readiness.md
  - Verify: FidelityReportCoversEveryCall; verdict recorded in the trial plan
- [ ] **T4–T8** — carried unchanged from the trial plan's review: Windows re-proof script, driver script, pack media
  and trap cases, Node 24+ and the release CLI on both machines, the day-1 checklist.

### Unresolved decisions

None.

### Completion summary

- Step 0: Scope Challenge — scope accepted as-is (D1: original arrangement); 6 findings, all resolved (D2–D7)
- Reality rows: 7/7 applicable rows emitted, 1 unverified premise (handled by R1's test)
- Architecture Review: 1 issue found
- Code Quality Review: 0 issues found
- Test Review: diagram produced, 5 gaps identified (all closed)
- Performance Review: 1 issue found
- NOT in scope: written
- What already exists: written
- TODOS.md updates: 0 items proposed to user
- Failure modes: 0 critical gaps flagged
- Unresolved decisions: 0 in this review
- Outside voice: Codex (`gpt-6.2-astra`), completed, 10 findings; 3 applied as corrections, 7 resolved (D9–D15)
- Parallelization: 3 lanes, 2 parallel / 1 sequential
- Lake Score: 14/14 = answers picking a 10/10 option / answers scored for Completeness

### Suppressed findings

None below confidence 5.

## GSTACK REVIEW REPORT

| Review | Trigger | Why | Runs | Status | Findings |
|--------|---------|-----|------|--------|----------|
| CEO Review | `/plan-ceo-review` | Scope & strategy | 0 | — | — |
| Outside Review | Codex `gpt-6.2-astra` (automatic in `/plan-eng-review`) | Independent 2nd opinion | 1 | completed | 10 findings: 3 corrections, 7 decided (D9–D15) |
| Eng Review | `/plan-eng-review` | Architecture & tests (required) | 2 | ISSUES OPEN | 7 issues, 0 critical gaps |
| Design Review | `/plan-design-review` | UI/UX gaps | 0 | — | — |
| DX Review | `/plan-devex-review` | Developer experience gaps | 0 | — | — |

- **OUTSIDE COVERAGE:** Codex, plan-review phase, completed (`OUTSIDE_STATUS: completed provider=codex host=claude`), 10 findings, all resolved. The trial plan's earlier review had Codex unavailable and a native fallback.
- **CROSS-MODEL:** Claude found F1–F6 and P1; Codex found O1–O10. They overlap on loss handling (F2 and O6, settled by D3 then D14) and on archive checks (F3 and O9, D4 then D15); the other Codex findings were new.
- **VERDICT:** no review CLEAR; ENG has issues open as mapped work (T1–T3), all decided — eng review required

NO UNRESOLVED DECISIONS
