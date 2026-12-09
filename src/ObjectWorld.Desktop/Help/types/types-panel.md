---
id: types/panel
types: panel
path: Built-in types
keywords: panel, container, scroll, group
order: 10
---
# Panel

A rectangle that holds other visual objects. Children move with it, and their `x` and `y` are
relative to the panel. Select a panel before adding or pasting objects to put them inside.

`scroll` = `none` cuts off children past the edge; `vertical`, `horizontal` or `both` show scroll
bars when needed. The scroll position isn't saved, but scripts can read `ScrollX` and `ScrollY` and
call `ScrollTo(x, y)`.

```csharp
World.Find<PanelObject>("Orders panel").ScrollTo(0, 400);
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)). As a container it has `padding` too, kept inside its edges for docked children.
