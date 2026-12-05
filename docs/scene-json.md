# Scene JSON versions

`aepdump scene <file.aep>` prints a project's compositions, layers, timing, transforms, keyframes, effects and
text as JSON for renderers and other tools. The first field, `schemaVersion`, says which version of the format
follows.

## When the version changes

The version goes up when a renderer has to change to read the output correctly:

- a field changes type (a number becomes a number or `null`, a value becomes a list);
- a field changes meaning or unit;
- a field is removed or renamed.

A new optional field does not change the version: a reader should ignore fields it does not know.

A transform value absent from the output is at its After Effects default.

## Versions

| Version | AepSharp | Change |
|---|---|---|
| 1 | up to 0.16.1 (#28) | The output before `schemaVersion` existed; it has no version field. |
| 2 | #29 and later | `schemaVersion` is written first. For a layer whose Position is separated, `transform.position` is `[x, y, z]` with `null` for an animated dimension, whose keys are in the layer's `animated` list (version 1 wrote the composition centre for it). Z counts as animated only on a 3D layer. An animated Position that is not separated is left out of `transform`, as in version 1. |

Since 0.16.1 (#28), `animated` and `expressions` list only properties After Effects uses: the keys and
expression of a separated Position, and of X/Y/Z Position while Position is not separated, are left out.
That release came before `schemaVersion`, so it is part of version 1.
