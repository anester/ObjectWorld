---
id: types/world
types: world
path: Built-in types
keywords: world, title, runscale, desktopsize, stretch, settings, taskbar
order: 0
---
# World settings

The world itself. Select nothing to see its settings in the inspector.

- `title`: the world's name, shown in the window title and the library.
- `runScale`: how [run mode](help:shell/run-mode) fits the desktop to the window: `none`, `fit` or
  `fill-width`. Not used while the desktop stretches.
- `desktopSize`: `fixed` (the default) keeps the [desktop](help:types/desktop) at its designed
  width and height; `stretch` makes it fill the canvas, in the editor and in run mode, never smaller
  than its `minWidth` × `minHeight`.
- `taskbar`: `true` shows the [taskbar](help:shell/taskbar) along the bottom of the desktop. Off by default.

```csharp
var world = World.Get<WorldObject>(World.Root.Id);
Print($"{world.Title} uses run scale {world.RunScale}, desktop size {world.DesktopSize}");
Print($"The desktop is {World.Desktop.ActualWidth} x {World.Desktop.ActualHeight}");
```
