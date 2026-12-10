# Plan: reader completeness

Status: plan, 2026-12-09, at `main` c004b6f (0.21.0-preview.2). Not yet eng-reviewed. /plan-design-review skipped: a
library API with no UI.

## Goal

Read the settings an `.aep` stores that AepSharp drops today, and add a corpus test that fails when the reader drops
one, so a gap like #62's is found by a test, not by a consumer.

## How #62's gap was missed

The reader is built from allowlists, and nothing checks what an allowlist leaves out:

- `AepLayer.Parse` exposes the root groups it asks for by match name (Transform, Effects, Masks, Text, Contents, Time
  Remap, Camera and Light Options, and now Layer Styles). Any other root group is skipped without a trace.
- `EngineTextExtractor` reads about ten text engine keys, by constant in `EngineDataSchema`; every other key is skipped.
- The corpus tests and the trial comparison check the values AepSharp reports against After Effects. A setting it does
  not report has no value to compare, so neither can fail.
- `after-effects-trial-readiness.md` scoped layer styles out of the trial ("still listed in the gaps note"), and that
  doc's gap list became the record of what was missing. It was never made from the files: it misses everything below,
  and its shape-item entries are out of date (stars, offset paths, repeaters, merges, round corners and trim type all
  read today; checked against `shapes.aep` cases 238, 330, 469, 707, 709, 710).

## What the files store (research, 2026-12-09)

Sources: the EffectCraft corpus (386 named cases, After Effects 2026), walked by a scratch RIFX script and a scratch
test over the parsed text engine data; py-aep at 9b59533 (`models/project.py`, `models/text/text_document.py`,
`binary/item_chunks.py`, `binary/layer_chunks.py`). A corpus case names the setting it changes, so each row below has
a case that sets it.

### Text: character settings (a style run's sheet, `/0/6/0[]/0/0/6/<key>`)

| Key | Setting | Corpus case | py-aep |
|---|---|---|---|
| 2, 3 | faux bold, faux italic | 335, 336 | `faux_bold`, `faux_italic` |
| 6, 7 | horizontal, vertical scale (1 = 100%) | 539 (0.9), 540 (1.5) | `horizontal_scale`, `vertical_scale` |
| 9 | baseline shift | 541 (41) | `baseline_shift` |
| 11 | kerning: 0 none, 1 metrics, 2 optical | 542, 543 | — |
| 13 | font baseline: 0 normal, 1 superscript, 2 subscript | 528, 340 | `font_baseline_option` |
| 18 | ligatures | 555 | `ligature` |
| 35 | baseline direction: 1 default, 2 rotated, 3 cross-stream | 573, 576 | `baseline_direction` |
| 36 | tsume | 553 (0.5) | `tsume` |
| 52 | no break | 552 | `no_break` |
| 56, 57, 58 | apply fill, apply stroke, stroke over fill | 546, 544, 550 | `apply_fill`, `apply_stroke`, `stroke_over_fill` |
| 62 | stroke line join | 548 (1 = round) | `line_join_type` |
| 63 | stroke width | 545 (5) | `stroke_width` |
| 70 | digit set: 0 default, 1 Arabic, 2 Hindi | 571, 578 | `digit_set` |
| 68 | unnamed | 734 (a byte edit) | — |

Already read: 0 font, 1 size, 4 auto leading, 5 leading, 8 tracking, 12 caps, 53 fill colour, 54 stroke colour.

### Text: paragraph settings (a paragraph run's sheet, `/0/5/0[]/0/0/5/<key>`)

| Key | Setting | Corpus case | py-aep |
|---|---|---|---|
| 1, 2, 3 | first-line, start, end indent | 560 (20), 561 (30), 562 (40) | `first_line_indent`, `start_indent`, `end_indent` |
| 4, 5 | space before, after | 563 (10), 564 (12) | `space_before`, `space_after` |
| 8 | leading type: 0 Roman, 1 Japanese | 572 | `leading_type` |
| 9 | auto hyphenate (default on) | 556 | `auto_hyphenate` |
| 21 | hanging Roman punctuation | 558 | `hanging_roman` |
| 29 | every-line composer | 559 | `every_line_composer` |
| 33 | direction: 0 left to right, 1 right to left | 569 | `direction` |
| 35 | composer engine | 733 (a byte edit) | `composer_engine` |
| 24, 34 | unnamed | 732 (a byte edit), 727 (paragraph reset) | — |

Already read: 0 justification, 7 auto-leading factor; both from the first paragraph only.

### Project settings

`AepProject` reads bit depth and the expression engine. The corpus sets each of these (settings-a/b/c.aep, cases
621–634); py-aep names where each is kept:

| Setting | Corpus case | Stored in (py-aep) |
|---|---|---|
| time display style (timecode / frames) | 629 | `nnhd` `time_display_type` |
| frame count start (0 or 1) | 630 | `nnhd` `display_start_frame`, `frames_count_type` |
| feet + frames film size (16 / 35 mm), frames as feet+frames | 633, 634 | `nnhd` `feet_frames_film_type`, `frames_use_feet_frames` |
| timecode default base, footage start time | — | `nnhd` |
| working colour space | 623 | `cpid` / profile records |
| working gamma | 625 (2.4) | `dwga` |
| compensate for scene-referred profiles | 628 | `acer` |
| linearize working space, blend colours using 1.0 gamma | 632 | `lnrp`, `lnrb` |
| audio sample rate | — | `adfr` |

### Labels and comments

- **Item label:** idta byte 0x3A (py-aep `IdtaChunk.label`). The corpus has six values (15 ×392, 1 ×64, 2 ×33,
  5 ×15, 3 ×3, 7 ×1).
- **Layer label:** an `ldta` byte (py-aep `LdtaChunk.label`; the offset is taken from py-aep's field layout and checked
  against the corpus).
- **Item comment:** a `cmta` chunk (py-aep `CmtaChunk`). The corpus has none: a fixture is built in the tests, and
  After Effects' own is a trial measurement.

### Layer root groups never read

Stored on most layers of the corpus, and always at After Effects' defaults there:

| Group | Holds | Layers |
|---|---|---|
| `ADBE Material Options Group` | Casts / Accepts Shadows, Accepts Lights, Light Transmission, Ambient, Diffuse, Specular, Shininess, Metal, Reflection, Glossiness, Fresnel, Transparency, Rolloff, Index of Refraction, Shadow Color, Appears in Reflections | 621 |
| `ADBE Extrsn Options Group` | Bevel Direction (and, under a ray-traced renderer, depth and bevel) | 621 |
| `ADBE Plane Options Group` | Curvature, Subdivision | 9 (3d.aep) |
| `ADBE Source Options Group` | Layer Source Alternate | 484 |
| `ADBE Audio Group` | Audio Levels | 621, always empty |
| `ADBE Layer Overrides`, `ADBE Data Group`, `ADBE Layer Sets` | nothing stored | always empty |

### Footage interpretation

`AepItem` exposes none of Interpret Footage: alpha mode (ignore / straight / premultiplied, and the matte colour),
invert alpha, loop count, field order, pulldown phase, pixel aspect and the conformed rate's source. The footage writer
already reads several of these from `sspc` (`FootageSource.Stored`); py-aep's `SspcChunk` names the rest.

## Scope

1. **The completeness guard** (first, so it shows what remains).
   - A corpus test walks every layer's root group list and every text document's character and paragraph sheets, and
     fails on a match name or key that is neither read nor on an explicit list of known gaps
     (`test/AepSharp.Tests/KnownReadGaps.cs`, each entry with a reason).
   - A second test fails when an entry on that list is now read, so the list can't go stale.
   - The private set runs it too (on the work machine), which can only add entries.
2. **Text:** every named character and paragraph key in the tables above. Character settings go on `AepTextRun`, per
   run, as the existing ones do. Paragraph settings go on a new `AepTextParagraph`, one per paragraph run, listed by a
   new `AepLayer.TextParagraphs`. Unnamed keys (char 68; para 24, 34) stay on the known-gaps list.
