# Third-party notices

ObjectWorld includes the following third-party material.

## Fluent UI System Icons

A subset of the icons, embedded as path data in `src/ObjectWorld.Desktop/Views/Icons.cs`.
Source: https://github.com/microsoft/fluentui-system-icons

```text
MIT License

Copyright (c) 2020 Microsoft Corporation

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

## AvaloniaEdit

NuGet package `Avalonia.AvaloniaEdit` 12.0.0, the code editor control (Spec 4).
Source: https://github.com/AvaloniaUI/AvaloniaEdit. License: MIT (package license expression
`MIT`, https://licenses.nuget.org/MIT). It is a port of ICSharpCode.AvalonEdit,
Copyright (c) AvalonEdit and AvaloniaEdit contributors; the MIT terms are as quoted above.

## Roslyn language service packages

NuGet packages `Microsoft.CodeAnalysis.CSharp.Features` and `Microsoft.CodeAnalysis.Workspaces.Common`
5.12.0 (Spec 4.2), from https://github.com/dotnet/roslyn, Copyright (c) .NET Foundation and
Contributors. License: MIT. They bring in these transitive packages, all MIT:
`Microsoft.CodeAnalysis.Features`, `Microsoft.CodeAnalysis.CSharp.Workspaces`,
`Microsoft.CodeAnalysis.Elfie` 1.0.0, `Microsoft.DiaSymReader` 2.2.10, `Humanizer.Core` 2.14.1,
`System.Composition` 10.0.10 (and its parts), `System.Configuration.ConfigurationManager` 10.0.10 and
`System.Data.DataSetExtensions` 4.5.0 (the .NET corefx MIT license).

## Microsoft Edge WebView2 SDK

NuGet package `Microsoft.Web.WebView2` 1.0.3179.45, used by the Browser extension (Spec 11):
`Microsoft.Web.WebView2.Core.dll` and the native `WebView2Loader.dll`. The WebView2 Runtime itself is
part of Windows and is not bundled. Source and license: https://www.nuget.org/packages/Microsoft.Web.WebView2.
License: BSD-3-Clause, as follows (from the package's `LICENSE.txt`):

```text
Copyright (C) Microsoft Corporation. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
copyright notice, this list of conditions and the following disclaimer
in the documentation and/or other materials provided with the
distribution.
   * The name of Microsoft Corporation, or the names of its contributors 
may not be used to endorse or promote products derived from this
software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

The package's `NOTICE.txt` points to https://3rdpartysource.microsoft.com for third-party material
in the SDK.

## Microsoft.Data.Sqlite and SQLitePCLRaw

The durable message store (Spec 14) uses `Microsoft.Data.Sqlite` (MIT, Copyright (c) Microsoft Corporation)
and its dependencies `SQLitePCLRaw.*` (Apache-2.0, Copyright 2014-2024 Zumero, LLC / SQLite Authors),
which bundle SQLite itself (public domain).
Sources: https://github.com/dotnet/efcore, https://github.com/ericsink/SQLitePCL.raw

## KubernetesClient

The Kubernetes extension uses the official Kubernetes .NET client, `KubernetesClient` 17.0.14,
licensed under the Apache License 2.0 (https://www.apache.org/licenses/LICENSE-2.0). Copyright the
Kubernetes authors. It brings `YamlDotNet` 16.3.0 (MIT, copyright Antoine Aubry and contributors) and
`Fractions` 7.3.0 (BSD-2-Clause, copyright Daniel Mueller).
