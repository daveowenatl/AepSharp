# AepSharp

[![CI](https://github.com/daveowenatl/AepSharp/actions/workflows/ci.yml/badge.svg)](https://github.com/daveowenatl/AepSharp/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/AepSharp.svg)](https://www.nuget.org/packages/AepSharp/)

AepSharp reads Adobe After Effects project files (`.aep`, and the XML form `.aepx`) from C#. You get the item tree,
compositions, footage, layers, transforms and keyframes, effects, shape contents and text,
without After Effects installed and without ExtendScript. It can also edit a template in place and save it.

## Install

```bash
dotnet add package AepSharp
```

The package targets .NET 8, 9 and 10. What changed in each version, and how to upgrade from an earlier one, is in
[CHANGELOG.md](https://github.com/daveowenatl/AepSharp/blob/main/CHANGELOG.md).

## Quick start

```csharp
using AepSharp;

var project = AepProject.Open("template.aep");   // .aep or .aepx; or AepProject.FromStream(stream)

foreach (var comp in project.Items.Values.Where(i => i.ItemType == ItemType.Composition))
{
    Console.WriteLine($"{comp.Name}  {comp.Width}x{comp.Height} @ {comp.Framerate}fps, {comp.DurationSeconds}s");

    foreach (var layer in comp.CompositionLayers)
        Console.WriteLine($"  {layer.Index} {layer.Name} ({layer.LayerType}) {layer.CompositionInPoint}s–{layer.CompositionOutPoint}s");
}
```

## Editing a template

Names, static property values, keyframes, a text layer's text and marker comments can be changed and the project saved as a binary `.aep`.
When the project was read from an `.aep`, everything you don't edit is written back byte for byte; a project read
from an `.aepx` is converted to the binary form.

```csharp
var project = AepProject.Open("template.aep");
var comp = project.Items.Values.First(i => i.Name == "Main");

comp.Rename("Main - Spring Sale");
comp.CompositionLayers[0].Rename("Headline");
comp.CompositionLayers[0].SetSourceText("Spring Sale\nUp to 50% off");   // a line break starts a paragraph
comp.CompositionLayers[0].FindTransformProperty("ADBE Opacity")?.SetValue(0.8);   // as stored: 80% is 0.8
comp.CompositionLayers[0].Effects[0].Properties.First(p => p.Name == "Slider").SetValue(42);
comp.Markers[0].SetComment("Swap the product shot here");

var position = comp.CompositionLayers[0].FindTransformProperty("ADBE Position")!;
position.Keyframes[1].SetValue(960, 300, 0);   // an existing key's value
position.Keyframes[1].SetTime(1.5);            // and time, in seconds of layer time
position.RemoveKeyframe(position.Keyframes[0]);

var opacity = comp.CompositionLayers[1].FindTransformProperty("ADBE Opacity")!;
opacity.AddKeyframe(0, 0);     // animates a static property: 0% at 0 s
opacity.AddKeyframe(1, 1);     // 100% at 1 s

project.Save("output.aep");   // written to a temporary file first, then moved into place
```

`SetValue` takes values in the units `Value` reports, which are the stored units: an effect's percent slider
may store 0 to 255 (Drop Shadow's Opacity reads 127.5 at 50%), and an effect's point is a fraction of the layer
size. It refuses animated properties, references, and a property After Effects ignores (`IsIgnored`), whose
own value would have no effect: a Position whose dimensions are separated, which After Effects reads from X/Y/Z
Position; X/Y/Z Position while they are not; and, on a 2D layer, a property only a 3D layer uses (Z Position of
a separated Position, Orientation, X and Y Rotation), which the layer keeps from when it was 3D. A camera or light
is always 3D. The z of a 2D layer's unseparated Position is part of Position's value and can still be set.

An effect parameter left at its default has no stored value; After Effects keeps only the default in the
effect's definition. Setting a slider, angle, checkbox, popup, colour or 2D point at its default adds the value
record After Effects writes once a parameter is changed, built as the corpus shows it (every static value record
of the corpus is rebuilt byte for byte by the tests). Other kinds of parameter at their default are refused.

A property exposed in
the Essential Graphics panel keeps the panel's own stored value unchanged. Renaming a placeholder is not
supported, a solid's new name must be ASCII (the encoding of its name field is not yet verified), and
expressions that refer to a renamed comp or layer are not updated.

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
decides what renders, and the Essential Graphics panel keeps its own stored value. A file written this way has
been checked by reading it back, not yet by opening it in After Effects.

## Building

```bash
dotnet build
dotnet test
```

Some tests check against projects saved by After Effects from the
[EffectCraft corpus](https://github.com/storytold/effectcraft-corpus). It isn't committed here.
Fetch it at its pinned commit (every file is checked against a SHA-256 kept in this repo), then
point `AEPSHARP_CORPUS` at it; without it those tests skip:

```powershell
./scripts/fetch-corpus.ps1
$env:AEPSHARP_CORPUS = (Resolve-Path ../effectcraft-corpus/aep)
dotnet test
```

## Credits

AepSharp started as a port of [boltframe/aftereffects-aep-parser](https://github.com/boltframe/aftereffects-aep-parser)
(MIT). Boltframe did the original reverse engineering of the format, and their README has the
research notes and a Kaitai definition.

The record layouts for keyframes, layers (`ldta`), effect parameters (`pard`), footage aliases and
text layout come from [py-aep](https://github.com/forticheprod/py-aep) (MIT), and so does keyframe
interpolation. py-aep ported its interpolation from [lottie-web](https://github.com/airbnb/lottie-web) (MIT).

Corrections to keyframe labels, stretched-layer key times, colour keyframes, mask and shape path
order, the effect switch and conformed footage come from the format notes of
[EffectCraft](https://github.com/storytold/effectcraft) (MIT OR Apache-2.0), and the tests check
them against its corpus. So do the text document's paths and the way its text is rewritten.

## License

[MIT](https://github.com/daveowenatl/AepSharp/blob/main/LICENSE). © 2026 Dave Owen, © 2020
Boltframe. Code ported from py-aep (© 2023 Fortiche production) and lottie-web (© 2015 Bodymovin)
is listed in [THIRD-PARTY-NOTICES.md](https://github.com/daveowenatl/AepSharp/blob/main/THIRD-PARTY-NOTICES.md).