3. **Project settings:** the table above, on `AepProject`.
4. **Labels and comments:** `AepItem.Label`, `AepLayer.Label` (0–16, After Effects' label index), `AepItem.Comment`.
5. **Layer groups:** `AepLayer.MaterialOptions`, `ExtrusionOptions`, `PlaneOptions`, `SourceOptions`, `AudioLevels` as
   `AepProperty` groups, as Camera and Light Options are. Read only, like Layer Styles: edits refused until verified.
   The three empty groups go on the known-gaps list.
6. **Footage interpretation:** an `AepFootageInterpretation` on `AepItem`, read from `sspc`, sharing the offsets the
   writer uses (one definition, read and written).
7. **Docs:** the readiness doc's gap list is replaced by a pointer to `KnownReadGaps.cs`, and its shape entries are
   removed.

## API

```csharp
run.FauxBold; run.FauxItalic; run.HorizontalScale; run.VerticalScale; run.BaselineShift;
run.Kerning;            // TextKerning.None | Metrics | Optical
run.FontBaseline;       // TextFontBaseline.Normal | Superscript | Subscript
run.Ligatures; run.NoBreak; run.Tsume; run.BaselineDirection; run.DigitSet;
run.ApplyFill; run.ApplyStroke; run.StrokeOverFill; run.StrokeWidth; run.StrokeLineJoin;

foreach (var paragraph in layer.TextParagraphs)    // AepTextParagraph
    _ = (paragraph.Text, paragraph.Justification, paragraph.FirstLineIndent, paragraph.StartIndent,
         paragraph.EndIndent, paragraph.SpaceBefore, paragraph.SpaceAfter, paragraph.LeadingType,
         paragraph.AutoHyphenate, paragraph.HangingRoman, paragraph.EveryLineComposer, paragraph.Direction,
         paragraph.Composer);

project.TimeDisplay; project.FrameCountStart; project.FeetFramesFilm; project.WorkingSpace; project.WorkingGamma;
project.CompensateSceneReferred; project.LinearizeWorkingSpace; project.BlendInLinear; project.AudioSampleRate;

item.Label; item.Comment; layer.Label;
layer.MaterialOptions; layer.ExtrusionOptions; layer.PlaneOptions; layer.SourceOptions; layer.AudioLevels;
item.Interpretation;    // AepFootageInterpretation: AlphaMode, PremultiplyColor, InvertAlpha, Loop, FieldOrder, ...
```

Every new member is null where the file stores nothing, as `AepTextRun`'s members are (D3). After Effects writes
every text key in every run's sheet (all 92 character and 42 paragraph keys in the corpus), so only a file another tool
wrote can lack one.

## Tests

- The guard and its stale-entry test (scope 1), over the corpus and `test/AepSharp.Tests/data`.
- One corpus test per table row, asserting the case's value and the base case's default (for text, `text.aep` case
  000's layer).
- A per-run test: `styles.aep` 340 (two styles in one layer) reads each run's own value.
- A per-paragraph test: a document with two paragraphs of different indents, built from case 560's bytes.
- Labels: item labels over the corpus (each of the six values), a layer label, a built `cmta` comment.
- Layer groups: Material Options' defaults read from 3d.aep; a refused edit throws as Layer Styles' does.
- Interpretation: the movie and sequence fixtures in `FootageWriteTests` read back what they set.
- CHANGELOG: under Unreleased, ### Added, and one upgrade-table row: `AepTextRun.Leading` of a run in a later paragraph
  whose auto-leading factor differs from the first paragraph's (D9). No other existing member changes what it reads.

## Open questions for the eng review

1. **One PR or two?** Recommended: two. PR A is the guard and text (scope 1, 2, 7), the largest and the one PrixRender's
   rendering depends on. PR B is the rest (scope 3–6). The guard lands first, with PR B's root groups on its list, and
   PR B empties those entries. The guard sees only root groups and text keys: project settings, labels, comments and
   interpretation stay on PR B's backlog in the readiness doc, not on `KnownReadGaps.cs` (outside voice, finding 2).
2. **Paragraph settings per paragraph or per layer?** Recommended: per paragraph (`TextParagraphs`), since a document
   can hold several. `TextJustification` stays as the first paragraph's, documented as such.
3. **Defaults or null** for a text setting the sheet omits? Answered by D3: null.
4. **The private set:** run the guard there before merge, so its gaps land on the list in this PR, or after?
5. **Unnamed keys:** keep them on the list, or measure them in the trial (`measure/text-unnamed-keys`)?

## Trial measurements this adds

- `measure/text-unnamed-keys`: what character key 68 and paragraph keys 24 and 34 are (the corpus sets them only by
  byte edits).
- `measure/item-comment`: After Effects' own `cmta` for an item comment, and a layer comment if it has one.
- `measure/layer-groups`: a layer with Casts Shadows on, a plane with curvature, and audio levels at −6 dB, saved by
  After Effects, so those groups are read from a non-default value.

## Implementation tasks (draft; PR A is replaced by "Implementation Tasks" below, PR B keeps R5–R9)

- [ ] **R1** — The guard and the known-gaps list, failing on today's gaps; the stale-entry test.
- [ ] **R2** — Character settings on `AepTextRun`.
- [ ] **R3** — `AepTextParagraph` and `TextParagraphs`.
- [ ] **R4** — Readiness doc's gap list replaced; CHANGELOG. (End of PR A.)
- [ ] **R5** — Project settings.
- [ ] **R6** — Labels and comments.
- [ ] **R7** — Layer groups, read only.
- [ ] **R8** — Footage interpretation, sharing the writer's offsets.
- [ ] **R9** — CHANGELOG. (End of PR B.)

## Eng review (2026-12-09)

Target: this plan, `docs/designs/2026-12-09-reader-completeness-plan.md`, at bf7867d on `feat/reader-completeness`.
/plan-eng-review, gstack 1.109.3.0. Prior learning applied: prixrender-v1-exact-parity (10/10, 2026-10-01): a
template must render exactly as After Effects does, so every text setting that changes rendering is in scope.

### Scope record

feature answers: D1 (Second PR); structure: B, Smaller arrangement (D2); accepted scope: PR A is scope items 1, 2
and 7 (the guard with its known-gaps list, text character and paragraph settings, the readiness doc), with every
scope 3–6 item on the known-gaps list; PR B is scope items 3–6 (project settings, labels and comments, layer groups,
footage interpretation) and empties those entries. PR A's files: AepTextRun.cs, AepTextParagraph.cs (new),
AepLayer.cs, EngineTextExtractor.cs, EngineDataSchema.cs, Enums.cs (the new enums), ReaderCompletenessTests.cs (new:
the guard and the list), EngineTextExtractorTests.cs and CorpusTests.cs (the text tests), the readiness doc and
CHANGELOG; pending remedies: none.

### Reality rows

| premise | claim | file:line receipt | verdict |
|---|---|---|---|
| P1 | Layer root groups are read by name only | src/AepSharp/AepLayer.cs:703-752 (a TryGetValue per group) | true |
| P2 | Text engine keys are read by constant only (char 0, 1, 4, 5, 8, 12, 53, 54; para 0, 7) | src/AepSharp/EngineModel/EngineDataSchema.cs:15-104 | true |
| P3 | The shape items on the gaps note read today | scratch dump of shapes.aep cases 238, 330, 469, 707, 709, 710 | true |
| P4 | The unread root groups and their counts | scratch walker over the corpus (621, 621, 621, 501, 484, …) [measured] | true |
| P5 | The text key meanings | corpus case names; py-aep models/text/text_document.py:283-499 | true |
| P6 | The item label is idta byte 0x3A | py-aep binary/item_chunks.py:36-50 (fields sum to 58); six values in the corpus | true |
| P7 | Project settings live in nnhd, dwga, acer, lnrb, lnrp, adfr | py-aep models/project.py:229-345; corpus: nnhd, dwga, acer, adfr in 24 of 24 files, lnrb and lnrp in 1 (written only when set) | true |
| P8 | AepSharp reads the project depth from nhed, not nnhd | src/AepSharp/AepProject.cs:212-216 | true |
| P9 | The layer label's offset in ldta | py-aep binary/layer_chunks.py:73 (field order only) | unverified |
| P10 | An item comment is a cmta chunk | py-aep models/items/item.py:77; the corpus has none | unverified |
| P11 | No existing member changes what it reads | the plan's Tests section; no code yet | unverified |
| P12 | The footage writer reads sspc's interpretation fields | src/AepSharp/Footage/FootageSource.cs:109, 171, 187 | true |

unverified=3

REALITY: premise-table finding 12 premises, unverified=3 (ldta label offset, cmta, no reading change) docs/designs/2026-12-09-reader-completeness-plan.md:108
REALITY: already-done pass only #62 touched these files since 2026-12-08, and it is the trigger src/AepSharp/AepLayer.cs:493
REALITY: surface-check pass no CLI, flag or route named; the API names are proposals docs/designs/2026-12-09-reader-completeness-plan.md:150
REALITY: binding-decisions pass no branch decisions recorded and no Binding decisions section docs/designs/2026-12-09-reader-completeness-plan.md:1
REALITY: numbers pass counts tagged [measured: scratch walkers over the corpus]; no effort figures docs/designs/2026-12-09-reader-completeness-plan.md:118
REALITY: deferred-asks pass no linked issue docs/designs/2026-12-09-reader-completeness-plan.md:1
REALITY: pr-count finding the plan proposes 2 PRs against the default 1; D1 accepted the split at one extra PR cycle docs/designs/2026-12-09-reader-completeness-plan.md:173

PLAN_REALITY: phase=eng rows=7/7 missing=none unverified=3 verdict=complete

### Scope Challenge findings

1. [INFORMATIONAL] (confidence: 9/10) plan:173 — two PRs against the default one per batch of work (pr-count). Resolved
   by D1: Second PR.
2. [INFORMATIONAL] (confidence: 8/10) plan:108 — three premises unverified: the ldta label offset (P9), the cmta comment
   (P10), "no existing member changes what it reads" (P11). P9 and P10 belong to PR B and are already planned as
   "checked against the corpus" and a trial measurement; P11 becomes a test requirement (Section 3). No remedy needed now.

Dispositions: 1 accepted (D1); 2 carried to PR B and Section 3. Scope Challenge result: scope accepted as-is (D1 moves
work to a second PR, cutting nothing; D2 is a smaller arrangement of the same scope). MODE: FULL_REVIEW.

### Section 1: Architecture

Probe (2026-12-09, a scratch test over the corpus, removed): every style span's sheet holds all 92 character keys (86
spans) and every paragraph span's sheet all 42 paragraph keys (85 spans); each span also names a parent (`/0/0/0`)
in the resource dict's sheet sets (`/0/5`, `/0/6`, one entry each). Correction to plan:158: After Effects does not store
only a text setting's changes; it writes every key. Only a document written by another tool can lack one.

## Decision ledger

### R1: what a text setting reads when its sheet lacks the key
Finding: A1, INFORMATIONAL, confidence 9/10, docs/designs/2026-12-09-reader-completeness-plan.md:158 and :182, Section 1 (Claude)
Plan baseline: original proposal (plan:158, :182): report After Effects' default, not null, where the sheet omits a key.
Runtime evidence: After Effects writes all 92 character and 42 paragraph keys in every span (corpus probe above);
the existing AepTextRun members are null when absent (src/AepSharp/AepTextRun.cs:20-43, "or null if absent").
Comparison grid:

| Choice | Current | A | B | C |
|---|---|---|---|---|
| R1 absent key reads | proposal: AE default | null, as AepTextRun's existing members | After Effects' default (py-aep's values), documented per member | the parent sheet's value from the resource dict (needs a probe of the parent link first) |
| Other choices | — | unchanged, pending | unchanged, pending | unchanged, pending |

Question D3:
D3 — What should a new text setting read when its style sheet has no value for it? Project: AepSharp reader completeness, PR A (plan:158, :182).

ELI10: The plan said After Effects stores only the text settings you changed, so a missing one should read as After Effects' default. A probe of the corpus shows that's wrong: After Effects writes every setting (all 92 character keys, all 42 paragraph keys) in every run. A missing value can only come from a file another tool wrote. So the question is only what such a file reads.

Stakes: small for After Effects' own files, which never miss a key. For a file another tool wrote, a reported default could be wrong (that tool may mean something else), while null says "not stored".

Recommendation: A) null, because that is what AepTextRun's existing members (FontSize, Tracking, Leading) already do, and it never reports a value the file doesn't hold, which fits the exact-match rule.

Pros / cons:
A) null — ✅ matches the existing members, reports only what's stored ❌ a caller handles null for settings After Effects always writes.
B) After Effects' default — ✅ never null ❌ invents a value for a file that didn't store one; needs a documented default per member.
C) Parent sheet — ✅ follows the document's own inheritance ❌ the parent link is unverified; needs a probe and more code for a case After Effects never produces.

