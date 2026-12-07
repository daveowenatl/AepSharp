# Plan: footage replacement (trial phase 1)

Status: plan, 2026-12-06, at `main` e458bbd. Eng-reviewed 2026-12-06 (D1–D15, below); the amendments section
supersedes the text it names. /plan-design-review skipped: a library API with no UI.

## Goal

Phase 1 of `docs/designs/after-effects-trial-readiness.md`: replace a footage item's file, and point a layer at a
different item, so that After Effects opens the saved project with the new media found and described correctly
(size, duration, frame rate, alpha, name), on the machine that saved it and on the other platform.

Two public calls, in the library's existing style:

```csharp
item.ReplaceSource("/Volumes/Assets/hero_v2.png");   // a footage item now reads another file
layer.SetSource(otherItem);                           // a layer now shows another item
```

## What the files store (research, 2026-12-06)

Sources: AepSharp's reader, the EffectCraft corpus (every footage kind, all saved on Windows), and py-aep's
`docs/file_format.md` (MIT; § Footage, `sspc`, `opti`, `alas`), which documents each field against After Effects
2026.

A file footage item's source is its `LIST:Pin`: `sspc Utf8 LIST:Als2 [Utf8 Utf8 | LIST:StVc] opti pgui LIST:CLRS
LIST:mnfo Utf8`. What depends on the file:

| Chunk | What it holds | Replacement must |
|---|---|---|
| `alas` (in `Als2`) | JSON: `fullpath`, `target_is_folder`, `platform` (1 drive/UNC, 2 POSIX), `server_name`, `server_volume_name`, `ascendcount_base`, `ascendcount_target`; keys sorted, compact | rewrite it; the counts let After Effects find the file relative to the project when the absolute path fails |
| `sspc` | importer code (0x16), width, height, duration, time base, frame rate, pixel depth, alpha, audio, sequence kind and frame numbers, modification time (0x76), data size (0xCC) | rewrite the media fields from the new file; keep the Interpret Footage fields (conform rate, alpha override, fields, loop) |
| `opti` | the importer's record; for a still or sequence it carries the file name | rebuild for the new file's importer |
| `Utf8`, `Utf8` / `LIST:StVc` | a numbered sequence's prefix and extension / an alphabetical sequence's frame names | rewrite for sequences |
| `LIST:CLRS` | colour management, with the file's embedded profile | rewrite the media profile records; keep the user's overrides |

**After Effects trusts the cache.** It doesn't re-read media on open while `sspc` 0x76 matches the file's
modification time, so a patched 8x8 size opens as 8x8 (py-aep, AE 2026). When the stamp differs or is 0 it re-reads
the media, but it still checks `sspc` against its importer: a claimed video track it can't decode opens as missing.

**EffectCraft trusts it too, stamp or not.** An experiment (session scratchpad, `fp/swap.py`): `footage-precomp.aep`'s
8x8 `test8x8.png` pointed at a 200x120 PNG, once with 0x76 kept and once zeroed. EffectCraft 0.26.0 found the file in
both and reported 8x8 and the old name both times. So a path-only swap fails the EffectCraft gate: AepSharp has to
read the new file's header and write `sspc` and `opti` itself, as After Effects' own Replace Footage does.

**Prior art.** py-aep implements this (`FootageItem.replace`, `replace_with_sequence`; `resolvers/media_probe.py`,
about 4,000 lines of header parsing with no external tools, for PNG, JPEG, TIFF, PSD/PSB, TGA, BMP, GIF, EXR,
QuickTime/MP4, WAV, AIFF and more). This plan ports it, with attribution as for its other ports
(`THIRD-PARTY-NOTICES.md`, README).

## Scope and PRs

Each PR is a complete, released feature and goes through the phase gate (below). A kind not yet supported is
refused with a clear message, never written half-right.

1. **PR 1a: stills, layer sources, paths.** `ReplaceSource` for single still images (PNG, JPEG, TIFF, TGA, BMP, GIF
   still, PSD and PSB merged) replacing any file footage item; `SetSource`; the alias writer with both path styles
   and relative counts. The bulk of the consumer need (ad templates swap images).
2. **PR 1b: image sequences.** `ReplaceSource` given a frame of a numbered sequence, or a folder; alphabetical
   sequences; EXR.
3. **PR 1c: movies and audio.** QuickTime/MP4 (the codecs After Effects decodes), WAV, AIFF.
4. **PR 1d: one layer of a layered file.** PSD/PSB layer and AI/PDF layer sources (py-aep's `ai_bounds`,
   `psd_layers`, `psd_bounds`, `psd_styles`).

Not in phase 1: proxies, replacing with a solid or placeholder, Interpret Footage edits, importing new items.

## PR 1a in detail

### API

- `AepItem.ReplaceSource(string path)`: the item must be file footage (has `Als2`). Reads the new file's header;
  refuses a missing file, an unsupported format, or a kind change PR 1a doesn't cover (still to movie). Updates
  `SourcePath`, `Width`, `Height`, `FootageType`, and the derived `Name` when the item has no name of its own.
- `AepLayer.SetSource(AepItem item)`: the layer must be an AV layer with a source (not text, shape, camera, light,
  null? see the open question); the item must be footage or a composition, in the same project, and not the layer's
  own composition or one that contains it (a cycle). Writes `ldta` 40.
- Paths are written as given; the platform style follows the path (`C:\`, `\\server\share` → 1; `/` → 2), as After
  Effects does.

### What gets written

- `alas`: rebuilt with sorted keys. `server_name` for a drive path is the saving machine's name in After Effects'
  files; AepSharp writes `Environment.MachineName`'s uppercase form (the trial checks whether it matters), and empty
  for POSIX. The relative counts need the project's own path, which only `Save(path)` knows: the item records the
  replacement, and `Save(path)` computes the counts against the target path (0/0 across drives or styles, as After
  Effects writes). `Save(Stream)` writes 0/0.
- `sspc`: importer code, size, duration and time base, frame rate 0 for a still, pixel depth, alpha byte and flag (the
  pair must agree), modification time from the file (seconds since 1904), data size, source flags 0x70 for the
  format (bit 27 on JPEG, BMP, GIF for files of AE 2025+ versions: follow the project's version). Interpret Footage
  fields stay.
- `opti`: the importer record for the new format, per py-aep's layouts, with the file name where the format keeps it.
- `CLRS`: the media profile records from the file's embedded ICC profile or the format's default (py-aep
  `_media_profile_records`); user overrides (`Mcsp`/`ocsp` set by the user) stay.
- Item name: unchanged when the item has a name of its own; otherwise it is derived again (`FileNameOf`), which the
  reader already does.

### Layer source and anchor

A layer's Anchor Point defaults to its source's centre (`AfterEffectsDefaults`). When a file leaves the anchor out,
a source of another size would move it. After Effects keeps a replaced layer's transform values as numbers, so
`SetSource` and `ReplaceSource` write the effective anchor explicitly before the size changes when the file leaves it
out (to be confirmed in the trial: `measure/replace-anchor`).

## Tests

- **Probe:** per format, a header test against small files generated in the test (PNG, JPEG, TIFF, TGA, BMP, GIF,
  PSD) and the corpus media; every field the probe returns compared with what After Effects stored for the same file
  in the corpus (`footage-precomp.aep`'s items and its cases 650-653, 902), so the probe is checked against After
  Effects' own reading.
- **Write:** replace each corpus footage item with the same file and compare `sspc`/`opti`/`CLRS` with the original
  byte for byte, apart from fields After Effects varies per import (`pgui`, stamps); replace with another file and
  read it back through AepSharp.
- **Alias:** both styles, UNC, relative counts (same folder, sibling, deeper, other drive, other style), compared
  with After Effects' records in the corpus and py-aep's examples.
- **EffectCraft (the gate):** the trial dump reads the replaced item's size, duration, name and file, and a layer
  shows the new source; added as catalogue cases so `CompareCase` checks them.
- **Refusals:** missing file, unsupported format, kind change, non-footage item, layer without a source, cycles.

## Gate (from the trial plan, D6)

Round trips on every footage item of the corpus and the private set (replace with the same file: identical apart
from per-import fields), EffectCraft reading each replaced file, the full re-proof, and probe files for the trial
pack: a still, a sequence, a video, a Photoshop layer, and a path from the other platform (the last three arrive with
PRs 1b-1d).

## Open questions for the eng review

1. Should `SetSource` accept a null layer or adjustment layer's solid? After Effects allows replacing any AV layer's
   source with Alt-drag, including a null's.
2. Is `Environment.MachineName` right for `server_name`, or should AepSharp keep the old value / write empty?
3. Should PR 1a cover a still-to-movie kind change by refusing, or wait for PR 1c and allow it then?
4. The CLRS profile records: port py-aep's whole colour logic in 1a, or write the format default and leave embedded
   ICC profiles to a follow-up?

## Trial measurements this adds

- `measure/replace-anchor`: does After Effects keep a replaced layer's anchor as a number?
- `measure/replaced-footage-opens`: each replaced kind opens found, at the probed size, on both machines, and with a
  path written on the other platform.
- `measure/server-name`: does a foreign `server_name` change anything?

## Amendments from the eng review (binding; they supersede the text above)

- **Structure (D1):** three new files in `src/AepSharp/Footage/`: `MediaProbe` (static, one method per format, ported
  from py-aep's `media_probe.py` with attribution), `MediaInfo` (record), `FootageSource` (owns an item's `Pin`: alas,
  sspc, opti, CLRS, sequence chunks).
- **API (D8):** `AepItem.ReplaceSource(string path, string mediaFile)` probes `mediaFile` here and stores `path`;
  `ReplaceSource(string path)` is `ReplaceSource(path, path)`. The stored path is checked for its style only.
  Public when 1a merges (correction 3); CHANGELOG under Unreleased.
- **Formats (D10):** PNG, JPEG, TIFF, TGA, BMP, GIF, PSD/PSB merged in 1a; movies, sequences and layered sources refused
  by name. Any file footage item may be replaced by a still (finding 5); for a still, conform rate and loop are
  cleared, the sequence chunks removed, `DurationSeconds` and `Framerate` updated, and the layers' clamp refreshed (D11).
  Items with a proxy are refused (D13).
- **Writes:** `sspc` 0x76 = 0, so After Effects re-reads the media (D9); embedded ICC profiles go into CLRS (D2);
  `opti` edited in place (D15·10); every chunk probed and built before any is written, and sizes over After Effects'
  limit refused (D15·9).
- **alas:** `server_name` is the UNC server for a UNC path, empty otherwise (D7). Relative counts for replaced items
  are computed at `Save(path)` into the written copy only, the tree untouched; `Save(Stream)` writes 0/0 (D5, D15·8).
- **Layers (D3, D6, D14):** the stored anchor fraction is kept; in memory the anchor, ValueScale, tangents and eases are
  re-scaled, `LayerAspect`, `ClampSourceDuration` and an unnamed layer's name refreshed; a change of aspect rewrites the
  aspect in the layers' effect point records (D12). `SetSource` accepts any layer with a source, nulls and adjustment
  layers included; clears Collapse Transformations when a composition source becomes footage; keeps time remap and the
  out point; leaves the audio switch; refuses an audio-only source swapped for an image.
- **Proof (D4):** byte-identical decode-encode of every corpus and private-set footage `Pin` through `FootageSource`;
  probe tests on generated files (PNG with and without iCCP and each other format); one `.aepx` round trip (D15·12);
  EffectCraft read-back as a consistency check; After Effects' reading of the D5 pack media becomes the probe's fixture
  after the trial.
- **Trial measures added:** replace-anchor, replace-aspect, stamp-zero, server-name, replaced-footage-opens.

## Eng review (2026-12-06)

Target: this plan, at `main` e458bbd, on `feat/footage-replacement`. Original plan text above is unchanged until the
amendments section.

Scope record: feature answers: D2 "Include in 1a" (embedded ICC colour records stay in PR 1a); structure: D1
"Smaller arrangement" (3 new files under `src/AepSharp/Footage/`: `MediaProbe`, `MediaInfo`, `FootageSource`); accepted
scope: PRs 1a–1d as planned, 1a with embedded-profile CLRS and the smaller arrangement; pending remedies: R1–R5.

### Scope Challenge findings

1. `[CRITICAL] (confidence: 9/10) src/AepSharp/AepLayer.cs:303` — the plan's anchor premise (plan "Layer source and
   anchor") is wrong. `DenormalizeAnchorPoint`: "A layer with a source … stores its anchor point as a fraction of the
   source's size". A missing anchor isn't the problem: every sourced layer's stored anchor is relative, and AepSharp's
   in-memory `AnchorPoint`, `ValueScale`, tangents and ease speeds are scaled by the old size at open
   (`AepProject.cs:235`). After a size change they go stale, and a later anchor edit would divide by the old size. The
   same open pass sets `LayerAspect` (`AepProject.cs:223`), `ClampSourceDuration` (`:234`) and the layer's name from
   its source (`:232`). → R1.
2. `[CRITICAL] (confidence: 9/10) plan "Tests", "Write"` — "replace each corpus footage item with the same file"
   needs the corpus media, and none is on disk: every item points at `C:\fixtures\…`, and the corpus repo has no
   media files (`find … -iname '*.png' -o …` is empty). The trial's F3/D5 approval puts generated media in the pack,
   which covers new files, not the corpus round trip. → R2.
3. `[INFORMATIONAL] (confidence: 9/10) plan "Scope and PRs"` — factual correction: "Each PR is a complete, released
   feature" contradicts CLAUDE.md ("A release is chosen, not automatic"). Corrected to: each PR is complete and
   public when it merges (stills are a complete feature: other kinds are refused by name), with CHANGELOG notes under
   Unreleased, and released when a consumer needs it.
4. `[INFORMATIONAL] (confidence: 8/10) plan "What gets written", alas` — the counts at `Save(path)` keep pending
   state on the item across calls, and untouched items keep counts relative to wherever the project was saved before.
   → R3.
5. Open question 3 (kind change) needs no decision: a movie, sequence or layered source is refused as an unsupported
   format until 1b–1d, and any file footage item (a movie or sequence item too) may be replaced by a still in 1a, with
   the sequence chunks removed. Open questions 1, 2 and 4 → R4, R5, D2.

### Reality rows

- REALITY: premise-table finding 2 of 9 premises false (anchor default, corpus media), unverified=1 (After Effects keeps
  a replaced layer's anchor fraction) plan:97, src/AepSharp/AepLayer.cs:303
- REALITY: already-done pass no footage replacement on main (git log -- src/AepSharp/AepItem.cs: last b509a4f, naming) src/AepSharp/AepItem.cs:35
- REALITY: surface-check pass no CLI or route; API names checked: SourceId (AepLayer.cs:82), Save(Stream)/Save(string) (AepProject.cs:34,56)
- REALITY: binding-decisions finding the trial's D5 (pack media) and D6 (full re-proof per PR) bind; plan cites D6, R2 resolves D5's reach docs/designs/after-effects-trial-readiness.md:187
- REALITY: numbers pass "about 4,000 lines" [measured: media_probe.py, 4030 lines]; sspc 222 bytes [measured: corpus]; no effort figures plan:44
- REALITY: deferred-asks pass no linked issue plan:7
- REALITY: pr-count finding 4 PRs (1a–1d); each pays the D6 re-proof (full suite with corpus and private set, EffectCraft read-back); trial plan says one PR per feature plan:49

## Decision ledger

### R1: what a source change does to a layer's anchor and derived values
Finding: 1, CRITICAL, 9/10, src/AepSharp/AepLayer.cs:303, plan-eng-review
Plan baseline: original proposal (plan:97–100): write the effective anchor explicitly when the file leaves it out.
Runtime evidence: the stored anchor of a sourced layer is a fraction of the source size (AepLayer.cs:303–311, py-aep);
what After Effects does to it on a replace is unverified.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R1 anchor on a size change | write the anchor in pixels (plan) | keep the stored fraction (the anchor stays at the same relative spot, as the file stores it); re-scale the in-memory anchor, ValueScale, tangents and eases from the new size; refresh LayerAspect, ClampSourceDuration and an unnamed layer's name; trial measures what After Effects does | rewrite the stored fractions so the anchor stays at the same pixel; same in-memory refresh |
| R2–R5 | pending | pending | pending |

Question D3: see the AskUserQuestion payload recorded below.
Header: Anchor
Options:
A) Keep the fraction (Recommended)
The stored anchor is left as it is, so it stays at the same relative spot (a centred layer stays centred), which is what the file format implies After Effects does; AepSharp re-scales its in-memory anchor, ValueScale, tangents and ease speeds to the new size and refreshes LayerAspect, ClampSourceDuration and an unnamed layer's name. No bytes written for the anchor. Tests: a 100x100 to 200x50 replace reads the anchor back at the scaled pixel value, and a later anchor edit writes the right fraction. Trial measure/replace-anchor confirms After Effects agrees.
B) Keep the pixel value
Rewrite the stored anchor (value, keys, tangents) as new fractions so the pixel value stays: the layer's content shifts under it. Same in-memory refresh. More bytes rewritten, and it differs from what the stored format implies After Effects does.

State: approved
Actual answer: A) Keep the fraction (Recommended), D3, 2026-12-06
Accepted scope: keep the stored anchor fraction; on a source size change re-scale the in-memory anchor, ValueScale, tangents and ease speeds, and refresh LayerAspect, ClampSourceDuration and an unnamed layer's name; tests: 100x100→200x50 replace reads the scaled anchor, a later anchor edit writes the right fraction; trial measure/replace-anchor
History: none

### R2: how the writer and probe are proven without the corpus media
Finding: 2, CRITICAL, 9/10, plan "Tests", plan-eng-review
Plan baseline: original proposal: replace each corpus item with the same file and compare byte for byte.
Runtime evidence: no corpus media on this Mac; the private set's media on Windows is unknown.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R2 proof | same-file replace on corpus items | (1) writer round trip: decode each corpus and private item's Pin into a MediaInfo and write it back through FootageSource, byte-identical on every item; (2) probe tests on generated files with known headers; (3) the trial pack's media (D5) imported by After Effects becomes the probe-vs-AE fixture, checked in once the trial has run | ask the EffectCraft corpus maintainers for the media, or regenerate files matching each item's name and size, then the same-file replace as planned |
| R1, R3–R5 | pending | pending | pending |

Question D4: see the AskUserQuestion payload.
Header: Test media
Options:
A) Decode-encode round trip (Recommended)
Every corpus and private-set footage item's Pin is decoded and written back through FootageSource, byte for byte, which proves the writer without media; the probe is tested on generated files; After Effects' own reading of the trial pack's media (D5) becomes the probe's ground truth once the trial runs. All runnable on this Mac today.
B) Find or remake the media
Get the corpus media from its maintainers, or generate files to match each item, and run the planned same-file replace. Closer to the original plan, but blocks on files we don't have, and regenerated files wouldn't carry After Effects' own reading.

State: approved
Actual answer: A) Decode-encode round trip (Recommended), D4, 2026-12-06
Accepted scope: byte-identical decode-encode of every corpus and private-set footage Pin through FootageSource; probe tests on generated files; After Effects' reading of the D5 pack media becomes the probe fixture after the trial
History: none

### R3: the relative path counts in alas
Finding: 4, INFORMATIONAL, 8/10, plan "What gets written", plan-eng-review
Plan baseline: original proposal: the item records the replacement; Save(path) computes the counts; Save(Stream) writes 0/0.
Runtime evidence: AepProject keeps no path (Open → FromStream); the counts are only a fallback after the absolute path fails.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R3 counts | computed at Save(path) for replaced items | as planned: replaced items carry a pending flag; Save(path) fills their counts against the target (0/0 across drives or styles); Save(Stream) 0/0 | ReplaceSource always writes 0/0: no pending state; After Effects finds the file by its absolute path only |
| R1, R2, R4, R5 | pending | pending | pending |

Question D5: see the AskUserQuestion payload.
Header: Rel. counts
Options:
A) Fill counts at Save(path) (Recommended)
As the plan says: a moved project-plus-media folder still finds the replaced file, as with After Effects' own saves. Costs a pending flag on the item and a pass in Save(path); tests for same folder, sibling, deeper, other drive and other style.
B) Always write 0/0
No state between calls and less code, but a replaced file is found only at its absolute path: move the project and its media together and After Effects reports it missing.

State: approved
Actual answer: A) Fill counts at Save(path) (Recommended), D5, 2026-12-06
Accepted scope: replaced items carry a pending flag; Save(path) fills their counts against the target (0/0 across drives or styles); Save(Stream) 0/0; tests: same folder, sibling, deeper, other drive, other style
History: none

### R4: which layers SetSource accepts
Finding: plan open question 1, plan-eng-review
Plan baseline: original proposal: an AV layer with a source; null layers undecided.
Runtime evidence: a null layer has a solid source (SourceId set); AepLayer exposes IsNull/LayerType.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R4 null/adjustment | undecided | accept any layer with a source item, null and adjustment included, keeping their switches (After Effects allows it) | refuse null layers; accept adjustment layers |
| R1–R3, R5 | pending | pending | pending |

Question D6: see the AskUserQuestion payload.
Header: Null layers
Options:
A) Accept any sourced layer (Recommended)
SetSource works on every layer that has a source, nulls and adjustment layers included, and leaves their switches alone, as After Effects' replace does. A null stays a null. One more test row.
B) Refuse null layers
Simpler to explain, but a template that swaps a null's source can't be edited, and After Effects allows it.

State: approved
Actual answer: A) Accept any sourced layer (Recommended), D6, 2026-12-06
Accepted scope: SetSource accepts every layer with a source item, null and adjustment included, switches unchanged; a test row for a null
History: none

### R5: server_name in a written drive path
Finding: plan open question 2, plan-eng-review
Plan baseline: original proposal: Environment.MachineName in upper case for a drive path.
Runtime evidence: the corpus holds an anonymised value (HOST000); whether After Effects reads the field is unmeasured.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R5 server_name | MachineName (plan) | empty for a drive path (as for POSIX); the UNC server for a UNC path; trial measures whether After Effects minds | the saving machine's name, upper case |
| R1–R4 | pending | pending | pending |

Question D7: see the AskUserQuestion payload.
Header: server_name
Options:
A) Empty unless UNC (Recommended)
Write the server only for a UNC path, where it's part of the path; empty otherwise. Saved files don't carry the machine's name, and the output doesn't depend on which machine saved it. measure/server-name checks After Effects doesn't need it.
B) The machine name
Copy After Effects' own habit. Saved files then carry the build machine's name, and the output differs per machine.

State: approved
Actual answer: A) Empty unless UNC (Recommended), D7, 2026-12-06
Accepted scope: server_name is the UNC server for a UNC path, empty otherwise; trial measure/server-name
History: none

### R6: writing a path this machine can't read (the other platform's)
Finding: A1, CRITICAL, 8/10, plan "PR 1a in detail", API ("Reads the new file's header; refuses a missing file") against
the gate ("a path from the other platform", after-effects-trial-readiness.md:194), plan-eng-review
Plan baseline: original proposal: ReplaceSource(path) probes the file at path and refuses a missing one.
Runtime evidence: a `C:\…` path can't be opened on macOS, nor a `/Volumes/…` path on Windows; a render farm's paths
often don't exist on the authoring machine either.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R6 foreign path | refused (missing file) | an overload `ReplaceSource(string path, string mediaFile)`: probe `mediaFile` here, store `path`; `ReplaceSource(path)` is `ReplaceSource(path, path)`; the stored path is checked only for its style (drive, UNC, POSIX) | ReplaceSource(path) only; a foreign path is out of phase 1, and the gate's cross-platform probe is dropped to a later phase |
| R1–R5 | approved D3–D7 | unchanged | unchanged |

Question D8: see the AskUserQuestion payload.
Header: Foreign path
Options:
A) Probe a local copy (Recommended)
Add ReplaceSource(path, mediaFile): read the header of a local copy, store the path the render machine will use. Covers the gate's cross-platform probe and render farms whose drive letters differ from the authoring machine. Tests: a Windows path stored from a local PNG, a UNC path, a POSIX path; read back the path and the probed size.
B) Local paths only
Keep one method that needs the file present. Smaller API, but the gate's other-platform probe can't be built in phase 1, and nexrender setups whose paths exist only on the render machine can't use it.

State: approved
Actual answer: A) Probe a local copy (Recommended), D8, 2026-12-06
Accepted scope: ReplaceSource(string path, string mediaFile) probes mediaFile and stores path; ReplaceSource(path) = ReplaceSource(path, path); the stored path is checked for its style only; tests: Windows, UNC and POSIX paths stored from a local PNG, path and probed size read back
History: none

### Outside voice (Claude Plan subagent, native fallback; Codex unavailable: quota exhausted until 9:23 PM)

Twelve findings; verified against the code: 3 (AepItem.cs:262 conform branch), 4 (EffectValueRecord.cs:151 writes the
aspect at 24), 5 (AepItem.cs:241 takes the first `Pin`), 10 (AepItem.cs:271 holds the opti block). 1 and 2 follow from
the plan's own experiment (EffectCraft trusts `sspc`) and py-aep's stamp rule. Records O1–O6 below.

### O1: the sspc modification stamp (outside 1, 2, 11; High)
Plan baseline: the file's modification time (plan "What gets written").
Comparison grid: | O1 stamp | file mtime | A: write 0, so After Effects re-reads the media on open and corrects any probe error (size, duration, depth); EffectCraft gate becomes a consistency check, labelled so; trial measure/stamp-zero confirms After Effects re-reads | B: keep the file's time (needs the 1904 time-zone measured) |
State: approved
Actual answer: A) Write 0 (Recommended), D9, 2026-12-06
Accepted scope: sspc 0x76 = 0; the EffectCraft gate is labelled a consistency check; trial measure/stamp-zero

### O2: PR 1a's still formats (outside 6; Medium)
Plan baseline: PNG, JPEG, TIFF, TGA, BMP, GIF, PSD/PSB in 1a.
Comparison grid: | O2 formats | all eight | A: keep all eight | B: PNG and JPEG in 1a, the rest refused by name and added in a follow-up PR |
State: approved
Actual answer: A) Include all eight (Recommended), D10, 2026-12-06
Accepted scope: all eight still formats in 1a

### O3: replacing a movie or conformed item with a still (outside 3; Medium)
Comparison grid: | O3 kind change | Interpret Footage fields all kept | A: for a still, reset conform rate and loop; update DurationSeconds and Framerate in memory and refresh the layers' clamp; test movie→still | B: refuse replacing a movie or sequence item with a still in 1a |
State: approved
Actual answer: A) Reset for a still (Recommended), D11, 2026-12-06
Accepted scope: a still clears conform rate and loop; DurationSeconds and Framerate updated in memory; the layers' clamp refreshed; test: conformed movie item replaced by a PNG

### O4: stored effect point records keep the old layer aspect (outside 4; Medium)
Comparison grid: | O4 aspect | not handled | A: rewrite the aspect (tdb4 @24) in the affected layers' point records when a source change alters the aspect, with a test; trial measure/replace-aspect | B: leave the records; add only the trial measure, and fix in a later PR if After Effects uses the stored value |
State: approved
Actual answer: A) Rewrite the aspect (Recommended), D12, 2026-12-06
Accepted scope: a source change that alters the aspect rewrites tdb4 @24 in the affected layers' point records; test; trial measure/replace-aspect

### O5–O6: refusals and layer state (outside 5, 7; Medium)
Comparison grid: | O5 proxies | not refused | A: refuse an item with a proxy, with a test | B: leave as is |
| O6 SetSource layer state | ldta 40 only | A: define and test: collapse switch cleared when the source becomes footage; time remap and out point kept (as After Effects does); audio switch left; an audio-only source swapped for an image gets its anchor stored as a fraction (refuse until measured) | B: leave as is |
State: approved
Actual answer: O5 A) Refuse proxy items (Recommended) and O6 A) Define and test (Recommended), D13/D14, 2026-12-06
Accepted scope: refuse an item with a proxy (test); SetSource clears collapse when the source becomes footage, keeps time remap and out point, leaves audio, refuses an audio-only source swapped for an image; a test per case

### L: low findings (outside 8, 9, 10, 12)
Comparison grid, each selectable: 8 counts computed into the written copy, the tree untouched by Save(path); 9 probe and
build every chunk before writing any, refuse sizes above After Effects' limit; 10 edit opti in place (SetBytes) so
SolidOptions stays valid; 12 one .aepx replace round trip.
State: approved
Actual answer: 8, 9, 10, 12 (all), D15, 2026-12-06
Accepted scope: counts computed into the written copy; probe and build before writing, sizes over After Effects' limit refused; opti edited in place; one .aepx replace round trip

Approval readiness: PASS (D1, D2 scope selectors; R1–R6 D3–D8; O1–O6 and L D9–D15; each cites its answer above).

## Review sections

**Architecture.** Two shapes: (1) item-level `ReplaceSource` plus `FootageSource` owning the `Pin` (picked), and (2) a
project-level `AepProject.ReplaceFootage(item, path)` holding the pending counts where `Save` lives. (1) keeps the
library's item/layer edit style (`Rename`, `SetSolidColor`) and hides the whole `Pin` layout behind one call; the
pending count state is a flag read by `Save(path)` and written only into the output (D15·8), so there's one owner per
piece of state. Red flags: none after D1 (the four writers of the original arrangement were hand-synced chunk order).
Findings: R6 (A1, CRITICAL 8/10, foreign path) → D8.

**Code quality.** No issues beyond the outside voice's (O3, D15·9, D15·10), all accepted. Shared code: reuse
`RifxList.Blocks` insert/remove (AepProperty.cs:385, :429) and `StoredText`; no extraction.

**Tests.** Framework: xUnit + Xunit.SkippableFact (corpus/EffectCraft tests skip without their hosts).

```
CODE PATHS                                         USER FLOWS
[+] AepItem.ReplaceSource(path[, mediaFile])        [+] Swap a template's image and save
  ├── [GAP] refusals: missing, unsupported, proxy,    ├── [GAP] [→E2E] (headless) EffectCraft reads the replaced
  │         not file footage, too large                │         item and the layer (consistency check)
  ├── [GAP] MediaProbe × 8 formats (+ iCCP)            └── [GAP] reopen in AepSharp: size, name, path, anchor
  ├── [GAP] FootageSource decode-encode (corpus+private)[+] Cross-platform path
  ├── [GAP] still over a movie/sequence item           └── [GAP] Windows/UNC/POSIX stored from a local copy
  └── [GAP] build-then-write (a failure leaves no edit)[+] Error states
