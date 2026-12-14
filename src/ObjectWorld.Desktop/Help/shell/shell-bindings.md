---
id: shell/bindings
path: The shell
keywords: binding, bind, fx, completion, suggestions, follow, expression
order: 45
---
# Bindings

A property can follow other objects without a script. In the inspector press **fx** (Bind…) next to
it and write text with `{…}` holes, e.g. `Pods of {Namespace.selected}`. A lone hole keeps the value's
type. A hole can be a C# expression, such as `{Shop.restarts > 3 ? "red" : "green"}`.

A bound property is read-only until **Remove binding**.

## Suggestions while you type

Inside `{…}` a list under the box suggests what can go there. It opens on `{`, on `.` and on
Ctrl+Space, narrows as you type, and Tab or Enter takes the highlighted entry. Escape closes the list,
and a second Escape the prompt.

| Where | Offers |
|---|---|
| Start of an expression | Named objects |
| After an object | Its properties |
| After a data source | Also its columns, `rowCount`, `count()`, `sum`, `average`, `min`, `max`, `first` |
| After `row.` | The columns of the grid's source |

Each entry shows its kind. Only what this world can see is offered: an app's objects don't appear in
the world, or the world's in an app. A source that hasn't run has no columns yet.