Net: A keeps the new members consistent with the old ones at no extra cost.
Header: Absent key
Options:
A) Null (recommended)
A new member is null when its run's (or paragraph's) sheet has no value for its key, as AepTextRun's existing members are. Documented once on the class. No extra code; tests cover one built document missing a key.
B) After Effects' default
A new member reports the default named in its documentation (py-aep's values: scales 1, shifts 0, apply fill true and so on) when the key is missing. A default per member to document and test.
C) Parent sheet
A new member reads the span's parent sheet in the resource dict when its own lacks the key, then null. Needs a probe to confirm the parent link first, and a reader for the sheet sets.

State: approved
Actual answer: A) Null (recommended), D3, 2026-12-09
Accepted scope: every new text member (AepTextRun's character settings, AepTextParagraph's paragraph settings) is null when its run's or paragraph's sheet has no value for its key, as AepTextRun's existing members are; documented once on each class; a test reads a built document missing a key and gets null. plan:158 and :182 amended to match.
History: none

### R2: where the guard learns what the reader reads
Finding: A2, INFORMATIONAL, confidence 8/10, docs/designs/2026-12-09-reader-completeness-plan.md:117-118, Section 1 (Claude): hand-synced list (red flag 8)
Plan baseline: original proposal (plan:117-118): the guard fails on a match name or key "neither read nor on an explicit list of known gaps"; how it knows what is read is unstated.
Runtime evidence: what is read lives only in code: one TryGetValue per root group (src/AepSharp/AepLayer.cs:703-752) and one constant per text key (src/AepSharp/EngineModel/EngineDataSchema.cs:15-104), each used at its own call site in EngineTextExtractor.cs. No table lists them.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R2 source of "read" | unstated | the reader's own tables: an internal list of the root groups Parse reads (Parse walks it) and an internal key table for each text sheet (the extractor reads through it); the guard reads those tables | a second list in ReaderCompletenessTests.cs, kept by hand |
| R1 absent key reads | null (D3) | null (D3) | null (D3) |
| Other choices | — | unchanged, pending | unchanged, pending |

Question D4:
D4 — Where should the guard test learn which layer groups and text keys the reader already reads? Project: AepSharp reader completeness, PR A (plan:117-118).

ELI10: The guard fails when the file holds something the reader neither reads nor lists as a known gap. To know what's "read", it needs a list. Today that knowledge is scattered: one line of code per layer group in AepLayer.Parse, one constant per text key used at its own spot in the extractor. If the guard keeps its own copy, the two can drift. Worse, if someone removes a read but leaves the guard's copy alone, the guard says "read" for something that isn't read, which is exactly the silent gap this PR exists to stop.

Stakes: a hand-kept copy can hide the next layer-styles gap. One table the reader itself walks can't disagree with the reader.

Recommendation: A) the reader's own tables, because then the guard checks what the reader does, not what someone remembered to write down.

Pros / cons:
A) Reader's tables — ✅ can't drift; the guard proves the real behavior ❌ a small refactor: Parse walks a list of root groups, and the extractor reads keys through a table.
B) Hand-kept list — ✅ no change to reader code ❌ two lists to keep in step; a stale entry hides a real gap.

Net: A costs a small refactor and removes the one way the guard could lie.
Header: Read sets
Options:
A) Reader's own tables (recommended)
AepLayer.Parse walks an internal list of the root groups it reads, and the extractor reads each text key through an internal table (key, member). The guard reads both tables, so it can't disagree with the reader. Small refactor of Parse's group lookups and the extractor's key reads, covered by the existing corpus tests.
B) Hand-kept list in the test
ReaderCompletenessTests.cs keeps its own list of the groups and keys the reader reads. No reader refactor. Each new read must be added in two places, and a stale entry hides a gap.

State: approved
Actual answer: A) Reader's own tables (recommended), D4, 2026-12-09
Accepted scope: AepLayer.Parse walks an internal list of the root groups it reads (replacing its one-off TryGetValue lookups), and the extractor reads each text key through an internal table of (key, member) for the character sheet and for the paragraph sheet; the guard reads both tables. The existing corpus tests cover the refactor; no hand-kept copy in the test.
History: none

### R3: which text keys the guard checks
Finding: A3, INFORMATIONAL, confidence 9/10, docs/designs/2026-12-09-reader-completeness-plan.md:117-118, Section 1 (Claude)
Plan baseline: original proposal (plan:117-118): the guard fails on any key "neither read nor on an explicit list of known gaps".
Runtime evidence: every sheet holds all 92 character and 42 paragraph keys (probe above). After PR A reads its 28 named settings (17 character, 11 paragraph) plus today's 10 (8 character, 2 paragraph), 67 character and 29 paragraph keys remain, and the corpus changes only 3 of them (character 68, paragraph 24 and 34) [measured: scratch dump of every varying text path]. Root groups: 18 present, 8 unread after #62 (layer_roots.py).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R3 text keys checked | every present key | every present key: about 96 known-gaps entries, most "never changes in the corpus; meaning unknown" | only keys whose value differs between the scanned files: 3 entries today; a key starts failing the day a file changes it |
| R3 root groups checked | every present group | every present group | every present group (unchanged: few, and #62's gap was one) |
| R1 absent key reads | null (D3) | null (D3) | null (D3) |
| R2 source of "read" | reader's tables (D4) | reader's tables (D4) | reader's tables (D4) |
| Other choices | — | unchanged, pending | unchanged, pending |

Question D5:
D5 — Which text keys should the guard check: every key in a sheet, or only the ones whose value changes somewhere in the scanned files? Project: AepSharp reader completeness, PR A (plan:117-118).

ELI10: After Effects writes all 92 character keys and 42 paragraph keys in every run, whether you touched them or not. After this PR reads its 28 new settings, about 96 keys are still unread, but the corpus changes only 3 of them. Checking every key means a known-gaps list of about 96 entries, nearly all saying "never changes; we don't know what it is". Checking only keys that change means a list of 3, and any other key fails the guard the day a corpus case (or the private set) changes it, which is exactly when we can learn what it means and read it. Layer groups are checked either way, since there are few of them and #62's gap was one.

Stakes: with A, a list of about 96 entries that can't be verified, so it gets skimmed. With B, a key nobody has ever changed isn't flagged, but nothing could have tested reading it either.

Recommendation: B) keys that change, because every entry on the list is then a real, testable gap, and the guard fires at the moment a gap becomes testable.

Pros / cons:
A) Every key — ✅ names every unread key now ❌ about 96 entries of "meaning unknown"; noise hides the real ones.
B) Keys that change — ✅ 3 real entries; fires when a file changes a new key ❌ an unread key that no file changes stays silent.

Net: B keeps the list short enough to stay true; A documents more but proves nothing more.
Header: Text keys
Options:
A) Every key present
The guard fails on any character or paragraph key in any sheet that is neither read nor listed. The known-gaps list starts with about 96 text entries, most marked "never changes in the corpus". Root groups: every present group.
B) Keys that change (recommended)
The guard fails on a character or paragraph key whose value differs between the scanned files' sheets and that is neither read nor listed: 3 entries today (character 68, paragraph 24 and 34). Root groups: every present group, as in A.

State: approved
Actual answer: B) Keys that change (recommended), D5, 2026-12-09
Accepted scope: the guard fails on a character or paragraph key whose value differs between the scanned files' sheets and that is neither read (D4's tables) nor on the known-gaps list; the list starts with 3 text entries (character 68, paragraph 24 and 34). Root groups: every present group must be read or listed.
History: none

### R4: paragraph settings per paragraph or per layer
Finding: A4, INFORMATIONAL, confidence 8/10, docs/designs/2026-12-09-reader-completeness-plan.md:123 and :180, Section 1 (Claude), design-twice
Plan baseline: original proposal (plan:123, :180): a new AepTextParagraph per paragraph run, listed by AepLayer.TextParagraphs; TextJustification stays as the first paragraph's.
Runtime evidence: the extractor reads only the first paragraph's sheet today (src/AepSharp/EngineModel/EngineTextExtractor.cs:120-133, FirstParagraphStyle); a document holds one paragraph run span per paragraph (plan:62, /0/5/0[]).
Design-twice: shape 1 (plan) is a public AepTextParagraph per paragraph with flat members, as AepTextRun is per style run; shape 2 is flat members on AepLayer read from the first paragraph, as TextJustification is today (no new class, but a second paragraph's indent or spacing is lost). Depth: shape 1 hides the paragraph-run layout behind one list; shape 2 is smaller but loses data. Red flag 6 (two ways to do one task): AepLayer.TextJustification and the first paragraph's Justification; fix in either shape: TextJustification is documented and computed as TextParagraphs[0].Justification, one owner.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R4 paragraph settings | proposal: per paragraph | AepTextParagraph per paragraph, AepLayer.TextParagraphs; TextJustification computed from the first | flat members on AepLayer from the first paragraph only, as TextJustification |
| R1 absent key reads | null (D3) | null (D3) | null (D3) |
| R2 source of "read" | reader's tables (D4) | reader's tables (D4) | reader's tables (D4) |
| R3 keys checked | keys that change (D5) | keys that change (D5) | keys that change (D5) |
| Other choices | — | unchanged, pending | unchanged, pending |

Question D6:
D6 — Should paragraph settings be read for each paragraph, or once per layer from the first paragraph? Project: AepSharp reader completeness, PR A (plan:123, :180).

ELI10: A text layer can hold several paragraphs, and each can have its own indents, spacing and direction. Today AepSharp reads only the first paragraph's alignment (TextJustification). Option A adds an AepTextParagraph for each paragraph, the way AepTextRun already exists for each style run. Option B adds the new settings straight onto AepLayer, from the first paragraph only: simpler, but a second paragraph with a different indent would be reported wrong.

Stakes: PrixRender's rule is to render exactly as After Effects does. Per-layer settings would render a multi-paragraph layer wrong whenever its paragraphs differ.

Recommendation: A) per paragraph, because it reports what each paragraph really has, matches how AepTextRun already works, and TextJustification simply becomes the first paragraph's value.

Pros / cons:
A) Per paragraph — ✅ exact for every paragraph; mirrors AepTextRun ❌ one new public class and list.
B) Per layer — ✅ no new class ❌ wrong for a layer whose paragraphs differ; breaks the exact-match rule.

