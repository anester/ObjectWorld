---
id: objectworld.charts/chart
types: charts.chart
keywords: chart, column, bar, line, time, time series, window, aggregate, series, pointselected
order: 10
---
# Chart

Plots its `source`'s rows.

- `showValues` writes each bar's value at its end (column and bar). `kind`: `column` (vertical bars), `bar` (horizontal bars, good for long labels), `line`, `time`, `area` (a filled line), `stackedColumn`, `stackedBar`, `stackedArea` (each y column is a layer, adding up to a total), `pie` or `donut` (the first y column as shares of a whole: up to 11 slices, the rest folded into Other; negative values are refused with a message; hover shows the value and percentage, and slices over 6% carry their percentage). `scatter` plots the x column against the first y column as points (axes fitted to the data, not forced to zero, at most 5,000 points); `bubble` is a scatter whose point area follows `sizeColumn`; `histogram` counts the first y column (or the x column) into `bins` equal-width bins (1 to 100, the top edge counted in the last bin); `gauge` shows the last row of the first y column on a dial from `min` to `max` (a value outside is clipped to the end and the footer says so), green below the first number of `bands`, amber up to the second, red above (for example `70,90`); `stat` shows that value as one big number with its change from the row before. Changing `kind` keeps the source.
- `xColumn`: the categories along the axis. Empty uses the first column that isn't plotted.
- `yColumns`: comma-separated numeric columns, at most 8, on one axis. Empty uses the first numeric
  column.
- `aggregate`: `none` plots each row; `count`, `sum` or `average` group rows by the x column first.
- `title`: shown above the chart. Empty describes what is plotted.

In interact mode, hovering shows values, **Ctrl+C** copies the plotted data as tab-separated text, and
clicking a category raises **PointSelected** with a map: `category` and `values` (one entry per
series).

## Time charts

With `kind` `time`, the x axis is time: `xColumn` holds date-times, ISO text or seconds (or
milliseconds) since 1970; empty takes the first column of date-times. Each column in `yColumns` is a
line, or with `seriesColumn` (e.g. a pod name) each of its values is one, up to 8.

`window` says what to show: empty everything; `30s`, `15m`, `6h` or `7d` the last so long before the
newest point, sliding as data arrives; `from..to` (two date-times) a fixed span. Bind it to a dropdown
to let people choose. Clicking raises **PointSelected** with `time` and `values`.

```csharp
// On PointSelected: show the clicked category.
if (Event.Data is MapValue point && point.Entries.TryGetValue("category", out var category))
    World.Find<LabelObject>("Picked").Text = $"Showing {category}";
```

```csharp
// Switch a chart to totals per status.
var chart = World.Find<ChartObject>("Orders chart");
chart.Kind = "bar";
chart.XColumn = "status";
chart.YColumns = "total";
chart.Aggregate = "sum";
```
