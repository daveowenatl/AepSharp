# Third-party notices

AepSharp builds on the following MIT-licensed work. Their copyright and permission notices are
reproduced here as the MIT License requires.

## boltframe/aftereffects-aep-parser

AepSharp began as a C# port of <https://github.com/boltframe/aftereffects-aep-parser>
(RIFX reader, project, item and layer parsing).

Copyright (c) 2020 Boltframe

## forticheprod/py-aep

Record layouts and resolution rules ported from <https://github.com/forticheprod/py-aep>: keyframe
decoding and interpolation, effect definitions, mask atoms, text documents and styles (including
font caps), property flags (enabled, dimensions separated), anchor point normalisation, layer
timing, and media header probing for footage replacement (`resolvers/media_probe.py`).

Copyright (c) 2023 Fortiche production

## airbnb/lottie-web

py-aep's keyframe interpolation, which AepSharp ports, is itself ported from
<https://github.com/airbnb/lottie-web>.

Copyright (c) 2015 Bodymovin

## storytold/effectcraft

Format knowledge from <https://github.com/storytold/effectcraft> (MIT OR Apache-2.0; used here
under MIT): the keyframe label bits, per-property key time scale, spatial record template,
anchor point ease units, bezier point order, effect switch, conformed footage rate and
borrowed popup defaults. The optional test corpus <https://github.com/storytold/effectcraft-corpus>
is fetched by `scripts/fetch-corpus.ps1`, not redistributed.

Copyright (c) 2026 ArtCraft Team and the EffectCraft contributors

## MIT License (applies to each notice above)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
