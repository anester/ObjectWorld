---
id: types/logview
types: logview
path: Built-in types
keywords: log, log viewer, tail, follow, pause, search, highlight, level, error, warning, copy
order: 165
---
# Log viewer

Shows the lines of a log: that of its `source` (for example a pod's log), or without one the lines
scripts append to it. The last 10,000 lines are kept; they are not saved with the world.

```csharp
var log = World.Find<LogViewObject>("Activity");
log.Append("12:00 INFO order 42 received");
log.Append("12:01 ERROR payment service timed out");
```

The bar above the lines has:

- **Search**: shows only lines containing the text (`search`).
- **Follow**: keeps the newest line in view (`follow`).
- **Pause**: new lines are kept but not shown until you resume (`paused`).
- **Wrap**: wraps long lines (`wrap`).
- **Copy**: copies the selected lines, or all shown ones; **Ctrl+C** does the same.

`highlight` marks lines containing a text. With `levelColors` on, lines that say ERROR, FATAL or
Exception near their start are red, warnings orange and debug lines grey. `search` and `highlight` can
be bound, e.g. to a text box.

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
