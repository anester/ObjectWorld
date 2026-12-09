---
id: shell/docking
path: The shell
keywords: dock, docking, layout, margin, padding, fill, left, right, top, bottom, center, stretch, actual bounds
order: 96
---
# Docking

An object can be **docked** to an edge of its container, fill it, or sit in its center, so a layout
follows the size of the container instead of fixed `x` and `y`. It works in every container: the
desktop, Panel, Group box and each Tabs page.

Set `dock` in the inspector's **Layout** section (a cross of buttons), or right-click the object
and choose **Dock**:

| `dock` | The object |
|---|---|
| `none` | is placed by `x` and `y` (the default) |
| `left`, `right` | takes its own `width` from that side of what is left, and the full remaining height |
| `top`, `bottom` | takes its own `height` from that side, and the full remaining width |
| `fill` | takes all the space left |
| `center` | keeps its size and is centered in the space left, without taking any |

- Docked objects are laid out in **child order**, the explorer's order. A header docked `top`
  before a list docked `left` spans the full width; reorder them in the explorer to change that.
- `margin` keeps space around a docked object; the container's `padding` keeps space inside its
  edges. Objects placed by `x` and `y` ignore both.
- An object docked to an edge (or `fill`) after one that fills the container gets no room; the
  inspector says so.
- Docking never changes `x`, `y`, `width` or `height`, so resizing never makes the world dirty.
  Setting `dock` back to `none` keeps the object where it was shown.
- In design mode a docked object can't be dragged. Only its free edge has a resize handle: the right
  edge of a `left` object, the top edge of a `bottom` one. `center` resizes from the corner, both
  ways at once; `fill` can't be resized.
- With the world's `desktopSize` set to `stretch` the desktop fills the window, so docked objects
  follow it. The **App layout** sample (`samples/app-layout.oworld.json`) shows this.

```csharp
var status = World.Find<LabelObject>("Status");
status.Dock = "bottom";
status.Margin = 4;
Print($"Shown at {status.ActualX}, {status.ActualY}, {status.ActualWidth} x {status.ActualHeight}");
```
