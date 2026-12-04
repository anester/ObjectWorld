# Spec 2: More useful controls

**Status:** agreed 2026-12-04.
**Principle:** behavior stays in scripts. Controls expose values and raise events; behavior scripts
connect them. No-code bindings are sketched in §6 for later, not built now.

| Part | State |
|---|---|
| Check box (with switch style) | Done |
| Dropdown | Not started |
| Number box | Not started |
| Slider | Not started |
| Date picker | Not started |
| Radio group | Not started |
| Image | Not started |
| Hyperlink | Not started |
| Progress bar | Not started |
| Stat tile | Not started |
| List | Not started |
| Scrollable panels (§2) | Not started |
| Tabs | Not started |
| Group box | Not started |
| Text box changes (§3) | Not started |
| UI Automation check in the running app (§5) | Not started |

## 1. Built in, not an extension

These controls are **built-in types**, like Button and Label. Basic controls must always exist: a
world that uses a checkbox must open on any install, and it shouldn't depend on an extension being
present. They are registered through the same API as extensions (`BuiltInTypesExtension`,
`BuiltInRenderersExtension`), so they also test that API.

Data-bound controls (stat tile, list) use `DataSourceBinding` and a `source` reference slot, like
the grid and chart.

## 2. Scrollable containers

The **Panel** gets a `scroll` property:

- `none` (default, today's behavior): children outside the panel are clipped.
- `vertical`, `horizontal` or `both`: the panel shows scroll bars when its children extend past its
  edges.
  - The scroll extent is the bounding box of the children plus 8px padding, recomputed when they
    move or resize.
  - In design mode, dragging a child past the edge grows the extent. The view scrolls to follow the
    drag when the pointer nears the edge.
  - The scroll position is view state and isn't saved in the world.
- Scripts can call `panel.ScrollTo(x, y)` and read `ScrollX`/`ScrollY`, so a behavior can, for
  example, jump to a section.

The same applies to the **Tabs** container's pages (§3).

## 3. New controls

Every input control has the slot `Changed`, raised when the user changes its value in interact
mode. Its `Event.Data` is the new value. A script setting the value does **not** raise `Changed`, so
behaviors can't loop through each other.

| Control | Key properties | Events | Notes |
|---|---|---|---|
| **Check box** | `text`, `checked` (bool) | Changed | Also offered as a switch style: `style = checkbox \| switch` |
| **Dropdown** | `items` (list of text), `selected` (text), `placeholder` | Changed | Items set in the inspector's list editor or by a script |
| **Number box** | `value` (double), `min`, `max`, `step`, `decimals` | Changed | Up/down buttons; invalid text reverts on focus loss |
| **Slider** | `value`, `min`, `max`, `step`, `showValue` (bool) | Changed | Changed fires on release, not on every tick of a drag |
| **Date picker** | `value` (date-time or null), `includeTime` (bool) | Changed | Stored as UTC like every date-time value |
| **Radio group** | `items`, `selected`, `orientation` | Changed | One control holding the whole group, so no group-name wiring |
| **Image** | `path` (file), `stretch` (`uniform \| fill \| none`) | Click | Local files only; the path is stored as given (relative paths resolve against the world file's folder). Missing files show a placeholder. |
| **Hyperlink** | `text`, `url` | Click | Interact mode opens `http(s)` URLs in the default browser; other schemes are refused |
| **Progress bar** | `value`, `min`, `max`, `indeterminate` (bool) | | Fill color uses the status palette only through `state = normal \| warning \| error` |
| **Stat tile** | `label`, `source` (data source), `column`, `aggregate` (`first \| sum \| count \| average \| min \| max`), `format` (`number \| currency \| percent`), `decimals` | Click | One big number from a query, compact (12.9K); also settable by script via `value` when there's no source |
| **List** | `source` (data source), `column`, `selected` | SelectionChanged | A one-column list of a query's values; Event.Data is the selected row as a map |
| **Tabs** | `tabs` (list of titles), `selectedIndex` | SelectionChanged | A container: each child has an attached `tab` index; only the selected page's children show. Pages scroll like panels (§2) |
| **Group box** | `title` | | A container with a titled border; a lightweight panel for forms |

The existing **Text box** gets `placeholder`, `multiline` (bool) and `readOnly` (bool), and
`Changed` fires on commit (Enter or focus loss) instead of on every keystroke. Today it fires on
every keystroke, so existing worlds that relied on that get `changeOn = keystroke | commit` with
`keystroke` kept for old files. The orders sample uses commit.

## 4. Shared conventions

- All new types use category *Controls*, except Stat tile and List, which are *Data* (Data views).
- **Script handles**, e.g. `CheckBoxObject.Checked` or `DropdownObject.Items`, follow the existing
  pattern (`VisualObject` subclasses, imported by default).
- **Design mode:** controls render with their current values but don't take input, like the
  button and text box today.
- **Validation:**
  - Number values are clamped to `min`/`max`, and a value outside the range is rejected by the
    property validator.
  - A dropdown's `selected` value must be one of its `items` or empty. If the items change and
    leave it dangling, `selected` is cleared and `Changed` is not raised.
- **Accessibility:** every control has an automation name, its `text`, `label` or object name, so
  screen readers and the UI Automation checks can find it.

## 5. Tests

- **Per control:** default properties, validation, the view showing its value, and interact-mode
  input raising `Changed` with the right data.
- **Scripts:** setting a value doesn't raise `Changed`.
- **Persistence:** save and reload round-trips every new type.
- **Containers:** the panel's scroll extent follows its children; tabs show only the selected page.
- **Data-bound controls:** Stat tile and List are driven by a fake data source.
- **In the running app:** checked through UI Automation.

## 6. Later: bindings (not in this version)

A binding would connect a control value to another object's property without a script, e.g.
"Dropdown `selected` → query parameter `status`". A sketch, so today's design doesn't block it:

- A binding would be stored on the target as `bindings: { "parameters.status": "<dropdown id>.selected" }`,
  one direction only.
- The host would apply bindings on the dispatcher after the source changes, with the same origin
  rules as behaviors, and only in trusted worlds.
- The inspector would show a "bind…" affordance next to bindable properties.

Until then, a one-line behavior on the control's `Changed` slot does the same:
`World.Find<SqlQueryObject>("Orders").SetParameter("status", Event.Data.AsString());`.
