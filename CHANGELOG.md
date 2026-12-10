# Changelog

All notable changes to AepSharp. The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and
versions follow [Semantic Versioning](https://semver.org/). Before 1.0 any version may break, a patch included;
this file marks what did.

Changes that are merged but not yet released are listed under Unreleased. A version is a release: it is tagged
and published to nuget.org.

**Versions 0.7.0 to 0.19.0 were never published.** They were set in the project file but never tagged, so nuget.org
has 0.2.0 to 0.6.0 and then 0.20.0, which carries their reading changes (editing stays internal). Their sections
below record what each one changed.

## Upgrading from 0.6.0 or earlier

The public API only grew, with three exceptions that can stop code compiling or change what it does:

- **`AepProject.Items`** is an `IReadOnlyDictionary<uint, AepItem>`, no longer a `Dictionary` (0.14.0). Most code
  that reads it (`TryGetValue`, `ContainsKey`, `Count`, the indexer, LINQ over `Values`) compiles as before. Code that
  changes it, names its type as `Dictionary`, or uses `Items.Values.Count` or `Items.Keys.Count` does not: `Values`
  and `Keys` are now `IEnumerable`, so use `Items.Count`. An assembly built against 0.6.0 or earlier that reads
  `Items` fails with `MissingMethodException` until it is rebuilt.
- **`AepMaskMode`**: 0 is `None` and `Unknown` is 255 (0.8.0). In 0.6.0 the enum held only `Add` and `Unknown`
  (0), so every mask that was not Add read as `Unknown`; each now reports its mode (`Subtract`, `Intersect`,
  `Lighten`, `Darken`, `Difference`, `None`). Code that tests for `Unknown`, or stored the number, behaves
  differently.
- **`CompositionLayers`, `FolderContents`, `Effects`, `Properties`, `SelectOptions` and `BackgroundColor`** are
  read-only lists, no longer `List<T>` or `byte[]` (0.21.0-preview.1). Code that reads them compiles as before; see
  that version for the code that does not.

Values read from the same file can differ, because these readings were corrected:

| Version | Member | Before | Now |
|---|---|---|---|
| 0.4.0 | `AepLayer.TrackMatteLayerId` in a file from before After Effects 2023 | the stored id | the layer above, when the layer has a matte type |
| 0.4.0 | `AepTextRun.Text` | a paragraph end at its end trimmed | kept |
| 0.5.0 | Time Remap keyframe times | NaN | the time |
| 0.6.0 | an effect's mask parameter, such as Stroke's Path | an unnamed `PropertyType` 12, `Value` null, `Dimensions` 0 | `PropertyType.Mask`, the 1-based mask index, 0 for None (null when no mask has the id), `Dimensions` 1 |
| 0.7.0 | `AepPath.InTangents`, `OutTangents` | absolute positions | offsets from their vertex, as After Effects reports them |
| 0.7.0 | `AepKeyframe.TimeBase`, key times on a stretched layer | the composition's time base | the property's own; convert with `AepLayer.ToCompositionTime`, not by adding `StartTime` |
| 0.7.0 | `AepProperty.Enabled` on an effect | always true | the effect's switch |
| 0.7.0 | colour keyframes' `Value` | null | the colour |
| 0.7.0 | Bezier points of a path | out of order | vertex, out handle, next in handle |
| 0.7.0 | `AepKeyframe.Label` | some labels misread (label 9 as 2) | the label After Effects shows |
| 0.7.0 | Anchor Point keys' ease `Speed` | divided by the source height | pixels per second |
| 0.7.0 | `AepLayer.TransformValueAt` on a stretched or reversed layer | composition time minus `StartTime` | composition time mapped through the stretch |
| 0.7.0 | a conformed footage clip's `Framerate`, `DurationSeconds` | the file's own | the conformed rate and duration |
| 0.7.0 | a popup effect parameter left at its default, when another instance of the effect set it | the other instance's choice | **null**: the parameter has no stored value |
| 0.8.0 | mask keyframe times | NaN | the time |
| 0.13.0 | an animated shape Fill Color | keys with no value | keys with their values |
| 0.13.1 | `AepLayer.Position` of a light whose hidden flag is set (ambient, environment) | null: read as separated | the position |
| 0.14.0 | an integer slider's `PropertyType` | an unnamed value, 1 | `PropertyType.OneD` |
| 0.14.2 | `Framerate`, `DurationSeconds` when the stored divisor is 0 | NaN or infinity | 0 |
| 0.16.1 | `AepLayer.SeparatedPosition` | the stored X/Y/Z values, which most layers carry while not separated | `(null, null, null)` unless `PositionDimensionsSeparated` |
| 0.17.0 | `AepProperty.IsIgnored` on a 2D layer's Z Position, Orientation, X and Y Rotation | false | true: After Effects ignores them (a camera or light is always 3D) |
| 0.18.0 | `AepLayer.SourceText` | trailing spaces, tabs and line breaks trimmed | only the closing paragraph end dropped: trailing spaces and an empty last paragraph are kept |
| 0.21.0-preview.2 | `AepProperty.IsIgnored` on a camera's or light's Opacity and Scale, and an ambient light's Position | false | true: After Effects stores them but does not use them |
| 0.21.0-preview.2 | `AepItem.Name` of an image sequence without a name of its own | its folder's name | `prefix[first-last]suffix`, as After Effects shows it (`shot_[0101-0103].exr`); a sequence imported with Force alphabetical order, its first file's name |
| 0.21.0-preview.2 | `AepItem.Name` of one layer of a Photoshop file without a name of its own | the file's name | `layer/file`, as for a layer of an Illustrator file |
| 0.21.0-preview.2 | `AepProperty.Value` and `Dimensions` of a layer's Orientation, and its keys' `Value` | null, 0, null | the X, Y and Z degrees, 3 |
| 0.21.0-preview.2 | `AepProperty.Value` of Levels' Input Black, Input White, Gamma, Output Black and Output White, and Hue/Saturation's Master Hue, Saturation and Lightness | the default in the effect's definition (for an instance whose definitions are another's copy, often that instance's value) | the value After Effects shows, from the effect's data (Levels: the RGB channel's) |
| 0.21.0-preview.3 | `AepTextRun.Leading` of a run with auto leading in a paragraph after the first, whose auto-leading factor differs from the first paragraph's | font size × the first paragraph's factor | font size × its own paragraph's factor; **null** when the run spans paragraphs whose factors differ |
| 0.21.0-preview.3 | `AepLayer.TextJustification` when the stored value is not a whole number | the value cut to a whole number | **null** |
| 0.21.0-preview.2 | `AepItem.FootageType` of a JPEG, BMP, GIF (not animated), Targa or TIFF still | `AudioVideo` (JPEG, BMP, GIF), an undefined value 46 (Targa), `Photoshop` (TIFF): its importer record's kind | `Image` |

**`FromStream` reads its stream to the end** (0.8.1). Bytes after the project are kept, so that `Save` writes them
back, and more than 16 MiB of them is refused with `InvalidDataException` (0.9.0). Pass a stream that ends where the
project does: a stream that stays open, such as a socket, blocks, and anything after an embedded project is consumed.

Files that failed to open, or opened with wrong values, now open correctly: see 0.7.1 and 0.14.2. A malformed file
throws `InvalidDataException` or `EndOfStreamException` where it used to overflow the stack or read past its data
(0.7.1): the sizes it declares are checked against the bytes present, nesting is capped (64 chunk lists, 128 levels
of text engine data), and a RIFX file whose form is not `Egg!` is refused. These checks bound each read, not the
size of the project: a large file still makes a large model.

## [Unreleased]

## [0.21.0-preview.3] - 2026-12-10

A preview, like 0.21.0-preview.1: the editing API may still change before it is final.
Install it with `dotnet add package AepSharp --prerelease`.

### Added

- `AepTextRun` reads the rest of a text run's character settings: `FauxBold`, `FauxItalic`, `HorizontalScale`,
  `VerticalScale`, `BaselineShift`, `Kerning`, `FontBaseline`, `Ligatures`, `BaselineDirection`, `Tsume`, `NoBreak`,
  `ApplyFill`, `ApplyStroke`, `StrokeOverFill`, `StrokeLineJoin`, `StrokeWidth` and `DigitSet`. Each is null when the
  run's style sheet lacks it; After Effects writes all of them. An enum setting reads only a whole stored number that
  is one of its values, and null otherwise. Checked against the EffectCraft corpus (cases 335 to 578). A text layer
  After Effects creates stores the superscript baseline until it is set.
- `AepLayer.TextParagraphs` lists the layer's paragraphs, each an `AepTextParagraph` with its text, `Justification`,
  indents, space before and after, `AutoLeadingFactor`, `LeadingType`, `AutoHyphenate`, `HangingRoman`,
  `EveryLineComposer`, `Direction` and `Composer` (corpus cases 556 to 572, and 733 for the composer). `AepLayer.TextJustification` is the first
  paragraph's.

## [0.21.0-preview.2] - 2026-12-09

A preview, like 0.21.0-preview.1: the editing API may still change before it is final.
Install it with `dotnet add package AepSharp --prerelease`.

### Added

- `AepLayer.LayerStyles` reads the layer's Layer Styles group: Blending Options, then one switch group per style with
  its parameters, read only (an edit of any of them is refused). After Effects stores every style on every layer, used
  or not, so `AepLayer.AppliedLayerStyles` lists the switch groups of the styles it draws: applied, with the eye on.
  A style applied and switched off is not listed.
  Read against After Effects' own read-back in the EffectCraft corpus (cases 951 to 988).
- `AepLayer.IsVerticalText` is true for a text layer whose lines run vertically, read from the text frame's line
  orientation (EffectCraft corpus case 575); horizontal text stores none.
- `AepItem.ReplaceSource` points a file footage item at another still image (PNG, JPEG, TIFF, Targa, BMP, GIF, or a
  Photoshop file merged), as Replace Footage does: it reads the image's header for its size, depth, alpha and colour
  profile, and keeps the item's Interpret Footage and colour settings. The path may name another machine's file
  (`ReplaceSource(path, mediaFile)`), and `Save` to a path stores the relative path After Effects falls back to.
  `AepLayer.SetSource` shows another footage item or composition in a layer, as Replace Layer Source does; the
  anchor keeps its fraction of the source, so in pixels it follows the new size. An item that held a movie or a
  sequence can take a still. A movie (an animated GIF included), an image sequence or one layer of a Photoshop file
  can't yet be the new file, and a file cut short is refused; so are an item with a proxy and a stored path whose
  extension names another format than the file read. Every still of the corpus written back gives After
  Effects' bytes, apart from the file's date and the PNG importer's record; a replaced file has not yet been opened
  in After Effects.
- `AepProperty.SetExpression` replaces, adds or (with null) removes a property's expression, Source Text's
  included, and `AepProperty.SetExpressionEnabled` switches one on or off. An effect parameter at its default
  first gets its value record, holding the default. Groups, an effect's group markers, properties After Effects
  ignores (`IsIgnored`), a popup at a default the project does not store (its effect borrows its definitions from
  another instance), and adding an expression to a path are refused. Every expression of the corpus, and of a
  private set of 128 projects, removed and added back gives After Effects' file byte for byte.
- `AepLayer.SetSourceText` says where to find the Source Text expression that overrides it.
- A 3D layer's Orientation is read: `Value` holds its X, Y and Z degrees (each key's `Value` when it is animated),
  from the `otst` list After Effects keeps it in. `ValueAtTime` interpolates its keys as After Effects does, as one
  rotation along the shortest arc rather than angle by angle (a port of EffectCraft's, matching the values After
  Effects read back for linear keys). `SetValue` sets a static Orientation; its keys, whose values are kept apart
  from their records, cannot be edited yet.
- `AepLayer.SetVideoEnabled` turns a layer's video switch (the eye in the Timeline) on or off. Only that bit of the
  layer's header changes: every layer of the corpus and of a private set of 128 projects turned and turned back
  gives the file byte for byte, and EffectCraft reads each turned layer as turned.
- `AepItem.SetSolidColor` sets a solid's colour (red, green and blue from 0 to 1). Only the colour's twelve bytes in the
  solid's options change: every solid of the corpus and of a private set of 128 projects recoloured and set back
  gives the file byte for byte, and EffectCraft reads each recoloured solid in its new colour.
- `AepMask.Properties` lists a mask's path, feather, opacity and expansion, which are edited like any property
  (`SetValue`, keys, expressions). One After Effects has not stored, because it is at its default, is listed at its
  default, and its first edit adds the record After Effects writes: every stored feather, opacity and expansion of
  the corpus and of a private set of 128 projects is rebuilt byte for byte, and EffectCraft reads the new values.
  A feather given two different values is marked unlinked, as After Effects marks every such feather.

### Changed

- `AepMask.Feather`, `Opacity` and `Expansion` read the mask's properties, so they show an edit at once.
- `AepProperty.IsIgnored` is true for the Opacity and Scale of a camera or light, and the Position of an ambient
  light, which After Effects stores but does not use, so the edit methods refuse them instead of saving an edit
  that changes nothing.
- **Breaking:** values After Effects would not accept are refused with `ArgumentOutOfRangeException` (an
  `ArgumentException`) by `SetValue`, `AddKeyframe` and a key's `SetValue`, before anything is written:
  - a mask's feather, opacity or expansion outside its panel's range;
  - an effect colour's channel outside 0 to 255 (below 0 in a project of 32 bits per channel);
  - a checkbox other than 0 or 1;
  - a popup choice that is not one of its items, or that is a separator;
  - an integer slider's value that is not whole;
  - a slider's value outside its valid range (the values its parameter accepts, read from its definition).

  Every value stored in the corpus and in a private set of 128 projects passes these checks.
- Levels' input and output values and gamma (of the RGB channel), and Hue/Saturation's master hue, saturation and
  lightness, are read from the effect's data, where After Effects keeps them, and `SetValue` writes them there (a
  Levels value as a 32-bit float, a Hue/Saturation value as a whole number). **Breaking:** keys and an expression,
  which would need a value record of their own that After Effects ignores, are refused with
  `InvalidOperationException`, as is every edit when the effect's data is of a form this library does not read:
  keyed data, data under an expression, or a Channel (Channel Control) other than RGB (Master).