Net: A costs one small class and is the only option that is exact.
Header: Paragraphs
Options:
A) Per paragraph (recommended)
A public AepTextParagraph per paragraph run (its text and its paragraph settings), listed by AepLayer.TextParagraphs in order. AepLayer.TextJustification stays, documented and computed as the first paragraph's. Tests: a two-paragraph document with different settings reads each.
B) Per layer
The paragraph settings become members of AepLayer, read from the first paragraph only, as TextJustification is today. No new class. A second paragraph's different settings are not reported.

State: approved
Actual answer: A) Per paragraph (recommended), D6, 2026-12-09
Accepted scope: a public AepTextParagraph per paragraph run (its text and its paragraph settings), listed in order by AepLayer.TextParagraphs; AepLayer.TextJustification stays, documented and computed as TextParagraphs[0].Justification (one owner, red flag 6 fixed); a test reads a two-paragraph document whose paragraphs differ.
History: none

Section 1 summary. Findings, most severe first:
- [INFORMATIONAL] (confidence: 9/10) plan:158 — "After Effects stores only a text setting's changes" is false: every span's sheet holds every key. Resolved by D3 (null when absent) and the correction above.
- [INFORMATIONAL] (confidence: 9/10) plan:117-118 — the guard's checked set would be about 96 unverifiable keys. Resolved by D5.
- [INFORMATIONAL] (confidence: 8/10) plan:117-118 — the guard's "read" set had no source; a hand copy would drift (red flag 8). Resolved by D4.
- [INFORMATIONAL] (confidence: 8/10) plan:123, :180 — per paragraph or per layer; TextJustification a second way to read the first paragraph (red flag 6). Resolved by D6.
Failure mode for the new path: a damaged text document (a NaN, a negative span length, a wrong type) meets ApplyTextDocument's try, which catches only InvalidDataException (src/AepSharp/AepLayer.cs:970-990), and the extractor's span clamp (src/AepSharp/EngineModel/EngineTextExtractor.cs:186-192). The existing reads use pattern matches (`is EngineNumber`), which return null on a wrong type instead of throwing; the new reads must do the same, so nothing else escapes (Section 3 tests a wrong type, a NaN and an out-of-range number). Security: none (a reader of local files, no new I/O). Distribution: public members added to the existing NuGet package; no new artifact.
Dispositions: A1 accepted (D3), A2 accepted (D4), A3 accepted (D5), A4 accepted (D6).

### Section 2: Code quality

### R5: how a setting with a partly known set of values is exposed
Finding: C1, INFORMATIONAL, confidence 8/10, docs/designs/2026-12-09-reader-completeness-plan.md:135-142 (API), Section 2 (Claude)
Plan baseline: original proposal (plan API block): enums for kerning, font baseline, baseline direction, digit set, leading type, direction, line join and composer; what an unknown stored value reads is unstated.
Runtime evidence: the codebase has two conventions: TextJustification is an enum read through a range check, anything else null (src/AepSharp/AepLayer.cs:979-981); FontCaps is a raw int with its values in the doc comment (src/AepSharp/AepTextRun.cs:32-36). The corpus shows only some values of each setting (digit set 0, 1, 2; After Effects also offers Farsi).
Comparison grid:

| Choice | Current | A | B | C |
|---|---|---|---|---|
| R5 enum-like settings | unstated | enum; a value outside the verified members reads null, as TextJustification | raw int, values listed in the doc comment, as FontCaps | enum plus a raw int member beside it, as AepMask.Mode and ModeCode |
| R1–R4 | D3–D6 | unchanged | unchanged | unchanged |
| Other choices | — | unchanged, pending | unchanged, pending | unchanged, pending |

Question D7:
D7 — How should the new settings that take one of a few values (kerning, font baseline, baseline direction, digit set, line join, leading type, direction, composer) be exposed, given the corpus shows only some of their values? Project: AepSharp reader completeness, PR A (plan:135-142, the API block).

ELI10: These settings store a small number, like 0 for "no kerning" and 2 for "optical". The corpus confirms some of the numbers but not all; digit set has a Farsi value the corpus never uses, for example. The codebase already does this two ways: TextJustification is a named list (an enum), and a number outside the list reads null; FontCaps is just the number, with its meanings in the doc comment. A third way (used by masks) gives both: the named value and the raw number.

Stakes: a named value is easier for callers and harder to misread. An unverified number that reads null tells a renderer "unknown, don't trust this layer", which fits the exact-match rule; the raw number lets a caller handle values we haven't named yet.

Recommendation: A) enum, unknown reads null, because it matches TextJustification, the closest sibling, and null is the honest answer for a value nobody has verified.

Pros / cons:
A) Enum, unknown is null — ✅ clear API, matches TextJustification, no invented meanings ❌ a real but unverified value (Farsi digits) reads null until it is verified.
B) Raw int — ✅ never loses a value ❌ callers decode magic numbers; a second convention spreads.
C) Enum plus raw int — ✅ both ❌ eight extra members, two ways to read one setting (red flag 6).

Net: A is the smallest clear API; the cost is that unverified values wait for a corpus case.
Header: Enum values
Options:
A) Enum, unknown is null (recommended)
Each setting is a nullable enum holding only the values verified in the corpus or py-aep; any other stored value reads null, through a range check as TextJustification does. A corpus test asserts every stored value maps to a member.
B) Raw int
Each setting is an int? holding the stored number, its known meanings listed in the doc comment, as FontCaps does. No enums added.
C) Enum plus raw int
Each setting gets a nullable enum (unknown values null) and an int? with the stored number beside it, as AepMask has Mode and ModeCode. Twice the members.

State: approved
Actual answer: A) Enum, unknown is null (recommended), D7, 2026-12-09
Accepted scope: kerning, font baseline, baseline direction, digit set, line join, leading type, direction and composer are nullable enums in Enums.cs holding only values verified in the corpus or py-aep; any other stored value reads null through a range check, as TextJustification does; a corpus test asserts every stored value maps to a member.
History: none

### R6: one span walker for style runs and paragraph runs
Finding: C2, INFORMATIONAL, confidence 8/10, src/AepSharp/EngineModel/EngineTextExtractor.cs:181-199, Section 2 (Claude), shared code
Plan baseline: original proposal (plan:123): an AepTextParagraph per paragraph run; how its text is cut is unstated.
Runtime evidence: ExtractStyledRuns walks a run array's spans, cuts the text by each span's length with a clamp against corrupt lengths ("clamp to [0, remaining] so the cursor never rewinds", :186-192), and finds each span's sheet at /0/0/<key> (:196-198). Paragraph runs have the same layout under key 5 instead of 6 (plan:62, the probe above). Callers: ExtractStyledRuns (existing, :171-219) and the paragraph extractor (proposed by D6; assumption: same span layout, confirmed by the probe's parent keys 0, 5, 6). Shared-code rubric: helper `Spans(string text, EngineArray spans, string sheetKey)` returning (slice, sheet) pairs, private to EngineTextExtractor; about 20 implementation lines moved, about 20 not duplicated, net saving about 15 to 20 lines; the clamp is the reliability gain (one copy to get right); blast radius: both run kinds' text, covered by the existing styled-run tests plus the new paragraph tests.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R6 paragraph text cutting | unstated | one private span walker shared by style runs and paragraph runs, with the existing clamp | a second copy of the loop and clamp for paragraph runs |
| R1–R5 | D3–D7 | unchanged | unchanged |
| Other choices | — | unchanged, pending | unchanged, pending |

Question D8:
D8 — Should paragraph runs and style runs share one piece of code that cuts the text into spans? Project: AepSharp reader completeness, PR A (src/AepSharp/EngineModel/EngineTextExtractor.cs:181-199).

ELI10: Style runs are read by walking a list of spans, each with a length, cutting the text into pieces. That loop has a safety clamp so a damaged length can't make text repeat or overflow. Paragraph runs are stored the same way, just under a different key. We can move the loop into one small private helper both use, or copy it for paragraphs.

Stakes: two copies of the clamp means two places to get a corruption guard right; a fix to one could miss the other.

Recommendation: A) share it, because the clamp is a safety guard and one copy can't drift; the helper is private and small.

Pros / cons:
A) Share — ✅ one clamp, about 15 to 20 lines fewer ❌ touches the existing style-run loop (covered by its tests).
B) Copy — ✅ leaves existing code alone ❌ two copies of a corruption guard.

Net: A is smaller and safer; its risk is covered by existing tests.
Header: Span walker
Options:
A) Share one walker (recommended)
A private Spans(text, spans, sheetKey) in EngineTextExtractor yields each span's text and sheet, with the existing clamp; ExtractStyledRuns and the new paragraph extractor both use it. Existing styled-run tests cover the move; a test with a corrupt span length covers paragraphs.
B) Copy the loop
The paragraph extractor gets its own span loop and clamp. ExtractStyledRuns is untouched. Two copies of the clamp to keep in step.

State: approved
Actual answer: A) Share one walker (recommended), D8, 2026-12-09
Accepted scope: a private Spans(text, spans, sheetKey) in EngineTextExtractor yields each span's text and sheet with the existing clamp; ExtractStyledRuns and the new paragraph extractor both use it; the existing styled-run tests (EngineStyledRunTests.cs:83, the corrupt span length) cover the move, and a paragraph test with a corrupt span length covers the new caller.
History: none

### R7: a run's auto leading uses its own paragraph's factor
Finding: C3, INFORMATIONAL, confidence 9/10, src/AepSharp/EngineModel/EngineTextExtractor.cs:100, :107, :209, :227-236, Section 2 (Claude): an existing defect the per-paragraph read (D6) exposes
Plan baseline: not in the plan. The plan claims no existing member changes what it reads (plan:172-173).
Runtime evidence: `var paragraphStyle = FirstParagraphStyle(runArray);` (:100) is passed to every run (:107, `ExtractStyledRuns(runArray, paragraphStyle)`), and Leading reads `paragraphStyle.Get(EngineDataSchema.AutoLeadingFactor)` (:234): a run in a later paragraph whose auto-leading factor differs reads the first paragraph's. The corpus never changes the factor (key 7 is absent from the dump of varying keys), so no corpus value changes. Existing tests: EngineTextLayoutTests.cs:120, :132, :146 (single-paragraph documents).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R7 auto leading's factor | the first paragraph's, for every run | the run's own paragraph's (from D6's paragraph runs) | the first paragraph's, documented as such |
| Regression contract | — | preserve: every corpus Leading value and EngineTextLayoutTests :120, :132, :146 unchanged; intended change: a run in a later paragraph with a different factor reads its own; assert: a built two-paragraph document with factors 1.2 and 1.5 at size 40 reads 48 and 60 | preserve: everything; assert: none new |
| CHANGELOG | — | an upgrade-table row for AepTextRun.Leading | none; a doc-comment note |
| R1–R6 | D3–D8 | unchanged | unchanged |

