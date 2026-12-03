# ObjectWorld

A persistent, live object environment inspired by Smalltalk, with C# syntax. See
[ObjectWorld-Technical-Spec.md](ObjectWorld-Technical-Spec.md) for the full specification and
[docs/architecture.md](docs/architecture.md) for the design notes.

> **Security:** workspace scripts and behaviors are ordinary C# running with your user account's
> full permissions. They can read and write files, use the network and start processes. Import
> restrictions, cancellation and safe mode are conveniences, not a sandbox. Only run worlds you
> would run as a program.

## Status

| Milestone | State |
|---|---|
| M0: skeleton and core graph | Done |
| M1: desktop projection | Done |
| M2: C# workspace and live behavior | Done |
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
src/ObjectWorld.Core          Object model, values, schemas, commands, events, runtime, handles, clock scheduler
src/ObjectWorld.Persistence   (empty until M3) Versioned JSON snapshots
src/ObjectWorld.Scripting     Roslyn compiler, script worker, behavior engine, workspace, per-world session
src/ObjectWorld.Desktop       Avalonia shell: canvas, explorer, inspector, workspace, diagnostics
  ViewModels/                 Shell, explorer, inspector, scripting, drag/resize coalescing (no Avalonia dependency)
  Rendering/                  Renderer registry, per-type views, view-tree reconciliation
  Views/                      Main window and panes (built in C#, no XAML)
tests/ObjectWorld.Core.Tests       Core invariants, commands, events, threading
tests/ObjectWorld.Scripting.Tests  Real Roslyn compilation, behaviors, workspace, clocks, cancellation
tests/ObjectWorld.Desktop.Tests    View models and Avalonia headless rendering, input and end-to-end scripting
```

Package versions are pinned centrally in `Directory.Packages.props`. Warnings are treated as errors.

## Using the shell

- **Palette** (toolbar `+ Type` buttons) creates objects. Visual objects land on the desktop, or inside
  the selected panel. Counters are nonvisual and appear only in the explorer.
- **Design mode** (default): click to select, drag to move, and drag the blue corner handle to resize.
  Buttons do not fire and text cannot be edited.
- **Interact mode** (`Interact mode` toggle): buttons click and run their Click behavior, and text boxes
  and notes edit.
- **Inspector**: edit a value and press Enter, or move focus away, to commit. Escape reverts. Invalid
  values show an inline error and the object keeps its old value. Link buttons navigate to parents
  and referenced objects.
- **Behavior editor** (inspector, under Behaviors): one editor per slot the type declares (Button.Click,
  TextBox.Changed, Clock.Tick). Apply compiles first. If compilation fails, the errors appear with
  line and column and the previous behavior keeps working. The checkbox enables or disables the slot.
- **Workspace** (bottom left): C# statements or an expression; Ctrl+Enter or Run. Globals are `World`,
  `Selected` (the shell selection), `Print(...)` and `CancellationToken`. Each run starts with fresh
  script state: keep anything persistent in world objects. Cancel requests cooperative cancellation.
- **Safe mode**: no authored behavior runs and clocks are paused. Workspace runs still work.
- **Explorer**: the containment tree from the world root. Typing in search switches to a flat list
  matched on name, type or ID.
- `Delete` (key or button) deletes the selection and its children. It is rejected while other objects
  reference it, and the reason shows in the status bar.

### Counter example

Paste into the workspace and run, then switch to Interact mode and click the button:

```csharp
var count = World.Create<CounterObject>("Count");
var label = World.Create<LabelObject>("CountLabel");
label.Text = "0";
label.X = 40;
label.Y = 40;

var button = World.Create<ButtonObject>("Increment");
button.Text = "Click me";
button.X = 40;
button.Y = 90;
button.SetReference("counter", count.Id);
button.SetReference("label", label.Id);
button.SetBehavior("Click", """
    var counter = World.Get<CounterObject>(Self.GetReference("counter"));
    var label = World.Get<LabelObject>(Self.GetReference("label"));
    counter.Value++;
    label.Text = counter.Value.ToString();
    """);
```

Then select the button and change `counter.Value++` to `counter.Value += 10` in its Click editor.
The next click adds 10 without resetting the count.

## Scripting rules

- Behavior source is C# statements with globals `World`, `Self`, `Event` (slot, source ID, UTC
  timestamp, text for Changed, chain depth), `Print` (writes to Diagnostics) and `CancellationToken`.
- Script bodies run on a background worker, one at a time. Handle writes are marshaled to the UI
  thread and applied as ordinary runtime commands.
- **Scripts are not transactional.** Each write is atomic, but changes made before an exception or
  cancellation stay applied.
- Exceptions are logged with object and slot. A slot is disabled after 3 consecutive failures, or
  immediately if its stored source no longer compiles.
- Behaviors that trigger each other (e.g. two text boxes updating each other on Changed) are stopped
  after 8 hops with a diagnostic. The script queue holds at most 256 items. Clock ticks are coalesced
  and a clock's Tick behavior never overlaps itself.
- A behavior's `CancellationToken` is signalled after 5 s. This is a cooperative request, **not a hard
  timeout**: a script that ignores it, or blocks forever, keeps running and can require ending the
  process. If that happens when a world closes, the status bar recommends a restart.

## Manual smoke checks

Automated headless tests cover drag, selection, mode routing and the counter example through the
production dispatcher. Check these by hand on a real window:

1. Create a Panel, select it, and create a Label: the label appears inside the panel.
2. Drag the label: it moves smoothly, its x/y values update live in the inspector, and it is clipped
   to the panel.
3. Drag the resize handle: width and height update and do not go below 8.
4. Type `-5` into width and press Enter: an inline error appears and the size is unchanged.
5. Run the counter example, switch to Interact mode, and click: the label counts up.
6. Edit the Click behavior to `+= 10` and Apply: the next click adds 10. Enter `counter.Value++ ++;` and
   Apply: errors appear, and clicking still uses the previous behavior.
7. Add a Clock: it ticks every second. Turn on Safe mode: it stops, and button clicks do nothing.
8. Run `while (true) { CancellationToken.ThrowIfCancellationRequested(); await Task.Delay(100); }`.
   The UI stays responsive, the status shows Running, and Cancel stops it.
9. Bring to front / Send to back reorders overlapping objects. New world clears everything.

## Known limitations (M2)

- No persistence yet: worlds exist only for the current run. Workspace text is not saved.
- Each distinct compiled source loads a small assembly that is not unloaded until the process exits.
- The inspector edits built-in schema properties and behaviors. References are read-only there:
  set them from the workspace.
- Objects can't be dragged from one container into another yet.
- No undo, completion or syntax highlighting.
