---
id: types/slider
types: slider
path: Built-in types
keywords: slider, range, track bar
order: 120
---
# Slider

A slider for `value` between `min` and `max`, snapping to `step`. `showValue` shows the number
beside it. **Changed** fires once when the user releases the slider, not on every step of a drag.

```csharp
// On Changed:
World.Find<ProgressBarObject>("Level").Value = Event.Data!.AsDouble();
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
