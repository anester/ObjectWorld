---
id: types/numberbox
types: numberbox
path: Built-in types
keywords: number box, numeric, spin, up down, input
order: 110
---
# Number box

A number with up and down buttons. `value` stays between `min` and `max`; `step` is how far the
buttons move it and `decimals` how it's rounded. Text that isn't a number reverts when the user
leaves the box.

**Changed** fires when the user changes the value. A script setting a value outside the range gets an
error; use `SetRange(min, max)` to move both ends at once.

```csharp
var qty = World.Find<NumberBoxObject>("Quantity");
qty.SetRange(1, 99);
qty.Value = 1;
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
