---
id: types/dropdown
types: dropdown
path: Built-in types
keywords: dropdown, combo box, select, choice, items
order: 90
---
# Dropdown

A list of choices. `items` is the list of text choices, and `selected` is the chosen one or empty.
`placeholder` shows while nothing is chosen. Setting new items clears the selection if it's no
longer among them.

**Changed** fires when the user picks an item, with the item in `Event.Data`. A script setting
`Selected` doesn't fire it.

```csharp
var status = World.Find<DropdownObject>("Status");
status.Items = ["Open", "Closed"];
status.Selected = "Open";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
