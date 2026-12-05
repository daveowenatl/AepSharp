# Plan: editing a text layer's Source Text

Status: implemented on feat/source-text-tree, 2026-12-04 (both steps in one branch: the edit is small).

## Goal

`AepLayer.SetSourceText(string text)` replaces a text layer's characters, keeps every style and
paragraph setting, and saves a file After Effects opens and lays out correctly. Today the README says
"changing Source Text is not supported yet". Styling changes (font, size, colour) are out of scope.

## What After Effects stores

The text lives in the layer's `btds[ADBE Text Document]` as a `LIST btdk`. Its payload is not chunks but
an EngineData dictionary: `<< >>`, `[ ]`, `/names`, numbers, and strings written as `(` + `FE FF` +
UTF-16BE + `)` with `\` escapes. EffectCraft (`crates/aep/src/export/text.rs`, `textdoc.rs`,
`docs/aep-format.md` 3.10) has verified the paths below. `RUN` = `/1/1[0]/0`.

| Part | Path | Note |
|---|---|---|
| text | `RUN/0` | every paragraph, the last one included, ends in `\r`; a line break is `\r` too |
| paragraph runs | `RUN/5/0[n]/1` | lengths in UTF-16 units, including each `\r` |
| style runs | `RUN/6/0[n]/1` | lengths in UTF-16 units; the last one reaches the final `\r` |
| manual kerning | `RUN/8/0[n]/1` | one entry per stretch of characters; present in 79 of 3,706 documents |
| composed layout | `/1/1[0]/1/2` | lines and glyph positions After Effects caches; EffectCraft writes `[ ]` and After Effects lays the text out again |

## What the files show (survey, 2026-12-04)

`btdk_survey.py` (session scratchpad) read 3,706 documents in 152 files (EffectCraft corpus,
`C:\tmp\aep-extract`, the test data):

- A tree that keeps every number, name and string as its raw bytes, written back with After Effects'
  spacing (EffectCraft's `textdoc::write`), returns **all 3,706 byte for byte**.
- **Every layer holds one document**: no keyed Source Text anywhere.
- In every document, the paragraph runs and the style runs each sum to the text's UTF-16 length.
- Every document has the composed layout; 79 have manual kerning.

`RifxWriter` already recomputes every size from the tree, and the `btdk` payload is
`RifxList.RawPayload`, so a longer or shorter document needs no size bookkeeping.

## Design

1. **A lossless EngineData tree** (`EngineModel/EngineTree.cs`, internal). It is a port of EffectCraft's
   `TNode`: dictionaries and arrays, with every other value an atom of raw bytes. `Parse` and `Write`
   must round-trip byte for byte. The existing `EngineDataParser` stays for reading: it decodes to
   doubles and strings and cannot write back.
2. **The edit** (`AepLayer.SetSourceText`):
   - Normalize line breaks to `\r` and append the closing `\r`.
   - Write `RUN/0` as a UTF-16BE string, escaping `(`, `)` and `\`.
   - **Paragraph runs:** one run per paragraph, each a clone of the old run at the same position
     (extra paragraphs copy the last), so alignment and indents carry over.
   - **Style runs:** the first version keeps the style runs only when the text has a single style run.
     That run's length becomes the new length. A multi-style text is refused, since there is no clear
     mapping of styles onto new characters.
   - **Manual kerning:** drop `RUN/8` (EffectCraft never writes it). The kerning was tied to the old
     characters anyway. After Effects switches automatic kerning (style `/11`) to 0, none, when manual
     kerning is applied (EffectCraft 554), and the edit leaves `/11` as stored, so such a text is set
     with no kerning rather than with Metrics. `RUN/7` (the last manual amount) is kept; it also appears
     in documents without manual kerning.
   - **Per-paragraph layout runs:** 327 documents keep `/1/1[0]/1/1/0`, one run per paragraph whose
     lengths always equal the paragraph runs'. They are rebuilt the same way; a document where they do
     not match is refused.
   - **Composed layout:** set `/1/1[0]/1/2` to `[ ]`, as EffectCraft does.
   - Replace `RawPayload`, then refresh `SourceText`, `TextRuns` and friends from the new bytes.
3. **Refusals** (`InvalidOperationException`, nothing written):
   - the layer has no `btdk`, or only the anomalous-block fallback found its text;
   - the document doesn't parse, or lacks the paths above;
   - the Source Text `tdbs` has keys, since none was sampled and each key presumably carries its own
     document;
   - the text has more than one style run (first version);
   - the text contains a character After Effects stores differently: U+0003 is a paragraph break
     (EffectCraft maps it to `\r`), and other control characters were not sampled.
4. **Left as is, documented:**
   - an enabled Source Text expression still decides what renders;
   - the Essential Graphics panel's own stored value (`AepEssentialProperty`) is not changed;
   - the `btgu/pgui` ID is kept: After Effects changed it on a re-save (EffectCraft 399 against 400),
     but an edit in place is not a copy.

## Verification without After Effects

- **Round-trip:** parse and write every corpus `btdk`; the bytes must be identical (corpus test).
- **Self-consistency:** after `SetSourceText`, re-read the project:
  - `SourceText` equals the new text;
  - the runs sum to its length;
  - every other chunk is byte-identical to the original.
- **Against After Effects' own edits:** EffectCraft's samples 110/113 (`A`, `Hello`) and 243 (`A\rB`) are
  the same layer saved by After Effects with different text. Set the text of one to another's and
  compare the documents, ignoring the composed layout and the ID. **They are not in the pinned corpus**
  (its 37 entries hold no numbered samples). Look for such a pair in `C:\tmp\aep-extract`, otherwise
  record that the output was checked only by a re-read and by EffectCraft's prior art.
- **Opening in After Effects:** not available here. The PR says so; the empty composed layout relies on
  EffectCraft's tested behaviour (`t3`).

## Decisions (2026-12-04)

1. A multi-style text is refused for now.
2. `AepLayer.Name` is read only from the layer's own name chunk, never from its text, so it is not changed.
3. Version 0.16.0.

## Steps

1. `EngineTree` + corpus round-trip test (one PR).
2. `SetSourceText` with the refusals, the self-consistency tests and the README (second PR, or the same
   one if small).
