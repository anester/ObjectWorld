# ObjectWorld

A persistent, live object environment inspired by Smalltalk, with C# syntax. See
[ObjectWorld-Technical-Spec.md](ObjectWorld-Technical-Spec.md) for the full specification and
[docs/architecture.md](docs/architecture.md) for the design notes.

## Status

| Milestone | State |
|---|---|
| M0: skeleton and core graph | Done |
| M1: desktop projection | Done |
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
src/ObjectWorld.Desktop       Avalonia shell: canvas, explorer, inspector, diagnostics
  ViewModels/                 Shell, explorer, inspector, drag/resize coalescing (no Avalonia dependency)
  Rendering/                  Renderer registry, per-type views, view-tree reconciliation
  Views/                      Main window and panes (built in C#, no XAML)
tests/ObjectWorld.Core.Tests     xUnit v3 tests for Core
tests/ObjectWorld.Desktop.Tests  View-model tests and Avalonia headless rendering/input tests
```

Package versions are pinned centrally in `Directory.Packages.props`. Warnings are treated as errors.

## Using the shell

- **Palette** (toolbar `+ Type` buttons) creates objects. Visual objects land on the desktop, or inside
  the selected panel. Counters are nonvisual and appear only in the explorer.
- **Design mode** (default): click to select, drag to move, and drag the blue corner handle to resize.
  Buttons do not fire and text cannot be edited.
- **Interact mode** (`Interact mode` toggle): buttons click and text boxes and notes edit. A button
  click is logged in Diagnostics, because behaviors run only once scripting lands in M2.
- **Inspector**: edit a value and press Enter, or move focus away, to commit. Escape reverts. Invalid
  values show an inline error and the object keeps its old value. Link buttons navigate to parents
  and referenced objects.
- **Explorer**: the containment tree from the world root. Typing in search switches to a flat list
  matched on name, type or ID.
- `Delete` (key or button) deletes the selection and its children. It is rejected while other objects
  reference it, and the reason shows in the status bar.

## Manual smoke checks

Automated headless tests cover drag, selection and mode routing. Check these by hand on a real window:

1. Create a Panel, select it, and create a Label: the label appears inside the panel.
2. Drag the label: it moves smoothly, its x/y values update live in the inspector, and it is clipped
   to the panel.
3. Drag the resize handle: width and height update and do not go below 8.
4. Type `-5` into width and press Enter: an inline error appears and the size is unchanged.
5. Toggle Interact mode: dragging does nothing, a Button clicks (logged in Diagnostics), and a Text box
   accepts typing, with its inspector text value following along.
6. Bring to front / Send to back reorders overlapping objects.
7. New world clears everything.

## Known limitations (M1)

- No scripting or persistence yet: worlds exist only for the current run.
- Clocks show the time when last rendered. Live ticks come from the host scheduler in M2.
- The inspector edits built-in schema properties only. References and behaviors are read-only there.
- Objects can't be dragged from one container into another yet. Reparenting is available through
  `ReparentCommand`.
- No undo.
