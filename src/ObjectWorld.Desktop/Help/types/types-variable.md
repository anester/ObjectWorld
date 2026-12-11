---
id: types/variable
types: variable
path: Built-in types
keywords: variable, variables, vars, global, state, setting, json, value
order: 205
---
# Variable

A nonvisual object that holds one world-level value. Its `kind` says what the value is: `text`,
`number`, `truefalse` or `json` (lists and records). Edit the value in the inspector; it is saved
with the world. It shows only in the explorer.

Scripts reach a variable by its name through `Vars`:

```csharp
var user = World.Create<VariableObject>("CurrentUser");
Vars["CurrentUser"].Value = "Ann";
Print(Vars["CurrentUser"].Value);
```

A number or true/false variable has a typed property too:

```csharp
var total = World.Create<VariableObject>("Total");
total.Kind = "number";
Vars["Total"].Number += 5;
```

A JSON variable holds lists and records. Assign any object, and read it back with `As<T>()`:

```csharp
var names = World.Create<VariableObject>("Names");
names.Kind = "json";
names.Value = new[] { "Ann", "Bo" };
Print(names.As<List<string>>().Count);
```

Its **Changed** behavior runs whenever the value changes; `Event.Data` is the new value.

Each running copy of an app has its own copy of the app's variables and can't see the world's.
