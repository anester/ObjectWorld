---
id: types/clock
types: clock
path: Built-in types
keywords: clock, timer, tick, interval, schedule
order: 190
---
# Clock

Fires **Tick** every `intervalMs` milliseconds while `running` is on, and shows the time in its
`format`. Ticks never overlap: if a Tick behavior is still busy, extra ticks are skipped. Safe mode
pauses clocks.

```csharp
// On Tick:
World.Find<LabelObject>("Now").Text = DateTime.Now.ToString("HH:mm:ss");
```
