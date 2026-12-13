# Spec 17: Dashboard foundations

**Status:** draft 2026-12-13. Main decisions made; not yet agreed as a whole.
**Idea:** make ObjectWorld a good place to watch systems: controls wire to each other without glue
scripts, live data streams in, and problems make themselves known.

| Task | State |
|---|---|
| 17.1 Bindings | Not started |
| 17.2 Live data: sources that push changes | Not started |
| 17.3 Data grid: filtering, status colours, selected row | Not started |
| 17.4 Log viewer | Not started |
| 17.5 Time-series chart | Not started |
| 17.6 Alerts, pop-up messages and confirm dialogs | Not started |
| 17.7 `enabled`, `tooltip` and colours; Status light | Not started |
| 17.8 Sample, help, UI Automation check | Not started |

## 1. Bindings

A property, or one entry of a map such as a query's parameters, can take its value from another
object instead of a script:

| Target | Bound to |
|---|---|
| `Pods.parameters.namespace` | `{NamespaceDropdown.selected}` |
| `Title.text` | `Pods of {NamespaceDropdown.selected}` |
| `Grafana.url` | `https://grafana/d/abc?var-pod={PodGrid.row.name}` |
| `NamespaceDropdown.items` | `{Namespaces.name}` (a column of a data source) |

- One direction only. A bound property is read-only in the inspector, which has **Bind…** and
  **Remove binding**.
- Text around `{…}` makes text; a lone `{…}` keeps the value's type.

**Expressions.** What's inside `{…}` is C#, so the same syntax covers the harder cases:

| Target | Bound to |
|---|---|
| `Restart.enabled` | `{PodGrid.row != null && !Cluster.readOnly}` |
| `Restarts.color` | `{PodGrid.row.restarts > 3 ? "red" : "green"}` |
| `Total.text` | `{Money.Format(Orders.sum("total"))}` (shared code, Spec 13) |

- A plain `{Object.property}` is read directly; anything else is compiled like a script.
- An expression only reads: it can't change objects, await, or publish.
- It updates when anything it names changes. A mistake shows on the property and in diagnostics,
  and the last good value stays.

- Stored on the target (Spec 2 §6), undoable, renamed along with the object it names.
- A cycle is refused when it is made. Untrusted worlds don't apply bindings.

## 2. Live data

A data source may push new results as they happen (a watch or a log tail), not only on a refresh
interval. It shows **connecting, live, stale** or **failed**, and reconnects by itself. Views update
at most a few times a second.

## 3. Data grid

- A filter box, and a filter per column.
- **Colour rules:** e.g. `status = Failed` → red.
- `row` (the selected row) can be bound to. It stays selected, by key column, when data changes.
- Row actions: buttons or a right-click menu that run a behavior with the row.

## 4. Log viewer

Appends lines from a source: follow, pause, search, highlight, colour by level, wrap, copy. Keeps
the last 10,000 lines.

## 5. Time-series chart

A chart kind with a real time axis: several series, a fixed or sliding window, hover values.

## 6. Making problems known

- **Alerts list:** a control that collects alerts from any source or script
  (`Alerts.Raise(severity, title, detail)`), one per key, cleared when resolved. Clicking one runs a
  behavior, e.g. to open the pod's logs.
- **Pop-up:** a new critical alert shows a message in the corner and a Windows notification, also
  when ObjectWorld is minimized. No sound.
- **Scripts:** `Notify(…)` and `await Confirm(…)`.