### Fixed

- `AepItem.FootageType` of a still read through After Effects' still importers (JPEG, BMP, GIF, Targa, TIFF) is
  `Image`. It was taken from the kind word of the importer's record, which those importers share with movies and
  Photoshop files. An animated GIF stays `AudioVideo`, a Photoshop file `Photoshop`.
- An image sequence without a name of its own is named as After Effects shows it, `prefix[first-last]suffix` with the
  frame numbers padded to the sequence's digits, rather than after its folder; one imported with Force alphabetical
  order takes its first file's name. One layer of a Photoshop file is named `layer/file`, as a layer of an
  Illustrator file already was.
- `SetValue`, `SetExpression` (adding or replacing), `SetLayerReference` and a changed or removed key clear the mark
  of a record still at its default (`tdsb`), as `AddKeyframe` already did. After Effects saves every record it changed that way: all 8,914 expressions of a private set of 128 projects,
  and every static effect value that differs from its default. Before, an edited record kept the mark. A value
  passed back as read changes nothing, and removing an expression that was a record's only change restores the mark.
- `AepLayer.Rename` writes the copy of the name the layer's header keeps (its first 31 bytes). Before, the header
  kept the old name.

## [0.21.0-preview.1] - 2026-12-05

A preview: it publishes the editing and saving API for integration testing. It may change before it is final.
Install it with `dotnet add package AepSharp --prerelease`.

