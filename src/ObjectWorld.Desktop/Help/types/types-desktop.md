---
id: types/desktop
types: desktop
path: Built-in types
keywords: desktop, size, stretch, minwidth, minheight, actualwidth, actualheight, resized
order: 1
---
# Desktop

The surface every visual object sits on. Select it in the explorer to see its properties.

- `width`, `height` (**Designed width** and **height**): the desktop's size while the world's
  `desktopSize` is `fixed` (the default), 1600 × 1000 at first.
- `padding`: space kept inside the desktop's edges for [docked](help:shell/docking) objects.
- `minWidth`, `minHeight`: while `desktopSize` is `stretch`, the desktop fills the canvas but never
  gets smaller than this (800 × 600 at first); below it the canvas scrolls.

While the desktop stretches, resizing the window or a pane resizes the desktop without changing the
world. Objects keep their `x` and `y`; the extra space is more room.

**Scripts** read the size the desktop has on screen with `World.Desktop.ActualWidth` and
`ActualHeight` (the designed size while it is fixed). The **Resized** slot fires in interact mode
150 ms after a stretching desktop's size settles, with `Event.Data` = `{ width, height }`:

```csharp
// Resized behavior on the desktop: keep a label in the bottom-right corner.
var data = (MapValue)Event.Data!;
var label = World.Find<LabelObject>("Status");
label.X = data.Entries["width"].AsDouble() - label.Width - 12;
label.Y = data.Entries["height"].AsDouble() - label.Height - 12;
```
