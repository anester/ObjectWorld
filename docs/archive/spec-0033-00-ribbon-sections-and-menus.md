# Spec 33: Ribbon sections and right-click, finished

**Status:** agreed 2026-12-15. Finishes Spec 28 (ribbon) and Spec 30 (menus), whose deferred parts are in `docs/archive/specs-0027-0031-summary.md`.
**Idea:** build the ribbon from sections you make yourself, and right-click anywhere on the canvas.

| Task | State |
|---|---|
| 33.1 Right-click on the canvas in both modes | Done (Menu key / Shift+F10 open it for the selection; checked headless only) |
| 33.2 Canvas menu on empty space | Done (Paste and Add here; no Select all, there is no multi-select; no Dock choice, the desktop has none; "Add here" is also in a container's own menu) |
| 33.3 Custom ribbon sections: add, rename, delete, reorder | Done |
| 33.4 Drop a tool into a section | Done (drag-highlight of the target not built; drag in/out and reorder are model- and drop-tested, a real drag needs a hand check) |
| 33.5 Menu actions for dropdown, chart, grid, browser, timer; Properties | Done in part: drop-down, list and radio (Choose, Clear selection), clock (Run now, Pause, Resume), anything with a `source` (Copy as CSV, Copy selected row, Refresh), Properties. Deferred: browser Back/Forward/Reload, chart Copy as image / Clear selection, behaviors' Run now (they need an extension command API, as 30.4), "caused by menu" label in the Activity log |
| 33.6 Tools panel row menu | Done |

## 1. Right-click on the canvas (Spec 30 §1)

Today the canvas menu is cancelled in Interact mode, when nothing is selected, and when the selected object has no `dock` property.

- A right-click selects the object under the pointer first (the topmost one that was hit), then opens that object's menu. Works in Design and Interact mode.
- The menu is the shared object menu: the object's actions, then Select, Rename, Duplicate, Delete, order, Copy name, and Dock where the object has it. A missing `dock` hides only the Dock item, never the menu.
- In Interact mode a control that has its own text menu (cut, copy, paste in a text box) keeps it on its text; the object menu opens from the rest of the control and from everything else.
- Right-clicking a window's title bar keeps the window menu (Spec 30 §2).
- The Menu key and `Shift+F10` open it for the selected object.

## 2. Empty space

A right-click on empty desktop or an empty panel opens a canvas menu: Paste, Select all, and the Dock choice for the container where it applies. It also has "Add here" with the creatable types by category, so a new object lands where you clicked.

## 3. Ribbon sections

A ribbon entry can now be a **section** you make yourself, beside the built-in category dropdowns, single tools and separators.

- Right-click on the ribbon: **Add section…** (asks for a name, which can't be empty and must be unique among sections), and Reset to default (as today).
- A section looks like a category dropdown: one button with its name and an icon; clicking it lists its tools. An empty section says "Drag tools here".
- Right-click a section: Rename…, Change icon (from the icons the app has), Move left, Move right, Delete.
- **Delete** asks whether to keep the section's tools (they stay on the ribbon where the section was) or remove them with it.
- Sections can be dragged to reorder along the ribbon, as items can now.
- Built-in categories stay as they are: Hide removes one from the ribbon, and "Copy to a section" makes an editable section with the same tools. A hidden category can be added back from the Tools panel (drag its category node), as today.
- The layout, section names and contents are saved in settings with the rest of the ribbon, and survive a restart. A tool that is missing (an extension turned off) is hidden and kept in the saved layout, as in Spec 28 §3.

## 4. Dropping into a section

- Dropping a tool onto a section's button puts it **inside** the section, at the end. While the section's list is open, dropping between its tools puts it at that position.
- Dropping a tool between ribbon entries, not on a button, puts it on the ribbon itself, as today.
- The drop target shows which: a highlighted button means inside, a line between entries means beside.
- Inside a section, tools can be reordered by dragging, and dragged out (onto the ribbon or off it) to move or remove them. A right-click on a tool in a section has Remove.
- A tool can be in several sections.
- A category can be dropped onto a section too; it adds all of the category's tools (a copy, not a link).

## 5. The rest of the menu (Spec 30)

- **Actions** for: drop-down and list (choose an item, clear selection), chart (copy as image, clear selection), grid (copy selected rows, copy as CSV, refresh), browser (back, forward, reload), timer and behaviors (run now, pause, resume).
- A **Properties** item that opens the inspector on the object.
- Actions raise the same events as the same input in Interact mode; the Activity log marks them as caused by "menu".

## 6. Tools panel menu

Right-click a row in the Tools panel: **Create here** (on the selected container, or the desktop), and **Add to ribbon**, with the sections as a submenu.

## 7. Not included

Extension-added menu commands (needs an extension command API, a separate spec), per-world ribbons, ribbon import and export.

## 8. Checks

- Right-click a button, a check box, a chart and a window in both modes; the menu opens for the one under the pointer, and a missing `dock` doesn't hide it.
- Right-click empty desktop: Paste, Select all, Add here.
- Add, rename, reorder and delete a section; restart: the layout comes back. Reset restores the default.
- Drop a tool on a section's button: it lands inside. Drop between entries: it lands on the ribbon.
- A duplicate or empty section name is refused with a message.
- Delete with "keep tools" leaves the tools on the ribbon.
- UI Automation walk of all of the above, with every path under `%TEMP%`.