### Added

- Editing and saving are public (see [docs/editing.md](docs/editing.md)): `AepProject.Save`, `Rename` on items and
  layers, `AepLayer.SetSourceText`, `AepProperty.SetValue`, `SetLayerReference`, `AddKeyframe` and
  `RemoveKeyframe`, `AepKeyframe.SetValue` and `SetTime`, and `AepMarker.SetComment`. They were `internal` in
  0.20.0; 0.10.0 to 0.19.0, which added most of them, were never published.
- `AepProperty.SetLayerReference` sets the layer a layer parameter names (a Layer Control, or an effect's layer
  such as Set Matte's), a layer of the same composition or None.

### Changed

- **Breaking:** `AepItem.CompositionLayers`, `AepItem.FolderContents`, `AepLayer.Effects`, `AepProperty.Properties`
  and `AepProperty.SelectOptions` are `IReadOnlyList<T>`, no longer `List<T>`, and `AepItem.BackgroundColor` is an
  `IReadOnlyList<byte>`, no longer a `byte[]`. Adding to or removing from them never changed the file `Save` writes;
  now it does not compile. Code that reads them (`Count`, the indexer, `foreach`, LINQ) is unchanged; code that names
  the type as `List<T>` or `byte[]`, or calls `List` methods such as `FindIndex`, does not compile until it is
  changed, and an assembly built against 0.20.0 that reads them fails with `MissingMethodException` until it is
  rebuilt. A serializer that wrote `BackgroundColor` as a base64 string (as `System.Text.Json` does a `byte[]`) now
  writes an array of three numbers.
- The editing methods share one set of refusals, so each refuses what the others do: a key's `SetTime` now refuses a
  key of a mask or layer parameter, and `SetLayerReference` refuses a layer parameter with keys.
- `AepMarker.SetComment` and `Rename` refuse a NUL character and half of a surrogate pair, which has no UTF-8 form,
  as `SetSourceText` does.
- `AepProject.Save` throws `ArgumentNullException` for a null stream or path, and documents that the stream must be
  empty: it is written from its position and not truncated.
- `AepProperty.Value`, `AepKeyframe.Value` and the ease speed now document the Anchor Point of a layer with a
  source, which reads in pixels although the file stores a fraction of the source's size.

### Fixed

- Editing: `SetValue`, `AddKeyframe`, `RemoveKeyframe` and a keyframe's `SetValue` and `SetTime` refuse
  the start and end markers of an effect's parameter group, which After Effects stores with a value record but
  which are not parameters.
- A malformed file whose `Utf8` string declares a length near 2^32 threw `ArgumentOutOfRangeException`; the length
  is checked against the bytes present, and the string is read as plain text.

## [0.20.0] - 2026-12-05

The first release since 0.6.0: it publishes the reading changes of 0.7.0 to 0.19.0. To upgrade from 0.6.0 or
earlier, see above.

### Changed

- Editing and saving, added in 0.10.0 to 0.19.0, are not in this release: they stay `internal` until the API is
  complete (`AepProject.Save`, `Rename` on items and layers, `AepLayer.SetSourceText`, `AepProperty.SetValue`,
  `AddKeyframe` and `RemoveKeyframe`, `AepKeyframe.SetValue` and `SetTime`, and `AepMarker.SetComment`). They will
  be made public in a preview release. Their documentation moved from the README to `docs/editing.md`.

## [0.19.0] - 2026-12-05

### Added

- `AepLayer.SetSourceText` sets the text of a layer with several styles. The unchanged start and end keep their
  styles, a changed middle takes the styles of the characters it replaces in order, and inserted text takes the
  style of the character before it. Between two styles, inserted text takes the following style after a paragraph
  end, or after a symbol when the following character is of the same kind (digit, letter, space): a superscript
  `$` stays alone when a price gains a digit. Equal neighbouring runs are merged.

### Changed

- `SetSourceText` refuses a text document whose style runs do not cover its text, with `InvalidOperationException`.
  Reading is unchanged.

## [0.18.0] - 2026-12-05

### Changed

- `AepLayer.SourceText` drops only the closing paragraph end, not all trailing white space: trailing spaces, an
  empty last paragraph and text of spaces only are kept. The fallback reader follows the same rule, except that it
  still reads text of white space only as `""`.

## [0.17.0] - 2026-12-05

### Changed

- `AepProperty.IsIgnored` is true for a 2D layer's 3D-only Transform properties (Z Position, Orientation, X and Y
  Rotation), so their value and key edits throw `InvalidOperationException`. Camera and light layers count as 3D
  whatever their 3D switch says.

