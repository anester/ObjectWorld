---
id: shell/app-library
path: The shell
keywords: app library, share apps, save to library, import app, export app, update app, oapp, version
order: 99
---
# Sharing apps: the app library

Save an [app](help:shell/apps) from one world to your **app library**, and add a copy of it to any
other world. The library is the `Apps` folder in your world library.

- **Save to library:** select the app, then choose **Save to library** in the inspector. Saving
  again raises the version.
- **Insert:** on the ribbon, **World → App library…** lists the saved apps. Select one and choose
  **Insert into this world**: the app and a launcher for it are added, in one undo step.
- **Import…** and **Export…** in the same window move app files (`Notes.oapp.json`) in and out of the
  library, to send to someone.

## Copies, not links

A world holds its own copy, so it keeps working if the world moves to another machine or the library
changes. When the library has a newer version, the app's inspector offers **Update to version N**.
Updating replaces the app's contents and keeps the world's launchers and window settings; it is one
undo step. If the copy was also edited in this world, you are asked first. Windows that are already
open keep running the old version.

The app's own shared code files go with it, so it works in a world that doesn't have them, and uses
its own copy there.

## Trust

An app from **your own library**, saved on this machine, arrives with its behaviors as they were, and
they run if the world is trusted. An app **imported from a file** arrives with its behaviors off; turn
them on in the inspector after you have read them.

## What doesn't travel

- **Secrets:** only their names. After inserting, the status bar lists any the world lacks; add them
  under **Tools → Secrets**.
- **Extensions:** if one is missing the app may not be added; the message names the extension it needs.
- **Queues:** the app records the queues its code names, with their types. Inserting creates the ones
  the world doesn't have.
- Nothing else of the world: not its objects, Variables or data.

See also [Apps](help:shell/apps) and [Shared code](help:scripting/shared-code).
