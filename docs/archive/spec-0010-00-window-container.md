# Spec 10: Window container

**Status:** agreed 2026-12-09. Depends on Spec 9 (docking) for its client area.
**Idea:** a container with a title bar that the user can move, resize, minimize to a desktop icon,
maximize and close while the world is in interact mode (and in run mode), like a window on the
Windows desktop. Spec 12 (apps) builds on it.

| Task | State |
|---|---|
| 10.1 The Window type, its properties and its handle | Done |
| 10.2 The view: title bar, frame, client area | Done |
| 10.3 Interact mode: move, resize, bring to front | Done |
| 10.4 Minimize to an icon, maximize, restore, close | Done |
| 10.5 Keyboard and accessibility | Done (deviation: Avalonia 12.2.1 has no Window or Transform automation providers, so a window is a UIA Window element whose ValuePattern reads and sets its state — normal, minimized, maximized, closed; title-bar buttons and desktop icons are invokable buttons. The Alt+Space menu has Restore, Minimize, Maximize and Close, no keyboard Move/Size) |
| 10.6 Sample, help, UI Automation check | Done (deviation: the orders window lists its orders in a note rather than a data grid, so the sample stays built-in only; `scripts/uia-check-window.ps1` passes 10/10) |

## 1. The type (10.1)

A built-in container type, `window` ("Window", category *Controls*, `ContainmentKind.Visual`).
Like Panel and Group box it is built in, not an extension, so any world can use it.

| Property | Kind | Notes |
|---|---|---|
| geometry | the usual `x`, `y`, `width`, `height`, plus `dock` and `margin` (Spec 9) | `x`/`y`/`width`/`height` are the *normal* (restored) bounds |
| `title` | String | shown in the title bar |
| `icon` | String | an icon name from the host's icon set (the ribbon's), default `Window` |
| `iconPath` | String, `PathHint.File`, images | optional; a picture used instead of `icon` |
| `windowState` | String, `OneOf("normal", "minimized", "maximized")` | default `normal` |
| `canMove`, `canResize`, `canMinimize`, `canMaximize`, `canClose` | Bool | all default true |
| `closeAction` | String, `OneOf("hide", "delete")` | default `hide`. Closing a window hides it (`visible = false`); `delete` is for windows created by scripts or apps |
| `visible` | Bool | default true |
| `minWidth`, `minHeight` | Double | default 120 × 80; the smallest size a user can drag it to |
| `iconX`, `iconY` | Double, nullable | where its desktop icon sits when minimized; null means "auto" (§4) |
| `padding`, `scroll` | as other containers | for the client area |

**Slots:** `StateChanged` (`Event.Data` = the new `windowState`), `Closing` (a behavior may set
`Event.Cancel = true` to keep it open), `Closed`, `Moved`, `Resized` (the last two raised on release,
not during the drag).

**Script handle `WindowObject`:** `Title`, `WindowState`, `Minimize()`, `Maximize()`, `Restore()`,
`Close()`, `Show()`, `BringToFront()`, `IsActive`.

## 2. The view (10.2)

```
┌──────────────────────────────────────────┐
│ ▣ Orders                      ─   □   ✕  │  title bar (28px)
├──────────────────────────────────────────┤
│                                          │
│              client area                 │  children, docked or placed by x/y
│                                          │
└──────────────────────────────────────────┘
```

- The title bar holds the icon, the title, and the minimize, maximize/restore and close buttons
  (each shown only when its `can…` property is true).
- Children live in the **client area**. Their `x`/`y` are relative to it, not to the title bar.
  Docking (Spec 9) works inside it.
- The active window (the last one clicked) has an accent title bar; others are muted. Colors come
  from the theme.

## 3. Interact mode (10.3)

In **interact mode** and **run mode** the window behaves like a desktop window:

- **Move:** drag the title bar. The window can't be dragged so far that its title bar leaves its
  container; at least 40px of it stays reachable.