## [0.16.1] - 2026-12-04

### Fixed

- `AepLayer.SeparatedPosition` is `(null, null, null)` unless Position's dimensions are separated.

## [0.16.0] - 2026-12-04

### Added

- `AepLayer.SetSourceText(string)` replaces a text layer's characters, keeping its font, size, colour and paragraph
  settings. A line break is stored as After Effects' paragraph end; manual kerning is removed. Animated Source
  Text, a text with several styles (until 0.19.0) and control characters are refused.

## [0.15.0] - 2026-12-04

### Added

- `AepProperty.IsIgnored`: true for a separated Position, and for X/Y/Z Position while Position is not separated.

### Changed

- Value and key edits on an ignored property throw `InvalidOperationException`, where before they saved with no
  effect.

## [0.14.2] - 2026-12-04

### Fixed

- `AepKeyframe.Create` no longer overflows for times past about 35 minutes; times that are not finite, or too
  large to store, throw `ArgumentOutOfRangeException`.
- A zero divisor in footage or composition settings gives a `Framerate` or `DurationSeconds` of 0, not NaN or
  infinity.
- A property header shorter than its fixed size no longer stops the project from opening.
- `PropertyType` is read from byte 15 of the property header (no file is known to read differently).

## [0.14.1] - 2026-12-04

