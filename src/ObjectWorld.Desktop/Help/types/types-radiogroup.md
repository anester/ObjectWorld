---
id: types/radiogroup
types: radiogroup
path: Built-in types
keywords: radio, radio buttons, option, choice
order: 100
---
# Radio group

Like a dropdown, with every choice visible as a radio button. `orientation` is `vertical` or
`horizontal`. **Changed** fires when the user picks a choice.

```csharp
// On Changed:
Print($"Picked {Event.Data} (index {World.Get<RadioGroupObject>(Self.Id).SelectedIndex})");
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
