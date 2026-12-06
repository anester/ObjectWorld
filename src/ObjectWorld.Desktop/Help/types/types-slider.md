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