### Changed

- `AepProperty.SetValue`, `AepKeyframe.SetValue` and `AepKeyframe.SetTime` throw `InvalidOperationException` on a
  Position whose dimensions are separated, where before they saved with no effect.

## [0.14.0] - 2026-12-04

### Changed

- **Breaking:** `AepProject.Items` is an `IReadOnlyDictionary<uint, AepItem>`.

### Fixed

- An integer slider reports `PropertyType.OneD`.

## [0.13.1] - 2026-12-04

### Fixed

- Separated dimensions are read from the right flag. The flag read before is the Timeline's hidden flag, so
  ambient and environment lights read as separated and reported a null `Position`.

## [0.13.0] - 2026-12-04

### Added

- `AepProperty.AddKeyframe(double time, params double[] value)` and `AepProperty.RemoveKeyframe(AepKeyframe)`.
  Adding a key to a static property animates it; removing the last key makes it static again.

### Fixed

- An animated shape Fill Color's keys have their values.

## [0.12.0] - 2026-12-04

### Added

- `AepKeyframe.SetValue(params double[])` and `AepKeyframe.SetTime(double)`, in layer time, between the
  neighbouring keys.

## [0.11.0] - 2026-12-04

### Added

- `AepProperty.SetValue` sets an effect parameter left at its default (sliders, angles, checkboxes, popups,
  colours, 2D points), where before it threw.

