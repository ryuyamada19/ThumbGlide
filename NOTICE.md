# Notice

This project is an independent Windows reimplementation inspired by
[ScrollShift](https://github.com/scrollshift-dev/ScrollShift) (MIT licensed),
a Linux utility that performs intent-aware mouse-wheel acceleration at the
evdev/uinput layer.

The velocity-estimation model, the four acceleration profiles and their tuning
constants are derived from ScrollShift's public source so that the two
platforms feel recognizably similar. The Windows input plumbing, configuration,
tray UI, tests and documentation are original to this project.

ThumbGlide for Windows is not affiliated with or endorsed by the ScrollShift
project.

## Upstream license

The portions derived from ScrollShift remain under the upstream MIT license:

```
MIT License

Copyright (c) 2026 Nicholas Ham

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

## Third-party components

The application targets .NET 8 and uses the Windows Desktop (WinForms and the
UI Automation client types from WPF) framework assemblies. Those are provided
by Microsoft under the MIT license and are not redistributed as source here.
No third-party NuGet packages, icon fonts or image assets are bundled.
