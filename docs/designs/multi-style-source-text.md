# Plan: setting the Source Text of a text with several styles

Status: implemented on feat/multi-style-source-text, 2026-12-05. Follows `source-text-editing.md`, which
refused this case.

## Goal

`AepLayer.SetSourceText(string text)` today refuses a text with more than one style run ("setting it is
not supported yet"). Templates use exactly these texts for the values a renderer fills in: a price whose
`$` is superscript, a value whose first empty line is set smaller. The goal is to accept them, keep every
style, and give each new character the style a person editing the text in After Effects would expect.
Changing a style (font, size, colour) stays out of scope.

## What the files show (survey, 2026-12-05)

A throwaway test read every text document in 153 files (the EffectCraft corpus, the 128 production
templates in `C:\tmp\aep-extract`, the test data): 3,707 documents.

- **3,607 have one style run, 90 have two, 10 have three.** No document has more.
- **No two neighbouring runs hold the same style.** After Effects merges them, so a writer must too.
- **The 100 documents come in 11 shapes**, all short except two disclaimers:
  - a leading symbol in its own style: `$` then `250/mo` (superscript `/13`, size `/1`, baseline shift
    `/9`); `/` then `mo`;
  - a first, empty paragraph in its own size and leading: `\r` then `small print\r`;
  - a closing empty paragraph in its own size: `$` | `8,000` | `\r\r`;
  - one character in another font or style inside a long disclaimer (`/0` font, `/68`);
  - `H` | `el` | `lo\r`, the range-style samples of the corpus (`styles.aep`, `text.aep`: fill colour
    `/53`, size `/1`).
- **Style boundaries are not paragraph boundaries** in 64 of the 100, so styles cannot be mapped
  paragraph by paragraph.
- The slots that differ between neighbouring runs: `/13` superscript (46 documents), `/1` size (45),
  `/5` leading (36), `/68` (8), `/9` baseline shift (6), `/0` font (4), `/53` fill colour (2).

## The mapping

The typical edit replaces the value and keeps what surrounds it: `$250/mo` becomes `$1,299/mo`, and the
`$` must stay superscript while the digits keep their own style. Mapping character `n` to old character
`n` (EffectCraft's export does this for text it builds itself) breaks as soon as the value changes length
before a styled end. In the survey's `$` | `8,000` | `\r\r`, setting `$9,999,999` plus a line break gives
the last digits the empty paragraph's size, and setting `$9` plus a line break gives that paragraph the
digits' size.

The proposal is the rule a text editor applies when the user selects a span and types over it:

1. **Line breaks first.** The new text is stored as today (`\n` and `\r\n` become `\r`, a closing `\r`
   is added) and compared with the stored old text, closing `\r` included.
2. **Common prefix and suffix keep their styles.** The longest common prefix, then the longest common
   suffix of what remains, keep each old character's style.
3. **The changed middle takes the styles of the old middle**, position by position: new middle
   character `i` takes the style of old middle character `min(i, old middle length - 1)`.
4. **A pure insertion** (the old middle is empty) takes the style of the character before it, or of the
   character after it when it is at the start, as typing does. **Between two styles**, it takes the right
   side in two cases: after a paragraph end (the insertion starts that paragraph), and after a symbol (not a
   letter, digit or space) when the right character is of the inserted text's kind (digit, letter, white
   space, other; the inserted text's kind is that of its first letter or digit). The greedy suffix makes this
   matter: `$` | `250` set to `$1,250` keeps `250` as the common end, so `1,` is an insertion between the `$`
   and the digits, and it belongs with the digits (found in review; the first version gave it the `$`'s
   superscript). After a space or a letter the insertion stays left: `Sale ends ` | `Friday` set to
   `Sale ends this Friday` keeps `this ` out of Friday's style (a broader first fix got this wrong).
5. **One style per surrogate pair**: a low surrogate always takes its high surrogate's style, wherever the
   prefix, the suffix or a malformed old document put the halves.
6. **Runs are rebuilt** from the per-character styles: neighbours with the same old run merge, a run
   left with no characters is dropped, and each run keeps the old run's dictionary with its new length.
   The closing `\r` is always in the common suffix, so the last run reaches it.

Examples (`|` marks a style boundary):

| Old | New | Result |
|---|---|---|
| `$` \| `250/mo` | `$1,299/mo` | `$` \| `1,299/mo` |
| `$` \| `250` | `$1,299` | `$` \| `1,299` |
| `$` \| `250` | `$1,250` | `$` \| `1,250` |
| `$` \| `8,000` \| `\r\r` | `$8,0001` + `\n` | `$` \| `8,0001` \| `\r\r` |
| `Sale ends ` \| `Friday` | `Sale ends this Friday` | `Sale ends this ` \| `Friday` |
| `\r` \| `weeks left` | `\r12 weeks left` | `\r` \| `12 weeks left` |
| `\r` \| `for 36 weeks` | `\nfor 12 weeks` | `\r` \| `for 12 weeks` |
| `\r` \| `for 36 weeks` | `for 12 weeks` | `f` \| `or 12 weeks`: the `f` takes the empty paragraph's small style |
| `$` \| `8,000` \| `\r\r` | `$9,999` + `\n` | `$` \| `9,999` \| `\r\r` |
| `$` \| `8,000` \| `\r\r` | `$9,999` | `$` \| `9,999` \| `\r`: the empty paragraph is gone, the closing break keeps its style |
| `H` \| `el` \| `lo` | `Help` | `H` \| `el` \| `p` |
| `H` \| `el` \| `lo` | `World` | `W` \| `or` \| `ld` |

The rows without a line break show the rule's limit: it cannot tell a removed paragraph from a changed
one. `SourceText` reads `\rfor 36 weeks`, so a caller that edits what it reads keeps the break.

The rule reads only the two strings and the old runs, so it is a small pure function, testable on its
own; `ReplaceText` calls it where it now refuses. A one-style text gives what it gives today.

One case no rule gets right without being told: text added in front of a styled first character.
`From $399` over `$` | `250` gives `From $` the `$`'s superscript under both rules, as typing at the start
does in After Effects. A caller that needs otherwise needs the explicit API below.

## Left as is

- **Paragraph runs** are rebuilt per paragraph as today.
- **Manual kerning** (`RUN/8`) is removed as today, even on the unchanged prefix and suffix: keeping it
  means mapping its runs the same way, and only 79 of 3,706 documents have it.
- **No API to choose the styles** (`SetSourceText` with spans and style indices). The rule covers every
  shape in the survey; an explicit API can follow if a caller needs one.

## Verification without After Effects

- **Unit tests of the mapping** for every example above, surrogate pairs, empty old and new text, and a
  text grown or shrunk across every run.
- **Round trip:** set the text of every multi-style corpus layer, save, re-read: `SourceText` is the new
  text, the style runs sum to its length, no run is empty, no neighbours are equal, and every run's
  dictionary is byte-identical to an old one.
- **Shape check:** what is written has only the shapes the survey found in files After Effects saved.
- **Opening in After Effects:** not available (no After Effects here). EffectCraft writes multi-run
  documents in its export; that and the survey are the evidence, and the PR says so.

## Decisions (2026-12-05)

1. The mapping above (prefix and suffix kept, middle positional, insertion takes its left neighbour),
   not the positional one.
2. Version 0.19.0: a call that threw now succeeds.

## Results

- Every multi-style layer of the corpus and of the 128 local templates (98 layers) takes its own text with
  every run unchanged, then a digit-swapped value and an appended phrase: the runs cover the text, none is
  empty, no neighbours are equal, and each run's dictionary is one the document already held.
- The corpus round trip sets every text layer, multi-style ones included, and restoring the old documents
  writes each binary project byte for byte. It compares whole run dictionaries, apart from their length.
- After review: in 79 of the 98 template layers that hold a number, a `1` put in front of every number keeps
  every run and its style.
- Review also found that run lengths were narrowed to 32 bits before the coverage check: a length of 2^32 + 2
  read as 2 and passed. They are now summed as stored, each checked against what is left of the text before
  it is added (CodeRabbit found that huge lengths could otherwise wrap the sum round to the text's length).
- Inserted text and its neighbours are classified as whole characters, so a digit past U+FFFF is a digit.
