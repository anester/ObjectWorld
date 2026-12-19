# Spec 1: User interface cleanup

**Status:** agreed 2026-12-04. Phases in §8.

| Phase | State |
|---|---|
| 1. Panes | Done |
| 2. Inspector and explorer | Done |
| 3. Icons | Done |
| 4. Undo and redo | Done, except the saved point (below) |
| 5. Clipboard, duplicate, nudge, snap | Done, with two differences (below) |

Phase 5 is `EditOperations` and `ClipboardFragment` (the wrapper around a small world document),
`ShellViewModel.SnapToGrid`, the Edit menu and ribbon items, the explorer's context menu, and the
Ctrl+C/X/V/D and arrow-key shortcuts. Arrows are handled on the tunnelling pass, because keyboard
navigation claims them first. Tests are in `Desktop.Tests/ClipboardTests`.

It differs from §7.3 in two ways:

- The clipboard carries plain text only (the JSON wrapper), not a separate
  `application/x-objectworld-fragment` format.
- Holding Alt does not suspend snapping yet.

Snapping applies to canvas drags and resizes. Values typed into the inspector are taken as they are.

Phase 4 is `UndoManager`, owned by `ShellViewModel.History`, plus `RestoreObjectsCommand` in core.

- **What is recorded:**
  - `ShellViewModel.Run` records user edits.
  - `RunUnrecorded` is used by extension panels.
  - Renderers' `IRenderContext.Run` records only in design mode, so drags are recorded and
    interact-mode input is not. Drags now go through the render context (new
    `GeometryEditSession` overloads).
- **Merging:** consecutive edits of the same properties of one object within 1s merge into one
  step, which is how a drag becomes one step.
- **Controls:** Edit menu items name the step ("Undo Move label"), the Edit ribbon group holds Undo
  and Redo, and the shortcuts are Ctrl+Z / Ctrl+Y / Ctrl+Shift+Z outside text boxes.
- **Not done yet:** undoing back to the last save does not mark the document clean again; it stays
  dirty.
- **Tests:** `Desktop.Tests/UndoTests` and `Core.Tests/RestoreObjectsTests`.

Phase 3 is `Views/Icons.cs`: 42 Fluent icons embedded as path data, licensed under MIT, with the notice in
`THIRD-PARTY-NOTICES.md`.

- `ObjectTypeDefinition.Icon` names a type's icon. Every built-in and in-repo extension type sets one.
- `RibbonGroups.Icon` and `RibbonGroups.IconFor` give group icons and fallbacks.
- `ShellCommand.Icon` puts icons on commands.
- `Desktop.Tests/RibbonTests.EveryIconInUse_IsInTheSet` guards against misspelled names, which
  would otherwise fall back to the cube without anyone noticing.

Phase 2 is `PropertyDefinition.DisplayName`/`Section`/`Label`, `InspectorSections`, `ExplorerNode` headings and `MainWindow.BuildTrustIndicator`, plus Help → About. It is tested by `Core.Tests/PropertyLabelTests` and by `Desktop.Tests` (`InspectorTests`, `InspectorEditingTests`, `ExplorerTests`).

Phase 1 is `PaneLayoutViewModel`, `PaneFrame` and `ShellLayout` in `UserSettingsStore`, tested by
`Desktop.Tests/PaneLayoutTests`.

Phase 1 also fixed why the inspector never scrolled. `InspectorView` subclasses `ScrollViewer`, and
Avalonia looks up a control's template by exact type, so the subclass had none. It now sets
`StyleKeyOverride`, and so does `DiagnosticsView`, which had the same problem as a `ListBox`
subclass.
**Audience:** the main users are developers building worlds. Developer tools stay one click away
rather than being removed.

## 1. Problems

1. **The panes don't behave.**
   - The explorer (300px) and inspector (320px) are fixed widths with no splitters.
   - The bottom area is a fixed 280px.
   - Nothing can be collapsed, and the layout isn't remembered.
   - A long property list in the inspector can run off the bottom of the window.
2. **Developer tools are always on.** The C# workspace and an often empty Diagnostics list take a
   quarter of the window.
3. **The inspector reads like a debugger.**
   - It opens with `Type: label`, a GUID and a revision number.
   - Labels are raw keys (`connectionString`, `refreshSec`).
   - All properties are one flat list, with geometry mixed in with content.
4. **The explorer shows internals.** The world and desktop roots appear as `World (world)` and
   `Desktop (desktop)`.
5. **The status bar always carries a long security warning.**
6. **No icons.** Everything is grey text buttons.
7. **Basic editing is missing:** no undo or redo, no copy, paste or duplicate, no arrow-key nudging
   and no snap-to-grid.

## 2. Goals and non-goals

Goals:

- every pane can be resized and collapsed, remembers its layout, and scrolls when its content is
  taller than the window;
- the developer tools are hidden by default but one click or key away;
- the inspector and explorer speak in names, not keys;
- an icon set;
- undo and redo of the user's own changes;
- the editing basics above.

