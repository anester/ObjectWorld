---
id: types/window
types: window
path: Built-in types
keywords: window, title bar, minimize, maximize, restore, close, desktop icon, container
order: 21
---
# Window

A container with a title bar, like a window on the Windows desktop. In interact mode and run mode
the user can move it by its title bar, resize it by its edges, minimize it to a desktop icon,
maximize it and close it. Select it before adding controls to put them in its client area; their
`x` and `y` are relative to the client area, and they can be [docked](help:shell/docking) in it.

- `title`, `icon` (a name from the ribbon's icon set) and `iconPath` (a picture used instead).
- `windowState`: `normal`, `minimized` or `maximized`. It is saved, so a world reopens with its
  windows as they were left. `x`, `y`, `width` and `height` are the normal bounds.
- `canMove`, `canResize`, `canMinimize`, `canMaximize`, `canClose`: what the user may do.
- `closeAction`: `hide` (the default) sets `visible` to false; `delete` deletes the window and its
  contents.
- `minWidth`, `minHeight`: the smallest size the user can drag it to.
- `iconX`, `iconY`: where its desktop icon sits when minimized; empty means the next free slot
  along the container's left edge.

**Slots:** `StateChanged` (`Event.Data` is the new state), `Closing`, `Closed`, `Moved` and
`Resized`.

```csharp
var orders = World.Find<WindowObject>("Orders");
orders.Title = "Orders (live)";
if (orders.WindowState == "minimized")
    orders.Restore();
orders.BringToFront();
Print(orders.IsActive);
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)). As a container it has `padding` too, kept inside its edges for docked children.
