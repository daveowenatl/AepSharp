# Editing a template (preview)

> The editing and saving API is a preview, published in the `-preview` versions of the package
> (`dotnet add package AepSharp --prerelease`). It may change before it is final.

Names, static property values, keyframes, expressions, a text layer's text, a layer's video switch, a solid's colour, a mask's feather, opacity and expansion, marker comments, a footage item's image and a layer's source can be changed and the project saved as a binary `.aep`.
When the project was read from an `.aep`, everything you don't edit is written back byte for byte; a project read
from an `.aepx` is converted to the binary form.

```csharp
var project = AepProject.Open("template.aep");
var comp = project.Items.Values.First(i => i.Name == "Main");

comp.Rename("Main - Spring Sale");
project.Items.Values.First(i => i.SolidColor is not null).SetSolidColor(0.1, 0.2, 0.6);   // RGB 0-1
comp.CompositionLayers[0].Rename("Headline");
comp.CompositionLayers[2].SetVideoEnabled(false);   // the eye in the Timeline
comp.CompositionLayers[0].SetSourceText("Spring Sale\nUp to 50% off");   // a line break starts a paragraph
comp.CompositionLayers[0].FindTransformProperty("ADBE Opacity")?.SetValue(0.8);   // as stored: 80% is 0.8
comp.CompositionLayers[0].Effects[0].Properties.First(p => p.Name == "Slider").SetValue(42);
comp.Markers[0].SetComment("Swap the product shot here");
project.Items.Values.First(i => i.Name == "product.png").ReplaceSource("/Volumes/media/spring/product.png");
comp.CompositionLayers[3].SetSource(project.Items.Values.First(i => i.Name == "Logo"));

var position = comp.CompositionLayers[0].FindTransformProperty("ADBE Position")!;
position.Keyframes[1].SetValue(960, 300, 0);   // an existing key's value
position.Keyframes[1].SetTime(1.5);            // and time, in seconds of layer time
position.RemoveKeyframe(position.Keyframes[0]);

var opacity = comp.CompositionLayers[1].FindTransformProperty("ADBE Opacity")!;
opacity.AddKeyframe(0, 0);     // animates a static property: 0% at 0 s
opacity.AddKeyframe(1, 1);     // 100% at 1 s

project.Save("output.aep");   // written to a temporary file first, then moved into place
```

