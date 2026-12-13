---
id: types/texttable
types: texttable
path: Built-in types
keywords: table, csv, data source, sample data, rows, static
order: 168
---
# Text table

A data source holding its own rows, for small fixed lists and for trying things out. Point a data
grid, chart, list or stat tile at it with their `source`.

`csv` is a header line, then one line per row:

```
name,status,restarts
shop-web,Running,0
mail-worker,Failed,4
```

A column is whole numbers, numbers, true/false or date-times (`2026-01-05T10:00:00Z`) when every value
in it is, else text. Empty values are missing. Put quotes around a value holding a comma. Scripts can
replace the rows:

```csharp
World.Find<TextTableObject>("Pods").Csv = "name,status\nshop-web,Running";
```
