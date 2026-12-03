# ObjectWorld

A persistent, live object environment inspired by Smalltalk, with C# syntax. See
[ObjectWorld-Technical-Spec.md](ObjectWorld-Technical-Spec.md) for the full specification and
[docs/architecture.md](docs/architecture.md) for the design notes.

## Status

| Milestone | State |
|---|---|
| M0: skeleton and core graph | Done |
| M1: desktop projection | Not started (desktop is a placeholder window) |
| M2: C# workspace and live behavior | Not started |
| M3: persistent worlds | Not started |
| M4: MVP polish | Not started |

## Requirements

- .NET SDK 10.0 (tested with 10.0.101)
- Windows first; no Windows-only APIs are used.

## Commands

From the repository root:

```sh
dotnet restore
dotnet build
dotnet test
dotnet run --project src/ObjectWorld.Desktop
```

## Layout

```text
src/ObjectWorld.Core          Object model, values, schemas, commands, events, runtime, handles
src/ObjectWorld.Persistence   (empty until M3) Versioned JSON snapshots
src/ObjectWorld.Scripting     (empty until M2) Roslyn compilation and behaviors
src/ObjectWorld.Desktop       Avalonia shell (M0: placeholder window)
tests/ObjectWorld.Core.Tests  xUnit v3 tests for Core
```

Package versions are pinned centrally in `Directory.Packages.props`. Warnings are treated as errors.

## Known limitations (M0)

- No UI beyond a placeholder window, no scripting and no persistence yet.
- No inspector or script surface exists yet, so the only way to work with the runtime is from code and tests.
- Unknown-type placeholders (needed when loading worlds with unrecognized types) arrive with persistence in M3.
- Drag-update coalescing is left to the desktop layer (M1). Core provides an atomic `SetPropertiesCommand` for multi-key geometry updates.
