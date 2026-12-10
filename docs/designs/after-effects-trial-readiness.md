# After Effects trial readiness

Status: plan, eng-reviewed 2026-12-06 (decisions D1–D9 below). Written 2026-12-06 at `main` b509a4f.

## Goal

Adobe gives one free After Effects trial per Adobe ID, and it lasts **7 days**. Adobe's own trial pages say 7 days;
one 2026 review says 14, but Adobe's pages are the authority. Unless it's cancelled, the trial turns into a paid
membership. There is no second trial.

Those 7 days are the only time we'll have the one oracle AepSharp has never had. Every day of the trial should go to
**asking After Effects questions and fixing what it answers**. None of it should go to building what could have been
built beforehand. So, before the trial starts:

1. **Everything we want After Effects to judge is already built:** the edits on `main`, footage replacement, adding and
   removing things, and the remaining key and text gaps.
2. **Everything has already passed every check we can run without After Effects:** byte-for-byte round trips against
   the corpus and the 128 private templates, plus EffectCraft reading the edits back. EffectCraft's AEP code was
   checked against After Effects by its authors, so it's the best stand-in we have. When the trial finds a bug, it
   should be one only After Effects could have found, and we should already know where to look.
3. **The trial is scripted.** A test pack of edited files, plus ExtendScript probes that open them, dump values,
   render frames and save copies, so a day of the trial is a batch run and a diff, not an afternoon of clicking.
4. **The trial's results outlive it.** Every file After Effects saves, and every value it reports, becomes a fixture or
   an expected value in the repo, so fixes can continue after the trial ends.

## Where things stand

- **Editing on `main`:** rename; `SetValue` on transform, effect, mask, Orientation (static), and Levels and
  Hue/Saturation values; key value and time edits; adding and removing linear keys; layer references; Source Text;
  marker comments; expressions; the video switch; solid colours; mask properties; and range checks. See
  `docs/editing.md`.
- **Verification so far:** byte-for-byte round trips (corpus plus the 128 private templates, counts only), and
  EffectCraft reading edits back. **The EffectCraft read-back was done by hand on Windows** (`C:\src\effectcraft`,
  `crates/aep`); nothing in this repo runs it, and CI only fetches the corpus.
- **EffectCraft on this Mac:** the app (kept current by Artcraft) and the CLI (`~/.local/bin/effectcraft-cli`, which
  the EffectCraft MCP server runs and Artcraft doesn't update) are both 0.26.0 as of 2026-12-06. The CLI reads `.aep`
  directly: `effectcraft-cli info file.aep --json` prints the composition and its layers, and `exec file.import`
  reports what it read and which After Effects version saved the file. `effectcraft-cli script FILE.jsx` runs
  JavaScript with an After Effects-style object model. The 0.20.0 CLI it replaced refused `.aep`.
- **Never opened in After Effects:** no file AepSharp has saved. The open questions are listed in the vault note
  *Capabilities and Gaps*, § "Correctness questions only After Effects can settle".

## Both machines

The trial runs on both the Mac and Windows. Forum answers (not an official Adobe page) say one Adobe ID can be
signed in on two computers but used on one at a time, and that trial status on a second machine can be unreliable.
**Check this on the first day**, and don't depend on running both at the same time.

Both are worth having for one reason above all: footage paths. A swapped footage file's path is stored in the alias
data, and a file saved on Windows has to open on the Mac and the other way round. Every other probe runs on whichever
machine is free.

## Phases

Each feature in phases 1–3 is its own PR, and each gets its own plan and eng review before it's built (the standing
method). Every one of those PRs also re-proves what already works (D6): the full suite green with the corpus and the
private set; every corpus and private file opened and saved unedited gives the same bytes; the EffectCraft comparison
over every existing case stays clean; and a changed reading is allowed only when it is listed in CHANGELOG's upgrade
table. One script runs the whole re-proof on the Windows machine: it fails if the private set's manifest doesn't
match (so a missing folder can't pass, as it can today at `TestSupport.cs:36`), opens and saves every file through
`AepProject.Open` and `Save` (not only the RIFX reader and writer), and writes the counts and the commit into the
PR. This document fixes the order, the gates, and what "ready" means. It doesn't design the features.

### Phase 0: The checks that run without After Effects

Everything after this depends on it, so it comes first.

- **One case catalogue, one dump script, one comparison** (D1). These are built here and reused unchanged by the
  trial in phase 4:
  - **The case catalogue** (C#): each case names a source file, the edit, and the values the edit should produce,
    and states exactly what it observes: the property, the time basis, the sample time, the value before or after
    expressions, and the tolerance (D8). Every edit feature adds its cases here, and the trial pack is generated from
    it, so there is one list. High-risk edits (footage swaps, Orientation keys, every phase 3 change) also carry an
    "After Effects makes it" twin and an unedited save, so a file After Effects refuses still leaves evidence. Three
    trap cases are named up front: a sequence swap that changes prefix, start number and length (checked on the
    first and last frames); removing the first of two identical effects under a published Essential Graphics control
    (checked through a precomp); and a swap to a different-sized source followed by an Anchor Point edit without
    reopening the project.
  - **The dump script** (`.jsx`, After Effects' object model): walks every item, layer, property, value, key and
    expression and writes JSON. It runs in EffectCraft today (`effectcraft-cli script`, which loads an `.aep` with
    `app.project.importFile(new ImportOptions(new File(path)))`; `app.open` refuses `.aep`, and `importFile`
    returns null where After Effects returns the item) and in After Effects during the trial (`app.open`). Only
    the opening differs.
  - **The comparison** (an AepSharp test category): reads a folder of dumps from either program and checks each
    case's expected values. It skips without `AEPSHARP_EFFECTCRAFT`, as the corpus tests skip without
    `AEPSHARP_CORPUS` (`TestSupport.cs:26-27`).
    It converts between AepSharp's stored units and the script model's units before comparing: AepSharp reports
    stored values (`docs/editing.md:35-38`; a mask opacity of 0.5 is 50%, an effect point is a fraction of the
    layer size), and After Effects' object model, which EffectCraft copies, reports the panel's units. Without the
    mapping, trial day 1 opens on a flood of false mismatches. The mapping is proved against EffectCraft before the
    trial by a whole-file mode of the same comparison: every value AepSharp reads from an unchanged corpus file is
    compared with the dump, and the result is clean apart from a written list of known disagreements (the two
    already known between AepSharp and EffectCraft among them), each of which becomes a trial measurement (D1).
  - **Archived results:** dumps saved from After Effects are compared from the files alone, unconditionally, with no
    EffectCraft needed, so the trial's evidence keeps testing after the trial ends (goal 4). The EffectCraft pin
    applies only when making new EffectCraft dumps.
  - **EffectCraft can do what phase 3 needs:** before phase 3 starts, phase 0 checks that EffectCraft can make and
    export each phase 3 change (add or remove a marker, key, mask, effect, layer, composition). One it can't do is
    built against the corpus's own records instead, as the key tests already do (D2's strict gate depends on it).
  - **The pin:** EffectCraft CLI 0.26.0, the same on both machines, recorded the way `fetch-corpus.ps1` records
    the corpus. The comparison refuses to run when `effectcraft-cli --version` doesn't match the pin, so the two
    machines can't drift apart silently. The pin is the release binary's SHA-256 as well as its version, because a
    source build on Windows can report 0.26.0 and still differ; both machines use the 0.26.0 release binary.
- **EffectCraft's writer as a reference for structure.** For edits that add records (phase 3), EffectCraft can make
  the same change and export it. We don't compare byte for byte with its output (its exporter isn't After Effects).
  We compare chunk layout and record contents, and every difference gets explained.
- **Check how closely `effectcraft-cli script` matches ExtendScript** for the rest of what the trial probes use
  (`valueAtTime`, saving, rendering a frame). Walking a project is already confirmed. If it's close, phase 4 rehearses
  the whole trial against it. If not, the probes get rehearsed only on their parsing logic.

**Gate:** the read-back check runs on both machines, and it passes over every edit already on `main`, replacing the
hand-run checks behind #45–#54.

**Status (2026-12-06):** met on the Mac. With the corpus and the pinned CLI, 988 tests pass and 7 skip; without
them, 674 pass and 321 skip. Windows, with the pinned CLI, the corpus and the private set: not yet run.

#### Phase 0 results (2026-12-06, EffectCraft CLI 0.26.0, macOS)

**Phase 3 changes EffectCraft can make and export** (`Phase3CapabilityTests`): the change is made through the object
model, exported with losses allowed, and its losses must match an unedited export's. AepSharp then opens the export
and has to see the change.

| Op | Result |
|---|---|
| add-marker, remove-marker | exported |
| add-hold-key-checkbox, add-hold-key-popup | **built against the corpus's own records**: EffectCraft doesn't write keys on a popup, checkbox, angle or integer slider, only the first key's value |
| remove-key | exported |
| add-mask, remove-mask | exported |
| add-effect, add-repeat-effect, remove-effect | exported |
| add-solid-layer, add-null-layer, add-text-layer, add-footage-layer, remove-layer | exported |
| add-composition, remove-composition | exported |

**The exporter's structure baseline** (`EffectCraftsExportOfAnUneditedFile`): an unedited `masks.aep` and EffectCraft's
import-then-export of it differ in 603 chunks. The largest groups are footage options it doesn't write
(`fvdv`, `fiop`, `ftts`, `foac`, `fiac`, `fipc` and `fifl`, 68 each), `LIST:Ewst` (24), `LIST:FEE` (20), `LIST:Item` (19) and
`LIST:SLay` (12). It adds `LIST:Sfdr` and `sfdt`. Phase 3 explains its own differences against this baseline, not
against zero.

**The catalogue** (`CatalogueTests`): 35 cases cover the edits on `main`. AepSharp reads all of them back, and
EffectCraft reads 33. The other two are known disagreements: Levels' parameter numbering (EffectCraft drops the
histogram, `-0002`, and renumbers) and text style runs (EffectCraft has no `characterRange`).

