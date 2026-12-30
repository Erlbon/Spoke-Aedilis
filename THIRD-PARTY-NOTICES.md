# Third-party notices

The administration tools Spoke is licensed under the Apache License 2.0 (see `LICENSE`). It ships the libraries below as
NuGet packages (no code of theirs is copied into this repository) and the font files below. Licences and copyright lines
were read from each package's `.nuspec` in the NuGet cache, and the font's from its own licence file, on 24 Dec 2026.

## Under the MIT License

| Library | Version | Copyright |
|---|---|---|
| System.Diagnostics.EventLog (reads Windows' event logs) | 10.0.2 | © Microsoft Corporation. All rights reserved. |
| System.Management (reads services from WMI) | 10.0.2 | © Microsoft Corporation. All rights reserved. |
| System.CodeDom (comes with System.Management) | 10.0.2 | © Microsoft Corporation. All rights reserved. |

```
Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
documentation files (the "Software"), to deal in the Software without restriction, including without limitation the
rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to permit
persons to whom the Software is furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or substantial portions of the
Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE
WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR
COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR
OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

Each of the three packages also carries Microsoft's general `THIRD-PARTY-NOTICES.TXT` for the .NET runtime (the same file
in all three, which were compared). It is provided by Microsoft for information only, and was not checked line by line
against these three libraries.

## .NET, in the large download only

The zip whose name does not end in `-net10` includes the .NET 10 runtime and Windows Presentation Foundation (the packages
`Microsoft.NETCore.App.Runtime.win-x64` and `Microsoft.WindowsDesktop.App.Runtime.win-x64`), unchanged. Both are under the MIT License,
copyright © .NET Foundation and Contributors. `pack.ps1` puts the runtime's own licence and its list of other people's code beside the
program, as `DotNet-LICENSE.txt` and `DotNet-THIRD-PARTY-NOTICES.txt`. The second package (version 10.0.16, looked at on
27 Dec 2026) has the same licence and no such list.

## Jost, Atkinson Hyperlegible Next, Atkinson Hyperlegible Mono (SIL Open Font License 1.1)

Roda's typefaces, in `Roda-Look/Fonts` (the submodule Roda-Look) and built into the program. Their licences' full texts are the
`*-OFL.txt` files there and in the `Fonts` folder beside the program. The fonts are not changed and are not sold on their own.

- Jost: https://github.com/indestructible-type/Jost, version 3.710 (Light, Regular, Medium, SemiBold, Bold, Italic). Copyright 2020
  The Jost Project Authors.
- Atkinson Hyperlegible Next: https://github.com/googlefonts/atkinson-hyperlegible-next, version 2.001 (Regular, Medium, SemiBold,
  Bold, Italic), made by the Braille Institute of America. Copyright 2020-2024 The Atkinson Hyperlegible Next Project Authors.
- Atkinson Hyperlegible Mono: https://github.com/googlefonts/atkinson-hyperlegible-next-mono (Regular, Bold, Italic, Bold Italic),
  made by the Braille Institute of America. Copyright 2020-2024 The Atkinson Hyperlegible Mono Project Authors.

## Copied from the owner's other projects

The look of the pages is copied from Roda (the wheel, the wait line, the button and input styles, the theme colours) and
from the Quaero Spoke (the cut-corner border). Both are the same owner's and public under the Apache License 2.0 (as GitHub
shows, 24 Dec 2026). Each copied file says in its first lines where it came from.
