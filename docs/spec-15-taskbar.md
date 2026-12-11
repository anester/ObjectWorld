# Spec 15: Taskbar

**Status:** agreed 2026-12-11. Depends on Specs 10 and 12.
**Idea:** a Windows-style taskbar along the bottom of the desktop. Its main job is to give minimized
windows and apps a place to go, and to get them back. It also starts apps.

| Task | State |
|---|---|
| 15.1 The bar and running-app buttons | Not started |
| 15.2 The Start menu | Not started |
| 15.3 Help, sample, UI Automation check | Not started |

## 1. Layout

```
┌───────────────────────────────────────────────────────────┐
│                        the desktop                        │
├───────────────────────────────────────────────────────────┤
│ [⊞] │ ▣ Notes │ ▣ Counter (1) │ ▣ Counter (2) │     14:32 │
└───────────────────────────────────────────────────────────┘
```

- Turned on by a world setting, `taskbar` (default off, so existing worlds don't change).
- It takes space from the desktop, so docked objects stay above it.
- Shown in interact and run mode, and in design mode as a placeholder.

## 2. Buttons

- One per open window: app instances and the world's own Windows, in the order they opened.
- Icon and title. The active one is highlighted.
- **Click:** brings it to front; if it's already active, minimizes it; if minimized, restores it.
- **Right-click:** Restore, Minimize, Maximize, Close.
- When they don't fit, they shrink, then scroll.
- With the taskbar on, minimized windows go to it instead of becoming desktop icons.

## 3. Start button

Opens a list of the world's apps; clicking one launches it.

## 4. Clock

The time at the right end.

## 5. Not included

Pinning, grouping, thumbnails, a notification area, moving the bar to another edge, search.
