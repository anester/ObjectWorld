---
id: objectworld.files/file
types: files.file
keywords: file, csv, json, text, read, watch, path
order: 10
---
# File

A **File** points at one file on this computer and reads it. It never writes, deletes or moves
anything.

## Properties

- **path**: a full path such as `C:\Data\orders.csv`. Use **Browse…** to pick one. Variables such
  as `%USERPROFILE%` are kept as typed and expanded when the file is read, so the world works on
  other computers too. Relative paths are refused.
- **encoding**: `utf-8`, `utf-16`, `latin1` or `ascii`, used when the file has no byte-order mark.
- **format**: how the file becomes a table: `csv`, `json`, `text` (one `line` per row), or `auto`
  (by the file's extension).
- **delimiter** and **hasHeader**: for CSV. The delimiter is `,` by default; `auto` picks comma,
  semicolon or tab from the first line.
- **watch**: notice changes on disk and run **Changed**.
- **Status** (not saved): `exists`, `size`, `modified` and a status line.

## Trust

Until you trust the world, a File reads nothing; its status says
"Not read: trust this world to read files".

## Tables

A File is a data source: bind a grid, list or stat tile to it. CSV columns whose values are all
numbers become numbers, and all ISO dates (`2026-12-06`) become dates. A JSON array of objects
becomes one row per object. Tables stop at 100,000 rows, and reads at 50 MB.

## Scripts

```csharp
var orders = World.Find<FileObject>("Orders file");
if (orders.FileExists)
    Print(orders.ReadLines().Count);
var table = await orders.RunAsync(CancellationToken);
```

`ReadText()`, `ReadLines()` and `ReadBytes()` have `…Async(CancellationToken)` versions. `Path` is
the expanded path; `FileName`, `Extension`, `Size` and `Modified` (UTC) describe the file.

## Changed

With **watch** on, **Changed** runs about half a second after the file changes. `Event.Data` is a
map with `path` and `change` (`created`, `changed`, `deleted` or `renamed`).