## [0.10.0] - 2026-12-04

The editing and saving API that 0.10.0 to 0.19.0 add is `internal` in 0.20.0 and public from 0.21.0-preview.1.

### Added

- Editing a template in place: `AepItem.Rename`, `AepLayer.Rename`, `AepProperty.SetValue(params double[])` for
  static values, `AepMarker.SetComment`, and `AepProject.Save(Stream)` and `Save(string)`. Saving an `.aepx`
  project writes a binary `.aep`.

### Changed

- A layer that shows its source's name reports the new name after the source is renamed.

## [0.9.0] - 2026-12-03

### Added

- `AepProject.Open` and `FromStream` read `.aepx` (XML) projects.
- `AepProject.FileVersion` and `SavedByVersion`, as `AeVersion`.

### Changed

- `AepLayer.ToCompositionTime` treats a stretch of 0 as 1.
- `AepMask.Mode` is `AepMaskMode.Unknown` when the file stores no mode.

## [0.8.1] - 2026-12-03

### Changed

- `FromStream` reads its stream to the end, and keeps any bytes after the project.
- Internal: a lossless RIFX writer. No change to the public API.

## [0.8.0] - 2026-12-03

### Added

- `AepLayer.Markers` and `AepItem.Markers` (`AepMarker`, `AepMarkerCueType`).
- `AepMask.Inverted`, and every mask mode.
- `AepKeyframe.Path` and `AepProperty.PathAtTime(double)` for keyed mask and shape paths.
- Composition settings: `WorkAreaStart`, `WorkAreaDuration`, `PixelAspect`, `MotionBlurEnabled`, `ShutterAngle`,
  `ShutterPhase`, `DisplayStartTime`, `Renderer`, `RendererName`.
- `AepLayer.LightType`, `CameraOptions`, `LightOptions` and `FindOption(string)`.

### Changed

- **Breaking:** `AepMaskMode.None` is 0 and `AepMaskMode.Unknown` is 255.

### Fixed

- Mask keyframe times are no longer NaN.

## [0.7.1] - 2026-12-03

### Fixed

- A malformed or hostile file throws `InvalidDataException` or `EndOfStreamException`, instead of overflowing the
  stack, allocating gigabytes or reading past its data. A RIFX file whose form is not `Egg!` is refused.

## [0.7.0] - 2026-12-03

Readings checked against After Effects' own.

### Added

- `AepLayer.ToCompositionTime(double)` and `ToLayerTime(double)`.

### Changed

- `AepPath.InTangents` and `OutTangents` are offsets from their vertex.
- `AepKeyframe.TimeBase` is the property's own time scale, so key times on a stretched layer differ.

### Fixed

