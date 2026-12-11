---
id: shell/windows
path: The shell
keywords: window, windows, desktop icon, minimize, maximize, restore, close, title bar, ctrl+tab, ctrl+f4, alt+space
order: 97
---
# Windows and desktop icons

A **Window** object (ribbon: **+ Window**) is a movable container with a title bar, like a window
on your own desktop, but inside the world. Put any objects in it; they are laid out in its client
area below the title bar and can be docked there.

## Using windows

In interact and run mode:

- Drag the title bar to move a window and its edges or corners to resize it. A click brings the
  window to front; the frontmost window has the accent-coloured title bar.
- Double-click the title bar, or use the maximize button, to fill the container. Dragging a
  maximized window restores it under the pointer.
- **Minimize** puts the window on the desktop as an icon. Double-click the icon (or select it and
  press Enter) to restore it. Drag an icon to place it; its place is saved.
- **Close** hides the window, or deletes it when **Close action** is `delete`. A `Closing`
  behavior can set `Event.Cancel = true` to keep it open.

Keyboard: **Ctrl+F4** closes the active window, **Alt+Space** opens its window menu (Restore,
Minimize, Maximize, Close) and **Ctrl+Tab** / **Ctrl+Shift+Tab** bring the next or previous window
of the same container to front.

In design mode windows are objects like any other: select, move and resize them with the design
handles. Hidden windows are shown dimmed so you can still find them.

## From a script

```csharp
var notes = World.Find<WindowObject>("Notes");
notes.Minimize();
notes.Restore();
notes.BringToFront();
```

## Sample

The **Desktop** sample (`samples/desktop.oworld.json`) has a stretching desktop with three windows:
notes, orders and a clock, which is saved minimized as a desktop icon.

See also [Window](help:types/window), [Docking](help:shell/docking) and [the taskbar](help:shell/taskbar).