`SetValue` takes values in the units `Value` reports, which are the stored units, except for the Anchor Point of a
layer with a source: `Value` reports it, and `SetValue` takes it, in pixels, while the file stores a fraction of
the source's size. An effect's percent slider may store 0 to 255 (Drop Shadow's Opacity reads 127.5 at 50%), and an
effect's point is a fraction of the layer size. It refuses animated properties, references (a mask parameter, or a
layer parameter, which `SetLayerReference` sets), an effect's group start and end markers, and a property After
Effects ignores (`IsIgnored`), whose own value would have no effect: a Position whose dimensions are separated,
which After Effects reads from X/Y/Z Position; X/Y/Z Position while they are not; and, on a 2D layer, a property
only a 3D layer uses (Z Position of a separated Position, Orientation, X and Y Rotation), which the layer keeps
from when it was 3D. A camera or light is always 3D. The z of a 2D layer's unseparated Position is part of
Position's value and can still be set. A camera or light also stores an Opacity and a Scale it does not use (every
one of the corpus and of a private set of 128 projects holds 1 and [1, 1, 1]), and an ambient light a Position;
those are ignored too. A camera's Anchor Point is its point of interest, in pixels, and stays editable, although
a one-node camera does not use it. Other properties a light may not use (an ambient light's Orientation and
Rotation, a point light's Orientation) are not yet marked ignored.

A 3D layer's Orientation takes its X, Y and Z degrees. After Effects keeps it apart from other properties, in a list
holding one value per key (or one static value) beside the key records, and repeats a static value in its value
record; `SetValue` writes both. Its keys hold no value of their own, so they cannot be added, removed, moved or set
yet; its expression is set as any property's. Between keys, `ValueAtTime` turns the rotation along the shortest arc
from one key to the next, as After Effects does, and writes the angles in [0, 360); an eased segment follows
EffectCraft's reading of the ease, which was not measured.

An effect parameter left at its default has no stored value; After Effects keeps only the default in the
effect's definition. Setting a slider, angle, checkbox, popup, colour or 2D point at its default adds the value
record After Effects writes once a parameter is changed, built as the corpus shows it (every static value record
of the corpus is rebuilt byte for byte by the tests). Other kinds of parameter at their default are refused.

A value After Effects would not accept is refused with `ArgumentOutOfRangeException` before anything is written,
by `SetValue`, `AddKeyframe` and a key's `SetValue`:
- a mask's feather below 0 or above 32,000, an opacity outside 0 to 1, or an expansion beyond 32,000 either way, as
  the mask's panel allows them;
- an effect colour's channel outside 0 to 255, or below 0 in a project of 32 bits per channel, whose colour picker
  allows colours beyond white;
- a checkbox other than 0 or 1;
- a popup choice that is not a whole number from 1 to its number of items, or that names one of its separators
  (the `(-` items of Invert's Channel);
- an integer slider's value that is not whole;
- a slider's value outside its valid range: the values its parameter accepts, which its definition holds (Gaussian
  Blur's Blurriness 0 to 30,000, Fast Box Blur's Iterations 1 to 50), wider than the range its slider covers. A float
  slider's bounds are 32-bit floats, and a value is compared at that precision, so Exposure's Gamma Correction takes
  0.1 although its stored minimum is a little more.

Every value the corpus and the private set store passes these checks.

Levels' Input Black, Input White, Gamma, Output Black and Output White, and Hue/Saturation's Master Hue, Master
Saturation and Master Lightness, are kept in the effect's data (its Histogram or Channel Range parameter), never in a
value record of their own. `Value` reads them from the data (Levels: the RGB channel's, which the visible parameters
show; the other channels are not exposed), and `SetValue` writes there: a Levels value as a 32-bit float, read back
widened, and a Hue/Saturation value as a whole number. Keys and an expression would need a record After Effects
ignores, so they are refused, as is every edit when the data is of a form this library does not read: keyed data (a
key list on the data parameter's record, or an `aRbp` per key), data under an expression, or a Channel (Channel
Control) set to anything but RGB (Master), whose visible values may be another channel's. A record After Effects did
write for one (which no file has) is that parameter's value, and stays editable.

A record still at its default carries a mark saying so (the `tdsb` chunk). A changed value, the first key or an
added expression clears it, because After Effects saves every record it changed that way. That holds for all 8,914
expressions of the private set, and for every static effect value that differs from its default. A value passed back
as read changes nothing, and removing an expression that was a record's only change puts the mark back. Replacing an
expression, choosing another layer for a layer parameter, and changing a key's value or time or removing a key clear
the mark too.

A mask's properties are in `AepMask.Properties`: Mask Path (`ADBE Mask Shape`), Mask Feather (`ADBE Mask
Feather`, two values in pixels), Mask Opacity (`ADBE Mask Opacity`, a fraction: 0.5 is 50%) and Mask Expansion
(`ADBE Mask Offset`, pixels). Feather, opacity and expansion take values, keys and expressions like any property; the
path is a path key's or static path's shape, so it has no numeric value to set, its keys can be moved but not
added, and it takes no expression. `AepMask.Feather`, `Opacity` and `Expansion` read the static values, and the
default while a property is keyed: read a keyed one from its property's `Keyframes` or `ValueAtTime`.

After Effects stores a feather, opacity or expansion only once it differs from its default (0, 100% and 0), so a
mask often holds only its path; the list then has the property at its default. Its first edit adds the record After
Effects writes, which starts with the default as its static value: `SetValue` then replaces that value with the one
given, `AddKeyframe` replaces it with a key list holding the new key, and `SetExpression` leaves the default under
the expression. The tests take every stored static feather, opacity and expansion without an expression, of the
masks that have a path in the corpus and in a private set of 128 projects, out of the file and set it again, and get
After Effects' file byte for byte. A feather given two different values, by a value or a key, is marked unlinked, as
After Effects marks every such feather (one made equal keeps the mark, which may be the user's choice). EffectCraft
reads the new values of every static feather, opacity and expansion set on the corpus's masks, stored or added; the
keyed ones and a mask with no record were left out. A mask that stores no record at all, not even its path, gives no
time scale and is refused.

`AepProperty.SetLayerReference` sets the layer a layer parameter names: a Layer Control, or an effect's layer such
as Set Matte's Take Matte From Layer. It takes a layer of the parameter's own composition, or null for None, and
refuses a layer of another composition. After Effects keeps the chosen layer's id in the parameter's value record,
which every layer parameter has, and nothing else in the record changes with the choice; the owning layer itself is
the default. A layer parameter with keys is refused (no file has one; its keys would hold the choice).

A property exposed in
the Essential Graphics panel keeps the panel's own stored value unchanged. Renaming a placeholder is not
supported, a solid's new name must be ASCII (the encoding of its name field is not yet verified), and
expressions that refer to a renamed comp or layer are not updated. A layer's header keeps a copy of its name: the
first 31 bytes, padded with NULs, as every layer of the corpus and of the private set holds it. A rename writes the
copy too, cut before any character it cannot hold whole. No file has a name outside ASCII, so where After Effects
cuts such a name is not verified.

An existing keyframe's value and time can be changed (`AepKeyframe.SetValue`, `SetTime`). The key keeps its
ease, interpolation and spatial tangents as stored, and a new time must lie strictly between the neighbouring
keys' times, so keys keep their order. A roving key's time is set by After Effects and is refused, a path
key (a mask's or shape's path) can be moved but has no numeric value, and the keys of a property After Effects
ignores (`IsIgnored`) are refused.

`AepProperty.AddKeyframe` adds a key, and on a static property animates it, as switching on its stopwatch in
After Effects does; an effect parameter at its default first gets its value record. A new key is linear in and
out with no ease, as After Effects stores every linear key of the corpus, and hold on a checkbox or popup, which
After Effects keys with hold only (the corpus has no such key to compare with). `RemoveKeyframe` removes one, and
removing the last makes the property static again with that key's value. The keys already read stay valid. The
tests take every corpus property whose keys are stored as `AddKeyframe` writes them, remove all its keys and add
them back, and get After Effects' file byte for byte but for the cached length of spatial segments, which After
Effects fills in. Path keys, a property After Effects ignores (`IsIgnored`), and enabling or disabling time
remapping are refused.

`AepLayer.SetVideoEnabled` turns a layer's video switch (the eye in the Timeline) on or off. It changes one bit of
the layer's header and nothing else, as a file After Effects saved with the switch off shows: turning every layer of the corpus, and of a private set
of 128 projects, off and on again gives the file byte for byte, and EffectCraft reads each one turned. A layer
whose switch is off is not rendered but can still be a track matte or be read by expressions and effects; turning
on a matte's source shows it.

`AepItem.SetSolidColor` sets a solid's colour, red, green and blue from 0 to 1 as `SolidColor` reads them; every
layer that shows the solid takes it, and the solid keeps its name. The colour is stored as single-precision values
in the solid's options, where EffectCraft also reads and writes it, and only those twelve bytes change: recolouring every solid of
the corpus and of a private set of 128 projects, and setting the old colours back, gives the file byte for byte, and
EffectCraft reads each recoloured solid in its new colour. A component outside 0 to 1, or not a number, is refused.
A solid's layer whose colour is set by an effect (Fill, for one) still shows the effect's colour, and a null or
adjustment layer, which is backed by a solid too, shows no colour at all.

`AepLayer.SetSourceText` replaces a text layer's characters and keeps its font, size, colours and paragraph
settings: a new paragraph takes the settings of the old paragraph in its place, or of the last one. The text
document is rewritten through a tree that keeps every value as its stored bytes, so the rest of it is written as
After Effects wrote it (every text document of the corpus writes back byte for byte). Manual kerning, which
belongs to the old characters, is removed, and the line layout After Effects caches is cleared for it to lay the
text out again, as EffectCraft's exporter does. A text with several styles keeps them: the unchanged start and
end keep their styles, the changed middle takes the styles of the characters it replaces, and inserted text the
style before it (between two styles: the right one after a paragraph end, or after a symbol when the right
side is of its kind), so `$250/mo` set to `$1,250/mo` keeps a superscript `$` and digits in the digits' style. Animated Source Text (a key list, or
more than one text document on the layer), a control character other than a line break (a tab included), and
half of a surrogate pair are refused. An enabled Source Text expression still
decides what renders (replace or disable it with `SetExpression` or `SetExpressionEnabled`, below), and the
Essential Graphics panel keeps its own stored value. A file written this way has been checked by reading it back,
not yet by opening it in After Effects.

`AepProperty.SetExpression` replaces a property's expression, keeping it enabled or disabled, or adds one, enabled;
null removes it, and the stored value or keys decide the property again. `SetExpressionEnabled` switches an
expression on or off, as its switch in After Effects does. An enabled expression decides what renders, which
matters most on Source Text: on a text layer whose Source Text has an enabled expression, `SetSourceText` changes
the stored text but not the rendered one. The text is stored as After Effects stores it (a `Utf8` chunk after the
value or the key list, with a flag in the property's header), and the tests remove every expression of the corpus
and add it back to get After Effects' file byte for byte; the same holds for the 8,914 expressions of a private set
of 128 projects, Source Text, keyed properties and disabled expressions included, and EffectCraft's importer reads
the edits back. An effect parameter at its default first gets its value record, holding the default; a popup at a
default the project does not store (its effect borrows its definitions from another instance) is refused until its
value is set. A group, an effect's group start or end marker, and a property After Effects ignores (`IsIgnored`) are refused, and so is
adding an expression to a path (no file has one to compare with). After Effects compiles the expression when it
opens the project; this library does not check it.

`AepItem.ReplaceSource` points a file footage item at another still image (PNG, JPEG, TIFF, Targa, BMP, GIF, or a
Photoshop file, merged), as Replace Footage does in After Effects. It reads the image's header for its size, depth,
alpha and colour profile and writes them with the path. The item keeps its Interpret Footage and colour settings,
except what a still has no use for: a movie's conformed rate, looping, fields and pulldown. An item with no name of
its own takes the new file's name. `ReplaceSource(path, mediaFile)` stores `path`, which may name the file on another
machine (a Windows drive or UNC path, or a macOS path), and reads the image from `mediaFile`. The file's date isn't
stored, so After Effects reads the image again when it opens the project. `Save` to a path also stores the path
relative to the saved project, which After Effects falls back to when the absolute one is gone; a save to a stream
stores none. A merged Photoshop file reads back as `Photoshop` footage, as After Effects' own do; other stills read as
`Image`. These are refused: a path that isn't absolute (a Windows device path such as `\\?\C:\…` included), a path
whose extension names another format than the file read (After Effects picks the importer by the extension), an item
that isn't a file or has a proxy, an audio-only item, a file that is missing, damaged, cut short, without a size or of
an unsupported kind (movies, an animated GIF, which After Effects reads as one, image sequences and one layer of a
Photoshop file aren't supported yet), and an image more than 32,767 pixels wide or tall. A file counts as cut short
when a PNG's chunks, a GIF's blocks or a BMP's pixels don't all fit in it (a PNG without IEND or a GIF without its
trailer included); a JPEG, TIFF or Photoshop file is checked only as far as its header. An item that held a movie or a
sequence can still take a still. An embedded colour profile
larger than 16 MiB, which no real profile is, is left out. Expressions that refer to an item or layer by a name that
follows the new file are not updated.

`AepLayer.SetSource` shows another footage item or composition of the project in a layer, as Replace Layer Source
does. The layer keeps its transform, effects, masks, switches, time remapping and timing. After Effects stores a
sourced layer's Anchor Point as a fraction of its source's size, and that fraction stays, so in pixels the anchor
moves with the new size (a centred anchor stays centred). The aspect an effect's point parameter keeps follows the
source too. Collapse Transformations is turned off when footage replaces a composition, and a layer showing its
source's name shows the new one's. These are refused: a layer with no source (text, shape, camera or light), a
folder, another project's item, a composition that is or contains the layer's own, and a swap between an audio-only
source and one with a picture. The layers that show a replaced item follow it the same way.

Describing every still of the corpus and writing it back gives After Effects' bytes, apart from the file's date
and the PNG importer's record (AepSharp writes the generic one, as py-aep measured that After Effects needs).
EffectCraft reads each replaced item back with its new file and size, and each layer with its new source. A
replaced file has not yet been opened in After Effects.
