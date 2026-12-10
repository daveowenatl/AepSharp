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

Every new member is null (or the type's default for a bool After Effects defaults) where the file stores nothing, as
`AepTextRun`'s members are; where After Effects stores only a change from its default (text sheets, layer styles), the
member reports the default named in its documentation, not null, and the test pins which.

## Tests

- The guard and its stale-entry test (scope 1), over the corpus and `test/AepSharp.Tests/data`.
- One corpus test per table row, asserting the case's value and the base case's default (for text, `text.aep` case
  000's layer).
- A per-run test: `styles.aep` 340 (two styles in one layer) reads each run's own value.
- A per-paragraph test: a document with two paragraphs of different indents, built from case 560's bytes.
- Labels: item labels over the corpus (each of the six values), a layer label, a built `cmta` comment.
- Layer groups: Material Options' defaults read from 3d.aep; a refused edit throws as Layer Styles' does.
- Interpretation: the movie and sequence fixtures in `FootageWriteTests` read back what they set.
- CHANGELOG: all under Unreleased, ### Added. Nothing changes what an existing member reads, so no upgrade-table rows
  (the eng review checks that claim against the per-paragraph justification).

## Open questions for the eng review

1. **One PR or two?** Recommended: two. PR A is the guard and text (scope 1, 2, 7), the largest and the one PrixRender's
   rendering depends on. PR B is the rest (scope 3–6). The guard lands first, with every PR B item on its list, and
   PR B empties those entries.
2. **Paragraph settings per paragraph or per layer?** Recommended: per paragraph (`TextParagraphs`), since a document
   can hold several. `TextJustification` stays as the first paragraph's, documented as such.
3. **Defaults or null** for a text setting the sheet omits? Recommended: the default, as above, since After Effects
   shows it; null only where the document has no sheet at all.
4. **The private set:** run the guard there before merge, so its gaps land on the list in this PR, or after?
5. **Unnamed keys:** keep them on the list, or measure them in the trial (`measure/text-unnamed-keys`)?

## Trial measurements this adds

- `measure/text-unnamed-keys`: what character key 68 and paragraph keys 24 and 34 are (the corpus sets them only by
  byte edits).
- `measure/item-comment`: After Effects' own `cmta` for an item comment, and a layer comment if it has one.
- `measure/layer-groups`: a layer with Casts Shadows on, a plane with curvature, and audio levels at −6 dB, saved by
  After Effects, so those groups are read from a non-default value.

## Implementation tasks (draft, for the eng review to settle)

- [ ] **R1** — The guard and the known-gaps list, failing on today's gaps; the stale-entry test.
- [ ] **R2** — Character settings on `AepTextRun`.
- [ ] **R3** — `AepTextParagraph` and `TextParagraphs`.
- [ ] **R4** — Readiness doc's gap list replaced; CHANGELOG. (End of PR A.)
- [ ] **R5** — Project settings.
- [ ] **R6** — Labels and comments.
- [ ] **R7** — Layer groups, read only.
- [ ] **R8** — Footage interpretation, sharing the writer's offsets.
- [ ] **R9** — CHANGELOG. (End of PR B.)