**Whole files** (`WholeFileTests`): the first run found 12,867 mismatches. Defaults the file leaves out, which
EffectCraft fills in, are now accepted when they equal After Effects' default (`AfterEffectsDefaults`). That leaves
4,879, each listed exactly in `scripts/trial/effectcraft-baseline.txt` and explained by a group in
`known-disagreements.json`. The baseline also lists, once per file, each effect EffectCraft imports without
rendering (9 lines, `host-loss`). The run also found AepSharp's unit rules for shape and text-animator colours and for
seven effect percentages.

**Measurement list** (what only After Effects can settle; the pack's probes cover each):

- `measure/levels-match-names`, `measure/effect-parameter-match-names`: effect parameter match names and values,
  colour alpha included
- `measure/text-runs-after-source-edit`: each character's style after a source text edit
- `measure/text-selectors-and-etx`: selector properties, and the character a Shift+Return break reads as
- `measure/appears-in-reflections`, `measure/material-shadow-defaults`: the Appears in Reflections switch, and
  the Casts Shadows and Accepts Shadows defaults
- `measure/time-remap-off`: Time Remap's value with remapping off
- `measure/camera-light-transform`, `measure/light-options`: which transform properties cameras and lights have, and
  the light options
- `measure/match-names-text-shape-styles`, `measure/shape-properties`: match names EffectCraft makes up, and shape
  properties it lacks
- `measure/mask-id-save-down`, `measure/spatial-flag-bits`: the two disagreements known before phase 0, which the
  dump doesn't record
- `measure/text-unnamed-keys`: what character keys 68, 20, 27, 38, 87 and 88 and paragraph keys 24, 26, 32 and 34
  do (20, 27, 38, 87, 88, 26 and 32 change only in the private set; `KnownReadGaps.cs` gives each one's probable
  name). Set each in a saved file, open
  it, and record what the Character and Paragraph panels and `textDocument` show (the corpus changes them only by
  byte edits or a reset, and the private set's values can't leave the work machine)
- `measure/item-comment`: an item saved with a comment (and a layer, if After Effects offers one), so the reader of
  `cmta` is checked against After Effects' own bytes
- `measure/layer-groups`: one saved file with a 3D layer with Casts Shadows on, a plane with curvature, and a layer
  with audio levels at −6 dB, so those groups are read at values other than their defaults

**The probes' calls in EffectCraft's script model** (`FidelityTests`, on `keyframes.aep`):

| Call | Result |
|---|---|
| open (`app.open(new File(path))`) | fails: "not a text project file"; EffectCraft opens an `.aep` only through `app.run("file.importAep")` |
| walk | works |
| `valueAtTime` after expressions | works (wiggle on Opacity: 102.17) |
| `valueAtTime` before expressions | works (100) |
| `keyTime` | works (composition time) |
| save (`app.project.save`) | works |
| render a frame (render queue) | works: the frame is written as `<name>_00000.png`, a numbered sequence's first frame |
| write a file | fails: blocked unless the app's preference allows scripts to write files (the CLI has no switch for it) |

**Verdict: rehearse the probes' parsing only.** The rule needs open to work, and After Effects' open fails here.
Everything else the rule needs works with the host-specific open that `dump.jsx` already uses (walk, both
`valueAtTime` modes, `keyTime`, save). So phase 4 could still rehearse the whole run with that one call swapped, but
not writing result files, which the runner needs. Results come back on standard output instead.

**Library gaps found** (AepSharp work, not disagreements): now kept in `test/AepSharp.Tests/KnownReadGaps.cs`, which
`ReaderCompletenessTests` holds true against the files: a root group or a changing text key that is neither read nor
listed fails it. Camera and light options and the shape items first listed here read today.

### Phase 1: Footage replacement

The top gap, and the one a consumer is most likely to need: replace a footage item's file, and point a layer at a
different item. It writes the alias data (its JSON path), which differs by platform. That's what both machines
check.

**Gate:** round trips on every footage item of the corpus and the private set, EffectCraft reading the new file, and
probe files for a still, a sequence, a video, a Photoshop layer, and a path from the other platform.

**PR 1a (stills; plan `docs/designs/2026-12-06-footage-replacement-plan.md`):** `AepItem.ReplaceSource` and
`AepLayer.SetSource`. Each still the corpus stores is described and written back as After Effects wrote it, with the
exemptions the plan rules. EffectCraft reads each catalogue case back with its new file, size and layer source
(`footage/replace-still`, `footage/replace-movie-with-still`, `layer/set-source`). Because the file's date is left
unstored, After Effects reads the image again, so this is a consistency check, not proof that After Effects agrees.
Measurements it adds:

- `measure/replace-anchor`: whether After Effects keeps a replaced layer's anchor at the same fraction of its source
- `measure/replace-aspect`: whether After Effects reads an effect point's stored aspect after a source change
- `measure/stamp-zero`: whether After Effects re-reads an unstamped still on open and takes its own size
- `measure/server-name`: whether an empty `server_name` on a drive path changes anything
- `measure/replaced-footage-opens`: each replaced kind opens found, at the probed size, on both machines, and with a
  path written on the other platform

### Phase 2: The remaining key and text gaps

In this order (cheapest to verify first):

1. **Time remap on and off.**
2. **Orientation keys:** add, remove, move and set. Their values are in the `otst` list, apart from their key
   records.
3. **Path keys:** add a mask or shape path key.
4. **Text styles:** superscript, baseline shift, stroke on and off, stroke width. `AepTextRun` reads them all
   (reader completeness, PR A), so this is an edit feature.

**Gate:** as phase 1, with EffectCraft's read-back per feature.

### Phase 3: Adding and removing things

The biggest piece, and the riskiest, because it writes records AepSharp has never written. Ordered from the smallest
change to a file to the largest:

1. **Markers** (composition and layer).
2. **Keys of the kinds that can't be added today** (hold keys on checkboxes and popups are untested; see the gaps
   note).