- **Resize:** drag any edge or corner (8px grips), down to `minWidth`/`minHeight`.
- **Bring to front:** clicking anywhere in a window moves it to the top of its container's z-order
  (`ReorderCommand`).
- **Double-click the title bar:** maximize, or restore.
- **Saving:** a move or resize is one `SetPropertiesCommand` on release, through
  `GeometryEditSession`, so it's one undo step in the editor and is kept in memory only in run mode
  (Spec 3 §6). Bring to front is a reorder, saved the same way.
- A docked window (`dock` other than `none`) can't be moved or resized by the user, and its
  maximize button is hidden; it can still minimize and close.

In **design mode** the window is selected, dragged and resized like any other container, using the
normal handles. Its title-bar buttons don't act. The inspector shows `windowState`, so the author
can save a world with a window minimized or maximized.

## 4. Minimize, maximize, restore, close (10.4)

- **Minimize:** the window is hidden and a **desktop icon** appears in its container: the window's
  icon (48px) with its title below, wrapped to two lines, like a Windows desktop shortcut.
  - **Where:** at `iconX`/`iconY` if set. Otherwise, at the next free slot in a grid along the
    container's left edge, top to bottom, then the next column (Windows' default arrangement).
    Slots are 80 × 90px.
  - **The icon in interact mode:** double-click (or Enter) restores the window to the state it had
    before minimizing (normal or maximized). Single click selects the icon. Dragging the icon moves
    it, and the drop stores `iconX`/`iconY`.
  - **In design mode** the icon is shown too, so the author can place it, and it selects its window.
- **Maximize:** the window fills its container's client area (minus the container's padding),
  above every docked and undocked sibling. Its stored `x`/`y`/`width`/`height` are kept, so restore
  puts it back. It follows the container's size, including a stretched desktop (Spec 8). While
  maximized it can't be moved or resized; dragging the title bar restores it first, like Windows.
- **Restore** returns to the stored bounds.
- **Close:** `Closing` runs first and can cancel. Then:
  - with `closeAction = hide`, `visible` becomes false. A hidden window shows nowhere, not even as an
    icon. A script brings it back with `Show()`; in design mode it shows dimmed so it can still be
    edited;
  - with `closeAction = delete`, it's deleted with its children (`DeleteCommand(Subtree: true)`).
    In the editor that's undoable.
- **`windowState` is saved**, so a world reopens with its windows as they were left (except in run
  mode, which never writes).

## 5. Keyboard and accessibility (10.5)

- With a window active in interact mode: **Ctrl+F4** closes it, **Alt+Space** opens a window menu
  (Restore, Move, Size, Minimize, Maximize, Close), **Ctrl+Tab** cycles between the windows of the
  same container.
- **UI Automation:** the window exposes `WindowPattern` (minimize, maximize, restore, close and the
  current state) and `TransformPattern` (move and resize). Its automation name is its title. A
  desktop icon is a button named after the window, with `InvokePattern` to restore.

## 6. Tests, sample and help (10.6)

- **Unit and headless view tests:**
  - the defaults and validation;
  - moving and resizing in interact mode producing one command each, and keeping the title bar
    reachable;
  - minimum size;
  - bring to front;
  - minimize showing an icon in an auto slot, and dragging the icon storing its position;
  - maximize following the container's size and restoring the stored bounds;
  - `Closing` cancelling;
  - `hide` versus `delete`;
  - docked windows not moving;
  - design mode ignoring the title-bar buttons;
  - save and reload keeping `windowState` and icon positions.
- **Sample:** a "Desktop" world with a stretched desktop and three windows (a notes text box, the
  orders grid, a clock), one of them saved minimized.
- **Help:** a Window reference topic and a "Windows and desktop icons" how-to.
- **UI Automation** (`scripts/uia-check-window.ps1`): through `WindowPattern` and
  `TransformPattern` only, minimize a window, check the icon appears, invoke it to restore, maximize
  it, check its bounds match the desktop, and close it.

## 7. Later

- A taskbar container that lists the windows of a container.
- Snapping to edges and halves (Windows Snap).
- Modal windows that block their siblings.
