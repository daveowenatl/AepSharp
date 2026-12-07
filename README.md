# AepSharp

[![CI](https://github.com/daveowenatl/AepSharp/actions/workflows/ci.yml/badge.svg)](https://github.com/daveowenatl/AepSharp/actions/workflows/ci.yml)
[![NuGet](https://img.shields.io/nuget/v/AepSharp.svg)](https://www.nuget.org/packages/AepSharp/)

AepSharp reads Adobe After Effects project files (`.aep`, and the XML form `.aepx`) from C#. You get the item tree,
compositions, footage, layers, transforms and keyframes, effects, shape contents and text,
without After Effects installed and without ExtendScript. In preview, it can also edit a template in place and
save it.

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

## Editing a template (preview)

Names, static values, effect parameters (including which layer a layer parameter names), keyframes, expressions, a
text layer's text, a layer's video switch, a solid's colour, a mask's feather, opacity and expansion, marker comments, a footage item's image and a layer's source can be changed, and the project saved as a binary `.aep`. When the project was read from
an `.aep`, everything you don't edit is written back byte for byte; a project read from an `.aepx` is converted to
the binary form.

```csharp
var project = AepProject.Open("template.aep");
var comp = project.Items.Values.First(i => i.Name == "Main");
comp.CompositionLayers[0].SetSourceText("Spring Sale\nUp to 50% off");
comp.CompositionLayers[0].Effects[0].Properties.First(p => p.Name == "Slider").SetValue(42);
project.Save("output.aep");
```

The editing API is a preview (the `-preview` versions, installed with `dotnet add package AepSharp --prerelease`):
it may change before it is final, and a saved file has been checked by reading it back, not yet by opening it in
After Effects. What each method does and refuses is in
[docs/editing.md](https://github.com/daveowenatl/AepSharp/blob/main/docs/editing.md).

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