3. **Masks.**
4. **Effects**, including the shared-definition list (`EfdG`) that repeat instances borrow from.
5. **Layers** (solid, null, text, footage), including ids, indexes, and anything that refers to a layer by index.
6. **Compositions and items**, including the folder tree.

Each adds its own records, and removing one has to leave nothing pointing at it: a track matte, a parent or a layer
parameter. Expressions that name it are reported, not rewritten.

**Gate:** per item, the EffectCraft read-back passes, and the structure compared with EffectCraft's export of the
same change differs only where we can say why.

### Phase 4: The trial pack

Built and rehearsed while phases 1–3 are under way, finished when they are.

- **The pack:** generated from phase 0's case catalogue (D1): one edited file per case, from the corpus and from
  files we make, with the catalogue's expected values and, where it matters, a frame to render. It carries its own
  media (D5): generated stills, a short numbered sequence, a short video and a layered Photoshop file in a `media/`
  folder beside the case files, copied to both machines under one pack root. Footage cases point inside it, and
  cross-platform cases store the other system's path to the same file. The private templates stay out of the pack. They get their own Windows-only pass in
  After Effects (D9, below).
- **The probes (ExtendScript):**
  - **Open:** open each file and record any warning or error dialog text (`app.beginSuppressDialogs` plus the error
    report).
  - **Dump:** phase 0's dump script, unchanged apart from opening the file with `app.open`, plus expression errors
    (D1).
  - **Render:** render named frames to PNG for the cases that need eyes.
  - **Save:** save each file from After Effects and compare its records with ours and with After Effects' own
    reference for the same change, structurally and record by record. After Effects re-saves the whole project in
    its own version, so a raw byte diff would be mostly noise.
  - **Make references:** have After Effects make each phase 3 change itself (add a marker, a mask, an effect, a
    layer...) and save it. These become the fixtures that phase 3 was missing.
  - **Measure:** answer the open questions with numbers: eased Orientation, automatic spatial tangents after a key
    edit, the two points where AepSharp and EffectCraft disagree, keyed checkboxes and popups, non-ASCII names.
    Three more come from reviewing phase 0's scripts, and only After Effects can settle them:
    - `measure/render-template`: `fidelity.jsx`'s render probe names its file `.png` but keeps the output module's
      default template, which in After Effects is a movie format. Find the PNG sequence template on each machine
      (names are localised), apply it, and check that the frame written is a PNG.
    - `measure/hidden-property-reads`: whether reading a hidden property's value (Layer Styles with none applied,
      Geometry Options under the classic renderer) throws. If it does, `dump.jsx` records each one as a host error;
      the dump then needs to tell hidden from failed.
    - `measure/negative-stretch-key-order`: on a layer stretched -100%, whether `keyTime(1)` is the earliest key in
      composition time or in layer time. The comparison keeps layer-time order, which EffectCraft matches.
