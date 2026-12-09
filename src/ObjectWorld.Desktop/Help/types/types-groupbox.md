---
id: types/groupbox
types: groupbox
path: Built-in types
keywords: group box, frame, border, title, container
order: 20
---
# Group box

A container with a titled border: a lighter panel for grouping form fields. Select it before
adding or pasting controls to put them inside.

```csharp
World.Find<GroupBoxObject>("Address").Title = "Delivery address";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)). As a container it has `padding` too, kept inside its edges for docked children.
