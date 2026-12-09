---
id: types/button
types: button
path: Built-in types
keywords: button, click, action
order: 50
---
# Button

Runs its **Click** behavior when clicked in interact mode. `text` is its caption.

```csharp
// On Click:
var counter = World.Find<CounterObject>("Clicks");
counter.Value++;
World.Get<ButtonObject>(Self.Id).Text = $"Clicked {counter.Value} times";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