Question D9:
D9 — Should a text run's auto line spacing use its own paragraph's leading factor instead of the first paragraph's? Project: AepSharp reader completeness, PR A (src/AepSharp/EngineModel/EngineTextExtractor.cs:100, :209, :234).

ELI10: With auto leading on, a run's line spacing is its font size times its paragraph's auto-leading factor (1.2 by default). AepSharp reads the factor from the first paragraph only, and uses it for every run. So if a later paragraph has a different factor, its runs report the wrong Leading. Once this PR reads every paragraph (D6), the fix is one line: pass each run its own paragraph's sheet. The corpus never changes the factor, so no corpus value moves.

Stakes: a wrong line spacing renders differently from After Effects, against the exact-match rule. The fix changes what AepTextRun.Leading reads for such a run, so it needs an upgrade-table row.

Recommendation: A) fix it, because the per-paragraph data now exists, the change is small, and every existing value is pinned by a regression test.

Pros / cons:
A) Fix — ✅ exact line spacing for every paragraph ❌ a changed reading (an upgrade-table row), checked only by a built document since the corpus never varies the factor.
B) Keep — ✅ no changed reading ❌ a known wrong value stays, documented.

Net: A trades one upgrade-table row for a correct reading.
Header: Leading fix
Options:
A) Fix, with regression tests (recommended)
Each run's auto leading uses its own paragraph's factor. Regression contract: every corpus Leading value and EngineTextLayoutTests :120, :132, :146 stay as they are; a built two-paragraph document with factors 1.2 and 1.5 at size 40 reads 48 and 60. CHANGELOG: an upgrade-table row for AepTextRun.Leading.
B) Keep the first paragraph's
Leading keeps using the first paragraph's factor for every run, documented on AepTextRun.Leading. No changed reading, no new tests.

State: approved
Actual answer: A) Fix, with regression tests (recommended), D9, 2026-12-09
Accepted scope: each run's auto leading uses its own paragraph's factor (from D6's paragraph runs). Regression contract: every corpus Leading value and EngineTextLayoutTests.cs:120, :132, :146 stay unchanged; a built two-paragraph document with factors 1.2 and 1.5 at size 40 reads 48 and 60. CHANGELOG: an upgrade-table row for AepTextRun.Leading (plan:172-173 amended).
History: none

Section 2 summary. Findings, most severe first:
- [INFORMATIONAL] (confidence: 9/10) src/AepSharp/EngineModel/EngineTextExtractor.cs:100, :209, :234 — every run's auto leading uses the first paragraph's factor. Resolved by D9 (fix, with a regression contract).
- [INFORMATIONAL] (confidence: 8/10) plan:135-142 — unknown values of enum-like settings unstated; two conventions in the codebase. Resolved by D7.
- [INFORMATIONAL] (confidence: 8/10) src/AepSharp/EngineModel/EngineTextExtractor.cs:181-199 — paragraph runs need the same span walk and clamp. Resolved by D8.
Error handling: covered by the Section 1 failure-mode note (pattern-matched reads, the span clamp). Technical debt: none added; D4 removes one-off lookups. Diagrams: the plan's tables only; no ASCII diagram to keep accurate.
Dispositions: C1 accepted (D7), C2 accepted (D8), C3 accepted (D9).

### Section 3: Tests

Framework: xUnit with SkippableFact (CLAUDE.md: `dotnet test`; corpus tests skip without `AEPSHARP_CORPUS`, the private
set without `AEPSHARP_PRIVATE_AEP`, test/AepSharp.Tests/TestSupport.cs:27-44). Read: EngineTextExtractor.cs:80-240 and
EngineStyledRunTests.cs (its builder `Span(...)` and the clamp test at :81). Correction to the D2 arrangement, no change
in behavior: built-document tests for character settings extend EngineStyledRunTests.cs, whose builder already makes
style spans; paragraph tests go in EngineTextExtractorTests.cs; corpus cases in CorpusTests.cs.

```
CODE PATHS                                               USER FLOWS (library callers)
[+] AepLayer.Parse root groups (D4's table)              [+] A renderer reads an After Effects file
  ├── [★★  TESTED] read groups parse — CorpusTests         ├── [GAP] a run's faux bold, scale, baseline shift
  ├── [GAP] present, not read, not listed → guard fails    │         match After Effects — CorpusTests rows
  └── [GAP] listed but now read → stale entry fails        └── [GAP] a two-paragraph layer's indents and
[+] Guard, text keys (D5)                                            spacing per paragraph
  ├── [GAP] a changing key, not read or listed → fails   [+] The private set (manual, D10)
  ├── [GAP] a changing key on the list → passes            └── [GAP] guard over 128 templates
  ├── [GAP] a key that never changes → ignored
  └── [GAP] a listed key now read → stale entry fails
[+] Character settings (17 keys, D3, D7)
  ├── [GAP] each corpus case's value, and case 000's
  ├── [GAP] key absent → null
  ├── [GAP] wrong type or NaN → null, nothing thrown
  └── [GAP] enum value outside the members → null
[+] Paragraph runs (D6, D8)
  ├── [★★★ TESTED] span clamp, style runs — EngineStyledRunTests.cs:81
  ├── [GAP] two paragraphs with different settings
  ├── [GAP] corrupt paragraph span length → clamped
  ├── [GAP] closing \r dropped from the last paragraph only
  └── [GAP] TextJustification equals TextParagraphs[0]
[+] Leading (D9, regression contract)
  ├── [★★  TESTED] one paragraph — EngineTextLayoutTests.cs:120, :132, :146
  └── [GAP] factors 1.2 and 1.5 at size 40 → 48 and 60

COVERAGE: 2/19 paths tested today (11%)  |  Code paths: 2/17  |  User flows: 0/3 (the plan adds the rest)
QUALITY: ★★★:1 ★★:2  |  GAPS: 17, all unit or corpus tests (no E2E, no eval)
```
Legend: ★★★ behavior + edge + error  |  ★★ happy path  |  ★ smoke check

Required tests (approved by D3–D9; value cards):
1. ReaderCompletenessTests.GuardFindsNoUnlistedGap (corpus and `test/AepSharp.Tests/data`, and the private set when set).
   Value: protects=a stored root group or a changing text key is read or listed; fails_when=a new group or key appears unread (the #62 class); why_new=no test checks what is not read; seam=D4's internal tables; no_claim=keys no scanned file changes
2. ReaderCompletenessTests.KnownGapsListHoldsNoStaleEntry. Value: protects=every list entry is still unread and still present; fails_when=a reader starts reading a listed item; why_new=keeps the list true; seam=D4's tables; no_claim=none beyond protects
3. CorpusTests, one row per character and paragraph setting in the plan's tables (the case's value and case 000's).
   Value: protects=each setting reads After Effects' value; fails_when=a wrong key, scale or sign; why_new=none read today; seam=none; no_claim=values the corpus never sets
4. EngineStyledRunTests: a sheet missing a key, a wrong type, a NaN, an out-of-range enum value each read null.
   Value: protects=D3 and D7; fails_when=a cast throws or invents a value; why_new=new members; seam=none; no_claim=none beyond protects
5. EngineTextExtractorTests: two paragraphs with different indents and direction; a corrupt paragraph span length;
   the closing \r; TextJustification equals TextParagraphs[0].Justification.
   Value: protects=D6 and D8; fails_when=paragraphs share the first's sheet or the clamp is lost; why_new=paragraphs are new; seam=none; no_claim=a corpus file with differing paragraphs (none exists)
6. EngineTextLayoutTests: factors 1.2 and 1.5 at size 40 read 48 and 60; :120, :132, :146 unchanged.
   Value: protects=D9's regression contract; fails_when=Leading uses the first paragraph's factor again; why_new=only one-paragraph tests exist; seam=none; no_claim=After Effects' own two-factor file (none in the corpus)
7. CorpusTests: every stored enum-like value maps to a member (D7).
   Value: protects=no corpus value reads null; fails_when=a verified value is missing from an enum; why_new=D7's range check; seam=none; no_claim=values outside the corpus

Tests made obsolete: none.

### R8: run the guard over the private set before PR A is marked ready
Finding: T1, INFORMATIONAL, confidence 7/10, docs/designs/2026-12-09-reader-completeness-plan.md:121 and :184, Section 3 (Claude)
Plan baseline: original proposal (plan:121, :184): "The private set runs it too (on the work machine), which can only add entries"; before or after merge left open.
Runtime evidence: the private set is read only when AEPSHARP_PRIVATE_AEP is set (test/AepSharp.Tests/TestSupport.cs:36-44); it lives on the work machine, and no CI runs it since #60 removed the self-hosted workflow.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R8 private-set guard run | open | before PR A is marked ready: one `dotnet test --filter ReaderCompleteness` on the work machine; any new gaps go on the list in PR A | after PR A merges, whenever the suite next runs there; new gaps go on the list in a follow-up |
| R1–R7 | D3–D9 | unchanged | unchanged |
| Other choices | — | unchanged, pending | unchanged, pending |

Question D10:
D10 — Should the guard be run over the private set (128 templates, on your work machine) before PR A is marked ready, or after it merges? Project: AepSharp reader completeness, PR A (plan:121, :184).

ELI10: The guard test reads the corpus here, and also the private set when its folder is set. Only your work machine has the private set, and no CI runs it. If it finds settings the corpus doesn't, they need entries on the known-gaps list (or the guard fails there). Running it before marking PR A ready means those entries land with PR A. Running it later means the guard fails at work after merge, and a follow-up adds them.

Stakes: the private set is real templates, the best evidence of what PrixRender meets. Running it first costs one filtered test run at work; running it later leaves main failing there until a follow-up.

Recommendation: A) before ready, because it's one filtered run, and it keeps main green on every machine that runs the suite.

Pros / cons:
A) Before ready — ✅ PR A carries every real gap; main stays green at work ❌ a step on the work machine before marking ready.
B) After merge — ✅ no wait ❌ main fails at work until a follow-up; real templates' gaps are found later.

