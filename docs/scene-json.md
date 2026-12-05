# Scene JSON versions

`aepdump scene <file.aep>` prints a project's compositions, layers, timing, transforms, keyframes, effects and
text as JSON for renderers and other tools. The first field, `schemaVersion`, says which version of the format
follows.

## Reading transform values

A layer's `transform` holds static values only. An animated property is left out of `transform`, and its keys
are in the layer's `animated` list; an expression is in the layer's `expressions` list. A transform value is at
its After Effects default only when it is absent from `transform` **and** neither `animated` nor `expressions`
lists it.

For a layer whose Position is separated, `transform.position` is one `[x, y, z]` built from X, Y and Z Position.
A `null` element is an animated dimension: take it from that dimension's entry in `animated`.

`animated` and `expressions` list only properties After Effects uses. A 2D layer can keep Z Position, Orientation
and X/Y Rotation, with their keys and expression, from when it was 3D; After Effects ignores them, so on a 2D
layer they are not listed, and a separated position's z is its stored value or 0. A camera or light layer is
always 3D. On a 2D layer the z of a three-component value (an unseparated Position, Anchor Point or Scale, static
or in its keys) is still written as stored, and a renderer should ignore it.

## When the version changes

The version goes up when a renderer has to change to read the output correctly:

- a field changes type (a number becomes a number or `null`, a value becomes a list);
- a field changes meaning or unit;
- a field is removed or renamed;
- a list's entries change meaning, or entries a renderer used are dropped.

A new optional field does not change the version: a reader should ignore fields it does not know. Nor does a new
value of a string field such as `blendingMode`: a reader should treat a value it does not know as unsupported.

## Versions

| Version | Output | Change |
|---|---|---|
| 1 | AepSharp up to 0.16.1, and `main` between #29 and #30 | No `schemaVersion` field. Separated Position: an animated dimension took its default (the composition centre for x and y, 0 for z) when another dimension had a static value, and `position` was left out when none had. Output from `main` between #29 and #30 (never released) already has version 2's `null` dimensions, so a reader of output with no version field should accept `null` in `position`. |
| 2 | #30 and later | `schemaVersion` is written first. For a layer whose Position is separated, an animated dimension of `transform.position` is `null` (see above). |

Since 0.16.1 (#28), `animated` and `expressions` list only properties After Effects uses: the keys and
expression of a separated Position, and of X/Y/Z Position while Position is not separated, are left out.
That release came before `schemaVersion`, so it is part of version 1.

Since #31, a 2D layer's Z Position, Orientation and X/Y Rotation are no longer listed in `animated` or
`expressions`. The version stays 2: version 2 already told renderers to ignore Z keys on a 2D layer, and
Orientation and X/Y Rotation do nothing on a 2D layer in After Effects, so a renderer that draws a 2D layer as
After Effects does reads this output the same way. A tool that used these entries to see what a 2D layer kept
from when it was 3D no longer finds them.

Since 0.18.0, a text layer's `text.content` keeps trailing spaces, whitespace-only text and empty last
paragraphs; only the closing `\r` After Effects ends every text document with is left out (before, all trailing
spaces, tabs and line breaks were). Paragraphs are separated by `\r`. The version stays 2: the field keeps its
type and meaning and now holds the text as After Effects lays it out. No text in the corpus changes. One
exception: a text document AepSharp cannot parse structurally (none in the corpus) is read by a fallback that
keeps trailing spaces but gives `""` for whitespace-only text.
