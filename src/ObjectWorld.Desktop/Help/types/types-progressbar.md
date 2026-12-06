---
id: types/progressbar
types: progressbar
path: Built-in types
keywords: progress, bar, loading, indeterminate
order: 130
---
# Progress bar

Shows `value` between `min` and `max`. `indeterminate` shows activity of unknown length, and
`state` (`normal`, `warning` or `error`) picks the color. It has no slots.

```csharp
var bar = World.Find<ProgressBarObject>("Upload");
bar.Value = Math.Min(bar.Max, bar.Value + 10);
bar.State = bar.Value >= bar.Max ? "normal" : "warning";
```