Non-goals for this spec:

- a dark theme for the shell (later);
- multi-select and align/distribute (a later editing spec; §7.4 leaves room for them);
- zooming the canvas;
- changing how the canvas itself looks.

## 3. Panes

The window becomes a frame of five regions:

```
┌ menu bar ────────────────────────────────────────────────────────────┐
├ ribbons ─────────────────────────────────────────────────────────────┤
├ trust banner (when untrusted) ───────────────────────────────────────┤
│ Left pane   ║            Canvas            ║   Inspector            │
│ (Explorer,  ║                              ║   (scrolls)            │
│  panels)    ║                              ║                        │
├═════════════╩══════════════════════════════╩════════════════════════┤
│ Developer pane: [Workspace] [Diagnostics ⚠2]          (hidden by default)
├ status bar ──────────────────────────────────────────────────────────┤
```

- **Splitters** (`║`, `═`) resize the left pane, the inspector and the developer pane. Each pane
  has a minimum size, and dragging below it collapses the pane.
- **Collapsing:**
  - Every pane header has a collapse button.
  - **View** has a check item per pane: *Explorer & panels* (Ctrl+1), *Inspector* (Ctrl+2) and
    *Developer tools* (Ctrl+`).
  - A collapsed side pane leaves a thin strip with its name rotated, and clicking it reopens the
    pane. A collapsed developer pane leaves nothing; the status bar badge reopens it.
- **Scrolling:**
  - The inspector body is one vertical `ScrollViewer`, and its header (name and type) stays fixed.
  - The explorer tree and each extension panel scroll on their own.
  - Nothing ever runs off the window.
- **Remembered** per user in `settings.json` (`UserSettingsStore`, next to favorites): each pane's
  size and whether it's collapsed, the window size and position, and whether it was maximized.
  - Restoring clamps sizes to the current window, so a layout saved on a big monitor still fits a
    small one.
- **Defaults:** left pane 280px, inspector 340px, developer pane collapsed (240px when opened).
- **The developer pane** holds Workspace and Diagnostics as tabs.
  - A new diagnostics warning or error adds a badge to the status bar ("⚠ 2"). Clicking it opens
    the pane on the Diagnostics tab.
  - Running a workspace script from the Tools menu or Ctrl+Enter opens the pane on Workspace.

## 4. Inspector

```
┌───────────────────────────────┐
│ [icon] Orders query        ✎  │  name, editable in place
│        SQL Server query       │  friendly type name
├───────────────────────────────┤
│ ▾ Content / Query             │
│   SQL           [multi-line ]  │
│   Parameters    [map editor ]  │
│ ▾ Data                        │
│   Connection    [Orders DB ▾]→ │
│   Auto run      [x]           │
│   Refresh every [ 0 ] s       │
│ ▾ Behaviors                   │
│   Completed     [edit…]       │
│ ▸ Status (read-only)          │
│ ▸ Layout                      │  x, y, width, height
│ ▸ Advanced                    │  ID, type key, revision
└───────────────────────────────┘
```

- **Labels:** each property shows a readable label (`connectionString` → "Connection string").
  - `PropertyDefinition` gains an optional `DisplayName`. When it's absent, the label is derived
    from the key (split camelCase, capitalize the first word).
  - The key is still shown in the tooltip, so scripts can be written from what you see.
- **Help text:** the property's `Description` shows as small gray text under the editor, not only
  as a tooltip.
- **Sections:**
  - *Content* holds everything not listed below.
  - *Data* holds reference slots and properties with a data role (`autoRun`, `refreshSec`,
    connection settings).
  - *Behaviors*.
  - *Status* holds runtime-only properties (`persisted: false`). It is read-only and collapsed by
    default.
  - *Layout* holds `x`, `y`, `width` and `height`, and is collapsed by default.
  - *Advanced* holds the ID, type key, revision and undeclared references, and is collapsed by
    default.
  - `PropertyDefinition` gains an optional `Section` to override the default.
  - Expanded and collapsed sections are remembered per section name, not per object.
- **Actions** (Test connection, Run, Send) are a row of buttons under the header, not at the
  bottom.
- **Nothing selected:** the inspector shows the world's own settings (title), plus a hint on how to
  add objects.

## 5. Explorer

- **No roots.** The world root and the desktop aren't shown as rows.
- **Two groups:**
  - **Screen** holds the visual objects in their containment tree, in z-order.
  - **Data** holds the nonvisual objects, sorted into Connections, Queries and Other by the same
    rule the ribbon uses (`RibbonGroups.For`).
- **Rows** show an icon, the name, and the type's friendly name in gray, not its key. Unnamed
  objects show the type name in italics.
- **Search** keeps matching on name, type and ID.
- **Context menu:** Rename, Duplicate, Delete, Bring to front and Send to back.

## 6. Status bar and icons

- **Status bar:** the current message on the left, and the diagnostics badge and a trust indicator
  ("Trusted" / "Untrusted, behaviors off") on the right. The long script-permissions warning moves
  into the trust banner and Help → About.
- **Icons:** Microsoft's **Fluent UI System Icons** (MIT license), embedded as path data in one
  `Icons` class, so no package or font is needed. Only the icons we use are included.
  - The icons go on the ribbon group dropdowns, favorites (icon plus label), the explorer rows,
    the inspector header, pane headers and the collapse buttons.
  - Each type maps to an icon by key, with a fallback per ribbon group.
  - `ObjectTypeDefinition` gains an optional `Icon` name, so extensions can pick one from the set.

## 7. Editing

### 7.1 What undo covers

Undo records **the user's own edits** and nothing else:

| Recorded | Not recorded |
|---|---|
| Moving and resizing on the canvas | Clock ticks |
| Property edits in the inspector | Anything a behavior or workspace script does |
| Create, delete, duplicate, paste, rename | Query, command and request results; runtime-only status (`rowCount`, `lastError`, …) |
| Reference changes (pickers) | Auto-refresh runs |
| Bring to front / send to back | Changes made by extension panels and commands |
| Behavior code edits, enabling and disabling | Opening, saving or replacing the world |

- **How it knows:** user edits go through `ShellViewModel.Run`, which tags each command with the
  origin `"user"` (`WorldRuntime.BeginOrigin` already exists). The undo stack records only commands
  with that origin, so a behavior reacting to a user edit isn't recorded either.
- **Interleaving:** undo restores each edited value to what it was before the user's edit,
  *where nothing else has changed it since*.
  - **Example:** you move a label, and a clock behavior then updates the label's text. Undoing the
    move moves it back and leaves the text alone.
  - **Conflict:** if a script changed the same property after your edit, undo still restores your
    earlier value and logs an info message saying it overrode a later change.

### 7.2 Mechanics

- **Inverse commands.** Before executing a user command, the undo manager captures what it needs
  from the current immutable snapshot and builds the inverse:
  - set property → set the old values;
  - create → delete;
  - delete → restore;
  - reparent → move back to the old parent and index;
  - rename and reference changes → the old value;
  - behavior bind and unbind → the old source and enabled flag.
- **Restoring deleted objects** needs one new core command, `RestoreObjectsCommand`. It re-creates
  a captured subtree atomically, with the same IDs, properties, references, behaviors and child
  order. It also re-points references other objects had to it (deleting clears them), using the
  captured set.
- **One gesture, one step:**
  - A drag or resize that sends many `SetProperties` becomes a single undo step.
  - An inspector edit is one step per commit (Enter or focus loss).
  - Paste, duplicate and multi-object delete are one step each. The manager has
    `BeginGroup`/`EndGroup`.
- **Shortcuts:** Ctrl+Z undoes and Ctrl+Y or Ctrl+Shift+Z redoes, unless a text box has focus,
  where the text box keeps its own undo. Edit-menu items show what will be undone: "Undo Move
  label".
- **History limits:**
  - The stack holds 200 steps, and the history clears when the world is replaced.
  - Saving doesn't clear it. Undoing back to the saved revision makes the document clean again.
  - Recorded edits mark the world dirty as today, and so do undo and redo.

### 7.3 Clipboard, duplicate, nudge, snap

- **Copy and Cut (Ctrl+C / Ctrl+X)** copy the selected object's subtree as a world fragment in the
  normal file format (JSON). The fragment uses the `application/x-objectworld-fragment` format,
  plus a plain-text copy.
- **Paste (Ctrl+V)** gives every pasted object a new ID.
  - **Placement:** the paste goes into the selected panel, or onto the desktop, offset by 16px each
    time you paste the same fragment again.
  - **References inside the fragment** are remapped to the new IDs. References to objects outside
    it are kept when the target exists, and dropped otherwise.
  - **Behaviors** are pasted as source text but start **disabled** when the clipboard came from
    another world. This is the trust rule: code from elsewhere doesn't run without a look.
- **Duplicate (Ctrl+D)** is copy plus paste in one step.
- **Nudge:** the arrow keys move the selected visual object 1px, or 10px with Shift, in design mode
  when the canvas has focus.
- **Snap to grid:** a View toggle with an 8px grid. Drags and resizes round to the grid; holding
  Alt suspends snapping. The grid is drawn faintly while snap is on.

### 7.4 Future-proofing

Selection stays single for now, but the undo, clipboard and arrange code take a list of IDs, so
multi-select can come later without rework.

## 8. Phases

1. **Panes:** splitters, collapse, scrolling, remembered layout, the developer pane, the status
   badge.
2. **Inspector and explorer:** sections, labels, help text, the header, groups, context menu; and
   the short status bar.
3. **Icons:** the `Icons` class, type icons, ribbon and pane icons.
4. **Undo and redo:** origin tagging, the undo manager, `RestoreObjectsCommand`, gesture grouping,
   Edit menu items.
5. **Clipboard, duplicate, nudge, snap.**

Each phase ships with headless tests. Each is also checked in the running app through UI
Automation, which drives the real window without keystrokes, before it's committed.
