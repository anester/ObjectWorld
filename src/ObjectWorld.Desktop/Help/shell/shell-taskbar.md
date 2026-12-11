---
id: shell/taskbar
path: The shell
keywords: taskbar, start, start menu, clock, minimize, restore, window buttons, apps
order: 98
---
# The taskbar

A bar along the bottom of the desktop that gives minimized windows a place to go and starts apps. Turn
it on with the world's `taskbar` setting (select nothing, then tick **Taskbar** in the inspector). It is
off by default, so existing worlds don't change.

- **Buttons:** one for each open window, app instances and the world's own
  [Windows](help:shell/windows), in the order they opened, with icon and title. The active one is
  highlighted. Buttons shrink when there are many, then the bar scrolls.
- **Click** a button to bring its window to the front; click the active window's button to minimize
  it; click a minimized window's button to restore it.
- **Right-click** a button for Restore, Minimize, Maximize and Close.
- With the bar on, minimized windows go to it instead of becoming desktop icons.
- **Start** lists the world's [apps](help:shell/apps); click one to launch it.
- The **clock** at the right shows the time.

The bar shows in interact and run mode; in design mode it is a dimmed placeholder. It takes space
from the desktop, so docked objects stay above it.

```csharp
World.Get<WorldObject>(World.Root.Id).Taskbar = true;
```

The **Mini apps** sample has the taskbar on.
