# Third-party notices

DesktopDance Lite is licensed under the PolyForm Noncommercial License 1.0.0 (see [LICENSE](LICENSE)), inherited from the upstream project [DesktopDance](https://github.com/mickey-str/DesktopDance) by Jennifer Fang.

The Windows build bundles the following third-party components, each remaining under its own license.

## NAudio

<https://github.com/naudio/NAudio> — used to decode and play the built-in MP3 (Mp3FileReader / WaveOutEvent, with MediaFoundationReader as fallback). In upstream DesktopDance, NAudio.Wasapi was used for WASAPI loopback capture; DesktopDance Lite uses NAudio and NAudio.Wasapi for local playback instead.

Packages: NAudio 2.2.1, NAudio.Wasapi 2.2.1, and their dependencies (NAudio.Core, NAudio.WinMM, NAudio.Asio, NAudio.Midi, NAudio.WinForms, Microsoft.Win32.Registry, System.Security.AccessControl, System.Security.Principal.Windows, Microsoft.NETCore.Platforms). MIT License.

```text
Copyright 2020 Mark Heath

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated documentation files (the "Software"), to deal in the Software without restriction, including without limitation the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
