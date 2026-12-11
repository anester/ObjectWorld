---
id: shell/apps
path: The shell
keywords: apps, app, instance, launch, launcher, app editor, island, mini apps
order: 98
---
# Apps

An **app** is a small world inside your world. You design it once; every launch opens a new
**instance** of it in a window of its own, and the same app can run several times at once.

## The island rule

Each instance is an island. Its objects, scripts and data are its own. It can't see or change
anything in the world around it, or in another instance, and the world around it can't see inside
it either: it can only launch instances, count them and close them. Two copies of a counter app
count separately.

## Make one

1. On the ribbon, **Apps → + App** adds an [App](help:types/app) and an
   [App launcher](help:types/applauncher) icon for it on the desktop.
2. Select the app in the explorer and choose **Edit app…** (or double-click it there). The canvas,
   explorer, inspector, workspace and behaviors now work on the app, with their own undo history.
3. **F5** tries the app out; leaving run mode discards what the run changed.
4. **Back to world** returns.

## Use it

Double-click the launcher in interact mode or run mode, or choose **Launch** in the app's inspector.
The instance's window moves, resizes, minimizes, maximizes and closes like any
[window](help:shell/windows). Its ⋯ menu lists the instance's own problems.

Instances aren't saved: closing the world closes them. Editing an app leaves running instances as
they are, and the app editor offers to restart them.

## Trust

An app's behaviors are part of the world, so trusting the world trusts its apps. In an untrusted
world, or in safe mode, an app opens with its behaviors off. Apps can read your
[secrets](help:shell/secrets), as the world's own scripts can.

The **Mini apps** sample world has two small apps to try.

To use an app in another world, see [Sharing apps](help:shell/app-library).
