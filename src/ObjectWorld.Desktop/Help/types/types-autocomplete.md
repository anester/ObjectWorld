---
id: types/autocomplete
types: autocomplete
path: Built-in types
keywords: autocomplete, suggest, suggestion, search box, type ahead, combo box
order: 91
---
# Autocomplete box

A text box that suggests as you type. Down and Up move through the suggestions, Enter or a click
takes one, and Escape closes the list.

- The suggestions are `items`, or, when a `source` is set, the values of `column` (empty uses the
  first column), each listed once.
- `match` is `contains` (the default) or `startsWith`; case doesn't matter.
- `text` is what is in the box and changes as you type. `selected` is set when you pick a suggestion
  or press Enter.
- `allowFreeText` (on by default) lets any text be entered. With it off, leaving the box with text
  that matches no suggestion puts the last choice back.

**Changed** fires when the text changes, and **SelectionChanged** when something is picked, each with
the value in `Event.Data`. A script or new data fires neither.

```csharp
var city = World.Find<AutoCompleteObject>("City");
city.Items = ["Ashford", "Brookfield", "Carbury"];
city.Selected = "Brookfield";
```

## Searching on a server

Bind a parameter of a query to `{City.text}`, switch the query's `autoRun` on and make it the box's
`source`. It runs again shortly after you stop typing, never more than a few times a second.

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
