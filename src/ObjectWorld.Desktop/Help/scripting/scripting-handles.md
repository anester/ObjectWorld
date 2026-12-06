---
id: scripting/handles
path: Scripting
keywords: handle, objecthandle, find, get, create, property, reference, typed
order: 20
---
# Handles

A **handle** is how a script talks to an object. It's a small view onto the object, not a copy:
reading a property always gives the current value, and setting one changes the world right away.

Every type has a typed handle, such as `LabelObject`, `ButtonObject` or `CounterObject`, with C#
properties for its settings. The reference part of each type's help topic lists them.

```csharp
var label = World.Find<LabelObject>("Status");
label.Text = "Ready";
label.FontSize = 18;
label.X += 10;
```

## What every handle has

| Member | Does |
|---|---|
| `Id`, `Name`, `TypeKey` | Identity. `Name` can be set. |
| `Exists` | False once the object is deleted. |
| `ParentId`, `Children` | Where it sits in the tree. |
| `GetProperty(key)`, `SetProperty(key, value)` | Any property by its key, e.g. `"text"`. |
| `GetReference(name)`, `TryGetReference(name)` | The ID a reference points at. |
| `SetReference(name, target)`, `ClearReference(name)` | Point a reference at another object. |
| `SetBehavior(slot, source)`, `ClearBehavior(slot)` | Change a behavior's code. |

## Untyped access

`SetProperty` and `GetProperty` work on any object, including ones from extensions you don't have
a typed handle for:

```csharp
var tile = World.Find("Revenue");
tile.SetProperty("label", "Revenue this month");
Print(tile.GetProperty("value"));
```

## References

References connect objects without relying on names. Set one in the inspector's Data section, then
follow it in a behavior:

```csharp
var counter = World.Get<CounterObject>(Self.GetReference("counter"));
counter.Value++;
```
