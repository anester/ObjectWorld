---
id: types/datepicker
types: datepicker
path: Built-in types
keywords: date, time, calendar, datetime
order: 140
---
# Date picker

Picks a date, or a date and time with `includeTime`. `value` is stored in UTC, or is empty. With
`includeTime` the time is shown in your local time. Without it, the date is stored at 00:00 UTC so it
shows as the same date in every time zone.

**Changed** fires when the user picks or clears a date; `Event.Data` is null when cleared.

```csharp
var due = World.Find<DatePickerObject>("Due").Value;
World.Find<LabelObject>("DueText").Text = due is { } d ? $"Due {d:yyyy-MM-dd}" : "No due date";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
