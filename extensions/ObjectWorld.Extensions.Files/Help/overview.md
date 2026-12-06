---
id: objectworld.files/overview
keywords: files, folders, local, disk, read only
order: 0
---
# Files & folders

Read local files and list folders, read-only: the extension never writes, deletes or moves anything.

- a [File](help:objectworld.files/file) reads one file: its status, its text, or its rows as a table
  (CSV, JSON or lines of text);
- a [Folder](help:objectworld.files/folder) lists a folder's files as a table, optionally including
  subfolders.

**Permissions:** `uses: filesystem`. Nothing is read until the world is trusted.

Try **File → Open sample world → Photo folder sample**.
