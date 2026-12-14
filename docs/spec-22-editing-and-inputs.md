# Spec 22: Binding completion, data-fed choices, a source editor and log containers

**Status:** agreed 2026-12-14.
**Idea:** make bindings easy to write without remembering names, let choice controls take their items
straight from a data source, and add a control for showing and editing source text.

| Task | State |
|---|---|
| 22.1 Completion when adding a binding | Not started |
| 22.2 Dropdown fed by a source | Not started |
| 22.3 Autocomplete box | Not started |
| 22.4 Source editor control | Not started |
| 22.5 Container picker for pod logs | Not started |
| 22.6 Sample, help, UI Automation check | Not started |

## 1. Completion when adding a binding

The **Bind…** prompt stays as it is, with a suggestion list under the text box. Bindings themselves
don't change (Spec 17 §1).

The list opens on `{`, on `.` and on Ctrl+Space, inside `{…}` only, narrows as you type, and Tab or
Enter takes the highlighted entry:

| Where | Offers |
|---|---|
| Start of an expression | Named objects |
| After an object | Its properties |
| After a data source | Also its columns, `rowCount`, `count()`, `sum`, `average`, `min`, `max`, `first` |
| After `row.` | The columns of the grid's source |

- Each entry shows its kind (object type, property, column or function).
- Only what the world can see is offered (the island rule, Spec 12 §6).
- A source that hasn't run has no columns yet, so none are offered.
- Escape closes the list first, then the prompt.

Not included: a value preview, completion for shared code, or members of a value.

## 2. Dropdown fed by a source

The dropdown gets the `source` and `column` that a List has, plus `labelColumn` (what is shown, when
it differs from the value). With no source it uses `items`, as now.

- `selected` holds the value from `column`.
- Repeated values are listed once.
- When new data arrives the selection stays. It is cleared only when a result no longer has it, not
  while the source is loading or has failed.
- Changes from data don't raise Changed, as for scripts today.

`items` bound to `{Source.column}` keeps working.

## 3. Autocomplete box

A new control: a text box that suggests as you type.

- Suggestions come from `items`, or from `source` and `column` as above.
- `match`: `contains` (default) or `startsWith`, ignoring case.
- `allowFreeText` (default true). When false, leaving the box with no matching choice restores the
  last one.
- `text` is what's typed and updates as you type; `selected` is set when a suggestion is picked or
  Enter is pressed.
- Events: Changed (text) and SelectionChanged (selected).
- Searching on the server needs no extra feature: bind a query's parameter to `{Box.text}` and make
  that query the box's source. Queries are not run more often than a few times a second.

## 4. Source editor

A new control showing source text with syntax highlighting, using the editor the app already has for
behaviors.

- Properties: `text`, `language`, `readOnly`, `lineNumbers`, `wordWrap`.
- Languages: plain text, C#, SQL, JSON, YAML, XML, HTML, CSS, JavaScript, PowerShell, Python,
  Markdown. All but YAML come with the editor; YAML is a small definition of our own. No new package.
- Changed is raised when typing pauses and when focus leaves, and Ctrl+Enter raises a Submitted
  event, so a query or script can be run from it.
- A bound `text` makes it read-only, as for other bound properties.
- Script handle: `Text`, `Language`, `ReadOnly`, `SelectedText`.

Not included: completion or error checking inside the control, for any language.

## 5. Pod log containers

A pod with more than one container needs one named before its log can be read. The pod log source
already has a `container` setting, but it has to be typed.

- Empty `container` now means the pod's default container (its
  `kubectl.kubernetes.io/default-container` annotation), otherwise the first.
- The log viewer showing it has a container dropdown when the pod has more than one. Init containers
  are listed too, marked as such.
- Choosing another pod goes back to the default.
- Still read-only, and tested against the fake cluster only.

## 6. Sample, help and checks

- A sample showing the dropdown, autocomplete box and source editor, with made-up data and no server.
- Help topics for both new controls, the dropdown's source, binding completion and log containers.
- A UI Automation check in the running app: completion list, picking from the box, typing in the
  editor.