Net: A costs one test run and avoids a red main.
Header: Private set
Options:
A) Before ready (recommended)
Before PR A is marked ready, run `dotnet test --filter ReaderCompleteness` with AEPSHARP_PRIVATE_AEP set on the work machine; any new gaps go on the known-gaps list in PR A (names and keys only, no template content).
B) After merge
PR A is marked ready on the corpus alone. The private set's gaps surface when the suite next runs at work, and a follow-up PR adds them to the list.

State: approved
Actual answer: A) Before ready (recommended), D10, 2026-12-09
Accepted scope: before PR A is marked ready, the user runs `dotnet test --filter ReaderCompleteness` with AEPSHARP_PRIVATE_AEP set on the work machine; any new gaps go on the known-gaps list in PR A, recorded by match name or key only, never template content.
History: none

### R9: the trial measurement for the unnamed text keys
Finding: T2, INFORMATIONAL, confidence 7/10, docs/designs/2026-12-09-reader-completeness-plan.md:184, :188, Section 3 (Claude)
Plan baseline: original proposal (plan:188): `measure/text-unnamed-keys`, what character key 68 and paragraph keys 24 and 34 are.
Runtime evidence: the corpus changes these keys only by byte edits (cases 734, 732; 727 a paragraph reset), so no After Effects action is known to set them; D5 keeps them on the known-gaps list. The trial catalogue already holds text measurements (docs/designs/after-effects-trial-readiness.md:152-155).
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R9 unnamed text keys | proposed measurement | add `measure/text-unnamed-keys` to the trial catalogue: in After Effects, read each key's effect by setting it in a saved file and reading the panel and `textDocument` back | no measurement; the keys stay on the known-gaps list until a corpus case or the private set shows them |
| R1–R8 | D3–D10 | unchanged | unchanged |

Question D11:
D11 — Should the After Effects trial measure what the three unnamed text keys (character 68, paragraph 24 and 34) do? Project: AepSharp reader completeness, PR A (plan:184, :188).

ELI10: Three text keys change in the corpus only because someone edited the file's bytes, so we don't know what setting they are. They stay on the known-gaps list either way (D5). The trial could find out: open a file with each key changed in After Effects and see what the panels and scripting report. That adds one item to the trial's list of things to check while the free trial window is open.

Stakes: unknown keys can't be read. If one turns out to change how text renders, PrixRender would want it; but each trial item costs time in a limited window.

Recommendation: A) measure them, because it costs one item in a catalogue that already measures text, and it's the only way to name these keys.

Pros / cons:
A) Measure — ✅ the only route to naming them ❌ one more trial item in a limited window.
B) Don't — ✅ keeps the trial shorter ❌ the keys stay unnamed until a real file changes them.

Net: A is cheap and turns three unknowns into answers or known non-issues.
Header: Unnamed keys
Options:
A) Measure in the trial (recommended)
Add `measure/text-unnamed-keys` to the trial catalogue (after-effects-trial-readiness.md's measure list): set each key in a saved file, open it in After Effects, record what the Character and Paragraph panels and `textDocument` show. The keys stay on the known-gaps list until then.
B) Don't measure
No trial item. The three keys stay on the known-gaps list until a corpus case or the private set changes one, when the guard fires.

State: approved
Actual answer: A) Measure in the trial (recommended), D11, 2026-12-09
Accepted scope: `measure/text-unnamed-keys` is added to the trial catalogue (after-effects-trial-readiness.md's measure list): set character key 68 and paragraph keys 24 and 34 in a saved file, open it in After Effects, record what the Character and Paragraph panels and `textDocument` show. The keys stay on the known-gaps list until then.
History: none

### R10: the trial measurement for item comments
Finding: T3, INFORMATIONAL, confidence 7/10, docs/designs/2026-12-09-reader-completeness-plan.md:190, Section 3 (Claude); premise P10
Plan baseline: original proposal (plan:190): `measure/item-comment`, After Effects' own cmta for an item comment, and a layer comment if it has one.
Runtime evidence: no corpus file holds a cmta chunk (scratch count: 0 of 24 files); py-aep reads it (models/items/item.py:77). PR B's AepItem.Comment would be tested only on a built chunk.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R10 item comment evidence | proposed measurement | add `measure/item-comment`: After Effects saves an item with a comment (and a layer comment, if After Effects has one); PR B reads that file | no measurement; PR B tests a built cmta from py-aep's layout only |
| R1–R9 | D3–D11 | unchanged | unchanged |

Question D12:
D12 — Should the After Effects trial save an item with a comment, so PR B's AepItem.Comment is checked against a real file? Project: AepSharp reader completeness, PR B (plan:190).

ELI10: After Effects lets you write a comment on a project item. py-aep says it's stored in a chunk called cmta, but no file in our corpus has one, so PR B could only test a chunk we build ourselves from py-aep's description. The trial could save one real file with a comment, and PR B would read that.

Stakes: without a real file, the comment reader rests on py-aep's word alone; if the encoding differs, comments would read wrong. Templates rarely carry comments, and PrixRender doesn't render them.

Recommendation: A) measure, because one saved file turns an unverified premise (P10) into a tested one, and it's a small item.

Pros / cons:
A) Measure — ✅ a real file to test against ❌ one more trial item.
B) Don't — ✅ shorter trial ❌ AepItem.Comment ships tested only against our own reading of py-aep.

Net: A is a small cost to verify the one PR B reader with no corpus evidence.
Header: Comment
Options:
A) Measure in the trial (recommended)
Add `measure/item-comment` to the trial catalogue: in After Effects, add a comment to an item (and to a layer, if After Effects offers one) and save; PR B's tests read that file. AepItem.Comment waits on it.
B) Don't measure
No trial item. PR B tests AepItem.Comment on a cmta chunk built from py-aep's layout only, and documents that no After Effects file has confirmed it.

State: approved
Actual answer: A) Measure in the trial (recommended), D12, 2026-12-09
Accepted scope: `measure/item-comment` is added to the trial catalogue: in After Effects, add a comment to an item (and to a layer, if After Effects offers one) and save; PR B's tests read that file, and AepItem.Comment waits on it.
History: none

### R11: the trial measurement for the layer groups
Finding: T4, INFORMATIONAL, confidence 7/10, docs/designs/2026-12-09-reader-completeness-plan.md:191, Section 3 (Claude)
Plan baseline: original proposal (plan:191): `measure/layer-groups`, a layer with Casts Shadows on, a plane with curvature, and audio levels at −6 dB, saved by After Effects.
Runtime evidence: every stored Material, Extrusion and Plane option in the corpus is at its default (scratch value dump: e.g. Casts Shadows 0 on 591 layers, Plane Curvature 0 on 9); Audio Levels is empty on every layer. PR B's MaterialOptions, PlaneOptions and AudioLevels would read only defaults in tests.
Comparison grid:

| Choice | Current | A | B |
|---|---|---|---|
| R11 layer-group evidence | proposed measurement | add `measure/layer-groups`: After Effects saves a 3D layer with Casts Shadows on, a plane with curvature, and a layer with audio levels at −6 dB; PR B reads each non-default value | no measurement; PR B tests only the corpus defaults, read-only as Layer Styles |
| R1–R10 | D3–D12 | unchanged | unchanged |

Question D13:
D13 — Should the After Effects trial save layers with non-default 3D material, plane and audio-level settings, so PR B's layer groups are checked against changed values? Project: AepSharp reader completeness, PR B (plan:191).

ELI10: PR B exposes five layer groups the reader skips today (3D material, extrusion, plane, source options, audio levels). In the corpus, every one of these settings sits at its default, and audio levels are never stored. A reader that only ever sees defaults can't prove it reads a changed value right. The trial could save one file with Casts Shadows on, a curved plane and audio at −6 dB.

Stakes: without it, PR B's groups are tested only at defaults; a wrong key or scale for a changed value would go unnoticed. These settings matter for 3D and audio templates, which PrixRender meets less often than text.

Recommendation: A) measure, because the groups are read-only until verified anyway, and one file gives them changed values to verify against.

Pros / cons:
A) Measure — ✅ changed values to test against ❌ one more trial item (three settings in one file).
B) Don't — ✅ shorter trial ❌ the groups are verified only at their defaults.

Net: A is one file and turns default-only coverage into real coverage.
Header: Layer groups
Options:
A) Measure in the trial (recommended)
Add `measure/layer-groups` to the trial catalogue: one saved file with a 3D layer with Casts Shadows on, a plane with curvature, and a layer with audio levels at −6 dB; PR B's tests read each changed value.
B) Don't measure
No trial item. PR B tests the groups only at the corpus defaults, read-only as Layer Styles are, and documents that no changed value has been read.

State: approved
Actual answer: A) Measure in the trial (recommended), D13, 2026-12-09
Accepted scope: `measure/layer-groups` is added to the trial catalogue: one saved file with a 3D layer with Casts Shadows on, a plane with curvature, and a layer with audio levels at −6 dB; PR B's tests read each changed value.
History: none

Section 3 summary. Findings, most severe first:
- [INFORMATIONAL] (confidence: 7/10) plan:121, :184 — when the private set runs the guard. Resolved by D10 (before ready).
- [INFORMATIONAL] (confidence: 7/10) plan:188 — unnamed text keys. Resolved by D11 (trial measurement).
- [INFORMATIONAL] (confidence: 7/10) plan:190 — no corpus comment. Resolved by D12 (trial measurement).
- [INFORMATIONAL] (confidence: 7/10) plan:191 — layer groups only at defaults. Resolved by D13 (trial measurement).
Test gaps: 17 paths, each covered by required tests 1–7 above. Regression contract: D9's.
Dispositions: T1 accepted (D10), T2 accepted (D11), T3 accepted (D12), T4 accepted (D13).


### Section 4: Performance

No issues found. Scale: a style span's sheet holds 92 keys and a paragraph span's 42 [measured: probe above];
EngineDict.Get is a linear scan of its entries (src/AepSharp/EngineModel/EngineValue.cs:18-24), so the 17 new
character reads cost about 1,600 key comparisons a span, and the corpus's largest documents hold a few spans: well
under a millisecond a layer [estimated]. The guard walks every layer and text document of the corpus (24 files) and,
when set, the private set (128 files); it opens each file once, as CorpusTests does. No caches, I/O or loops over
unbounded data are added.
Dispositions: none.

### Outside voice (Codex, gpt-6.2-astra, plan review)

Completed, VERDICT: FINDINGS, 9 findings. Verified against the code: 1, 3, 4, 5, 6, 8, 9 confirmed by reading the cited lines; 7 confirmed by the corpus (settings-a.aep holds cases 623-630); 2 a factual correction, applied to plan:178-180 without a question.

