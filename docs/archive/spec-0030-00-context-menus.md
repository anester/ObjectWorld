# Spec 30: Right-click menus

**Status:** agreed 2026-12-15.
**Idea:** right-click anything and get the useful commands, in Design mode too, so you don't switch to Interact mode for one click.

| Task | State |
|---|---|
| 30.1 One menu for every object on the canvas | Done in design mode (interact mode keeps each control's own menu; no Properties item; no Menu-key handling beyond Avalonia's default) |
| 30.2 Window commands: minimize, maximize, restore, close | Done (title-bar buttons and a title-bar menu work in every mode) |
| 30.3 Control actions (click, toggle, set value…) | Done for button, check box, text box/note, slider/number box; Deferred: dropdown, chart, grid, browser, timer |
| 30.4 Extension commands | Deferred: needs an extension command API; only the built-in list exists |
| 30.5 Explorer and Tools panel menus use the same list | Done for the Explorer; Deferred: Tools panel rows (Create here) |

## 1. The menu

Right-click an object in Design mode, or Interact mode, and a menu opens. It has up to three parts, with separators:

1. **Do** (what the object does): the actions below. Only shown for objects that have them.
2. **Object** (always): Select, Rename, Duplicate, Delete, Bring to front, Send to back, Properties, Copy name.
3. **Extension commands**: commands that the object's extension adds (§4).

- Right-click selects the object first, so the commands act on what you see highlighted.
- Right-click on empty canvas keeps today's menu (dock, and what is already there).
- Keyboard: the Menu key and `Shift+F10` open it for the selected object.
- In a trusted-only world, the Do part is available as in Interact mode; in an untrusted world, behaviors don't run, and the menu says so instead of acting.

## 2. Windows

The main friction: windows need Interact mode to be minimized or maximized. The menu works in Design mode:

- **Minimize**, **Maximize** (or **Restore** when maximized), **Close** (the window's own, not delete), **Bring to front**.
- The same commands appear when you right-click the window's title bar, in any mode.
- The title-bar buttons (minimize, maximize, close) work in Design mode as well as Interact mode.

## 3. Controls

Each control type says what its menu actions are; the menu shows them without leaving Design mode:

| Control | Actions |
|---|---|
| Button | Click (raises Click, as a click does) |
| Check box / toggle | Check, Uncheck, Toggle |
| Text box | Set text… (a small prompt), Clear, Copy text |
| Drop-down, list | Choose an item (submenu), Clear selection |
| Slider, number | Set value… |
| Chart | Copy as image, Clear selection |
| Grid | Copy selected rows, Copy as CSV, Refresh |
| Browser | Back, Forward, Reload |
| Timer, behaviors | Run now, Pause/Resume |

An action does exactly what the same input in Interact mode does: the same events fire and the same behaviors run. It is shown in the Activity log as caused by "menu".

## 4. Extensions add commands

An extension can declare commands for its own types: a name, an icon, an enabled rule and what it does. They appear in the third part of the menu. The built-in extensions get the obvious ones first:

- Kubernetes object: Open logs, Describe, Restart.
- Docker container: Logs, Start, Stop (each is a change, and keeps the rules of Spec 19).
- Any query: Run now, Copy as CSV.

Anything that changes something outside ObjectWorld shows its usual confirmation first; the menu never skips it.

## 5. The same list elsewhere

Right-click on a row in the Explorer or Tools panel opens the same menu for that object (the Tools panel row offers Create here instead). One list of commands, shown three places.

## 6. Not included

User-made menu items, per-world menu layouts, and a menu on text inside controls (the control's own cut/copy/paste stays).

## 7. Checks

- Design mode: right-click a button, Click raises Click once; right-click a toggle, Toggle flips it and fires the same event.
- Design mode: minimize, maximize, restore and close a window from the menu and from its title bar.
- Right-click selects; Escape closes; the menu follows the keyboard.
- A change command still asks for confirmation.
- UI Automation walk of each of the above.