- Key times on stretched and reversed layers, and keyframe labels.
- Colour keyframes have a `Value`.
- Anchor Point ease speeds.
- The order of Bezier points.
- An effect's switch (`AepProperty.Enabled`).
- A conformed footage clip's `Framerate` and `DurationSeconds`.
- A repeated effect no longer shows another instance's popup choice or loses its parameters. A popup left at its
  default on such an effect reads as null.

## [0.6.0] - 2026-12-02

### Added

- `PropertyType.Mask`: an effect's mask parameter, such as Stroke's Path, with the 1-based mask index as its
  value. `AepMask.Id`.

## [0.5.0] - 2026-12-02

### Added

- `AepLayer.TimeRemap`, present even while time remapping is off.

### Fixed

- Time Remap keyframe times are no longer NaN.

## [0.4.0] - 2026-10-01

### Added

- `AepLayer.HasTrackMatte` and `AepLayer.IsTrackMatte`.

### Changed

- `TrackMatteLayerId` is the layer above, for files from before After Effects 2023 whose layer has a matte type.
- `AepTextRun.Text` can end in a paragraph end.

### Fixed

- A paragraph end at the end of a text run is kept.

## [0.3.1] - 2026-09-16

### Added

- Shape group and Trim Paths names as property labels.

## [0.3.0] - 2026-09-16

### Added

- Essential Graphics tables, path shapes, masks and a public keyframe evaluator.

## [0.2.0] - 2026-09-13

First NuGet package, for net8.0, net9.0 and net10.0.

[Unreleased]: https://github.com/daveowenatl/AepSharp/compare/v0.21.0-preview.3...HEAD
[0.21.0-preview.3]: https://github.com/daveowenatl/AepSharp/compare/v0.21.0-preview.2...v0.21.0-preview.3
[0.21.0-preview.2]: https://github.com/daveowenatl/AepSharp/compare/v0.21.0-preview.1...v0.21.0-preview.2
[0.21.0-preview.1]: https://github.com/daveowenatl/AepSharp/compare/v0.20.0...v0.21.0-preview.1
[0.20.0]: https://github.com/daveowenatl/AepSharp/compare/v0.6.0...v0.20.0
[0.19.0]: https://github.com/daveowenatl/AepSharp/commit/76db753
[0.18.0]: https://github.com/daveowenatl/AepSharp/commit/0039e57
[0.17.0]: https://github.com/daveowenatl/AepSharp/commit/469be77
[0.16.1]: https://github.com/daveowenatl/AepSharp/commit/a7a2c35
[0.16.0]: https://github.com/daveowenatl/AepSharp/commit/53bf940
[0.15.0]: https://github.com/daveowenatl/AepSharp/commit/7c3853e
[0.14.2]: https://github.com/daveowenatl/AepSharp/commit/e5aef70
[0.14.1]: https://github.com/daveowenatl/AepSharp/commit/18e5e57
[0.14.0]: https://github.com/daveowenatl/AepSharp/commit/853351c
[0.13.1]: https://github.com/daveowenatl/AepSharp/commit/93e0558
[0.13.0]: https://github.com/daveowenatl/AepSharp/commit/27448ef
[0.12.0]: https://github.com/daveowenatl/AepSharp/commit/12e85ad
[0.11.0]: https://github.com/daveowenatl/AepSharp/commit/dbe9e03
[0.10.0]: https://github.com/daveowenatl/AepSharp/commit/22c110f
[0.9.0]: https://github.com/daveowenatl/AepSharp/commit/07c00db
[0.8.1]: https://github.com/daveowenatl/AepSharp/commit/8d55dbc
[0.8.0]: https://github.com/daveowenatl/AepSharp/commit/201913c
[0.7.1]: https://github.com/daveowenatl/AepSharp/commit/97d051e
[0.7.0]: https://github.com/daveowenatl/AepSharp/commit/5574f35
[0.6.0]: https://github.com/daveowenatl/AepSharp/compare/v0.5.0...v0.6.0
[0.5.0]: https://github.com/daveowenatl/AepSharp/compare/v0.4.0...v0.5.0
[0.4.0]: https://github.com/daveowenatl/AepSharp/compare/v0.3.1...v0.4.0
[0.3.1]: https://github.com/daveowenatl/AepSharp/compare/v0.3.0...v0.3.1
[0.3.0]: https://github.com/daveowenatl/AepSharp/compare/v0.2.0...v0.3.0
[0.2.0]: https://github.com/daveowenatl/AepSharp/releases/tag/v0.2.0
