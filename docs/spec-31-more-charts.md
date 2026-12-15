# Spec 31: More charts

**Status:** agreed 2026-12-15.
**Idea:** pie, donut, area, scatter and other useful charts, in the existing charts extension.

The charts extension (`objectworld.charts`) already draws column, bar, line and time charts from a data source. This spec adds kinds to its **Chart** object's `kind` property, so one chart object, one set of properties and one way to bind it. No new package unless the plot library lacks a kind (§6).

| Task | State |
|---|---|
| 31.1 Pie and donut | Done (pie and donut; no `showValues` property, percentage labels on big slices) |
| 31.2 Area and stacked (columns, bars, areas) | Done (area, stackedColumn, stackedBar, stackedArea) |
| 31.3 Scatter and bubble | Deferred: scatter and bubble |
| 31.4 Histogram | Deferred: histogram |
| 31.5 Gauge and single value | Deferred: gauge and stat |
| 31.6 Sample, help, checks | Partly: help and tests done; Deferred: sample world, Tools panel shortcuts per kind, chart right-click actions (Copy as image, Change kind), pixel-comparison tests (headless has no renderer) |

## 1. The kinds

| Kind | For | Columns used |
|---|---|---|
| `pie`, `donut` | Share of a whole, up to 12 slices | `xColumn` = name, first `yColumns` = size; with `aggregate` rows are grouped first |
| `area` | Change over an ordered x, filled | As `line` |
| `stackedColumn`, `stackedBar`, `stackedArea` | Parts adding up to a total | As `column`, `bar`, `area`; each y column or `seriesColumn` value is a layer |
| `scatter` | Two numbers against each other | `xColumn` and first `yColumns` both numeric; `seriesColumn` colours points |
| `bubble` | Scatter with a third number as size | Adds `sizeColumn` |
| `histogram` | How values spread | One numeric column; `bins` (default: automatic) |
| `gauge` | One number against a range, such as CPU | `value` from the first row's first y column; `min`, `max`, and `warnAt`, `dangerAt` for the colour bands |
| `stat` | One big number with its label and, if given, a small trend line | First y column; `trendColumn` optional |

## 2. New properties

`sizeColumn`, `bins`, `min`, `max`, `warnAt`, `dangerAt`, `trendColumn`, `showLegend` (default on for more than one series), `showValues` (labels on slices and bars). Each has a description and a validator, like the existing ones. A property that doesn't apply to the chosen kind is ignored, and the help says which kinds use it.

## 3. Behaviour

- Small slices after the 11th are folded into "Other" in pie and donut, so the chart stays readable.
- Negative values are refused for pie and donut, with a message on the chart saying so, not a blank one.
- Colours come from the theme's palette, in a fixed order, so the same series keeps its colour; colour is never the only mark (legend and labels carry the name), for colour blindness.
- Hover shows the label, value and percentage; click raises `PointSelected` as today, with the row.
- Empty data shows "No data", the same as the existing kinds.
- A chart can show up to 5,000 points; past it, it says that it is showing a sample and why.
- The Tools panel (Spec 28) lists the kinds under Data views, each with an icon, so a pie is created as a pie. These are shortcuts that create a Chart with `kind` set, not new types.

## 4. Extension rules

- Everything in the charts extension project; the app doesn't change except to list the kinds.
- A script or the `kind` property can switch a chart between kinds without losing its binding.
- Spec 30: the chart's right-click menu offers Copy as image and Change kind.

## 5. Not included

Maps, treemaps, candlesticks, 3D charts, animation, and zoom/pan on the new kinds (the time chart keeps what it has).

## 6. Open questions

- Does the plot library in use (ScottPlot or what the code uses today) draw pie, donut, scatter, bubble and gauge, or do some have to be drawn by hand? To be checked as the first step of the build; kinds the library can't do are drawn directly, not by a new package.

## 7. Checks

- Each kind draws from a sample of the right shape, headless, and the picture is compared with a stored image or checked by pixel counts.
- Bad input (negative pie, text in a numeric column, no rows) says so on the chart.
- Changing `kind` on a live chart keeps its source and selection.
- A `charts` sample world shows one of each.
- UI Automation walk: create each from the Tools panel, bind to a sample query, click a slice.
