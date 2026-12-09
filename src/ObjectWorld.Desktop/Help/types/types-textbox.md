---
id: types/textbox
types: textbox
path: Built-in types
keywords: text box, input, edit, typing, changed
order: 60
---
# Text box

A box the user types into. `placeholder` is a grey hint shown while it's empty; `multiline` allows
several lines; `readOnly` stops typing.

`changeOn` decides when **Changed** fires:

- `commit` (the default): when the user presses Enter in a single-line box or leaves the box. A
  script setting `text` doesn't fire it.
- `keystroke`: on every change, including changes made by scripts. Older worlds use this.

The text is in `Event.Text` and `Event.Data`.

```csharp
// On Changed:
World.Find<LabelObject>("Greeting").Text = $"Hello, {Event.Text}!";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
