---
id: types/checkbox
types: checkbox
path: Built-in types
keywords: check box, checkbox, switch, toggle, boolean
order: 80
---
# Check box

A check box or a switch (`style` = `checkbox` or `switch`) with a `text`. **Changed** fires when
the user toggles it, with the new state in `Event.Data`. A script setting `Checked` doesn't fire it.

```csharp
// On Changed:
var on = Event.Data!.AsBool();
World.Find<LabelObject>("Mode").Text = on ? "Advanced settings" : "Basic settings";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