[+] AepProject.Save(path) counts                       └── [GAP] each refusal names its reason
  └── [GAP] same/sibling/deeper/drive/style; Stream 0/0
[+] AepLayer.SetSource(item)
  ├── [GAP] anchor fraction kept, memory re-scaled, aspect records
  ├── [GAP] null/adjustment accepted; collapse cleared; audio-only refused
  └── [GAP] cycle, other project, no source → refused
[+] Existing behaviour (D6 re-proof)
  └── [★★★ TESTED] full suite, corpus, private set, trial catalogue

COVERAGE: 1/14 paths tested (new code)  |  GAPS: 13 (1 E2E), all planned in the test artifact
```

Test plan artifact: `~/.gstack/projects/AepSharp/daveowen-feat-footage-replacement-eng-review-test-plan-20261206-183828.md`.

**Performance.** No issues. Probes read headers only, with bounded reads (JPEG marker scan, TIFF IFDs, PSD header);
no whole-file loads. Scale: one probe per replace call.

## NOT in scope

- Proxies (refused, D13); solids and placeholders as replacements; Interpret Footage edits; importing new items.
- Sequences (1b), movies and audio (1c), single layers of PSD/AI (1d): each its own plan and eng review.

## What already exists

- Reading: `AepItem` parses alas, sspc, opti (AepItem.cs:241–271); `DenormalizeAnchorPoint` (AepLayer.cs:311).
- Editing pattern: `Rename`, `SetSolidColor` write in place; list edits via `RifxList.Blocks` (AepProperty.cs:385).
- py-aep (MIT): `FootageItem.replace`, `media_probe.py`, `platform_paths.py`: ported, attributed.

## Failure modes

| Path | Realistic failure | Covered by | User sees |
|---|---|---|---|
| Probe | misread size or depth | probe tests; stamp 0 makes After Effects correct it (D9) | correct in After Effects; EffectCraft shows the probe's value |
| Foreign path | path typo for the render machine | style check only | After Effects reports missing footage (clear) |
| Counts | project saved via Stream | 0/0, absolute lookup only | missing only if moved (documented) |
| Partial write | probe throws mid-replace | build-then-write (D15·9) | exception, item unchanged |
| Aspect records | After Effects ignores the rewrite | trial measure | effect points offset (measured before release) |

Critical gaps: 0.

## Worktree parallelization strategy

Sequential implementation, no parallelization opportunity: `FootageSource` depends on `MediaProbe` and `MediaInfo`, and
the layer work depends on both.

## Rulings during the build

- **T2: Ruling: D4's byte-for-byte round trip has four exemptions.**
  1. The stamp is 0 (D9).
  2. A PNG gets the generic 58-byte record. py-aep measured that AE ignores alpha in a transplanted copy of its own 322-byte `png!` record.
  3. AE rewrites a Targa record's bytes 0x0A–0x0D and 0x16–0x1D on every save, and they carry no meaning (py-aep), so the comparison skips them.
  4. A stored profile that doesn't hash to its `epid` keeps its hash. The corpus PSD carries a 252-byte sRGB stub that EffectCraft wrote under AE's sRGB ID. That ID (`1d3fda2e…`) is the MD5 of the real 3144-byte profile; this was checked against the copy macOS ships.

  *Cost if wrong:* an exempted field that does matter goes unchecked until the trial's open in AE.
- **T2: Ruling: a TIFF or Photoshop file's embedded profile is written with its own bytes, not AE's catalogued copy.** py-aep says the two copies differ only in rendering intent, which the profile ID leaves out, so `epid` comes out the same.

  An untagged RGB TIFF or PSD, which AE records as carrying its sRGB copy, is recorded without an embedded profile, and the item's assigned profile stays. This overrides "What gets written" (`CLRS` from the embedded profile *or the format's default*) for that case: writing the default would mean bundling AE's sRGB profile bytes. A non-RGB profile in a TIFF or PSD, which AE records by name (`empd`), is also left out. AepSharp bundles no ICC profiles, because their licences are unclear.

  *Cost if wrong:* an untagged TIFF or PSD replacing an item that had no assignment is read in the working space rather than as sRGB.
- **T2: Ruling: the tests are named `FootageWriteTests`, not `FootageSourceTests`.** They test what gets written, as `MediaProbeTests` tests what gets probed.

  *Cost if wrong:* none.

- **T3: Ruling: `FootageType` reads a still from a still importer as `Image`.** That covers `png!`, `ZPEG`, `TIF `, `TPIC`, `IMIO` and `STIL` with no duration.

  The reader used to take the type from the importer record's kind word. That word is 5 for the media importers' record, which AE writes for JPEG, BMP and GIF and AepSharp writes for PNG. It is 0x2E for Targa, and 0x0109 for TIFF. So a replaced PNG would have reopened as `AudioVideo`, and AE's own JPEGs, Targas and TIFFs already read wrong.

  This is a public reading change: it goes in the CHANGELOG's Fixed section and its upgrade table.

  *Cost if wrong:* code that tells stills from movies by `FootageType` sees a different answer for those formats.
- **T3: Ruling: `ReplaceSource` changes only the item; the layers that show it are refreshed in T5.** T5 owns every effect a source change has on a layer, for `SetSource` and `ReplaceSource` alike: an unnamed layer's name, the clamp, the anchor, and the aspect records.

  *Cost if wrong:* none once T5 lands. Until then the in-memory layers lag behind, but it's all internal.
- **T3: Ruling: until T4, the stored path isn't written.** `ReplaceSource` sets `SourcePath` and the pending flag, and T4 writes `alas` from them. The save tests in T3 check size and type; T4 adds the path.

  *Cost if wrong:* none; T3 and T4 ship in the same PR.
- **T3: Ruling: `PathStyle` and `StyleOf` live in `FootageSource.cs`.** That keeps D1's three files.
- **T3: Ruling: the .aepx round trip grafts a file footage item into the corpus `aepx-pair.aepx`.** The file holds only a solid, so the test puts in the corpus PNG's `sspc` and `opti` and a `<fileReference>`.

  *Cost if wrong:* the graft is shaped by hand rather than by AE, though it goes through the same reader code an AE `.aepx` does.
- **T3: Ruling: `MediaProbe` reports a missing folder as `FileNotFoundException`, as it does a missing file.**

- **T4: Ruling: `alas` writes non-ASCII characters as raw UTF-8.** py-aep's `dump_alas` escapes them as `\uXXXX`, because Python's `ensure_ascii` is on by default. The two forms are the same JSON, and raw UTF-8 matches how AE writes its other JSON chunks.

  *Cost if wrong:* a non-ASCII path would differ in bytes from AE's own record. It would still parse to the same path.
- **T4: Ruling: the counts go into the written file through a substitution map on `RifxWriter.Write`, keyed by block reference.** `Save(path)` computes the counts for replaced items against the path it saves to. The tree keeps 0/0, so `Save(Stream)` writes 0/0, and a second `Save(path)` somewhere else gets its own counts.

  *Cost if wrong:* none known.

- **T5: Ruling: swapping between an audio-only source and one with a picture is refused both ways, and so is `ReplaceSource` on an audio-only item.**

  D14 named only audio to image. But the stored anchor is a fraction of the source size, and an audio-only source has no size, so nobody knows what the fraction means going either way.

  *Cost if wrong:* a template that swaps a picture for audio can't do it through AepSharp until the trial measures what AE does.
- **T5: Ruling: a layer whose source id doesn't name an item has no source.** Lights in `3d.aep` store 0xFFFFFFFF there, so `SetSource` refuses them.
- **T5: Ruling: setting the layer's current source again writes nothing.**
- **T5: Ruling: the anchor tests use the only corpus layers that store an anchor.** The others keep the default, the source's centre, which AE doesn't store, so it follows the new source on its own. Those layers are the `212-anchor-400x300` solid (`layers-comps.aep`) and the animated `730-key-anchor-ease` (`keyframes.aep`).

  The `ReplaceSource` layer test checks the clamp and the name instead. Both kinds of source change go through the same refresh, `FollowSource`.

  *Cost if wrong:* none; mutation checks showed the anchor and aspect tests fail without the re-scale and the record rewrite.

- **T6: Ruling: the catalogue gets two observation kinds.** `ItemSource` is an item's file and size; `LayerSource` is the name of the item a layer shows. `dump.jsx` and the self-dump report both, and an archived dump without them still parses.

  The three cases are `footage/replace-still`, `footage/replace-movie-with-still` and `layer/set-source`. EffectCraft reads all three back.
- **T6: Ruling: the D6 re-proof is half done.** On this Mac, the suite is green with the corpus and EffectCraft: 1161 passed. The 7 skips are the tests that need the private set, and that half of D6 runs on the Windows machine before the PR is marked ready.

  *Cost if wrong:* a regression only the private set shows would surface at that run rather than here.

- **Review: Ruling: a damaged or hostile image is refused or trimmed, never trusted.** /review (PR #58) found five defects and fixed each test-first:
  - a PNG's compressed profile inflates to at most 16 MiB, and a larger one counts as absent;
  - a profile name whose offset or length runs past the profile is no name;
  - a header that gives no size (0 wide or tall), or a JPEG or BMP without its signature, is `InvalidDataException`;
  - an animated GIF is refused as a movie;
  - a merged PSD is `FootageType.Photoshop`, as it reads back.

  *Cost if wrong:* a real profile over 16 MiB would lose its embedding (After Effects falls back to the item's assigned profile).
- **Review: Ruling: the stored path must name the probed file's format, and a device path is no path.** After Effects picks the importer by the extension, so a `.jpg` path over a PNG description would open wrong. `\\?\` and `\\.\` paths name no share and are refused.

  *Cost if wrong:* a pipeline that stores renamed files would have to keep their extensions.
- **Review: Ruling: left as they are, for After Effects to settle.** A TIFF with Photoshop data (tag 37724) reads as having alpha even without a layer block, as py-aep does. `SetSource` on a null layer keeps the null switch. A re-scaled animated anchor keeps its cached segment lengths, which are in the stored fractions' units if After Effects caches them that way.

  *Cost if wrong:* each is a trial measure, not a crash.

- **CodeRabbit: Ruling: a file cut short is refused, as far as the format allows without decoding.** The probe walks a PNG's chunks to IEND (with an IDAT), a GIF's blocks to its trailer, a BigTIFF's whole directory, and checks that a BMP holds its pixel array; JPEG, TIFF pixel data and PSD stay header-only. A profile over 16 MiB in a TIFF or PSD is skipped unread, and a PSD's resources are walked rather than read whole. The 1-bit data size stays a ruling for After Effects to settle (above).

  *Cost if wrong:* a PNG without IEND or a GIF without its trailer that After Effects would have opened is refused.

## Implementation Tasks

- [x] **T1 (P1, human: ~3d / CC: ~1h)** — MediaProbe — port the eight still probes and iCCP from py-aep
  - Surfaced by: D1, D2, D10
  - Files: src/AepSharp/Footage/MediaProbe.cs, MediaInfo.cs, test/AepSharp.Tests/MediaProbeTests.cs, THIRD-PARTY-NOTICES.md
  - Verify: `dotnet test --filter MediaProbe`
- [x] **T2 (P1, human: ~2d / CC: ~45min)** — FootageSource — decode-encode the Pin byte for byte
  - Surfaced by: D4
  - Files: src/AepSharp/Footage/FootageSource.cs, test/AepSharp.Tests/FootageSourceTests.cs
  - Verify: decode-encode on every corpus and private footage item (hosts set)
- [x] **T3 (P1, human: ~2d / CC: ~45min)** — ReplaceSource — API, refusals, stamp 0, still over movie, build-then-write, aepx
  - Surfaced by: D8, D9, D11, D13, D15·9/10/12
  - Files: src/AepSharp/AepItem.cs, Footage/FootageSource.cs, tests
  - Verify: `dotnet test`
- [x] **T4 (P1, human: ~1d / CC: ~30min)** — alas — path styles, server_name, counts at Save(path) into the output
  - Surfaced by: D5, D7, D15·8
  - Files: Footage/FootageSource.cs, src/AepSharp/AepProject.cs, tests
  - Verify: `dotnet test --filter Alias`
- [x] **T5 (P1, human: ~2d / CC: ~45min)** — layers — SetSource, anchor re-scale, aspect records, collapse, refusals
  - Surfaced by: D3, D6, D12, D14
  - Files: src/AepSharp/AepLayer.cs, AepProject.cs, tests
  - Verify: `dotnet test --filter SetSource`
- [x] **T6 (P1, human: ~1d / CC: ~30min)** — gate — EffectCraft catalogue cases, D6 re-proof, trial measures, CHANGELOG, README
  - Surfaced by: trial D6, D9 labelling
  - Files: test/AepSharp.Tests/Trial/, docs/designs/after-effects-trial-readiness.md, CHANGELOG.md, README.md
  - Verify: full suite with AEPSHARP_CORPUS and AEPSHARP_EFFECTCRAFT

## Completion summary

- Step 0: Scope Challenge — scope accepted as-is (D1 smaller arrangement preserves scope)
- Reality rows: 7/7 applicable rows emitted, 1 unverified premise (After Effects keeps the anchor fraction; trial measure)
- Architecture Review: 1 issue found (R6)
- Code Quality Review: 0 issues found
- Test Review: diagram produced, 13 gaps identified (all planned)
- Performance Review: 0 issues found
- NOT in scope: written
- What already exists: written
- TODOS.md updates: 0 items proposed (no TODOS.md; deferrals are 1b–1d)
- Failure modes: 0 critical gaps flagged
- Unresolved decisions: 0 in this review
- Outside voice: codex unavailable (quota exhausted until 9:23 PM); native Claude Plan subagent completed, 12 findings, all resolved (D9–D15)
- Parallelization: 1 lane, 0 parallel / 1 sequential
- Lake Score: 13/13 answers picked the complete option

## GSTACK REVIEW REPORT

| Review | Trigger | Why | Runs | Status | Findings |
|--------|---------|-----|------|--------|----------|
| CEO Review | `/plan-ceo-review` | Scope & strategy | 0 | — | — |
| Outside Review | codex (unavailable) → Claude Plan subagent | Independent 2nd opinion | 1 | unavailable (native fallback completed) | 12 findings, all resolved D9–D15 |
| Eng Review | `/plan-eng-review` | Architecture & tests (required) | 1 | issues_open (all mapped to tasks) | 14 issues, 0 critical gaps |
| Design Review | `/plan-design-review` | UI/UX gaps | 0 | skipped (library API, no UI) | — |
| DX Review | `/plan-devex-review` | Developer experience gaps | 0 | — | — |

- **OUTSIDE COVERAGE:** codex, plan-review, unavailable (quota exhausted); native fallback (in-host) completed with 12 findings.
- **VERDICT:** ENG reviewed with all decisions resolved; issues mapped to T1–T6. Ready to implement PR 1a.

NO UNRESOLVED DECISIONS