- **The runner** (D4): one driver script (`.jsx`) that runs the probes on one case, writes its results and a done
  marker, and can also loop the pack. A done marker is keyed on the generated input's hash, the probe version, the
  After Effects build and the platform, so a regenerated case after a fix runs again. The case is recorded as active
  before it is opened; one that crashed After Effects twice is skipped and reported. A crash loses one case.
  Through the MCP, the agent sends one case per call and times each call out from outside After Effects, which a
  loop inside a blocked After Effects can't do; the loop is for the File > Scripts fallback. The
  agent runs it through [mcp-aftereffects](https://github.com/kumoproductions/mcp-aftereffects) in an After
  Effects already open on each machine (eval mode, `AE_MCP_ENABLE_EVAL=1`), using its `project.open` (no
  missing-files popup), frame render, save, dialog handling, and worker copies (`instance.start`) to run cases side
  by side. If the MCP misbehaves, the same script runs from File > Scripts > Run Script File. The command line
  (`afterfx -r`, `DoScriptFile`) isn't used: Adobe community reports cold-launch crashes, an exit code that is
  always 1, second copies, and `DoScriptFile` failing in AE 2024.
- **The comparison:** phase 0's comparison, pointed at the trial's results folder (D1). For the trial it also
  orders mismatches by how many cases share the same cause.

**Gate:** the pack runs end to end against EffectCraft (if phase 0 found it can run the probes), or the probes'
output parsing is tested on hand-made results (if it can't).

## Ready to start the trial when

- Phases 0–3 are merged, each feature with its EffectCraft check passing on both machines.
- The trial pack is generated from `main` and rehearsed (phase 4's gate).
- The trial runbook below is written down, with the cancellation date in the calendar before the trial starts.
- Node 24 or newer is installed on both machines, for mcp-aftereffects (D4; this Mac has 22.8).
- Nothing left on the list of things to build can wait for After Effects. If something can't be tested without
  After Effects, it's in the pack as a measurement, not a build.

## The trial week

- **Day 1:** sign in on both machines, and confirm the trial state on both. On each: turn on Preferences >
  Scripting & Expressions > "Allow Scripts to Write Files and Access Network", connect mcp-aftereffects (on the Mac,
  allow Automation and Accessibility for the terminal), and run one case through it before the batch. Save one file
  from the trial's After Effects and check that AepSharp and EffectCraft read it, since every reference depends on
  that. Run the whole pack once on each machine.
  Commit the raw results (minus anything from private templates) on a branch. This alone settles most of the preview
  status.
- **Day 1–2:** run the "make references" and "measure" probes. These are the results that can't be got any other
  way, so they come before the fixing starts.
- **Days 2–5:** fix in order of the comparison report, each fix with a test built from the trial's results. Rerun the
  affected cases after each fix.
- **Day 6:** rerun the whole pack on both machines against the fixed `main`.
- **Day 1 and day 6, Windows only (D9):** edit each private template with the catalogue edits that apply to it
  (Source Text, solid colour, expressions, mask values, footage swap), then open, dump and compare it in After
  Effects. Results stay on that machine; only counts and case names leave it.
- **Day 7:** take whatever measurements or references are still missing, then cancel the trial.

Anything still broken after the trial is fixed against the saved references and measurements, which stay in the repo.

## Risks

- **Scope.** Phases 1–3 together are most of the gaps list. Each PR gets its own plan, so the order holds even if
  phase 3 runs long. The trial waits for all of phase 3 (D2): nothing in it is built during the trial.
- **The probes are ExtendScript we've never run.** Phase 4's rehearsal is the only defence. If EffectCraft can't run
  them, budget day 1 for probe fixes.
- **Second-machine licensing** is from forum answers, not Adobe. Plan the week so it works on one machine.
- **What counts as private.** Results from the private templates stay on the Windows machine; only counts leave it,
  as now.
- **EffectCraft is a stand-in, not the oracle.** Where it and AepSharp disagree, the trial decides, and the case goes
  into the pack as a measurement.

---

## Engineering review (2026-12-06)

Target: this plan, `docs/designs/after-effects-trial-readiness.md` (the plan above is the original, unchanged at the
start of the review). Reviewer: `/plan-eng-review`, gstack `fedbb82`.

### Reality rows

| Premise | Claim | Receipt | Verdict |
|---|---|---|---|
| Trial length | 7 days, one per Adobe ID | Adobe trial pages and FAQ (web, 2026-12-06) | true [measured: adobe.com] |
| Two machines | one ID signs in on two computers | Adobe community forum answers only | unverified |
| EffectCraft reads `.aep` | the 0.26.0 CLI imports an `.aep` | `effectcraft-cli info Layer-01.aep --json`; `exec file.import` report | true [measured: probe] |
| EffectCraft runs AE-style scripts on an `.aep` | `script` walks comps, layers, `transform.position`, `.value`, `.numKeys`, `.expression` | `effectcraft-cli script probe3.jsx` printed comp 01, 17 layers, positions | true [measured: probe]; `app.open` refuses `.aep` ("not a text project file"), `importFile` works but returns null where AE returns the item |
| Command-line runner | `afterfx -r` (Windows), `DoScriptFile` (Mac) | Adobe community threads: cold-launch crashes, exit code always 1, second instance, DoScriptFile broken in AE 2024 | finding (see F2) |
| Test counts | 842 with corpus and private set, 625 without | checkpoint 20261206-130151 | [re-measure before gate] |
| Optional-tool skip pattern exists | env var plus `Skip.If` | `test/AepSharp.Tests/TestSupport.cs:26-27` | true |
| Private set | 128 templates, Windows only | vault note *Capabilities and Gaps* | true [cited] |

`unverified=1`

REALITY: premise-table finding 1 unverified claim (two-machine trial), runner claim corrected by F2 docs/designs/after-effects-trial-readiness.md:43
REALITY: already-done pass nothing on origin/main since 2026-12-06 touches docs/designs/ (git log) docs/designs/after-effects-trial-readiness.md:1
REALITY: surface-check finding `effectcraft-cli props` takes a composition, not a file; `app.open` refuses `.aep`; plan's Phase 0 names `props`/`get` as the read-back docs/designs/after-effects-trial-readiness.md:62
REALITY: binding-decisions pass gstack-decision-search returned none; standing method (plan, eng review per PR) honoured docs/designs/after-effects-trial-readiness.md:55
REALITY: numbers finding test counts cited, not re-measured; effort for phases 1-3 has no estimate docs/designs/after-effects-trial-readiness.md:28
REALITY: deferred-asks pass no linked issue; every scope item the user chose (existing edits, footage, add/remove, key gaps) is a phase docs/designs/after-effects-trial-readiness.md:53
REALITY: pr-count pass one PR per feature, about 13 PRs (phase 0, 1, four in phase 2, six in phase 3, phase 4); no ship-policy.json docs/designs/after-effects-trial-readiness.md:55

### Scope challenge

**What already solves each piece.**
- The read-back: `effectcraft-cli script` with `app.project.importFile(new ImportOptions(new File(path)))` loads an
  `.aep` into an After Effects-style object model. No Rust harness or `props`/`get` parsing is needed, and the same
  dump script can run in After Effects.
- Optional tools in tests: `TestSupport.cs:26-27` skips on a missing `AEPSHARP_CORPUS`; an `AEPSHARP_EFFECTCRAFT`
  variable can do the same.
- Pinning: `scripts/fetch-corpus.ps1` records a commit and hashes; the CLI pin follows it.

**Complexity.** About 13 PRs [estimated]. Phase 0: 3-4 files, 1-2 new classes. Phases 1-3: 2-5 files per feature,
30-50 in all. Phase 4: about 10 files (generator, five or six probe scripts, a runner per machine, the comparison).
Over 8 files and 2 new classes, so the complexity gate applies.

**Feature cuts proposed:** none. The user chose all four scope items, the trial starts when ready (no date to protect),
and the library goal is the thorough version.

**Scope record.** feature answers: no cuts proposed (user's scope answer, 2026-12-06: existing edits, footage
replacement, add/remove, remaining key gaps); structure: A, Smaller arrangement (D1, 2026-12-06); accepted scope: all
phases as planned, with one case catalogue, one dump script and one comparison built in phase 0 and reused by phase 4;
pending remedies: F1, F2, F3. Scope Challenge result: scope accepted as-is (smaller arrangement, no reduction).

### Scope Challenge findings

1. `[CRITICAL] (confidence: 9/10) docs/designs/after-effects-trial-readiness.md:157` — the ready gate says "Phases 0–3
   are merged", while the Risks section (line 180) says "When phase 3 isn't finished, its unfinished items go into the
   pack as 'make references' probes". Two different gates for the same moment. (F1)
2. `[CRITICAL] (confidence: 7/10) docs/designs/after-effects-trial-readiness.md:147` — the runner depends on launching
   After Effects from the command line. Adobe community reports: `-r` crashes on a cold launch (AE 2024, Windows),
   `AfterFX.exe` always exits 1, a command can open a second copy instead of using the running one, and
   `DoScriptFile` failed in AE 2024 on the Mac. Scripts that write files also need After Effects' scripting
   preference that lets them write files and use the network (from After Effects' documentation as I know it, not
   checked here). (F2)
3. `[INFORMATIONAL] (confidence: 8/10) docs/designs/after-effects-trial-readiness.md:49` — the pack doesn't say where
   its media lives. Footage cases (phase 1), and corpus files whose footage isn't on disk, open with missing-footage
   warnings, and a footage swap needs real files at a known path on each machine. (F3)
4. `[INFORMATIONAL] (confidence: 9/10) docs/designs/after-effects-trial-readiness.md:62` — factual correction, no
   behaviour change: `effectcraft-cli props` takes a composition, not a file, so the read-back is the dump script.
   Applied with D1.

## Decision ledger

### F1: The ready gate for phase 3
Finding: 1, CRITICAL, 9/10, docs/designs/after-effects-trial-readiness.md:157 and :180, plan-eng-review
Plan baseline: original proposal: ready when phases 0–3 are merged (line 157); Risks allows unfinished phase 3 items
to go in as reference probes (line 180). Nothing approved.
Runtime evidence: none (plan text).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| F1 phase 3 at trial start | contradictory (157 vs 180) | every phase 3 item built and EffectCraft-checked; line 180's escape hatch removed | each phase 3 item either built and checked, or, if a stated blocker needs After Effects' own file first, in the pack as a "make references" probe; line 157 says so |
| D1 structure | Smaller arrangement (approved, D1) | unchanged | unchanged |
| F2 runner | pending | pending | pending |
| F3 pack media | pending | pending | pending |

Question D2:
D2 — What does "ready" mean for phase 3 (adding and removing things)? (AepSharp, docs/designs/after-effects-trial-readiness.md:157 and :180)

ELI10: The plan contradicts itself. One line says the trial starts only when all of phase 3 is merged. Another says unfinished phase 3 items can go into the trial as "have After Effects make this so we can copy it" probes. Your goal was to build everything that can be built before the trial, so the question is whether anything in phase 3 is allowed to wait.

Recommendation: A, strict, because that's your stated goal: every phase 3 item can be built from EffectCraft's writer and the corpus without After Effects, so none of it has to wait, and trial days go to checking rather than building.

Pros / cons:
✅ A: the trial checks finished work only; fixes are precise.
❌ A: if one item (say compositions) turns out to need After Effects' own bytes to get right, the trial start waits on it.
✅ B: a genuinely stuck item can't hold the trial hostage.
❌ B: an item built during the trial costs trial days, the exact thing the plan exists to prevent; "stuck" needs a stated blocker to stop it becoming an easy out.

Net: same scope either way; the choice is whether a blocked phase 3 item delays the trial or moves into it.
Header: Phase 3 gate
Options:
A) Strict: all built (recommended)
Every phase 3 item is built and EffectCraft-checked before the trial starts; the Risks escape hatch is removed. Effort: none extra now; may delay the start if one item stalls.
B) Built, or blocked probe
Each phase 3 item is either built and checked, or, with a written blocker that needs After Effects' own file, goes in as a "make references" probe. Effort: none extra now; risk of building during the trial.

State: approved
Actual answer: A) Strict: all built (recommended), D2, 2026-12-06
Accepted scope: every phase 3 item is built and EffectCraft-checked before the trial starts; the Risks section's
escape hatch is removed; the ready gate ("Phases 0–3 are merged") stays as written. A stalled item delays the start.
History: none

### F2: How the trial probes are run
Finding: 2, CRITICAL, 7/10, docs/designs/after-effects-trial-readiness.md:147, plan-eng-review
Plan baseline: original proposal: one command per machine (`afterfx -r` on Windows, `osascript` with `DoScriptFile`
on the Mac) runs every probe over the pack. Nothing approved.
Runtime evidence: unknown (no After Effects here). Adobe community reports: `-r` crashes on a cold launch (AE 2024,
Windows); `AfterFX.exe` always exits 1; a command can start a second copy; `DoScriptFile` failed in AE 2024 on the Mac.
`kumoproductions/mcp-aftereffects` (MIT, AE 2024–2026, Windows and macOS, Node 24+, last push 2026-10-23; README and
docs/TOOLS.md read 2026-12-06): drives a running After Effects through a file mailbox served by a startup script;
tools for project info, save, JSON export, PNG frame render; arbitrary ExtendScript with `AE_MCP_ENABLE_EVAL=1`;
detects and dismisses dialogs; `project.open` suppresses the missing-files warning; `instance.start` runs extra
After Effects copies on project copies. Its README confirms the "Allow Scripts to Write Files and Access Network"
preference is required, and on macOS the Automation (and, for dialogs, Accessibility) permissions. It cannot be
tried before the trial: it needs After Effects.
Comparison grid:

