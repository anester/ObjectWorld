---
id: scripting/values
path: Scripting
keywords: value, worldvalue, string, number, list, map, date, null, data, asstring
order: 30
---
# Values

Everything stored in a world is a `WorldValue`: null, a boolean, an integer, a number, text, a
date-time (always UTC), a reference to another object, a list or a map. Typed handles convert for
you, so you mostly see plain C# types. You meet `WorldValue` in `GetProperty` and in `Event.Data`.

| Kind | Read it with | Make it with |
|---|---|---|
| Bool | `AsBool()` | `WorldValue.Of(true)` |
| Int | `AsInt()` | `WorldValue.Of(42L)` |
| Double | `AsDouble()` (also accepts Int) | `WorldValue.Of(1.5)` |
| String | `AsString()`, `AsStringOrNull()` | `WorldValue.Of("text")` |
| DateTime | `AsDateTime()` | `WorldValue.Of(DateTimeOffset.UtcNow)` |
| Reference | `AsReference()` | `WorldValue.Of(id)` |
| List | `is ListValue list` → `list.Items` | `WorldValue.List(a, b)` |
| Map | `is MapValue map` → `map.Entries` | `WorldValue.Map(pairs)` |

`Kind` tells you which one you have; `ToString()` gives readable text. Reading the wrong kind throws.

```csharp
// A List's SelectionChanged passes the picked row as a map.
if (Event.Data is MapValue row && row.Entries.TryGetValue("name", out var name))
    World.Find<LabelObject>("Picked").Text = name.ToString();
```

`SetProperty` also accepts plain C# values (`string`, `long`, `double`, `bool`, `DateTimeOffset`,
lists and dictionaries) and converts them. Limits: text up to 1,000,000 characters, lists and maps up
to 10,000 entries, nested 32 deep.
