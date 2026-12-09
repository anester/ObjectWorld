---
id: types/stattile
types: stattile
path: Built-in types
keywords: stat, kpi, tile, number, aggregate, dashboard
order: 150
---
# Stat tile

One big number with a `label`. With a `source` (a query or other data source) it summarizes a
`column` with `aggregate` = `first`, `sum` (the default), `count`, `average`, `min` or `max`; an empty
column means the first numeric one. Without a source it shows `value`, which scripts can set.

`format` is `number`, `currency` or `percent`, with `decimals`. Numbers of 10,000 or more are
shortened (12.9K, 3.4M). Clicking it raises **Click**.

```csharp
var tile = World.Find<StatTileObject>("Visitors");
tile.Value = 12_345;
tile.Format = "number";
```

## Layout

`x`, `y`, `width` and `height` place the object; `dock` and `margin` dock it in its container instead (see [Docking](help:shell/docking)).