| Choice | Current | A | B | C |
|---|---|---|---|---|
| F2 how probes run | one command-line launch per machine | mcp-aftereffects drives an open After Effects on each machine and runs our driver script through its eval, with `project.open`, frame render, save and worker copies; the same driver script also runs from File > Scripts > Run Script File if the MCP fails on day 1; Node 24+ installed on both machines before the trial (this Mac has 22.8); the day-1 checklist sets the file-writing preference and the macOS Automation and Accessibility permissions | one driver script run inside an open After Effects from File > Scripts > Run Script File; loops the pack, writes results and done markers, resumes after a crash; same day-1 preference | command-line launch, one per case, results read from files rather than exit codes |
| Driver script resumes from done markers | none | yes | yes | n/a |
| D1 structure | Smaller arrangement (approved, D1) | unchanged | unchanged | unchanged |
| D2 phase 3 gate | strict (approved, D2) | unchanged | unchanged | unchanged |
| F3 pack media | pending | pending | pending | pending |

Question D4:
D4 — How should the trial probes run inside After Effects, now that mcp-aftereffects is an option? (AepSharp, docs/designs/after-effects-trial-readiness.md:147)

ELI10: You asked whether an After Effects MCP server could do this. It can: kumoproductions/mcp-aftereffects lets me drive an After Effects that's already open on each machine. It runs our own scripts, opens files without the "missing files" popup, renders frames, saves, clears stuck dialogs, and can even start extra After Effects copies to run cases side by side. So the trial becomes "you open After Effects, I run the pack and fix things". The one catch: we can't try it until the trial starts, because it needs After Effects. So the plan keeps the plain in-app driver script as a fallback, and since it's the same script, a fallback costs nothing to prepare.

Recommendation: A, because it removes the command-line problems, handles the dialogs that would otherwise stall a batch, and lets the trial run in parallel, while the in-app fallback covers the risk that it misbehaves on day 1.

Pros / cons:
✅ A: an agent can run, watch and rerun the pack all week; stuck dialogs get cleared; worker copies speed up the batch; fallback is the same script.
❌ A: a third-party tool on the critical path that can't be rehearsed; needs Node 24+ (this Mac has 22.8) and macOS permissions; eval mode runs arbitrary scripts (local, opt-in).
✅ B: no extra dependency.
❌ B: every batch is started by hand, and a hidden dialog stalls it until someone notices.
❌ C: keeps all the reported command-line failure modes.

Net: A uses the MCP for speed and B as its safety net, for the same preparation work.
Header: Probe runner
Options:
A) MCP, in-app fallback (recommended)
mcp-aftereffects drives an open After Effects on each machine and runs our driver script; the same script runs from File > Scripts if the MCP fails. Before the trial: Node 24+ on both machines (this Mac has 22.8). Day-1 checklist: file-writing preference, macOS Automation and Accessibility. Effort: install on day 1 (minutes); low risk thanks to the fallback.
B) In-app driver only
One driver script run by hand from File > Scripts in an open After Effects; loops the pack, resumes after a crash. Effort: same; batches are started by hand and dialogs need a person.
C) Command-line launch per case
Keep the planned command-line launches, reading results from files. Effort: same; the reported crash and second-copy risks remain.

State: approved
Actual answer: A) MCP, in-app fallback (recommended), D4, 2026-12-06
Accepted scope: mcp-aftereffects drives an open After Effects on each machine and runs our driver script through its
eval, using `project.open`, frame render, save and worker copies; the same driver script runs from File > Scripts >
Run Script File as the fallback; the driver writes results and done markers and resumes after a crash; Node 24+ on
both machines before the trial; day-1 checklist sets the file-writing preference and the macOS Automation and
Accessibility permissions.
History: D3 (2026-12-06) offered A) In-app driver script and B) Command-line launch per case; the user answered "check to
see if we can use something like kumoproductions/mcp-aftereffects". The record was reopened with that evidence as D4.

### F3: Where the pack's media lives
Finding: 3, INFORMATIONAL, 8/10, docs/designs/after-effects-trial-readiness.md:49, plan-eng-review
Plan baseline: original proposal: phase 1's gate lists probe files for a still, a sequence, a video, a Photoshop layer
and a path from the other platform; the plan doesn't say where those files live. Nothing approved.
Runtime evidence: mcp-aftereffects' `project.open` suppresses the missing-files warning (README), so missing media no
longer stalls a batch (D4), but a footage swap to a file that isn't there can't show whether After Effects finds and
renders it.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| F3 pack media | unspecified | the pack carries its own media (small generated stills, a short numbered sequence, a short video, a layered Photoshop file) in a `media/` folder beside the case files, copied to both machines under one pack root; footage cases point inside it, and cross-platform cases deliberately store the other system's path to the same file; the pack's media is checked by rendering a frame | no media: footage cases are checked only by what After Effects reads back (the path, the item's name and size), with the missing-files warning suppressed |
| D1 structure | Smaller arrangement (approved, D1) | unchanged | unchanged |
| D2 phase 3 gate | strict (approved, D2) | unchanged | unchanged |
| D4 runner | MCP with in-app fallback (approved, D4) | unchanged | unchanged |

Question D5:
D5 — Where does the trial pack's media (images, video, Photoshop files) come from? (AepSharp, docs/designs/after-effects-trial-readiness.md:49)

ELI10: Footage replacement can only be checked properly if the new file is really there: After Effects then shows whether it found the file, how big it thinks it is, and what it renders. The plan never said where those files live. We can generate a small set (a few stills, a short numbered sequence, a short video, a layered Photoshop file), keep them in the pack, and copy them to both machines, with some cases saving the other machine's path on purpose to test that.

Recommendation: A, because phase 1 is the feature a consumer needs most and a swap that's never rendered isn't really verified; the files are small and generated once.

Pros / cons:
✅ A: footage swaps are rendered and seen on both machines; cross-platform paths are tested against a real file.
❌ A: a little more pack-building work and a media folder to copy to each machine.
✅ B: nothing extra to build.
❌ B: a swapped file is never seen to load or render, so the most-needed feature gets the weakest check.

Net: small generated media buys a real render check for footage replacement.
Header: Pack media
Options:
A) Pack ships media (recommended)
Generated stills, sequence, video and layered Photoshop file in the pack's media folder, copied to both machines; footage cases point inside it; cross-platform cases store the other system's path; checked by rendering a frame. Effort: small; low risk.
B) No media
Footage cases are checked only by what After Effects reads back (path, name, size), with missing-files warnings suppressed. Effort: none; footage swaps never rendered.

State: approved
Actual answer: A) Pack ships media (recommended), D5, 2026-12-06
Accepted scope: the pack carries generated media (stills, a short numbered sequence, a short video, a layered
Photoshop file) in a `media/` folder beside the case files, copied to both machines under one pack root; footage
cases point inside it; cross-platform cases store the other system's path to the same file; footage cases are
checked by rendering a frame.
History: none

