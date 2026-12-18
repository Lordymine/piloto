# Third-party notices

Piloto is distributed under the [MIT License](LICENSE). This file collects the copyright notices and licenses of
third-party components included in the source code or in the installer.

## Derived code

Portions of this software are derived from software licensed under the MIT License:

**Opensky** — https://github.com/saadkamal/opensky

```text
MIT License

Copyright (c) 2026 Saad Kamal and Opensky contributors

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
```

## Fonts

The interface fonts live in `assets/fonts` and ship in the installer together with the full text of their licenses
(SIL Open Font License, Version 1.1):

| Font | Copyright | License |
|---|---|---|
| Inter | Copyright (c) 2016 The Inter Project Authors (https://github.com/rsms/inter) | [OFL-Inter.txt](assets/fonts/OFL-Inter.txt) |
| JetBrains Mono | Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono) | [OFL-JetBrainsMono.txt](assets/fonts/OFL-JetBrainsMono.txt) |
| Space Grotesk | Copyright 2020 The Space Grotesk Project Authors (https://github.com/floriankarsten/space-grotesk) | [OFL-SpaceGrotesk.txt](assets/fonts/OFL-SpaceGrotesk.txt) |

## Libraries and models

NuGet packages and files included in the installer. The license texts are available at the linked addresses.

| Component | Use in Piloto | License |
|---|---|---|
| [NAudio](https://github.com/naudio/NAudio) 2.2.1 | Audio capture and playback, volume mixer | MIT |
| [Tesseract (.NET)](https://github.com/charlesw/tesseract) 5.2.0 | Local OCR for pointing at text on screen | Apache-2.0 |
| [Tesseract OCR](https://github.com/tesseract-ocr/tesseract) e [Leptonica](http://www.leptonica.org/) (native DLLs of the package above) | OCR engine | Apache-2.0 / Leptonica license (BSD-style) |
| [tessdata_fast](https://github.com/tesseract-ocr/tessdata_fast) 4.1.0, `eng.traineddata` | English OCR model | Apache-2.0 |
| [Velopack](https://github.com/velopack/velopack) 1.2.161 | Installer and updates | MIT |
| [Whisper.net](https://github.com/sandrohanea/whisper.net) 1.9.1 and [whisper.cpp](https://github.com/ggml-org/whisper.cpp) | Local speech transcription | MIT |