### R12: a style run that spans paragraphs with different auto-leading factors
Finding: CX1, High, src/AepSharp/EngineModel/TextDocumentEdit.cs:120; EngineTextExtractor.cs:171-219, outside voice (Codex)
Plan baseline: D9: each run's auto leading uses its own paragraph's factor; a run crossing a paragraph break is not considered.
Runtime evidence: Style runs and paragraph runs are independent span lists. RebuildStyles joins a neighbour of the same style into the run before it (TextDocumentEdit.cs:120-124), across paragraph breaks; After Effects likewise keeps one style span for same-styled multi-paragraph text. One AepTextRun.Leading can't hold 48 and 60.
Question:
D14 — When one text run spans two paragraphs whose auto-leading factors differ, what should its Leading read? Project: AepSharp reader completeness, PR A (EngineTextExtractor.cs:171-219).

ELI10: A style run (one font, size, colour) can cover several paragraphs. D9 makes Leading use the run's own paragraph's factor, but such a run has two. Proposed change: Leading reads null for that run (auto leading on, factors differ), and the caller computes each line's spacing from TextParagraphs. Runs are not split, so TextRuns.Count doesn't change.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Leading null when a run's paragraphs' auto-leading factors differ; runs not split; a built document with one style span over factors 1.2 and 1.5 reads null; same-factor spans read the value.
B) Keep this row's current value: Leading uses the paragraph where the run starts, documented.
C) Investigate before choosing: Check in the trial how After Effects stores and renders such a span before choosing.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D14, 2026-12-09
Accepted scope: Leading null when a run's paragraphs' auto-leading factors differ; runs not split; a built document with one style span over factors 1.2 and 1.5 reads null; same-factor spans read the value.
History: none

### R13: known-gap exemptions for empty root groups hold only while empty
Finding: CX3, High, plan:129; KnownReadGaps.cs (proposed), outside voice (Codex)
Plan baseline: The three always-empty groups (Layer Overrides, Data Group, Layer Sets) go on the known-gaps list by name.
Runtime evidence: Corpus survey: the three groups are present and empty on every layer. A name-only entry lets a later file with data in one of them pass the guard.
Question:
D15 — Should a known-gaps entry for an always-empty root group exempt it only while it is empty? Project: AepSharp reader completeness, PR A (plan:129).

ELI10: Three layer groups are always empty in the files we have, so the plan lists them as known gaps by name. If a future file puts data inside one, the guard would still pass. Proposed change: such entries carry "empty only", and the guard fails when the group has children; a built layer with a populated Layer Overrides group tests it.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Entries for the three empty groups are marked empty-only; the guard fails on a populated instance; a test with a populated group.
B) Keep this row's current value: Name-only entries, as planned.
C) Investigate before choosing: Survey the private set first (D10's run) before choosing.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D15, 2026-12-09
Accepted scope: Entries for the three empty groups are marked empty-only; the guard fails on a populated instance; a test with a populated group.
History: none

### R14: the guard refuses a configured private set that yields no files
Finding: CX4, High, test/AepSharp.Tests/TestSupport.cs:39-49, outside voice (Codex)
Plan baseline: D10: the user runs the guard with AEPSHARP_PRIVATE_AEP set before PR A is ready.
Runtime evidence: CorpusAndPrivateFiles adds the private folder only `if (!string.IsNullOrEmpty(folder) && Directory.Exists(folder))` (:44) and skips only when both are empty (:46): a mistyped path passes having scanned no private file.
Question:
D16 — Should the guard fail when AEPSHARP_PRIVATE_AEP is set but contributes no .aep files, and print how many files each source scanned? Project: AepSharp reader completeness, PR A (TestSupport.cs:44).

ELI10: D10 depends on the guard really reading the private set. Today a wrong folder path is silently ignored, so the run passes with zero private files. Proposed change: the guard fails if the variable is set but finds no files, and its output names the count per source.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Guard fails when AEPSHARP_PRIVATE_AEP is set and yields no .aep; per-source file counts in its output; a test sets the variable to a missing folder.
B) Keep this row's current value: Keep the shared helper's silent skip.
C) Investigate before choosing: Check how other corpus tests rely on the silent skip first.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D16, 2026-12-09
Accepted scope: Guard fails when AEPSHARP_PRIVATE_AEP is set and yields no .aep; per-source file counts in its output; a test sets the variable to a missing folder.
History: none

### R15: enum-like values map by exact number
Finding: CX9, Medium, src/AepSharp/EngineModel/EngineTextExtractor.cs:108; AepLayer.cs:979-981, outside voice (Codex)
Plan baseline: D7: nullable enums with a range check, as TextJustification does.
Runtime evidence: `(int)j.Value` (:108) truncates before the range check, so 1.5 reads as member 1; a range check also accepts gaps between verified codes.
Question:
D17 — Should the new enum settings map only an exact whole stored number that is a declared member, instead of D7's truncate-then-range check? Project: AepSharp reader completeness, PR A (EngineTextExtractor.cs:108).

ELI10: The TextJustification precedent cuts the stored number to a whole number before checking it's in range, so a damaged 1.5 reads as 1, and an undeclared value inside the range would read as an undefined enum. Proposed change: the value must be a whole number and a declared member, or it reads null; tests cover 1.5 and an in-range undeclared value.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Exact whole-number match to a declared member, else null; tests with 1.5 and an undeclared in-range value. TextJustification keeps its existing behavior.
B) Keep this row's current value: D7's truncate-then-range check.
C) Investigate before choosing: Survey stored values for non-integers first.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D17, 2026-12-09
Accepted scope: Exact whole-number match to a declared member, else null; tests with 1.5 and an undeclared in-range value. TextJustification keeps its existing behavior.
History: none

### R16: PR B's new root groups reach the trial walk and the time-base walk
Finding: CX5, High, test/AepSharp.Tests/Trial/TrialComparison.cs:322-330; src/AepSharp/AepLayer.cs:802-806, outside voice (Codex)
Plan baseline: D4: Parse walks an internal list of the root groups it reads.
Runtime evidence: The trial's AepSharp-side walk names each root (:322-330), and AssignTimeBase's walk lists them again (AepLayer.cs:803-805); AfterEffectsDefaults.cs:20-23 already lists Material Options values. A new group read only in Parse is missing from both.
Question:
D18 — Should PR B's new layer groups be added to the trial comparison's walk and the keyframe time-base walk, ideally from D4's table? Project: AepSharp reader completeness, PR B (TrialComparison.cs:322; AepLayer.cs:803).

ELI10: Two other places walk a layer's groups by name: the trial comparison (which reports values AepSharp misses) and the step that gives keyframes their times. If PR B only adds groups to Parse, the trial still reports them missing and animated material settings get no keyframe times. Proposed change: both walks take D4's table; PR B tests an animated material option and reviews the trial baseline change.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Both walks use D4's root-group table; a test with an animated Material option checks keyframe times; the trial baseline diff is reviewed in PR B.
B) Keep this row's current value: Add the groups to each walk by hand in PR B.
C) Investigate before choosing: Look at both walks during PR B's plan before choosing.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D18, 2026-12-09
Accepted scope: Both walks use D4's root-group table; a test with an animated Material option checks keyframe times; the trial baseline diff is reviewed in PR B.
History: none

### R17: Interpretation stays in step after ReplaceSource
Finding: CX6, Medium, src/AepSharp/AepItem.cs:77, outside voice (Codex)
Plan baseline: Scope 6: AepItem.Interpretation read at parse.
Runtime evidence: ReplaceSource rewrites sspc and refreshes the live item (AepItem.cs:77); a parse-only Interpretation would keep the old movie's loop and conformed rate.
Question:
D19 — Should AepItem.Interpretation be refreshed when ReplaceSource rewrites the source, and tested against the reopened file? Project: AepSharp reader completeness, PR B (AepItem.cs:77).

ELI10: Replacing footage with a still rewrites the source record. If Interpretation is read only when the file opens, it would still describe the old movie until reopened. Proposed change: ReplaceSource refreshes it, and a test compares it right after replacement with the saved-and-reopened item.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): ReplaceSource refreshes Interpretation; a test compares it after replacement with the reopened item.
B) Keep this row's current value: Interpretation read at parse only, documented as stale after ReplaceSource.
C) Investigate before choosing: Decide in PR B's plan.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D19, 2026-12-09
Accepted scope: ReplaceSource refreshes Interpretation; a test compares it after replacement with the reopened item.
History: none

### R18: project settings expected per file
Finding: CX7, Medium, plan:71-85; src/AepSharp/AepProject.cs:211, outside voice (Codex)
Plan baseline: The project-settings table names corpus cases (623, 625, 628, ...) as evidence.
Runtime evidence: Those cases are compositions in settings-a.aep and share one project header; a case can't show a changed project setting against 000-base of the same file.
Question:
D20 — Should PR B's project-settings tests expect values per file (settings-a/b/c), with a trial-saved file for any setting no pair of files changes? Project: AepSharp reader completeness, PR B (plan:71-85).

ELI10: Project settings live once per file, not per composition. The plan cites compositions as cases, but all of settings-a's cases share one header, so they can't prove a setting changed. Proposed change: tests expect values per file, and a setting not distinguished by settings-a/b/c gets a trial-saved file.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Per-file expected values; a trial-saved file for any setting settings-a/b/c don't distinguish.
B) Keep this row's current value: Keep per-case citations.
C) Investigate before choosing: Survey the three headers before PR B's plan.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D20, 2026-12-09
Accepted scope: Per-file expected values; a trial-saved file for any setting settings-a/b/c don't distinguish.
History: none

### R19: optional idta and sspc fields checked against record length
Finding: CX8, Medium, test/AepSharp.Tests/FootageSourceTests.cs:35-38, outside voice (Codex)
Plan baseline: Scope 4 and 6: label at idta byte 0x3A; interpretation fields from sspc.
Runtime evidence: The fixtures build a 20-byte idta and a 64-byte sspc (FootageSourceTests.cs:35-38); reading 0x3A or later sspc offsets unconditionally would throw on them.
Question:
D21 — Should PR B read the label and each interpretation field only when its record is long enough, null otherwise? Project: AepSharp reader completeness, PR B (FootageSourceTests.cs:35).

ELI10: Some records are shorter than the offsets PR B wants (test files use a 20-byte item record; the label is at byte 58). Reading past the end would make today's readable files fail. Proposed change: each field is read only if the record holds it, else null; the short fixtures keep passing.

