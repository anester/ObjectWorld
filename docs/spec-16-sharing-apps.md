# Spec 16: Sharing apps between worlds

**Status:** agreed 2026-12-11. Depends on Specs 12, 13 and 14.
**Idea:** save an app to your app library from one world, and add it to any other.

| Task | State |
|---|---|
| 16.1 The app file: export and import | Not started |
| 16.2 The app library | Not started |
| 16.3 Updating an app from the library | Not started |
| 16.4 Help, UI Automation check | Not started |

## 1. The app file

`Notes.oapp.json`: the app's properties, its document (objects, behaviors, workspace), an app ID, a
version number, and the extensions and code libraries it needs.

Saving an app also copies the world's shared code files into it (Spec 13 §5), so it works in a world
that doesn't have them. In its new world the app uses its own copy, which can't clash with that
world's code.

## 2. The app library

An `Apps` folder in the world library.

- **App → Save to library** writes it there. Saving again raises the version.
- **Insert → Apps → From library…** lists them and adds a copy, with a launcher.
- **Import…** and **Export…** move app files in and out of the library, for sending to someone.

## 3. Copies, not links

A world holds its own copy, so it still works if it's moved to another machine or the library
changes.

When the library has a newer version, the App's inspector shows **Update to version 3**. Updating
replaces the app's contents and keeps the world's launchers and window settings. It's undoable. If
the world's copy was also edited, it warns that those edits will be replaced.

## 4. Trust

- An app **from your own library** that this machine saved arrives with behaviors on, if the world
  is trusted.
- An app **imported from a file** arrives with behaviors disabled, like a pasted app today.

## 5. What doesn't travel

- **Secrets:** only their names. Adding the app lists any the world is missing.
- **Extensions:** if one is missing, the app is added and says which it needs.

Queues (Spec 14) belong to the world, so a saved app records the ones its code names, with their
types. Adding it creates any that are missing.

## 6. Later

- A shared folder or server as a second library.
- Linked apps that update on their own.