### F6: Regression contract for phases 1–3
Finding: 6, CRITICAL, 8/10, docs/designs/after-effects-trial-readiness.md (phase 1, 2 and 3 gates), plan-eng-review
Plan baseline: original proposal: each phase gate checks the new feature (its round trips, EffectCraft read-back, and
for phase 3 a structure comparison). Nothing says existing behaviour must be re-proved. Nothing approved.
Runtime evidence: existing protection is the test suite (842 tests with corpus and private set, 625 without, cited,
not re-measured) and the save path writes everything not edited back byte for byte (`docs/editing.md`). Phase 3 adds
and removes records, which shifts ids, indexes and list lengths that every existing read and edit depends on.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| F6 regression proof per PR in phases 1–3 | new-feature checks only | every PR also: the full suite green with corpus and private set; every corpus and private file opened and saved unedited gives the same bytes; the EffectCraft comparison over every existing case stays clean; a changed reading is allowed only when listed in CHANGELOG's upgrade table | new-feature checks only, as planned |
| D1, D2, D4, D5 | approved | unchanged | unchanged |

Question D6:
D6 — What must every phase 1–3 PR prove about the features that already work? (AepSharp, docs/designs/after-effects-trial-readiness.md, phase gates)

ELI10: Each new feature changes how AepSharp writes files. Adding and removing layers or effects especially shifts things every existing edit relies on (ids, positions in lists). The phase gates only check the new feature. If something old breaks quietly, the trial finds it, which wastes trial time on a bug we could have caught for free. The proposal: every PR also re-runs the whole safety net. That means all tests with the corpus and private templates, every file saved unedited coming back byte for byte, and the EffectCraft comparison over every earlier case. Any intended change in what AepSharp reads has to be listed in the changelog's upgrade table.

Recommendation: A, because it's the plan's own principle (the trial should only find what only After Effects can find), and the checks already exist, so it costs little more than running them on the Windows machine for each PR.

Pros / cons:
✅ A: old features can't break quietly between now and the trial; intended reading changes are documented as they happen.
❌ A: each PR needs a run on the Windows machine with the private set (minutes, not hours).
✅ B: slightly faster PRs.
❌ B: a phase 3 change could break an older edit unnoticed until the trial.

Net: A re-runs checks that already exist, for every PR.
Header: Regression gate
Options:
A) Full safety net per PR (recommended)
Every phase 1–3 PR: full suite green with corpus and private set; unedited open-and-save byte for byte on every file; EffectCraft comparison clean over every existing case; reading changes only if listed in CHANGELOG's upgrade table. Effort: one Windows run per PR; low risk.
B) New-feature checks only
Keep the gates as written. Effort: none extra; old features can break unnoticed until the trial.

State: approved
Actual answer: A) Full safety net per PR (recommended), D6, 2026-12-06
Accepted scope: every phase 1–3 PR proves: the full suite green with corpus and private set; every corpus and private
file opened and saved unedited gives the same bytes; the EffectCraft comparison over every existing case stays
clean; a changed reading only when listed in CHANGELOG's upgrade table.
History: none

### Outside voice

Codex (gpt-6.2-astra) completed a review but failed gstack's output check (no overall Recommendation line), so it is
not counted as outside coverage; its findings are kept as evidence. The native fallback (Claude Plan subagent)
completed within the five-minute limit with `VERDICT: FINDINGS`: (1) High, the trial isn't the only After Effects
access, so D2 may delay feedback and phase 3 is built blind; (2) High, the MCP can't be rehearsed; (3) Medium, "every
unchanged corpus file compares clean" can't be met without a whole-file comparison and a known-disagreement list;
(4) Medium, After Effects re-saves in its own version, so its saves can't be compared byte for byte; (5) Medium, the
`--version` pin is weak against a Windows source build; (6) Medium, the D6 re-proof is manual; (7) Low, the private
templates get no After Effects run; (8) Low, the trial version's saves must be readable by AepSharp and EffectCraft.
Codex added: After Effects-made counterparts for high-risk cases; each case names its time basis, sample time,
pre- or post-expression value and tolerance; D6 can pass with no private templates (`TestSupport.cs:36`); stale
sequence metadata on a footage swap (`AepItem.cs:465`); an Essential Graphics control silently redirected by a removal
(`AepEssentialProperty.cs:42`); a chained swap-then-edit case; done markers keyed on the input, probe, build and
platform, with repeated crashers skipped; per-case timeouts from outside After Effects; and archived After Effects
results compared without EffectCraft.

### F7: Is the free trial the only window?
Finding: outside voice 1 (Claude subagent), High, 8/10, docs/designs/after-effects-trial-readiness.md (Goal: "There is
no second trial"), reviewer: native fallback
Plan baseline: the plan treats the 7-day trial as the only After Effects access; D2 (approved) starts the trial only
after all of phase 3 is built.
Runtime evidence: Adobe help pages (2026): most plans are refunded in full when cancelled within 14 days of the
first purchase; a no-commitment monthly plan can be cancelled any time (about US$34.49/month per a third-party tracker;
the US price isn't confirmed on Adobe's page); the annual plan billed monthly is US$22.99/month with a cancellation fee
after 14 days. The free trial is one per person.
Comparison grid:

| Choice | Current | A | B | C | D |
|---|---|---|---|---|---|
| F7 when After Effects is used | one 7-day trial after all of phase 3 (D2) | two windows: the free trial early, as soon as phases 0–1 and the pack are ready, to capture After Effects-made references and measurements for phases 2–3 and check what's built; later a paid month (cancellable, about US$35) to check phases 2–3 once built against those references | one window, as approved in D2 | confirm the US monthly price and refund terms first (one look at Adobe's US plans page), then ask again; D2 stays as is meanwhile | leave this open; D2 stays as is |
| D2 phase 3 gate | strict (approved) | reopened: phase 3 is built after the early window, against its references; the paid month is gated strictly as D2 was | unchanged | unchanged | unchanged |
| D1, D4, D5, D6 | approved | unchanged | unchanged | unchanged | unchanged |

Question D7:
D7 — Should After Effects be used in two windows instead of one? (AepSharp, docs/designs/after-effects-trial-readiness.md, Goal and D2)

ELI10: The plan assumes the free 7 days are the only After Effects time we'll ever get, so it waits until everything is built. But Adobe sells After Effects month to month (about $35, cancel any time), so the free week isn't the only chance, just the free one. That opens a different order. Use the free week early, once footage replacement and the test kit are ready, to have After Effects make the reference files that phase 3 (adding layers, effects, masks...) needs, measure the open questions, and check what's built. Then build phase 3 against real After Effects files instead of guessing from EffectCraft, and buy one month at the end to check it. Phase 3 is where building blind is riskiest, so this is where real references help most.

Recommendation: A, because phase 3 writes records AepSharp has never written, and having After Effects' own versions before building them turns guesswork into copying; a month of After Effects costs far less than rebuilding phase 3 after the trial shows it's wrong.

Pros / cons:
✅ A: phase 3 is built from After Effects' own files; open questions (eased Orientation, tangents) are measured before the features that depend on them; feedback comes months sooner.
❌ A: costs about one month of After Effects (about $35); the final check is paid, not free; two runbooks instead of one.
✅ B: no cost; one concentrated week.
❌ B: phase 3 is built blind against EffectCraft for months, and the free week then has to find and fix its mistakes.
C/D: decide later; nothing changes now.

Net: A trades about $35 for real references before the riskiest building.
Header: Two windows
Options:
A) Apply: two windows (recommended)
Free trial early (after phases 0–1 and the pack): capture After Effects references and measurements for phases 2–3, check what's built. Then build phases 2–3 against them, and check them in one paid, cancellable month. Reopens D2 (phase 3 no longer gates the free trial; it gates the paid month).
B) Keep: one free window
Keep D2: one free 7-day trial after everything, including phase 3, is built.
C) Investigate first
Confirm Adobe's US monthly price and refund terms, then decide; D2 stays approved meanwhile.
D) Defer this change
Leave the question open; D2 stays approved.

State: approved
Actual answer: B) Keep: one free window, D7, 2026-12-06
Accepted scope: none (no change): one free 7-day trial after everything is built; D2 stands.
History: none

