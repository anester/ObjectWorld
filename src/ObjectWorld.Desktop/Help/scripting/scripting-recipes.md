---
id: scripting/recipes
path: Scripting
keywords: recipe, example, binding, bind, dropdown, filter, clock, timer, validation
order: 70
---
# Recipes

## Bind a control to another object

There are no no-code bindings yet. A one-line behavior on the control's `Changed` slot does the
same. For example, to filter a SQL query by a dropdown's choice, put this on the dropdown:
`World.Find<SqlQueryObject>("Orders").SetParameter("status", Event.Data.AsString());`

The same idea with built-in objects, copying a slider's value into a progress bar:

```csharp
World.Find<ProgressBarObject>("Level").Value = Event.Data!.AsDouble();
```

## Show the time

Add a **Clock**, set `intervalMs` to 1000 and `running` to true, and give it a Tick behavior:

```csharp
World.Find<LabelObject>("Now").Text = DateTime.Now.ToString("HH:mm:ss");
```

## Validate input

On a text box's Changed:

```csharp
var ok = int.TryParse(Event.Text, out var age) && age is >= 0 and <= 150;
var hint = World.Find<LabelObject>("AgeHint");
hint.Text = ok ? "" : "Enter an age between 0 and 150.";
```

## Fill a dropdown

```csharp
var dropdown = World.Find<DropdownObject>("Status");
dropdown.Items = ["New", "Shipped", "Delivered"];
dropdown.Selected = "New";
```