Recommendation: A) apply, because it closes the gap the finding names at small cost.
Options:
A) Apply this change (recommended): Each optional field bounds-checked against its record's length, null when absent; the existing short fixtures stay green.
B) Keep this row's current value: Read fixed offsets and lengthen the fixtures.
C) Investigate before choosing: Decide in PR B's plan.
D) Defer this proposed change only.

State: approved
Actual answer: A) Apply this change (recommended), D21, 2026-12-09
Accepted scope: Each optional field bounds-checked against its record's length, null when absent; the existing short fixtures stay green.
History: none

Outside voice dispositions: CX1 accepted (D14), CX2 applied as a factual correction (plan:178-180), CX3 accepted (D15),
CX4 accepted (D16), CX5 accepted (D18), CX6 accepted (D19), CX7 accepted (D20), CX8 accepted (D21), CX9 accepted (D17).
No remaining disagreement between the reviewers.


### R20: TextJustification uses D17's exact match (TODO)
Finding: TODO-1, Final planning decisions; src/AepSharp/AepLayer.cs:979-981, EngineTextExtractor.cs:108
Plan baseline: D17 left TextJustification's truncate-then-range check alone.
Runtime evidence: `(int)j.Value` (:108) truncates; the corpus stores only whole numbers 0–6.
Options: A) Add to TODOS.md B) Skip C) Build it now in PR A (recommended)
State: approved
Actual answer: C) Build it in PR A (recommended), D22, 2026-12-09
Accepted scope: TextJustification uses D17's helper in PR A; a test with 1.5 reads null; an upgrade-table row for AepLayer.TextJustification (a non-whole stored value now reads null).
History: none

Approval readiness: PASS. Checked R1–R20 against actual answers D3–D22 (D1, D2 in the Scope Challenge). Regression
contract carried forward exactly from D9. No deferrals; no pending records.

## Review output

### NOT in scope
- PR B (scope 3–6: project settings, labels and comments, layer groups, interpretation): split out by D1 and D2; its
  amendments D12, D13, D18–D21 are recorded above for its own plan and review.
- Writing any of the new settings: this is read-only work; edits come with the writer work, not here.
- Naming character key 68 and paragraph keys 24 and 34: waits on the trial measurement (D11).
- Splitting style runs at paragraph breaks: D14 chose a null Leading instead, so TextRuns.Count never changes.

### What already exists
- The span walk and its clamp, `EngineTextExtractor.ExtractStyledRuns` (:171-219): reused for paragraph runs through
  one private walker (D8; rubric in R6: about 20 lines moved, 15 to 20 not duplicated, one clamp).
- `EngineDataSchema` key constants: extended, now read through (key, member) tables the guard also reads (D4).
- `TextJustification`'s range check (AepLayer.cs:979-981): replaced by D17's exact-match helper, shared by every text
  enum (D17, D22).
- `TestSupport.CorpusAndPrivateFiles` (:39-49): reused by the guard, which adds the configured-but-empty check (D16).
- py-aep's text key map (text_document.py:283-499): the source of key meanings, checked against corpus cases.

### Diagram: reading a text document after PR A

```
EngineTextExtractor.Extract(root)
  ├── run array /1/1[]/0
  │     ├── Spans(text, styleRuns, "6") ──► AepTextRun ×n      (char key table, D4; null if absent, D3)
  │     │                                       └── Leading ◄── auto? factor of its paragraph(s):
  │     │                                                       one factor → size × factor (D9)
  │     │                                                       factors differ → null (D14)
  │     └── Spans(text, paraRuns, "5")  ──► AepTextParagraph ×m (para key table, D4)
  │                                             └── [0].Justification ──► AepLayer.TextJustification (D6)
  └── enum keys ──► ExactMember<T>(number) ──► member | null   (D17, D22)

ReaderCompletenessTests (corpus + test data + private set, D16 counts)
  root groups ──► read (Parse table) | listed | listed empty-only and empty (D15) | FAIL
  text keys   ──► value changes across files? ──► read | listed | FAIL      (D5)
  list entries ──► still unread and present? ──► ok | FAIL (stale)
```

### Failure modes

| Path | Realistic failure | Covered by | Seen as |
|---|---|---|---|
| Character and paragraph keys | wrong type, NaN, or a corrupt sheet | required test 4; pattern matches, no casts | null, no exception |
| Enum keys | 1.5 or an undeclared code | D17 tests | null |
| Paragraph spans | negative or huge span length | D8's shared clamp; required test 5 | clamped text |
| Leading | a run over two factors | D14 test | null |
| Guard | a new After Effects version adds a key or group | the guard itself | test failure naming it |
| Guard | private path mistyped | D16 | test failure |
| Guard | data in an "always empty" group | D15 | test failure |

Critical gaps: none. Every path has a test, and none fails silently.

### Worktree parallelization strategy
Sequential implementation, no parallelization opportunity: PR A's tasks all touch the text extractor and its tests.

## Implementation Tasks
Synthesized from this review's findings. Each task derives from a specific finding above. Run with Claude Code or
Codex; checkbox as you ship. Estimates assume ~30x for features, ~50x for tests.

- [ ] **T1 (P1, human: ~3h / CC: ~10min)** — guard — reader tables, the guard and the known-gaps list
  - Surfaced by: Section 1 — R2 (D4), R3 (D5); outside voice R13 (D15), R14 (D16)
  - Files: src/AepSharp/AepLayer.cs, src/AepSharp/EngineModel/EngineDataSchema.cs, test/AepSharp.Tests/ReaderCompletenessTests.cs, test/AepSharp.Tests/KnownReadGaps.cs, test/AepSharp.Tests/TestSupport.cs
  - Verify: `dotnet test --filter ReaderCompleteness` with AEPSHARP_CORPUS; fails on today's gaps before T2–T3
- [ ] **T2 (P1, human: ~4h / CC: ~15min)** — text — 17 character settings and exact-match enums
  - Surfaced by: Section 1 — R1 (D3); Section 2 — R5 (D7); outside voice R15 (D17); TODO R20 (D22)
  - Files: src/AepSharp/AepTextRun.cs, src/AepSharp/Enums.cs, src/AepSharp/EngineModel/EngineTextExtractor.cs, src/AepSharp/AepLayer.cs, test/AepSharp.Tests/EngineStyledRunTests.cs, test/AepSharp.Tests/CorpusTests.cs
  - Verify: required tests 3, 4, 7; D17 and D22 tests
- [ ] **T3 (P1, human: ~4h / CC: ~15min)** — text — paragraph runs, the shared span walker, Leading
  - Surfaced by: Section 1 — R4 (D6); Section 2 — R6 (D8), R7 (D9); outside voice R12 (D14)
  - Files: src/AepSharp/AepTextParagraph.cs, src/AepSharp/AepLayer.cs, src/AepSharp/EngineModel/EngineTextExtractor.cs, test/AepSharp.Tests/EngineTextExtractorTests.cs, test/AepSharp.Tests/EngineTextLayoutTests.cs
  - Verify: required tests 5, 6; D14 test; EngineStyledRunTests.cs:81 still green
- [ ] **T4 (P1, human: ~30min / CC: ~5min)** — docs — readiness doc, trial catalogue, CHANGELOG
  - Surfaced by: Scope 7; Section 3 — R9–R11 (D11–D13); D9, D22 upgrade rows
  - Files: docs/designs/after-effects-trial-readiness.md, CHANGELOG.md
  - Verify: the three measure entries present; two upgrade-table rows (Leading, TextJustification)
- [ ] **T5 (P1, human: ~15min / CC: user step)** — private set — run the guard at work before ready
  - Surfaced by: Section 3 — R8 (D10)
  - Files: test/AepSharp.Tests/KnownReadGaps.cs (entries only)
  - Verify: `dotnet test --filter ReaderCompleteness` with AEPSHARP_PRIVATE_AEP set; file counts printed

_No new tasks from Section 4 (Performance)._ PR B's amendments (D12, D13, D18–D21) go into PR B's own plan.

### Unresolved decisions
None.

### Completion summary
- Step 0: Scope Challenge — scope accepted as-is (D1 moved scope 3–6 to PR B; D2 the smaller arrangement)
- Reality rows: 7/7 applicable rows emitted (`PLAN_REALITY` line), 3 unverified premises
- Architecture Review: 4 issues found
- Code Quality Review: 3 issues found
- Test Review: diagram produced, 17 gaps identified (4 findings)
- Performance Review: 0 issues found
- NOT in scope: written
- What already exists: written
- TODOS.md updates: 1 item proposed to user (built in PR A, D22)
- Failure modes: 0 critical gaps flagged
- Unresolved decisions: 0 in this review
- Outside voice: Codex (gpt-6.2-astra), completed, 9 findings (8 decided D14–D21, 1 factual correction)
- Parallelization: 1 lane, 0 parallel / 5 sequential
- Lake Score: 20/20 = answers picking the recommended complete option / answers scored

## GSTACK REVIEW REPORT

| Review | Trigger | Why | Runs | Status | Findings |
|--------|---------|-----|------|--------|----------|
| CEO Review | `/plan-ceo-review` | Scope & strategy | 0 | — | — |
| Outside Review | Codex CLI (`codex exec`), from `/plan-eng-review` | Independent 2nd opinion | 1 | completed | 9 findings, all resolved (D14–D21, one correction) |
| Eng Review | `/plan-eng-review` | Architecture & tests (required) | 1 | ISSUES OPEN | 11 issues, 0 critical gaps (all resolved by decisions) |
| Design Review | `/plan-design-review` | UI/UX gaps | 0 | — | — |
| DX Review | `/plan-devex-review` | Developer experience gaps | 0 | — | — |

- **OUTSIDE COVERAGE:** codex, plan-review, completed, 9 findings (3 High on PR A, 1 High and 3 Medium on PR B, 1 Medium enum precedent, 1 correction).
- **CROSS-MODEL:** Claude (native sections) and Codex gpt-6.2-astra overlapped on the enum convention (D7 vs CX9) and the private-set run (D10 vs CX4); Codex alone found the cross-paragraph style span (CX1), the name-only empty-group exemption (CX3) and PR B's parallel walks (CX5).
- **VERDICT:** no review CLEAR; eng review status issues_open means 11 findings mapped to approved tasks, none open — eng review required by the status rule; ready to implement per the decisions.

NO UNRESOLVED DECISIONS