Applied without a question, as necessary work for approved decisions (outside voice): whole-file comparison with a
known-disagreement list and an EffectCraft capability check before phase 3 (D1, D2); archived After Effects results
compared without EffectCraft (goal 4); the pin by release binary hash (D1's pin); the D6 re-proof script that checks
the private manifest and uses `AepProject.Open`/`Save` (D6); the Save probe as a structural comparison (factual);
done markers keyed on input, probe, build and platform, crashers skipped, one case per MCP call with an outside
timeout (D4); a day-1 check that the trial version's saves are readable (D4). Outside voice 2 (MCP can't be rehearsed)
is already covered by day 1's "run one case through it before the batch".

### F8: How deep the case catalogue goes
Finding: outside voice (Codex, not credited; Claude subagent 7), High, 7/10, docs/designs/after-effects-trial-readiness.md
(phase 0 catalogue, phases 1 and 3), reviewers: Codex, native fallback
Plan baseline: D1 (approved): each case names a source file, the edit and expected values. Nothing more specified.
Runtime evidence: `AepItem.cs:465` (sequence data kept apart from the alias path), `AepEssentialProperty.cs:42`
(Essential Graphics controls address a layer id and an indexed property path), `AepProject.cs:214` (source-dependent
values derived at parse), `CorpusTests.cs:45` (After Effects measurements for stretched and reversed layers), per Codex;
not re-read in this review.
Comparison grid:

| Choice | Current | A | B | C | D |
|---|---|---|---|---|---|
| F8 catalogue depth | source, edit, expected values | add: (1) each case states what it observes: property, time basis, sample time, before or after expressions, tolerance; (2) for high-risk edits (footage swaps, Orientation keys, every phase 3 change) the pack also asks After Effects to make the same change on the untouched source and save it, plus an unedited save, so a file After Effects refuses still leaves evidence; (3) named cases: a sequence swap that changes prefix, start number and length, checked on first and last frames; removing the first of two identical effects under a published Essential Graphics control, checked through a precomp; a footage swap to a different size followed by an Anchor Point edit without reopening | as D1 | read the three source spots Codex cites, then ask again | leave open |
| D1, D2, D4, D5, D6, D7 | approved | unchanged | unchanged | unchanged | unchanged |

Question D8:
D8 — Should the case catalogue go deeper than "file, edit, expected values"? (AepSharp, docs/designs/after-effects-trial-readiness.md, phase 0 catalogue)

ELI10: The second reviewers found ways a test can pass while the feature is wrong, or fail without telling us why. A value can be read at the wrong time or before an expression changes it, so each case should say exactly what it looks at. A file After Effects refuses to open leaves us nothing, so for the risky edits After Effects should also make the same change itself. Then there are three specific traps. Swapping an image sequence can keep the old frame numbering. Removing an effect can quietly move an Essential Graphics control onto the wrong slider. And editing right after a footage swap, without reopening, can use the old size. Each gets a named case.

Recommendation: A, because each item is a way a green test would lie to us, and they cost cases, not features; catching them in the catalogue is free, catching them after the trial isn't.

Pros / cons:
✅ A: green means right; a refused file still teaches us something; three known traps are covered.
❌ A: more catalogue work in phase 0, and more probes per case in the trial week.
✅ B: smaller catalogue.
❌ B: those traps can pass both EffectCraft and the trial unnoticed.
C/D: decide later.

Net: A adds cases and probes, no features.
Header: Case depth
Options:
A) Apply: deeper cases (recommended)
Cases state what they observe (property, time basis, sample time, pre/post expression, tolerance); After Effects makes its own version of each high-risk edit plus an unedited save; three named trap cases (sequence swap, Essential Graphics after removal, swap then Anchor Point edit). Effort: more cases in phase 0; low risk.
B) Keep: as in D1
Cases name the file, edit and expected values only.
C) Investigate first
Read the three source spots Codex cites (AepItem.cs:465, AepEssentialProperty.cs:42, AepProject.cs:214), then ask again.
D) Defer this change
Leave the depth question open.

State: approved
Actual answer: A) Apply: deeper cases (recommended), D8, 2026-12-06
Accepted scope: each case states what it observes (property, time basis, sample time, before or after expressions,
tolerance); for high-risk edits (footage swaps, Orientation keys, every phase 3 change) the pack also has After Effects
make the same change on the untouched source and save it, plus an unedited save; three named trap cases: a sequence
swap changing prefix, start number and length (first and last frames), removing the first of two identical effects
under a published Essential Graphics control (checked through a precomp), and a swap to a different size followed by
an Anchor Point edit without reopening.
History: none

### F9: The private templates in the trial
Finding: outside voice 7 (Claude subagent), Low, 7/10, docs/designs/after-effects-trial-readiness.md (phase 4: "They're
tested on the Windows machine only"), reviewer: native fallback
Plan baseline: the private templates stay out of the pack; the trial week never runs them in After Effects.
Runtime evidence: the private set is on the Windows machine; only counts leave it (vault note, current practice).
Comparison grid:

| Choice | Current | A | B | C | D |
|---|---|---|---|---|---|
| F9 private templates in After Effects | none | a Windows-only pass on day 1 and day 6: each private template edited by the catalogue's edits that apply to it (Source Text, solid colour, expressions, mask values, footage swap), opened, dumped and compared in After Effects; results stay on the Windows machine and only counts and case names leave it | none, as planned | decide after day 1 | leave open |
| D1–D8 | approved | unchanged | unchanged | unchanged | unchanged |

Question D9:
D9 — Should the 128 private templates get an After Effects run during the trial? (AepSharp, docs/designs/after-effects-trial-readiness.md, phase 4)

ELI10: The private templates are the real ad templates the library exists for, but the plan only ever runs them through AepSharp and EffectCraft, never through After Effects. The proposal: on the Windows machine, on day 1 and day 6, apply the edits that matter for them (text, colours, expressions, masks, footage) and have After Effects open and check them. Nothing about the templates leaves that machine, only counts ("124 of 128 opened and matched") and which kind of edit failed.

Recommendation: A, because those templates are what the production pipeline actually edits, so an After Effects pass over them is the best evidence the library works where it matters, and the counts-only rule keeps them private.

Pros / cons:
✅ A: real templates checked by the real program; failures show up on the files that matter.
❌ A: two longer batches on the Windows machine; a failure there has to be fixed from counts and the Windows machine alone.
✅ B: simpler trial week.
❌ B: the templates the library is for are never opened in After Effects after editing.

Net: A adds two Windows batches for evidence on the real templates.
Header: Private set
Options:
A) Apply: Windows pass (recommended)
Day 1 and day 6 on Windows: edit each private template with the relevant catalogue edits, open, dump and compare in After Effects; only counts and case names leave the machine. Effort: two batches; low risk.
B) Keep: no private pass
The private templates stay out of the trial week.
C) Investigate first
Decide after day 1, once the pack's run time is known.
D) Defer this change
Leave it open.

State: approved
Actual answer: A) Apply: Windows pass (recommended), D9, 2026-12-06
Accepted scope: on day 1 and day 6, on the Windows machine, each private template is edited with the catalogue's
edits that apply to it (Source Text, solid colour, expressions, mask values, footage swap), opened, dumped and compared
in After Effects; results stay on that machine; only counts and case names leave it.
History: none

Approval readiness: PASS. Checked: D1 (structure: Smaller arrangement), D2 (phase 3 gate: strict), D4 (runner: MCP with
in-app fallback; D3 superseded), D5 (pack media), D6 (regression safety net), D7 (one free window, no change), D8
(deeper cases), D9 (private Windows pass). Applied as necessary work for those answers: unit mapping and whole-file
comparison (D1), archived results compared without EffectCraft (goal 4), pin by binary hash (D1), D6 re-proof script
(D6), Save probe wording (factual), done-marker keying and per-case dispatch (D4), day-1 readability check (D4).

### NOT in scope

- **A second, paid After Effects window:** considered in D7 and declined; the plan keeps one free trial.
- **Designing each feature:** each phase 1–3 feature gets its own plan and eng review before it's built.
- **A release:** #45–#54 and the new work stay under Unreleased; a release is chosen separately.
- **Expression checking, layer styles, large effect data (Curves, Mesh Warp):** not part of the trial scope the user
  chose; still listed in the gaps note.

### What already exists

- `effectcraft-cli` 0.26.0 `script`: an After Effects-style object model that loads `.aep` via `importFile` (reused as
  the EffectCraft dump; no Rust harness).
- `TestSupport.cs:26-27`: env-var skip for optional inputs (reused for `AEPSHARP_EFFECTCRAFT`).
- `scripts/fetch-corpus.ps1`: commit-and-hash pinning (reused for the CLI pin).
- Corpus record reconstruction in the key tests (`KeyframeAddTests.cs`, per Codex): reused when EffectCraft can't
  make a phase 3 change.
- `kumoproductions/mcp-aftereffects`: the trial's runner (D4), not rebuilt.

### Failure modes

| Path | Realistic failure | Covered by | Visible? |
|---|---|---|---|
| EffectCraft dump | CLI differs between machines | version and binary-hash check refuses to run | yes, error |
| Comparison | unit mismatch floods false failures | unit mapping, proved by whole-file mode on unchanged corpus | yes |
| Comparison | known AepSharp/EffectCraft disagreement blocks the gate | written known-disagreement list, each a trial measurement | yes |
| MCP runner | After Effects blocked on a dialog | `project.open`, dialog dismissal, outside per-case timeout | yes |
| MCP runner | MCP fails to set up on day 1 | File > Scripts fallback with the same driver | yes |
| Driver | crash mid-batch, or one file crashes every time | done markers keyed on input/probe/build/platform; active-case record; skip after two crashes | yes, reported |
| D6 | private set missing, suite still green | re-proof script fails on manifest mismatch | yes, error |
| Footage swap | stale sequence numbering | D8 trap case on first and last frames | yes |
| Phase 3 removal | Essential Graphics control silently retargeted | D8 trap case through a precomp | yes |

Critical gaps (no test, no handling, silent): 0.

### Worktree parallelization strategy

| Step | Modules touched | Depends on |
|------|----------------|------------|
| Phase 0 catalogue, dump, comparison | test/AepSharp.Tests, scripts/ | — |
| Phases 1–3 features | src/AepSharp, test/AepSharp.Tests, docs/ | Phase 0 |
| Phase 4 driver, probes, pack media | scripts/ (trial), test tooling | Phase 0 |

Lane A: phase 0 → phase 1 → phase 2 → phase 3 (shared `src/AepSharp` writer: sequential).
Lane B: phase 4 tooling (independent of the writer) after phase 0.
Execution order: phase 0 first. Then launch A and B together; B's rehearsal needs each A feature as it lands.
Conflict flags: both lanes add cases to the catalogue in `test/AepSharp.Tests`; merge catalogue changes in small PRs.

## Implementation Tasks
Synthesized from this review's findings. Each task derives from a specific finding above. Run with Claude Code or
Codex; checkbox as you ship. Effort assumes tests ~50x, features ~30x, scaffolding ~100x human ÷ CC.

- [ ] **T1 (P1, human: ~3d / CC: ~2h)** — phase 0 — Build the case catalogue, dump script and comparison
  - Surfaced by: D1, D8, Architecture (unit mapping), outside voice 3 and Codex (archived results)
  - Files: test/AepSharp.Tests (catalogue, comparison category), scripts/ (dump .jsx, pin record)
  - Verify: `dotnet test` with `AEPSHARP_EFFECTCRAFT` set; whole-file mode clean on unchanged corpus apart from the known-disagreement list
- [ ] **T2 (P1, human: ~1d / CC: ~30min)** — phase 0 — Check EffectCraft can make and export each phase 3 change
  - Surfaced by: outside voice (Codex 2), D2
  - Files: scripts/ (EffectCraft probe), docs/designs/after-effects-trial-readiness.md (result)
  - Verify: one exported file per change kind, or a note naming the corpus record used instead
- [ ] **T3 (P1, human: ~1d / CC: ~30min)** — D6 — Write the Windows re-proof script
  - Surfaced by: D6, outside voice (Codex 4, Claude 6)
  - Files: scripts/ (re-proof), test/AepSharp.Tests/TestSupport.cs (manifest check)
  - Verify: fails with the private folder missing; passes with it, printing counts and commit
- [ ] **T4 (P1, human: ~2d / CC: ~1h)** — phase 4 — Write the driver script
  - Surfaced by: D4, outside voice (Codex 8, 9)
  - Files: scripts/ (driver .jsx)
  - Verify: rehearsed in `effectcraft-cli script`: a forced crash resumes, a regenerated case reruns, a repeat crasher is skipped
- [ ] **T5 (P1, human: ~1d / CC: ~30min)** — phase 4 — Generate pack media and the trap cases
  - Surfaced by: D5, D8
  - Files: scripts/ (media generator), test/AepSharp.Tests (trap cases)
  - Verify: the pack builds on both machines with identical media hashes
- [ ] **T6 (P2, human: ~1h / CC: ~10min)** — machines — Install Node 24+ on both, and the EffectCraft 0.26.0 release CLI on Windows
  - Surfaced by: D4, outside voice (Claude 5)
  - Files: none (machines)
  - Verify: `node --version` ≥ 24; CLI binary hash matches the pin on both
- [ ] **T7 (P2, human: ~2h / CC: ~15min)** — runbook — Write the day-1 checklist and the private Windows pass
  - Surfaced by: D4, D9, outside voice (Claude 8)
  - Files: docs/designs/after-effects-trial-readiness.md
  - Verify: checklist names the preference, MCP setup, permissions, readability check, cancellation date

### Unresolved decisions

None in this review.

### Completion summary

- Step 0: Scope Challenge — scope accepted as-is (smaller arrangement, D1)
- Reality rows: 7/7 applicable rows emitted (`PLAN_REALITY: phase=eng rows=7/7 missing=none verdict=complete`), 1 unverified premise (two-machine trial)
- Architecture Review: 1 issue found
- Code Quality Review: 1 issue found
- Test Review: diagram produced, 9 gaps identified
- Performance Review: 1 issue found
- NOT in scope: written
- What already exists: written
- TODOS.md updates: 0 items proposed to user (the plan is the work list)
- Failure modes: 0 critical gaps flagged
- Unresolved decisions: 0 in this review
- Outside voice: Codex (gpt-6.2-astra) unavailable (output missing the required Recommendation marker; findings kept as evidence); native fallback (Claude Plan subagent) completed, issues found
- Parallelization: 2 lanes, 2 parallel / 1 sequential (phase 0 first)
- Lake Score: N/A (choices differed in kind; no completeness scores)

### Suppressed findings

- (confidence 4/10) The trial's After Effects build may differ between the two machines if one updates mid-week; the
  done-marker key includes the build, so mixed results stay separable. Not raised as a finding.

## GSTACK REVIEW REPORT

| Review | Trigger | Why | Runs | Status | Findings |
|--------|---------|-----|------|--------|----------|
| CEO Review | `/plan-ceo-review` | Scope & strategy | 0 | — | — |
| Outside Review | codex (from `/plan-eng-review`) | Independent 2nd opinion | 1 | unavailable (native fallback completed, issues found) | Codex: 10 findings, not credited; native: 8 findings, all resolved (D7–D9 or applied) |
| Eng Review | `/plan-eng-review` | Architecture & tests (required) | 1 | ISSUES OPEN | 12 issues, 0 critical gaps |
| Design Review | `/plan-design-review` | UI/UX gaps | 0 | — | — |
| DX Review | `/plan-devex-review` | Developer experience gaps | 0 | — | — |

**OUTSIDE COVERAGE:** codex, plan-review: unavailable (output check failed: no Recommendation line). Native fallback
(Claude Plan subagent, in-host): completed, 8 findings, VERDICT: FINDINGS. No completed external review.

**VERDICT:** Eng Review not CLEAR: 12 issues mapped to tasks T1–T7 and decisions D1–D9, none left open; eng review required by policy before a clean status.

NO UNRESOLVED DECISIONS
