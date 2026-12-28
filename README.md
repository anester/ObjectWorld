# ObjectWorld

A persistent, live object environment inspired by Smalltalk, with C# syntax. See
[ObjectWorld-Technical-Spec.md](ObjectWorld-Technical-Spec.md) for the full specification and
[docs/architecture.md](docs/architecture.md) for the design notes.

> **Security:** workspace scripts and behaviors are ordinary C# running with your user account's
> full permissions. They can read and write files, use the network and start processes. Import
> restrictions, cancellation and safe mode are conveniences, not a sandbox. Only run worlds you
> would run as a program.

## Status

| Milestone | State |
|---|---|
| M0: skeleton and core graph | Done |
| M1: desktop projection | Done |
| M2: C# workspace and live behavior | Done |
| M3: persistent worlds | Done |
| M4: MVP polish | Done |

Each acceptance scenario (A01–A19) is mapped to its tests in [docs/acceptance.md](docs/acceptance.md).

## Requirements

- .NET SDK 10.0 (pinned by `global.json` to 10.0.101 or a later 10.0 feature band)
- Windows first. No Windows-only APIs are used, but Linux and macOS are untested.

## Commands

From the repository root:

```sh
dotnet restore
dotnet build
dotnet test
dotnet run --project src/ObjectWorld.Desktop
```

Package versions are pinned in `Directory.Packages.props`, and the full package graph is locked in
each project's `packages.lock.json`.

**`run.bat`** is the easiest way to run with every extension. It builds the extensions in
`extensions/`, then starts the app with them loaded and trusted. You can pass a world file to import
and `--safe-mode`, e.g. `run.bat samples\orders.oworld.json`. It stops if ObjectWorld is already
running, because a running copy locks the files the build replaces.

### Quick start

Start the app (`run.bat`), choose **File → Open sample world → Counter sample**, switch on
**Interact mode** and click **Increment**. The sample lives in your library from then on.

With the Files extension loaded, **File → Open sample world → Photo folder sample** lists your
`%USERPROFILE%\Pictures` (read-only); pick a file in Interact mode to show it. Select the **Photos**
object to point it at another folder.

To try a world file, import it: `run.bat samples\counter.oworld.json`, or **File → Import world…**.
Imported worlds start untrusted; click **Trust this world** in the banner once.

### Command line

```text
ObjectWorld.Desktop [--safe-mode] [--no-extensions] [--extensions <dir>]... [--trust-extension-folder <dir>]... [--library <dir>] [world.oworld.json]
```

- A world file given on the command line is imported into the library (untrusted) and opened.
- `--library <dir>` uses another world library instead of `Documents\ObjectWorld`, e.g. for experiments.
- `--settings <file>` keeps the ribbon and window layout in that file instead of your own settings.
- `--browser-data <folder>` keeps the Browser's profile (cookies, sign-ins, saved passwords, cache) in that folder.
  Without it the profile is `%LOCALAPPDATA%\ObjectWorld\Browser`, or, with a `--settings` file other
  than the default, `<settings name>.browser` next to that file.
- `--secrets <file>` keeps secrets in that file instead of your own, e.g. for a test run.
- `--mount <name>=<folder>` sets the folder of a world's mount (Spec 42) for this run, without saving it (repeatable).
  Scripts read declared mounts with `Mounts["Music"]`, and never by a typed path.
  *View → Test mounts* runs a copy with missing, empty, scrambled or vanishing folders, to find code that relies on yours.
  A world with a required mount asks for its folder before it opens; Cancel at startup shows the library.

- `--safe-mode` starts with every authored behavior disabled and clocks paused. Use it to recover a
  world whose behaviors misbehave: open it, fix or disable the behavior, and save.
- `--no-extensions` loads no extensions. Use it to recover when an extension breaks startup.
- `--extensions <dir>` also searches this folder for extensions.
- `--trust-extension-folder <dir>` loads extensions under that folder without the approval prompt.
  It's meant for your own build output, which changes on every build.

### Developing extensions

Extension projects live under `extensions/`. Building the solution copies each one into
`artifacts/extensions/<id>/`. `dotnet run --project src/ObjectWorld.Desktop` from the repository root
uses the "ObjectWorld (dev extensions)" launch profile, which loads that folder without approval
prompts. The dev loop is therefore: edit, `dotnet build`, `dotnet run`. Pass
`-p:ObjectWorldDeployOnBuild=false` to skip the copy.

Arguments after `--` in `dotnet run` *replace* the profile's arguments. To open a file with the dev
extensions, repeat them:
`dotnet run --project src/ObjectWorld.Desktop -- --extensions artifacts/extensions --trust-extension-folder artifacts/extensions samples/orders.oworld.json`.

Shipped so far:

- **Data grid** (`objectworld.datagrid`): a read-only, virtualized grid that shows whatever its
  `source` reference publishes. In interact mode, click a header to sort (saved with the world),
  select rows to raise `RowSelected` with the row as `Event.Data`, and press Ctrl+C to copy rows as
  tab-separated text.
- **Charts** (`objectworld.charts`): a column, bar, line, area, stacked, pie, donut or time chart of whatever its `source` reference
  publishes, in **Data views**.
  - `xColumn` sets the categories, defaulting to the first column.
  - `yColumns` names up to 8 numeric series on one axis, defaulting to the first numeric column.
  - `aggregate` can group rows first by `count`, `sum` or `average`. For example, a query over
    orders with `xColumn = status` and `aggregate = count` charts orders per status.
  `kind = time` draws lines over a real time axis, one per value column or per value of
  `seriesColumn`, showing everything, the last `window` (`15m`, `6h`, `7d`) or a fixed `from..to`.
  - In interact mode:
    - hovering shows a category's values;
    - clicking raises `PointSelected` with `{category, values}`;
    - Ctrl+C copies the plotted data as tab-separated text.
  - Colors come from a fixed, colorblind-checked palette.
  - For a full table of the same data, bind a grid to the same source.
- **Spreadsheet** (`objectworld.spreadsheet`, Spec 37, in progress): a **Spreadsheet** object holds a workbook (up to 32 sheets of sparse cells,
  shared styles, names) as JSON in its `workbook` property; Excel-sized grid, limits in `SpreadsheetLimits`. A **Spreadsheet view** shows a sheet as a self-drawn grid (headers, selection, name box, scrolling over the whole grid). Keyboard and cell editing work (arrows, Ctrl+Arrow, typing, F2, Enter/Tab, formula bar), and so do copy, cut and paste (tab-separated text; formulas and formats inside the app), Paste Special, the fill handle (series), Ctrl+D/R and undo/redo, and rows and columns (resize, insert, delete, hide, autofit, freeze panes; formulas follow); sheet tabs (add, rename, delete, move, colour, hide); formatting and number formats (fonts, fill, borders, alignment, wrap, patterns with sections and colours, format painter); sort (several columns, header detection) and find and replace (sheet or workbook, options, find all). Formulas (Excel-style syntax, 58 functions, automatic recalculation on a dependency graph, `#CIRCULAR!` detection, references that move, names, other sheets, function hints, F4 and point-and-click references). Scripts read and write cells and ranges (`SpreadsheetObject`), CSV and xlsx in and out (xlsx with .NET's own zip and XML, macros never loaded). The `Sheets` script global and a `Changed` event; `{sheet:Budget!Sheet1!B2}` bindings (an extension can add its own `{prefix:Object!…}` source with `AddBindingSource`); a Spreadsheet, or a **Spreadsheet range**, is a data source for grids and charts.
- **SQL Server** (`objectworld.mssql`) and **PostgreSQL** (`objectworld.postgres`): a *connection*
  object (`connectionString` is a secret name, `readOnly` defaults to true, plus a timeout and a row
  cap) and a *query* object (`sql`, `parameters`, a `connection` reference).
  - Inspector actions: **Test connection** and **Run**.
  - A query is a data source: pick it as a grid's `source` in the inspector.
  - Events: `Completed` (`{rows, elapsedMs, truncated}`) and `Failed` (`{message}`).
  - From scripts: `await World.Find<SqlQueryObject>("Q").RunAsync(CancellationToken)` and
    `await World.Find<SqlConnectionObject>("DB").QueryAsync("SELECT …", new Dictionary<string, object?> { ["id"] = 1 })`.
  - Parameters are always bound (`@name`), never concatenated into the SQL.
  - **Read-only** (the default): the text of a query is checked before it is sent, and only statements
    that read are allowed; writing, `COMMIT` and the like are refused by name. Procedures need
    `allowProcedures` on the connection (new: a read-only SQL Server connection used to call them).
    The query also runs in a transaction that is always rolled back (`READ ONLY` in PostgreSQL).
    Functions a `SELECT` calls are beyond the check, so prefer a database login that can only read.
- **Redis** (`objectworld.redis`): a *connection* (`configuration` is a secret name, e.g.
  `host:6379,password=…`; plus `database`; `readOnly` defaults to true) and a *command* (`command`,
  `args`, a `connection` reference).
  - The command is a data source:
    - `HGETALL` shows as field/value;
    - `ZRANGE … WITHSCORES` as member/score;
    - lists and sets as one value column;
    - `SCAN` lists matching keys up to `maxRows`, with `describeKeys` adding type and TTL.
  - Read-only connections send only read commands. Everything else is refused before it reaches the
    server.
  - `KEYS` is always refused because it blocks the server; use `SCAN`.
  - Script shortcuts: `GetAsync(key)`, `HashGetAllAsync(key)`, `ScanAsync(pattern)` and
    `ExecuteAsync(command, args…)`.
- **HTTP / REST** (`objectworld.http`): an *endpoint* and a *request*.
  - The endpoint has `baseUrl`, an auth header whose value comes from a secret (e.g.
    `Authorization: Bearer …`), extra `headers` and `timeoutSec`. It is read-only by default: GET and
    HEAD only.
  - The request has `method`, `path`, `query`, `parameters`, a `body` template and `itemsPath`.
    `{{name}}` placeholders are URL-encoded in paths and queries, and JSON-escaped in bodies.
  - A request is a data source:
    - a JSON array of objects becomes one column per field, with nested values shown as JSON text;
    - `itemsPath` (e.g. `data.items`) picks the array out of a wrapper object.
  - Error responses fail with the status code and the start of the body.
  - Requests can't leave the endpoint's host: absolute URLs in paths are refused, and redirects are
    not followed, so credentials can't be forwarded elsewhere.
  - From scripts: `await World.Find<HttpRequestObject>("Req").SendAsync(CancellationToken)`, which
    returns the status, the parsed body and the table. `GetJsonAsync(path)` and `SendAsync(method,
    path, body)` are available on the endpoint.
- **Music** (`objectworld.music`): audio files as file types of the world (MP3, Ogg Vorbis, Opus, FLAC, WAV, AIFF, AAC, ALAC and
  Windows Media), and their decoders. FLAC, AAC, ALAC and Windows Media are decoded by Windows itself, the others by the extension.
  `Playlist` for scripts, and `.m3u8` playlist files with a list editor.
  - The **Music player** control (`music.player`) plays a playlist: buttons, seek bar, volume, shuffle, repeat and the list of tracks. It has a
    `playlist` file of the world, or a script gives it one: `player.Load(Playlist.FromFolder(Files.Get("/Music")))`. Nothing plays by itself.
  - Double-click an audio file in the Files pane, or choose **Play** for several or a folder, to hear it in a small window. It works for folders of this
    computer too, and no world or script learns of it.
- **Browser** (`objectworld.browser`, uses the network): a **Browser** control
  in a **Web** ribbon group. Its start page (`url`) is an `http` or `https` address or
  `about:blank`; `allowNavigation` is `any`, `same-site` or `none`; `zoom` is 25 to 500 %;
  `privateSession` keeps no cookies. `currentUrl`, `pageTitle`, `isLoading`, `canGoBack` and
  `canGoForward` are runtime-only. The inspector's **Use current page as start page** copies the
  current page.
  - Interact and run mode show the live page (Microsoft Edge WebView2) under an address bar with
    Back, Forward, Reload (Stop while loading) and Home, and a ⋯ menu: Open in default browser,
    Copy address, Zoom. Address text without a scheme becomes `https://…` when it looks like a host;
    nothing is searched for. Refused addresses (other schemes, other sites under `allowNavigation`)
    are cancelled with a reason in the status bar.
  - Design mode shows a stand-in instead: the last page's snapshot, or a globe and the start page.
  - A native page always draws above the canvas, so objects placed over a browser are hidden in
    interact mode; the inspector warns "Shown behind the browser in interact mode". While a Window
    above the browser's own window overlaps it, the browser shows its snapshot instead.
  - Without the WebView2 Runtime the control says so, with a link to Microsoft's download page.
  - Safety: in an untrusted world the browser says "Web pages are off until you trust this world"
    under the start page, with **Load this page** (for this session); safe mode never loads pages.
    Downloads are blocked ("use Open in default browser"), pop-ups open in the same control under
    `allowNavigation`, other programs' schemes (`mailto:` …) are refused, permission requests
    (camera, location, notifications …) are denied, and pages get no bridge to the world.
  - Try **File → Open sample world → Docs browser sample** (`samples/docs-browser.oworld.json`):
    bookmarks docked left, the browser filling the rest, the page title in a status line.
  - Through UI Automation, setting the address bar's value navigates, as Enter does.
  - Scripts: `World.Find<BrowserObject>("Docs").Navigate("docs.example.com")`, plus `Back()`,
    `Forward()`, `Reload()`, `Stop()`, `Home()` and the status properties. They need a page on show
    and throw otherwise, or for addresses the browser won't open. **Navigated** gets
    `{ url, title, ok, status }`, **TitleChanged** `{ title }`. Scripts can't read the page.
  - One profile is shared by all worlds, so sign-ins persist; `privateSession` uses an InPrivate
    profile instead. **Clear browsing data…** in the ⋯ menu clears the shared profile after asking.
- **Files & folders** (`objectworld.files`, uses the file system): read-only local files. It never
  writes, deletes or moves anything. The ribbon shows it in a **Computer files** group; the explorer lists
  its objects under Other.
  - A **File** has a `path` (with Browse…), `encoding` (used when there's no byte-order mark),
    `format` and `watch`. Its status (`exists`, `size`, `modified` and a status line) is checked on
    Refresh, when the path changes and when the world becomes trusted.
  - Paths must be full (`C:\Data\orders.csv`). Variables such as `%USERPROFILE%` are kept as typed
    and expanded when the file is read, so a world can move between machines.
  - Until the world is trusted (and outside safe mode), nothing is read: the status says
    "Not read: trust this world to read files".
  - Reads are capped at 50 MB, and files other programs hold open for writing can still be read.
  - A File is also a data source, so a grid can show it. `format` decides how: **csv** (RFC 4180;
    `delimiter` is `,` by default, or `;`, `tab`, or `auto`; `hasHeader`; columns whose values are
    all numbers become numbers and all ISO dates become dates; empty cells are empty), **json** (an
    array of objects becomes rows), or **text** (one `line` per row). `auto` goes by the extension.
    Tables stop at 100,000 rows and say so. It re-reads on Refresh and with auto-refresh.
  - **Watching:** with `watch` on (and the world trusted), a File or Folder notices changes on disk
    (debounced to 500 ms), updates its status, publishes its table again and runs its **Changed**
    behavior with `Event.Data` = `{ path, change }` (`created`, `changed`, `deleted` or
    `renamed`). At most 64 watchers per world; watchers stop when `watch` is turned off, the
    object is deleted or the world closes.
  - From scripts: `var f = World.Find<FileObject>("Orders file");` then `f.ReadText()`,
    `f.ReadLines()`, `f.ReadBytes()` (and `…Async(CancellationToken)`), `f.FileExists`, `f.Size`,
    `f.Modified`, `f.FileName` and `f.Extension`.
  - A **Folder** has a `path`, `pattern` (several separated by `;`, e.g. `*.png;*.jpg`),
    `recursive`, `includeFolders`, `maxItems` (default 5,000; the listing stops there and says so)
    and auto-refresh. It's a data source with the columns `name`, `path`, `folder` (relative),
    `extension`, `size`, `modified` (UTC) and `isFolder`, so a grid, list or stat tile can show it.
    Hidden and system files are skipped, and so are junctions, so a recursive listing can't loop.
  - From scripts: `var d = World.Find<FolderObject>("Drop");` then `d.Files("*.csv")`,
    `d.Folders()`, `d.File("orders.csv").ReadText()` (names stay inside the folder),
    `d.FolderExists` and `await d.RunAsync(CancellationToken)`.
- **SQL tools** (`objectworld.sqltools`): host UI for the SQL connectors.
  - **View → SQL schema** opens a panel listing the tables, views and columns of the selected
    connection, or of the selected query's connection. Reading the schema is always read-only.
  - Double-click a table to create a query for its first 100 rows, already bound to the connection.
    Then run it, or pick it as a grid's `source`.
  - A **data map** (`.owdatamap`, a file of the world) says once what the database doesn't: friendly names, the column that names a
    row, links between tables, and starting points. Open it to add tables with those around them, accept **suggested links**
    (guessed from names and types), and check a link against 100 values. It holds names only, and works with any database that has
    the same tables.
  - **File → New data page…** makes a page from ordinary objects: an investigation (a Record explorer and a grid for each
    section, `sqltools.rows`), or one table with filters that run in the database and paging by key (`sqltools.table`). It goes
    on the desktop, in a window or in an app of its own. A connection's `environment` and its colour are always in sight, and
    one Connection bar switches the whole page to another database and looks the same values up there.
  - A **Record explorer** (`sqltools.record`) starts from an ID and shows the row with the names of what it points at
    (`StatusId 3 (Failed)`), and a section for every way to other rows, also through several tables. Follow any link and come back,
    find where a value appears, and compare a record before and after, or in two databases. Read-only; rows are never saved.
  - **Tools → Test all SQL connections** tests every SQL connection in the world.
  - Scripts can read the schema too: `await World.Find<SqlConnectionObject>("DB").GetSchemaAsync(CancellationToken)`.
- **Auto-refresh**: SQL queries, Redis commands and HTTP requests have `autoRun` and `refreshSec`.
  - With `autoRun` on, the source runs when the world opens and about half a second after its SQL,
    parameters, connection or other settings change. A text box behavior that only calls
    `SetParameter` is enough to filter a grid.
  - `refreshSec` (0 = off, minimum 5) also runs it on an interval.
  - Auto-refresh only happens in **trusted** worlds and stops in safe mode. An opened world can't
    query your servers with your saved credentials until you trust it.
  - Only one run per source is in flight. Changes during a run queue a single follow-up run.
- **Orders sample** (`samples/orders.oworld.json`, needs PostgreSQL): create the database with
  `samples/orders-postgres.sql`, add a secret `orders-db`, open the sample, and trust it. The grid
  loads by itself (its query has `autoRun` on). Type a status in Interact mode to filter.

The SQL connectors are tested two ways. `tests/ObjectWorld.Extensibility.Sql.Tests` runs the shared
layer against SQLite, with no server needed. `tests/ObjectWorld.Extensions.Sql.IntegrationTests`
runs against real SQL Server 2022 and PostgreSQL 17 in Docker and **skips itself when Docker isn't
running**. `tests/ObjectWorld.Extensions.Redis.IntegrationTests` does the same with Redis 7. Start
Docker Desktop and run `dotnet test` to include them. The first run downloads the images. HTTP needs
no Docker: `tests/ObjectWorld.Extensions.Http.IntegrationTests` starts a local web server in the
test process.

Without Docker, point the tests at existing servers. Set `OBJECTWORLD_TEST_MSSQL`,
`OBJECTWORLD_TEST_POSTGRES` or `OBJECTWORLD_TEST_REDIS` to a connection string. Tests use unique
table names and key prefixes, so a shared server is fine. With `kubectl` access to a cluster,
`scripts/k8s-test-databases.ps1` does this for you:

```powershell
./scripts/k8s-test-databases.ps1 up     # PostgreSQL + Redis in namespace objectworld-test
./scripts/k8s-test-databases.ps1 test   # port-forward and run the SQL and Redis integration tests
./scripts/k8s-test-databases.ps1 down   # delete the namespace
```

SQL Server is opt-in (`up -Services mssql,postgres,redis`). Its image needs several GB of node disk,
and filling a small node's disk evicts other workloads. The script refuses if a node has less than
6 GB free for images.

Integration test projects load extensions from copied folders and **must not reference the extension
assembly directly**. A second copy in the default context is what scripts would bind to, and the
types would not match the world's objects. Unit tests of an extension's pure logic live in separate
`*.Tests` projects that do reference it.

### Secrets

**Tools → Secrets** stores connection strings and API keys encrypted for your Windows account
(DPAPI) in `%LOCALAPPDATA%\ObjectWorld\secrets`. Worlds store only a secret's *name*: the inspector
shows a picker for secret properties, and the value is never displayed again. Values are masked
(`••••••`) in diagnostics and workspace output, even when an extension or script includes them by
mistake. Scripts can read them with `Secrets.Get("name")`, but only in a trusted world.

### Extensions

An extension is a folder containing an `objectworld-extension.json` manifest, its DLL and its
dependencies. Put it under `<app folder>\extensions\` or `%LOCALAPPDATA%\ObjectWorld\Extensions\`.

On the next launch, ObjectWorld lists any new or changed extensions and asks before loading them,
because extensions run as unrestricted code. **Help → Extensions** shows what loaded, what didn't and
why, and lets you disable an extension (applies after a restart). See
[docs/extensibility-spec.md](docs/extensibility-spec.md) for the design, and
`tests/ObjectWorld.TestExtension` for a minimal working extension.

Extensions can ship help topics (SDK 1.4): Markdown files embedded as `Help.*.md` resources and
registered with `builder.AddHelpResources(assembly)`. Every shipped extension does this: an overview
(what it's for, setup, its `uses` permissions, troubleshooting such as SQL TLS errors) and a topic per
type with examples, under `extensions/*/Help/`. Their manifests now ask for SDK 1.4.
The host collects them in a help catalog with search, and generates a reference topic for every type
from its schema (properties, defaults, allowed values, slots) and its script handle's members with
their XML doc comments, so the reference can't drift from the code. Topics are rendered by a small built-in Markdown
renderer (headings, emphasis, code blocks with Copy, lists, tables, quotes, `help:` and web links).

Press **F1** (or Help → Help topics) to open the help pane on the right: a search box, the topic tree
and the open topic, with Back and Forward (also the mouse's side buttons). F1 with an object selected
opens its type's topic; F1 in a script editor opens the help for the symbol at the caret (e.g. `label.Text` opens the Label topic), or scripting help when there is none. In run mode, F1 or ☰ → Help opens
help in its own window. The pane is hidden by default and its width is remembered.

The host's own topics (getting started, the shell, scripting, and one per built-in type) are
Markdown files under `src/ObjectWorld.Desktop/Help/`, embedded at build time. Tests check that every
`help:` link resolves, every user-creatable type has a topic, and every ```` ```csharp ```` sample
compiles (as a workspace script when marked ```` ```csharp workspace ````). Coverage tests also require
a `Description` on every property of every type and an XML `<summary>` on every public script-handle
member. **Help → Export help…** writes the whole help as one Markdown file. Scripts get a read-only
`Help` global: `Help.Search(query, max)` returns hits with `Id`, `Title` and `Snippet`, and
`Help.Get(id)` returns a topic's Markdown or null.

The sample is generated by `SampleWorlds` with fixed IDs. A test checks that the committed file still
matches the generator. After changing the sample, regenerate it with
`OBJECTWORLD_REGENERATE_SAMPLES=1 dotnet test`.

## Layout

```text
src/ObjectWorld.Core          Object model, values, schemas, commands, events, runtime, handles, clock scheduler
src/ObjectWorld.Persistence   Versioned JSON world format, validation, the world library (index, history, trash)
src/ObjectWorld.Scripting     Roslyn compiler, script worker, behavior engine, workspace, per-world session
src/ObjectWorld.Extensibility          Extension SDK: entry point and registration API (Core only)
src/ObjectWorld.Extensibility.Avalonia  Extension SDK for visual types: ObjectView base, render context
src/ObjectWorld.Hosting        Extension catalog, isolated load contexts, built-in types extension
src/ObjectWorld.Desktop       Avalonia shell: canvas, explorer, inspector, workspace, diagnostics
  ViewModels/                 Shell, explorer, inspector, scripting, drag/resize coalescing (no Avalonia dependency)
  Rendering/                  Renderer registry, per-type views, view-tree reconciliation
  Views/                      Main window and panes (built in C#, no XAML)
tests/ObjectWorld.Core.Tests       Core invariants, commands, events, threading
tests/ObjectWorld.Persistence.Tests Round trips, malformed/future files, unknown types, atomic save, ordering
tests/ObjectWorld.Scripting.Tests  Real Roslyn compilation, behaviors, workspace, clocks, cancellation
tests/ObjectWorld.Hosting.Tests    Extension catalog rules and the load-context/Roslyn spike
tests/ObjectWorld.TestExtension    A real extension (with a private dependency) built like third-party ones
tests/ObjectWorld.Desktop.Tests    View models and Avalonia headless rendering, input and end-to-end scripting
```

Package versions are pinned centrally in `Directory.Packages.props`. Warnings are treated as errors.

## Using the shell

- **Panes:** the explorer and panels (left), the inspector (right) and the developer tools (bottom)
  can be resized with their splitters and collapsed.
  - **Collapsing:** use the « » ⌄ buttons, View → Explorer & panels / Inspector / Developer tools,
    or Ctrl+1 (explorer), Ctrl+2 (Tools panel), Ctrl+3 (inspector) and Ctrl+`. A collapsed side pane leaves a thin strip; click it to reopen.
  - **Developer tools:** the C# workspace and Diagnostics. Hidden by default; a "⚠ n" badge in the
    status bar appears for new warnings and errors and opens Diagnostics.
  - **Layout** and window placement are remembered per user.
- **Explorer** lists objects in tabs down its left edge (vertical buttons with the name turned to read upwards, an icon and a count): Objects (visual
  objects, nested in their panels), Data (connections, queries), Documents (documents, spreadsheets), Logic (counters, variables, queues and
  the shared code files), Apps, and Other (shown only when something is in it). A type chooses its tab with `ExplorerTab` (in code) or `explorerTabs` (in the extension manifest). Collapse all and Expand all (the header buttons, and a right-click on a tab button) act on the current tab only; groups opened in a crowded tab are remembered per world; when the explorer is too short for the rotated names the strip shows icons only. Outside Objects the
  objects sit under a node per type (not when the tab has one type; groups start collapsed from 30 objects). `Ctrl+Alt+1`...`6` choose a tab. Selecting or creating an object switches to
  its tab; search filters the current tab and the badges show matches per tab. The ▸/▾ chevron on a container with children collapses it; a
  collapsed row shows how many objects it hides, e.g. `Orders panel (12)`. Collapsing is view state
  and doesn't change the world. The header's buttons collapse or expand everything. On a row, → expands
  (or moves to the first child), ← collapses (or moves to the parent), and keypad * expands everything
  under it. Selecting a hidden object elsewhere expands its ancestors and scrolls it into view; search
  shows a flat list and clearing it brings the collapsed rows back. The collapsed rows are remembered
  per world in your settings file (never in the world). Drag a visual object's row onto a panel's
  row (or Screen) to move it inside, or near the top or bottom edge of a row to reorder it among
  that row's siblings; it's one undo step. Refused drops show the no-drop cursor. Right-click a row for Rename,
  Delete, Bring to front and Send to back.
- **Inspector** shows the selected object's name (edit it in place) and type, then its actions and
  collapsible sections:
  - Content, Data (references and auto-refresh) and Behaviors;
  - Status, Layout and Advanced (ID, type key, links), collapsed by default.

  Labels are readable ("Connection string"), the property key is in the tooltip, and each
  property's help text sits under its editor. Path properties (such as the Image's `path`) have a
  **Browse…** button that opens the Windows file or folder dialog. With nothing selected, it shows
  the world's own settings.
- **Status bar** shows the latest message, whether the world is trusted, and the problems badge. The
  full script-permissions warning is in the trust banner and Help → About.
- **Undo / redo** (Edit menu, Ctrl+Z / Ctrl+Y) covers your own edits:
  - moving, resizing, property and name changes;
  - create and delete (a deleted panel comes back with its children, references and behaviors);
  - reference picks and behavior code.

  What clocks, scripts, queries and interact-mode input change is never undone.
- **Copy, cut, paste, duplicate** (Edit menu, explorer context menu, Ctrl+C / X /
  V / D) work on the selected object and everything inside it.
  - **Pasted copies** get new IDs and land in the selected panel or on the desktop, cascading 16px
    per paste.
  - **References inside the copy** follow the copies; references to objects outside it are kept
    when the target exists.
  - **Pasting into another world** disables any behaviors that came with the copy until you enable
    them.
- **Arrow keys** nudge the selected object 1px, or 10px with Shift, in design mode. **Snap to grid**
  (Tools menu) rounds canvas moves and resizes to 8px and shows a faint grid.
- **Right-click menus** (Spec 30): right-click an object (canvas in design mode, or the Explorer) for its commands: Click on a button, Check/Uncheck/Toggle, Set text/Clear/Copy text, Set value, and for windows Restore/Minimize/Maximize/Close; then Select, Rename, Duplicate, Delete, Bring to front, Send to back, Copy name. The window title bar buttons and menu work in design mode too.
- **World state** (Spec 29): each world has its own small SQLite database in the library's `state` folder, used by trusted scripts through `State` (keys per object, a shared space, and tables with parameterized queries; 50 MB cap, 1 MB per value). World menu: World state… (size, tables, clear), Export state…, Import state…. Duplicate copies it; Delete forever removes it; apps cannot reach it.
  **Bindings** (Spec 32): a hole `{state:Object.key}` (or `{state:shared.key}`) shows a stored value and follows every write; a missing key reads as the property's default with the note "no value yet". Bindings read only; there is no two-way binding, so a control writes state through a behavior. Untrusted worlds and apps show the default.
  **State table** (Spec 32): a nonvisual Data type (`statetable`: `table`, `where` with `parameters`, `orderBy`, `limit`) is a data source over one state table; grids, charts, lists and drop-downs use it as `source`. Read only; it refreshes (once per burst) when the table is written; untrusted worlds and apps see no rows.
  **Taking state along** (Spec 32): Export world asks "Include its state too?" when the world has state and writes `<name>.oworld-state` beside the world file; importing a world file with such a file beside it asks "Import its state too?" and attaches it to the new world (checked like any state import). The explorer's remembered tab, scroll and collapsed rows live in each world's state under the reserved `app:explorer` scope (scripts can't reach it); old settings entries are moved there once and removed; if the state can't be opened the explorer forgets. **World state…** shows size and tables with **Clear all**, **Clear table &lt;name&gt;** (each confirmed) and **Open folder**.
- **The ribbon** sits under the menu bar (Spec 28) and holds what you put on it: single tools (creatable
  types), whole categories as dropdowns, and separators. At first it has one dropdown per category:
  Controls, Time & logic, Data views, Connections (every database connection and API endpoint), Queries
  (every query, command and request), then the extension categories and Other.
  - Drag a tool or a category from the **Tools** panel onto it to add it; drag its items to reorder them;
    right-click an item to remove it or move it, and the ribbon itself to **Reset to default**, **Show icons
    only** or add a separator. It is saved per user in `%LOCALAPPDATA%\ObjectWorld\settings.json`, never in
    a world. A tool that isn't there (its extension is off) is hidden and comes back with the extension.
  - **Sections** (Spec 33): right-click the ribbon → **Add section…** makes a button of your own (a unique, non-empty
    name) that lists its tools; empty, it says "Drag tools here". Right-click a section: **Rename…**, **Change icon**,
    **Move left/right**, **Delete…** (keep its tools on the ribbon, or remove them with it). Drop a tool or category
    on a section's button to put it inside; drop between entries to put it on the ribbon. Inside a section drag tools to
    reorder or out onto the ribbon; right-click a tool → **Remove from section**. A tool can be in several sections.
    A category's right-click has **Copy to a section**. Sections are saved in the settings file with the ribbon; Reset
    removes them. Not built: highlighting the target while dragging.
  - World, Mode, Edit, Arrange (in **Tools**) and the panels (in **View**) are menus, not ribbon items.
- **Right-click on the canvas** (Spec 33) works in both modes: it selects the topmost object under the pointer and opens
  its menu (Dock only where the object has one; a container's menu also has **Add here**). On empty desktop: **Paste** and
  **Add here** (every creatable type by category, created at the click). The Menu key / Shift+F10 open it for the selection.
- **Object menu actions** (Spec 33): drop-down, list and radio group: Choose ▸ item, Clear selection; clock: Run now, Pause, Resume; anything showing a data source (grid, chart, list): Copy as CSV, Copy selected row (when a row is selected), Refresh; every object: Properties (opens the inspector). Right-click a tool or category in the **Tools** panel: Create here, Add to ribbon ▸ Ribbon / each section.
- **World files** (Spec 41): every world has files and folders of its own, saved with it, in the **Files** pane: text, Markdown, web, data and code
  files, tables, pictures, spreadsheets and anything else to keep. Import, export, drag and drop, a recycle bin, editing in another program,
  a File browser control, a `Files` global for scripts, `{file:/path}` bindings and, per app, `filesAccess`. Worlds from before are converted
  when opened; the original is kept ("Before files").
- **Documents** (Spec 34): a **Document** (text, Markdown, HTML, XML or table) is a link to one of the world's files (Spec 41): it is saved, exported and duplicated with the world, and its file can also be opened in the Files pane (limits: 2 MB each, 20 MB per world; tables 50,000 rows and 100 columns; past a limit the edit is refused and nothing is cut). A **Document editor** shows one: highlighted source with a Markdown or HTML preview (the HTML preview is made from a safe subset, nothing runs or loads, only http/https links open on click), an XML error line with Format, and for tables a typed grid (a value that doesn't fit its column is refused) with sort, filter, add/remove rows and columns, and CSV export. Right-click a document → **Open in editor**. A table document is a data source for grids, charts and lists; `{doc:Notes.content}` binds a text document; scripts use `Docs.Get/Set/Exists` and `Docs.Table(name)` (writes need a trusted world; apps can't reach documents). The editor warns about text that looks like a key or password. Deviations: a table keeps `columns` as `name:type` lines and its rows as header-less CSV in `content`; the HTML preview is shown as Markdown; no world-format version bump (older builds keep documents as read-only placeholders).
- **Forms** (Spec 35): a **Form** control builds a form from a JSON list of fields (text, number, true/false, date, choice, note; required, default, help, pattern, length, min/max/step, secret). Fields are checked on leaving and on Submit, with messages that name the limit. Submit writes to a target table document (append, or update by key with optional upsert; a refused write keeps what was typed), then raises Submitted with the values; a behavior answers by setting `message` or `error`, and Submit stays off until then so a double click sends once. `values` follows the typing for bindings (`{Order.values.name}`). Set `rowSource` to a grid to edit the selected row. A secret field reaches the behavior only: never the world file, a table or the Activity log. Deviations/simplest choices: fields are edited as JSON in the inspector (no Fields… dialog); no `Validate` event (use the Submitted answer); Escape doesn't reset; unsaved changes are kept (a message asks you to Submit or Reset) instead of a confirm dialog; dates are typed as yyyy-MM-dd.
- **The Tools panel** is a tab next to the Explorer in the left dock (Ctrl+1 explorer, Ctrl+2 tools): a
  searchable tree of every creatable type by category. Double click or Enter creates; drag onto the canvas
  creates where you drop.
- **`+ Type`** items create objects. Visual objects land on the desktop, or inside the selected panel or group box.
  Nonvisual ones (counters, connections, queries) appear only in the explorer.
- **Design mode** (default): click to select, drag to move, and drag the blue corner handle to resize.
  Buttons do not fire and text cannot be edited.
- **Interact mode** (Mode menu → Interact mode): buttons click and run their Click behavior, and text boxes
  and notes edit.
- **Controls** ([docs/archive/spec-0002-00-controls.md](docs/archive/spec-0002-00-controls.md)) are built in, so a world that
  uses them opens on any install. Each input control has a `Changed` slot that fires when the *user*
  changes its value in interact mode, with the new value in `Event.Data`; a script setting the value
  does not fire it, so behaviors can't loop through each other.
  - **World** settings (nothing selected): `title`, `runScale` (Spec 3 run mode: `none`, `fit`
    or `fill-width`) and `desktopSize` (Spec 8: `fixed` or `stretch`).
  - **Text box** (`TextBoxObject`): `text`, `placeholder` (grey hint while empty), `multiline` and
    `readOnly`. `changeOn` = `commit` (the default) fires Changed when you press Enter in a
    single-line box or leave the box, with the text in `Event.Text` and `Event.Data`; a script
    setting `text` doesn't fire it. Worlds saved before this option keep `keystroke`, which fires on
    every change, scripted ones included, as before.
  - **Check box** (`CheckBoxObject`): `text`, `checked`, and `style` = `checkbox` or `switch`.
  - **Dropdown** (`DropdownObject`) and **Radio group** (`RadioGroupObject`): `items` (a list of
    text, edited in the inspector's list editor or set by a script) and `selected`, which must be one
    of the items or empty. Changing the items so the selection disappears clears it without raising
    Changed. The dropdown has a `placeholder`; the radio group an `orientation` (`vertical` or
    `horizontal`).
    A dropdown can also take its choices from a data source: set its `source`, the `column` holding the
    values (empty uses the first) and, when what is shown differs, `labelColumn`. Each value is listed
    once and `selected` holds the value. New data keeps the selection and clears it only when the result
    no longer has it, without raising Changed.
  - **Autocomplete box** (`AutoCompleteObject`): a text box that suggests from `items`, or from a
    `source`'s `column`, as you type (`match` = `contains` or `startsWith`). `text` follows the typing
    and raises Changed; picking a suggestion or pressing Enter sets `selected` and raises
    SelectionChanged. With `allowFreeText` off, leaving the box with no match restores the last choice.
    For a search on the server, bind a query's parameter to `{Box.text}` and make that query the source.
  - **Source editor** (`SourceEditorObject`): source text with syntax highlighting (`language`: plain
    text, C#, SQL, JSON, YAML, XML, HTML, CSS, JavaScript, PowerShell, Python or Markdown), with
    `readOnly`, `lineNumbers` and `wordWrap`. Changed fires when typing pauses and on leaving it,
    Ctrl+Enter fires Submitted, and scripts read `Text` and `SelectedText`. A bound `text` is
    read-only.
  - **Number box** (`NumberBoxObject`), **Slider** (`SliderObject`) and **Progress bar**
    (`ProgressBarObject`) hold a `value` between `min` and `max`. A script setting `value` outside the
    range gets an error; moving `min` or `max` past the value clamps it. Use `SetRange(min, max)` to
    move both at once.
    - Number box: `step` for the up/down buttons and `decimals`; typed values are rounded to
      `decimals`, and text that isn't a number reverts when you leave the box.
    - Slider: snaps to `step`, `showValue` shows the number beside it, and Changed fires once when
      you release it rather than on every step of a drag.
    - Progress bar: `indeterminate` for work of unknown length, and `state` = `normal`, `warning` or
      `error`, which picks the fill color. It has no Changed slot.
  - **Date picker** (`DatePickerObject`): `value` is a date-time or empty, stored in UTC like every
    date-time value. With `includeTime` you also pick a time of day, shown and picked in your local
    time. Without it you pick a date, stored as that date at 00:00 UTC so it shows as the same date
    in every time zone. Clearing the date sets `value` to empty (`Event.Data` is null).
  - **Panel** (`PanelObject`): `scroll` = `none` (children past the edge are cut off), `vertical`,
    `horizontal` or `both`, which show scroll bars when children extend past the edges. The content
    reaches 8 px past the furthest child and grows as you drag a child outward; the view follows
    the drag. The scroll position isn't saved, but scripts can read `ScrollX`/`ScrollY` and call
    `ScrollTo(x, y)`, e.g. to jump to a section.
  - **Tabs** (`TabsObject`): a container with pages. `tabs` lists the page titles and
    `selectedIndex` is the page shown (0 = first). Each child's `tab` property (in the inspector's
    Layout section, shown only inside Tabs) says which page it's on. New and pasted objects go on
    the page being shown, and a child whose page was removed shows on the last page. In interact
    mode, clicking a header switches pages and raises SelectionChanged with the new index. In design
    mode, change `selectedIndex` in the inspector to work on another page. Pages scroll like panels
    (`scroll`, `ScrollTo`).
  - **Group box** (`GroupBoxObject`): a container with a titled border (`title`), a lighter panel
    for grouping form fields. Select it before adding or pasting controls to put them inside.
  - **Stat tile** (`StatTileObject`, in **Data views**): one big number with a `label`. With a
    `source` it summarizes a `column` with `aggregate` = `first`, `sum` (the default), `count`,
    `average`, `min` or `max`; an empty column means the first numeric one. Without a source it
    shows `value`, which scripts can set. `format` = `number`, `currency` or `percent` with
    `decimals`, and numbers of 10,000 or more are shortened (12.9K, 3.4M). Clicking it raises Click.
  - **List** (`ListObject`, in **Data views**): the values of one `column` of its `source` (the
    first column by default). Picking one in interact mode stores it as text in `selected` and
    raises SelectionChanged with the whole row as a map in `Event.Data`.
  - **Image** (`ImageObject`): `path` to a local PNG, JPEG, BMP or GIF file, and `stretch` =
    `uniform`, `fill` or `none`. A relative path starts at the folder of the world's file, so it
    works once the world is saved. A missing file or a web address shows a note in place of the
    picture. Clicking it in interact mode raises Click. Its optional `file` reference can point at
    a File object (Files extension): the image then shows that File's path and reloads when the
    File reports a change.
  - **Hyperlink** (`HyperlinkObject`): `text` and `url`. Clicking it in interact mode raises Click
    and opens `http` and `https` links in your default browser; other kinds of link are refused
    with a message in the status bar.
- **Inspector**: edit a value and press Enter, or move focus away, to commit. Escape reverts. Invalid
  values show an inline error and the object keeps its old value. Link buttons navigate to parents
  and referenced objects.
  - **References** a type declares, such as a grid's `source`, a query's `connection` or a request's
    `endpoint`, are pickers listing only suitable objects. → selects the target.
  - **Lists and maps** (query `parameters`, HTTP `headers` and `query`, Redis `args`) are edited entry
    by entry, each with a kind (text, integer, number, boolean, date/time or null), then applied with
    Apply.
  - **Long text** (SQL, request bodies) gets a multi-line box. Enter adds a line; Ctrl+Enter or
    clicking away applies.
- **Behavior editor** (inspector, under Behaviors): one editor per slot the type declares (Button.Click,
  TextBox.Changed, Clock.Tick). Apply compiles first. If compilation fails, the errors appear with
  line and column and the previous behavior keeps working. The checkbox enables or disables the slot.
- **Workspace** (bottom left): C# statements or an expression, in a code editor with line numbers, C# highlighting and bracket matching, a completion list on `.` or Ctrl+Space (inside the quotes of `World.Find("…")`, `GetProperty("…")`, `Secrets.Get("…")` and `query.SetParameter("…")` it lists object names, property keys, secret names or parameter names), signature help on `(` or Ctrl+Shift+Space, and live error squiggles (behavior code and long text such as SQL use the same editor); Ctrl+Enter or Run. Globals are `World`,
  `Selected` (the shell selection), `Print(...)` and `CancellationToken`. Each run starts with fresh
  script state: keep anything persistent in world objects. Cancel requests cooperative cancellation.
- **Safe mode**: no authored behavior runs and clocks are paused. Workspace runs still work.
- **Explorer**: the containment tree from the world root. Typing in search switches to a flat list
  matched on name, type or ID.
- `Delete` (key or button) deletes the selection and its children. It is rejected while other objects
  reference it, and the reason shows in the status bar.

### Counter example

Paste into the workspace and run, then switch to Interact mode and click the button:

```csharp
var count = World.Create<CounterObject>("Count");
var label = World.Create<LabelObject>("CountLabel");
label.Text = "0";
label.X = 40;
label.Y = 40;

var button = World.Create<ButtonObject>("Increment");
button.Text = "Click me";
button.X = 40;
button.Y = 90;
button.SetReference("counter", count.Id);
button.SetReference("label", label.Id);
button.SetBehavior("Click", """
    var counter = World.Get<CounterObject>(Self.GetReference("counter"));
    var label = World.Get<LabelObject>(Self.GetReference("label"));
    counter.Value++;
    label.Text = counter.Value.ToString();
    """);
```

Then select the button and change `counter.Value++` to `counter.Value += 10` in its Click editor.
The next click adds 10 without resetting the count.

## Shared code

Write a class once and use it from every behavior, the workspace and every app in the world:

```csharp
public static class Money
{
    public static string Format(decimal value) => value.ToString("C");
}
```

```csharp
Print(Money.Format(12.5m));   // in any behavior, no import needed
```

- Add a file from the explorer's right-click menu (**New code file**) or the **Shared code** tab in
  the developer tools. **Ctrl+S** applies; edits can be undone.
- Shared code has no `World`, `Self` or `Print`: pass in what a method needs.
  `global using static Money;` makes `Format(…)` callable bare.
- While an edit has errors, the last good version stays in use. Applying a change lists the
  behaviors it broke.
- No mutable statics, here or in behaviors: every app instance would share them. `const`, and
  `static readonly` numbers, text and immutable collections, are fine.
- It runs only in trusted worlds.

Check the tab in the real app with `powershell.exe -NoProfile -File scripts\uia-check-shared-code.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\shared-code.oworld.json -Work %TEMP%\ow-uia-shared`
(UI Automation only, scratch library, and the app is closed afterwards).

Open **File → Open sample world → Shared code and variables** (`samples/shared-code.oworld.json`) for
a working example.

### Code libraries

To reuse code in several worlds, build a .NET class library and install it like an extension, with
`"kind": "library"`, `"sdk": "1.7"` and `"imports": ["Your.Namespace"]` in its
`objectworld-extension.json`. It has no entry class; its public types are available to every script
and shared code file once you approve it in the Extensions dialog. The help topic **Shared code** has
the walkthrough.

### Variables

A **Variable** object holds one world-level value: text, a number, true/false or JSON. Edit it in the
inspector, or from a script: `Vars["CurrentUser"].Value = "Ann";`. Its **Changed** behavior runs when
the value changes. Each running app has its own copy of the app's variables.

## Message bus

The world and its apps talk through named **queues**, the only way a message crosses an app's
island. Add a **Queue** object (type `standard`, `message` or `stream`), then:

```csharp
Bus.Publish("orders", new { id = 42, customer = "Ann" });
Bus.Subscribe("orders", message => Print(message.Data["customer"]));
```

Subscribe from the **Started** behavior of the world or app, which runs when it opens (in a trusted
world). Data is copied: text, numbers, true/false, lists and records, never objects or handles. Today
**message** queues work (every current subscriber gets it; with none it is gone), and so do **standard**
queues (below) and **stream** queues. Apps use the host world's queues by name; a name no Queue object has is an error.

**Stream queues** keep a window of messages (`keepCount`, default 1,000, and `keepDays`, default 7) with an
`Offset` that only goes up. Reading removes nothing. `Bus.Subscribe("prices", StreamOffset.Start, handler)`
replays the window, `StreamOffset.New` takes only later messages (the default), or pass an offset you saved
in `App.Store`; one older than the window starts at the oldest kept. A handler that throws is logged and
the subscriber moves on.

**The Bus tab** (Developer tools, next to Shared code) lists every queue with its type and waiting
messages. Selecting one shows the publishers and subscribers found in code (click one to select its
object), who is subscribed live and who last sent, the waiting or recent messages, the Failed list with
Retry and Delete, **Send test message** and **Purge**. A queue name used in code that no Queue object
has gets a **Create queue** button; calls whose name isn't plain text are listed as decided at run time.

Open **File → Open sample world → Message bus** (`samples/message-bus.oworld.json`) to try it. Limits: 64 KB per
message, 10,000 waiting in a standard queue, and a chain of 8 messages that trigger each other. Untrusted worlds and
safe mode send and receive nothing; stored messages wait. Deleting a Queue object deletes its messages (no second
question; undo brings back the object, not the messages). Check the tab in the real app with
`powershell.exe -NoProfile -File scripts\uia-check-bus.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\message-bus.oworld.json -Work %TEMP%\ow-uia-bus`

**Standard queues** give each message to one subscriber, oldest first, subscribers taking turns. A
message waits when nobody is subscribed, is removed once a handler finishes without error, and after 3
failures moves to the queue's Failed list. If the world or app closes while handling it, the message
goes back to the queue. At most 10,000 wait; past that `Publish` throws. Messages are kept in a
SQLite file per world under `%LOCALAPPDATA%\ObjectWorld\Data\bus`, outside the world file. Use
`--data <folder>` to keep them elsewhere (a `--settings` file other than the default puts them beside
it, as `<name>.data`).

**App storage:** `App.Store["visits"] = App.Store.Get("visits", 0L) + 1;` keeps named values (text, numbers,
true/false, lists, records; 1 MB in all) per app, shared by its instances and kept in the same data
folder. The world's own scripts have a store too. Deleting the app deletes its store.

## Kubernetes

The **Kubernetes** extension (`objectworld.kubernetes`, on the official .NET client) watches a cluster;
it changes nothing in it.

- A world or app has at most one **Cluster**: a kubeconfig context (the file `KUBECONFIG` names, else
  the usual one), with a `title` and `color` shown in the window's title and as a band, so test and
  production don't look alike. It connects only in trusted worlds.
- **Resources** is a live table of one kind (pods, deployments, events, …) by namespace and label, for a
  data grid or chart. Secrets show key names only.
- **Pod logs** feed a log viewer (one pod or a whole deployment); **Resource details** give an object's
  YAML (secret values hidden) and events for bound text boxes.
- **Cluster health** turns problems (crash loops, image pulls, replicas, nodes, pending pods, warning
  events, Argo CD) into a colour and alerts; each rule is popup, list or off.
- **Port-forward** gives a service a `127.0.0.1` address for HTTP endpoints and browsers.
- Scripts query it: `await cluster.PodsAsync("demo")`, and likewise deployments, services, events and nodes.

`samples/k8s-dashboard.oworld.json` is a ready-made dashboard of whatever cluster `kubectl` is using,
with nothing to fill in: health and alerts, pods with logs and YAML, events and nodes.

`samples/kubernetes.oworld.json` puts these together for a made-up namespace `demo`; change the
Namespace box to yours. It needs the Kubernetes and Data grid extensions.

**Changing things.** A cluster is read-only until you turn `readOnly` off. Every change asks first
(with `confirmByName` you also type the cluster's title) and is recorded in `activity.log` in the data
folder. Scripts can restart, scale, delete and apply YAML files or folders (with a server-side dry run
and a line diff), and the **Secret form** writes secrets from masked boxes or the secret store. The
sample's pod grid offers **Delete pod**.

The built-in **Script runner** lists the PowerShell scripts of a folder, makes fields from their
parameters and runs one after showing the command, in a trusted world only; a **Log viewer** whose
`source` is the runner shows the output.

## Docker

The **Docker** extension (`objectworld.docker`) watches and handles the local Docker engine, talking to
its API directly over the named pipe, or at the address in `DOCKER_HOST` (`npipe://`, `unix://` or
`tcp://`; no contexts, TLS or SSH).

- **Docker**: the connection; one per world or app, read-only until you turn `readOnly` off.
- **Containers**: a live table of containers (with their Compose project), images or volumes, filtered
  by label.
- **Container logs** (for the log viewer) and **Container details** (ports, mounts, CPU and memory;
  environment values are hidden).
- **Docker health**: a container that exited with an error or keeps restarting pops up; an unhealthy one
  is listed.

Containers are started, stopped, restarted and removed from a grid row's menu through a short script;
each change is confirmed and written to the activity log. Nothing connects while the world isn't
trusted.

`samples/docker.oworld.json` puts these together; it needs the Docker and Data grid extensions. Type a
label such as `com.docker.compose.project=shop` in its box to see only those containers.

Its tests use a fake engine. One more, against the local engine, runs only with
`OBJECTWORLD_DOCKER_LIVE=1`: it creates and removes one `alpine:3` container named `ow-test-…`.

## GitHub Actions

The **GitHub Actions** extension (`objectworld.github`, on GitHub's REST API) shows which builds pass or
fail, and why.

- **GitHub**: the connection; its token is a secret, and it is read-only until you turn `readOnly` off.
  Public repositories work without a token, within GitHub's low limit.
- **Workflow runs**: a live table across the repositories you list, which alerts when a run fails on a
  watched branch, and asks less often when the rate limit gets low.
- **Jobs** (with their steps) and **Job log** (for the log viewer). Logs and artifact downloads need a
  token.

Runs are re-run or cancelled from a grid row's menu through a short script; each change is confirmed and
written to the activity log.

`samples/github.oworld.json` puts these together; type your repositories as `owner/name`. It needs the
GitHub Actions and Data grid extensions.

Its tests use a fake server on `127.0.0.1`, which `OBJECTWORLD_GITHUB_API` can name; no other address is
accepted there.

## Git repositories

The **Git** extension (`objectworld.git`) gives one view of the repositories under a folder, using your
installed `git` with your own credentials and settings.

- **Repositories**: branch, uncommitted files, ahead and behind, for every repository under `folder`.
- **Git history** and **Git changes**: a repository's commits, changed files and a file's diff.
- Fetch, and pull by fast-forward only, one at a time or all, from a short script. Pull is refused with
  uncommitted changes or diverged branches. Nothing commits, pushes, merges or throws work away.

It runs only in a trusted world, never asks for a password, and writes each fetch and pull to the
activity log. `samples/git.oworld.json` puts these together; type your folder's full path. It needs the
Git and Data grid extensions.

## SSH hosts

The **SSH hosts** extension (`objectworld.ssh`) watches Linux servers and runs your usual commands on
them, with your installed OpenSSH `ssh`, so your own config, keys and agent apply. ObjectWorld never
reads or stores keys or passwords.

- **SSH host**: a name from your SSH config, or `user@host`; read-only until you turn `readOnly` off.
- **Host status** (disks, memory and load, systemd services), **Host log** (for the log viewer) and
  **Host health** (alerts).
- **SSH command**: a saved command with fields, shown in full before it runs. Service restart too.

It connects only in a trusted world, nothing prompts, and an unknown host key is refused.
`samples/ssh.oworld.json` puts these together; type your host. It needs the SSH hosts and Data grid
extensions.

Its tests use a fake. `OBJECTWORLD_SSH` names another program to run instead of `ssh`.

## Observability

The **Observability** extension (`objectworld.observability`) watches, and changes nothing:

- **Prometheus query:** PromQL as a table (instant) or time series (range), with an optional threshold.
- **Prometheus alerts:** firing alerts in the alerts list.
- **Loki logs:** a LogQL query, followed into a log viewer.
- **RabbitMQ queues:** depth, consumers and rates, with a warning threshold per queue.

Each has an `address` and an optional `authSecret`, and connects only in trusted worlds.
`samples/observability.oworld.json` expects made-up services on `127.0.0.1` (ports 9090, 3100 and
15672); it needs the Observability, Charts and Data grid extensions and a secret `rabbitmq`.

## Dashboard sample

`samples/dashboard.oworld.json` shows Spec 17 together with made-up services: a grid with a bound
filter and colour rules, a status light and a button that follow the selected row, a time chart, a log
and alerts. It needs the Data grid and Charts extensions. Its rows come from two **Text table**
objects: a data source holding CSV text, for small fixed lists and for trying things out.

## Inputs sample

`samples/inputs.oworld.json` shows Spec 22 with made-up data and no server: a dropdown fed by a text
table, an autocomplete box of town names, and two source editors (SQL, where Ctrl+Enter runs the
Submitted behavior, and read-only YAML). It needs no extension.

## Mounts sample

`samples/mounts.oworld.json` shows Spec 42 (also under **Samples**, "Pictures of yours"): a world that asks for a folder "Pictures", which it
can do without. A File browser shows it, and two buttons count the pictures and remember a favourite. `--mount Pictures=<folder>` sets the folder.

## Music sample

`samples/music.oworld.json` shows Spec 43 (also under **Samples**, "Music"): one small app with a search box, a list of what was found, the Music
player and saved playlists, in about forty lines of script. The world opens by itself; the app asks for a folder with music when you launch it.
No music comes with it. It needs the Music extension, which comes with the app.

## Documents sample

`samples/files.oworld.json` shows Spec 41: a world with one file of each built-in type, a document, an editor and an image that show
files, and a Notes app that keeps its notes in the world's files (also under **Samples**, "World files").

`samples/documents.oworld.json` shows Spec 34 with made-up data: a Markdown note and a table of tasks, each in a
Document editor, and a label bound to the note. It needs no extension.

`samples/document-workspace.oworld.json` is a small document manager. Its **Documents** window makes (text, Markdown,
HTML, XML or table), opens and deletes documents; each open document is shown in a window of its own, made by copying a
hidden template window (`World.Clone`). Closing a window deletes it, and **Open** makes a new one. Documents are part of the world, which saves
itself a few seconds after each change, so there is no separate save step. **New** can also make a spreadsheet (it then needs the Spreadsheet extension, which comes with the app; documents need none).

`samples/charts.oworld.json` shows one chart of each kind (column, bar, line, area, stacked, pie, donut, scatter, bubble, histogram, gauge and stat) over made-up numbers kept in a Spreadsheet; it needs the Spreadsheet and Charts extensions.

`samples/data-page.oworld.json` (also under File → Open sample world) investigates a made-up shop: a Record explorer, grids for an order's lines, shipments and what happened on the way, and one bar to switch between a SQL Server and a PostgreSQL database. `samples/data-page.sql` makes the shop in either. It needs the SQL tools, SQL Server, PostgreSQL and Data grid extensions.

`samples/spreadsheet.oworld.json` is a made-up household budget: a Spreadsheet with a Plan and a Log sheet (formulas, formats, a name, a frozen header row), a grid view, a chart on a range of it, a label bound with `{sheet:Budget!Total}`, and a button that appends a made-up expense to the Log with `Sheets["Budget"]`. It needs the Spreadsheet and Charts extensions.

## Appearance

Every object on the canvas has `enabled` (greyed out and taking no input when false) and `tooltip`.
Labels, buttons and stat tiles have `color` and `background` (a colour name or `#RRGGBB`), and a
**Status light** shows a coloured light with a text. All of them can be bound, e.g.
`color` to `{Shop.restarts > 3 ? "red" : "green"}`.

## Bindings

A property can follow other objects without a script. In the inspector press **fx** (Bind…) next to it,
or call `label.Bind("text", "Pods of {Namespace.selected}")`.

| Bound to | Means |
|---|---|
| `{Namespace.selected}` | another object's property, keeping its type |
| `Pods of {Namespace.selected}` | text around `{…}` makes text (`{{` is a brace) |
| `{Orders.status}` | a column of a data source; also `{Orders.rowCount}`, `{Orders.sum("total")}` |
| `{Orders.sum("total") > 100 ? "red" : "green"}` | any C# expression, including shared code |

A map property (such as a query's `parameters`) can be bound entry by entry. Expressions only read: no
assignment, `++` or `await`. A bound property is read-only in the inspector until **Remove binding**.
A mistake shows under the property and in Diagnostics, and the last good value stays. Cycles are
refused, renaming an object renames it in bindings, and only names that are C# identifiers can be used.
Untrusted worlds apply no bindings; expression bindings that arrive by paste or app import are switched
off, like behaviors. Bindings never cross between a world and an app.

While you type a binding, a list under the box suggests what can go there: object names, then after a
`.` their properties (and, for a data source, its columns, `rowCount` and functions such as `sum`), and
after `row.` a grid's columns. It opens on `{`, `.` or Ctrl+Space; Tab or Enter takes the highlighted
entry and Escape closes it. A source that hasn't run has no columns to offer yet.

## Live data

A data source may push results as they happen instead of on an interval. Its `state` is **connecting**,
**live**, **stale** (connection lost, the last result still shown) or **failed**, with the reason in
`problem`; it reconnects by itself. Extensions get this from `LiveDataSourceRuntime` (SDK 1.8).

A pod log follows the pod's default container unless `container` names another. When the pod has
several, the log viewer showing it lists them (init containers marked); a log source offers such a
list by implementing `ILogChoices` (SDK 1.9).

## Data grid

In interact mode the grid has a filter box and a filter per column (`=text` whole cell, `!text` leaves
out). `colorRules` tints rows (`status = Failed -> red`). The selected row is `row`, so other objects can
be bound to it (`{Pods.row.name}`); it stays selected, by `keyColumn`, when the data changes.
`rowActions` (e.g. `Logs, Restart`) adds buttons and a right-click menu that run **RowAction** with the row.

## Alerts, pop-ups and questions

An **Alerts list** (in **Data views**) shows the current problems, the most severe first. Scripts use:

- `Alerts.Raise(AlertSeverity.Critical, "Shop is down", "no replicas", key: "shop")` and
  `Alerts.Clear("shop")`: one alert per key, until it is resolved. A new critical one shows a message in
  the corner and a Windows notification, also when ObjectWorld is minimized, without sound.
- `Notify("The export finished")`: the same message and notification, without an alert.
- `await Confirm("Restart the shop?")`: a yes/no question; waiting doesn't count against the
  behavior's time.

Clicking an alert raises `AlertSelected` with the alert as `Event.Data`. Each world and each running
app has its own alerts, which are not saved.

## Log viewer

**Log viewer** (`logview`, Data group) shows a source's log (such as a pod's) or the lines scripts
append: `World.Find<LogViewObject>("Activity").Append("12:01 ERROR timed out")`. It searches,
highlights, colours by level, follows, pauses, wraps and copies, and keeps the last 10,000 lines.

## Scripting rules

- Behavior source is C# statements with globals `World`, `Self`, `Event` (slot, source ID, UTC
  timestamp, text for Changed, chain depth), `Print` (writes to Diagnostics) and `CancellationToken`.
- Script code runs on one background script thread, never the UI thread. Handle writes are marshaled
  to the UI thread and applied as ordinary runtime commands. Only one piece of script code runs at a
  time, but an `await` (a query, an HTTP call, `Task.Delay`) lets other behaviors run in the
  meantime. Code that *blocks* instead of awaiting (`Thread.Sleep`, `.Result`, a busy loop) still
  holds up every other script.
- **Scripts are not transactional.** Each write is atomic, but changes made before an exception or
  cancellation stay applied.
- Exceptions are logged with object and slot. A slot is disabled after 3 consecutive failures, or
  immediately if its stored source no longer compiles.
- Behaviors that trigger each other (e.g. two keystroke text boxes updating each other on Changed) are stopped
  after 8 hops with a diagnostic. The script queue holds at most 256 items. Clock ticks are coalesced
  and a clock's Tick behavior never overlaps itself.
- A behavior's `CancellationToken` is signalled after 5 s. This is a cooperative request, **not a hard
  timeout**: a script that ignores it, or blocks forever, keeps running and can require ending the
  process. If that happens when a world closes, the status bar recommends a restart.

## Manual smoke checks

Automated headless tests cover drag, selection, mode routing and the counter example through the
production dispatcher.

`scripts/uia-check-controls.ps1` checks the Spec 2 controls in the real app through Windows UI
Automation, without keystrokes. It starts the app with a scratch library and settings file in a
folder you give under `%TEMP%`, creates every control from the ribbon, operates them in interact
mode, closes the window and checks the saved world:

```
powershell.exe -NoProfile -File scripts\uia-check-controls.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Work %TEMP%\ow-uia
```

`scripts/uia-check-run-mode.ps1` checks run mode the same way: it starts the app with
`--run <copy of the counter sample>`, checks that the editor is hidden and the world is untrusted,
trusts it, clicks Increment twice, and checks that the world file was never written. A second
start with `--run "Counter sample" --locked` checks that the menu offers no way into the editor:

```
powershell.exe -NoProfile -File scripts\uia-check-run-mode.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\counter.oworld.json -Work %TEMP%\ow-uia-run
```

`scripts/uia-check-explorer.ps1` checks the collapsible explorer (Spec 6): it creates a group box
with a check box inside, collapses and expands its row and the Screen heading through the chevron
buttons, uses Collapse all and Expand all, and checks that the state went to the scratch settings file:

```
powershell.exe -NoProfile -File scripts\uia-check-explorer.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Work %TEMP%\ow-uia-explorer
```

`scripts/uia-check-files.ps1` checks the Photo folder sample (Spec 7). Everything is under the
`%TEMP%` folder you give: library, settings, a copy of the files extension (trusted by folder, so
nothing asks for approval) and a fake profile whose `Pictures` holds two test images. The app is
started with `USERPROFILE` pointing there, so the sample never lists your own pictures. It opens
the sample from the File menu, selects a file in Interact mode, checks that the image shows it,
and checks that the test images were not changed:

```
powershell.exe -NoProfile -File scripts\uia-check-files.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Extension extensions\ObjectWorld.Extensions.Files\bin\Debug\net10.0 -Work %TEMP%\ow-uia-files
```

`scripts/uia-check-help.ps1` checks the help pane (Spec 5): it opens Help > Help topics through the
menu's UIA patterns (the F1 command), searches by setting the search box's value, opens a hit,
follows a `help:` link, goes Back, and checks that the open pane went to the scratch settings file:

```
powershell.exe -NoProfile -File scripts\uia-check-help.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Work %TEMP%\ow-uia-help
```

`scripts/uia-check-intellisense.ps1` checks completion in the workspace editor (Spec 4): the code
editor is an Edit control whose ValuePattern sets the text and whose ExpandCollapsePattern opens the
completion list at the caret (as Ctrl+Space does). The script sets `World.`, expands, checks the
list's items and collapses it:

```
powershell.exe -NoProfile -File scripts\uia-check-intellisense.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Work %TEMP%\ow-uia-intellisense
```

`scripts/uia-check-full-screen.ps1` checks full screen (Spec 8): it copies the counter sample with
`desktopSize = stretch`, starts it with `--run <file> --fullscreen`, checks that the window covers
its monitor and the desktop (named "Desktop" for UI Automation) has the monitor's size, then invokes
☰ → Full screen on the hidden run bar and checks the window and desktop are restored. It always
closes the app, which also leaves full screen:

```
powershell.exe -NoProfile -File scripts\uia-check-full-screen.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\counter.oworld.json -Work %TEMP%\ow-uia-fullscreen
```

`scripts/uia-check-docking.ps1` checks docking (Spec 9): it runs a copy of the App layout sample
(untrusted), checks through the automation bounds that the status bar is docked at the bottom of the
desktop across its width and the navigation at its left, maximizes the window and checks again:

```
powershell.exe -NoProfile -File scripts\uia-check-docking.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\app-layout.oworld.json -Work %TEMP%\ow-uia-docking
```

`scripts/uia-check-window.ps1` checks Window objects (Spec 10): it runs a copy of the Desktop sample,
minimizes the Notes window with its title-bar button, restores it from its desktop icon, maximizes
and restores it through its ValuePattern, and checks the Clock window starts as an icon:

```
powershell.exe -NoProfile -File scripts\uia-check-window.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\desktop.oworld.json -Work %TEMP%\ow-uia-window
```

`scripts/uia-check-browser.ps1` checks the Browser (Spec 11): it serves three pages from an
`HttpListener` on `127.0.0.1`, runs a copy of the Docs browser sample whose bookmarks point at them
(trusted, with `--browser-data` under the work folder), checks the start page and the status line,
navigates by setting the address bar's ValuePattern, goes Back and picks a bookmark. Only loopback
pages are visited:

```
powershell.exe -NoProfile -File scripts\uia-check-browser.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Extension extensions\ObjectWorld.Extensions.Browser\bin\Debug\net10.0 -Sample samples\docs-browser.oworld.json -Work %TEMP%\ow-uia-browser
```

`scripts/uia-check-music.ps1` checks the Music sample (Spec 43) with generated tones and volume 0: the app asks for its folder, and then it searches,
plays, pauses, goes on, stops and closes. It opens the sound device, and sends it silence:

```
powershell.exe -NoProfile -File scripts\uia-check-music.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Extension extensions\ObjectWorld.Extensions.Music\bin\Debug\net10.0 -Sample samples\music.oworld.json -Work %TEMP%\ow-uia-music
```

Check these by hand on a real window:

1. Create a Panel, select it, and create a Label: the label appears inside the panel.
2. Drag the label: it moves smoothly, its x/y values update live in the inspector, and it is clipped
   to the panel.
3. Drag the resize handle: width and height update and do not go below 8.
4. Type `-5` into width and press Enter: an inline error appears and the size is unchanged.
5. Run the counter example, switch to Interact mode, and click: the label counts up.
6. Edit the Click behavior to `+= 10` and Apply: the next click adds 10. Enter `counter.Value++ ++;` and
   Apply: errors appear, and clicking still uses the previous behavior.
7. Add a Clock: it ticks every second. Turn on Safe mode: it stops, and button clicks do nothing.
8. Run `while (true) { CancellationToken.ThrowIfCancellationRequested(); await Task.Delay(100); }`.
   The UI stays responsive, the status shows Running, and Cancel stops it.
9. Bring to front / Send to back reorders overlapping objects. New world clears everything.
10. Open the counter sample, click a few times, and close the app. Reopen it: the same world opens,
    trusted, with the saved value, and clicks continue from it.
11. Edit any object, then close the window: no prompt, and the edit is there next time.
12. Import a text file renamed to `.oworld.json`: an error explains why, and the current world stays
    open.

## Run mode

Run mode ([docs/archive/spec-0003-00-run-mode.md](docs/archive/spec-0003-00-run-mode.md)) shows only the world, in interact
mode, for using it rather than editing it.

- **View → Run mode** (F5) switches the open world into run mode; **Esc** or **F5** returns to the
  editor. This is a view change: the same world, undo history and trust, and your selection comes
  back.
- A thin bar shows the world's title, its trust state with **Trust**, **Reload** (⟳) and **☰**:
  Open…, Safe mode, Secrets…, Messages, Edit this world and Exit. The menu, ribbons, panes and
  status bar are hidden.
- Warnings and errors (a failed query, a missing secret) appear as small toasts in the bottom-right
  corner that fade after a few seconds, and stay listed under ☰ → Messages.
- **Nothing is saved while running.** Changes, by scripts or typed into controls, stay in memory.
  Back in the editor they are saved like any other change. **Reload** (⟳) drops them and reads the
  world again. It stays trusted unless its behavior code changed in the meantime.
- **File → Run world…** imports a world file (untrusted) and opens it in run mode.
- **Sizing:** the world's `runScale` (in the inspector with nothing selected) sets how the desktop
  fits the window: `none` (actual size, centered, scroll bars when smaller), `fit` (scaled to fit,
  centered, at most 200%) or `fill-width` (scaled to the window's width, scrolls down). Scaling is
  visual only. Run mode remembers the window size per world in your settings file.
- **From the command line:** `ObjectWorld.Desktop --run <world>` starts in run mode. `<world>` is
  the title or ID of a world in your library, or a world file, which is imported first, untrusted.
  - `--trust` trusts it. Use it only for your own worlds; it is ignored without `--run`.
  - `--locked` hides *Edit this world* and *Open…* and turns Esc/F5 off. This is not a security
    feature: it only keeps a casual user in the world.
  - `--fullscreen` starts in full screen (Spec 8); it is ignored without `--run`.
  - An unknown world starts the editor as usual, with the error in the status bar.

## Full screen

Full screen ([docs/archive/spec-0008-00-full-screen.md](docs/archive/spec-0008-00-full-screen.md)):

- **View → Full screen** (F11), or ☰ → Full screen in run mode, gives the monitor the window is on
  to the app. F11 again returns to the normal or maximized window you had; the saved window size and
  position are never the full screen bounds.
- In the editor the menu, ribbons, panes and status bar stay; only the title bar and taskbar go. In
  run mode only the desktop and the thin run bar show. Full screen never changes the shell mode,
  canvas mode or selection.
- Run mode remembers per world whether it was last left in full screen, with its window size; the
  editor remembers its own full screen state once.
- **Full screen run mode:** the thin bar hides. Rest the pointer at the top edge of the screen (or
  press Alt to open ☰) to bring it back; it hides again a second after the pointer leaves it.
  **Esc** leaves full screen first, a second Esc leaves run mode. With `--locked`, Esc and F11 do
  nothing; ☰ → Exit and closing the window still work.
- **A stretching desktop:** set the world's `desktopSize` to `stretch` and the desktop fills the
  canvas, in the editor and in run mode, but never less than the desktop's `minWidth` × `minHeight`
  (800 × 600; below that the canvas scrolls). The desktop's `width` and `height` become the
  "Designed size", used again with `fixed`; resizing never changes the world. `runScale` doesn't
  apply. Scripts read the size as `World.Desktop.ActualWidth` and `ActualHeight`, and the desktop's
  **Resized** slot fires (in interact mode) 150 ms after the size settles, with `Event.Data` =
  `{ width, height }`. Objects keep their `x`/`y`; dock them (Spec 9) to follow the edges.

## Docking

Docking ([docs/archive/spec-0009-00-docking.md](docs/archive/spec-0009-00-docking.md)) lets layouts follow the size of their
container instead of fixed `x`/`y` positions:

- Every visual object has `dock` (in the inspector's Layout section): `none` (placed by `x`/`y`, the
  default), `left`, `right`, `top`, `bottom`, `fill` or `center`, and a `margin` kept around it
  while docked. Containers (the desktop, Panel, Group box, Tabs) have `padding`.
- Docked objects are laid out in child order (the explorer's order), like a dock panel: `left` and
  `right` take their own width from that side of what's left, `top` and `bottom` their own height,
  `fill` takes the rest, and `center` keeps its size in the middle. Each Tabs page docks on its own;
  scrolling containers dock against the visible area. With the desktop's `desktopSize = stretch`
  (Spec 8) docked objects follow the window.
- Docking never writes `x`, `y`, `width` or `height`, so resizing never makes the world dirty.
  Setting `dock` back to `none` copies where the object was shown into its geometry, in one undo
  step.
- **Design mode:** the inspector shows `dock` as a cross of buttons (top, left, fill, right, bottom,
  with Center and None beside it), and right-clicking an object offers **Dock** too. A docked object
  can't be dragged (the status bar says why; reorder it in the explorer instead). Only its free edge
  has a resize handle: the right edge of a `left` object, the top edge of a `bottom` one; `center`
  resizes from the corner symmetrically, `fill` has none. An object docked after a `fill` gets no
  room, and the inspector says so.
- **Scripts:** every visual handle has `Dock`, `Margin` and the read-only `ActualX`, `ActualY`,
  `ActualWidth` and `ActualHeight` (where it is shown, after docking). Panel, Group box and Tabs
  handles (`ContainerObject`) and `World.Desktop` have `Padding`. Inside `obj.Dock = "…"` the editor
  offers the dock values, as it does for `DesktopSize` and `RunScale`.
- **Sample:** `samples/app-layout.oworld.json` ("App layout") has a stretching desktop with a header
  docked top, a status bar docked bottom, a navigation radio group docked left and a content panel
  filling the rest (built-in types only, so a panel stands in for a data grid). Once trusted, its
  desktop's Resized behavior shows the size in the status bar.

## Windows

The **Window** container ([docs/archive/spec-0010-00-window-container.md](docs/archive/spec-0010-00-window-container.md),
ribbon Controls → Window) has a title bar with its icon, title and minimize, maximize and close
buttons (each only when its `canMinimize`, `canMaximize`, `canClose` is true), above a client area
for its children, which can be docked in it. The frontmost window shown is active and has an accent
title bar.

- Properties: `title`, `icon`/`iconPath`, `windowState` (`normal`, `minimized`, `maximized`; saved),
  `canMove`, `canResize`, `closeAction` (`hide` or `delete`), `visible`, `minWidth`/`minHeight`,
  `iconX`/`iconY` (the desktop icon's place), `padding` and `scroll`.
- Slots: `StateChanged`, `Closing`, `Closed`, `Moved`, `Resized`.
- Scripts: `WindowObject` with `Title`, `WindowState`, `Visible`, `Minimize()`, `Maximize()`,
  `Restore()` (a minimized window returns to the state it had), `Close()`, `Show()`,
  `BringToFront()` and `IsActive`.
- **Interact and run mode:** drag the title bar to move a window (its title bar always stays at
  least 40px reachable), drag an edge or corner to resize it down to its minimum size, and click
  anywhere in it to bring it to the front. Double-click the title bar to maximize or restore it.
  A move or resize changes the world once, on release (one undo step in the editor, kept in memory
  only in run mode), and raises `Moved` or `Resized`. A docked window can't be moved or resized.
  In design mode a window is selected, dragged and resized like any other container.
- **Minimize** shows the window as a desktop icon (its icon and title) at `iconX`/`iconY`, or in the
  next free 80 × 90 slot along the container's left edge. Double-click the icon to restore the window
  to the state it had; drag it to place it (stored in `iconX`/`iconY`, in design mode too).
  **Maximize** fills the container's client area (minus its padding) above every sibling and
  follows its size; restore returns to the stored bounds. **Close** first raises `Closing`, where a
  behavior can set `Event.Cancel = true`; then the window is hidden (`visible = false`; dimmed in
  design mode) or deleted, and `Closed` is raised.

Keyboard in interact and run mode: Ctrl+F4 closes the active window, Alt+Space opens its window
menu and Ctrl+Tab cycles windows of one container. For UI Automation a window is a `Window` element
named after its title whose ValuePattern reads and sets its state (`normal`, `minimized`,
`maximized`, `closed`); its title-bar buttons and its desktop icon are invokable buttons.

- **Sample:** `samples/desktop.oworld.json` ("Desktop") has a stretching desktop with three windows:
  notes, orders and a clock saved minimized as a desktop icon. Help: **Windows and desktop icons**.

## Apps

An **app** is a small, self-contained world stored inside a world. You design it once; every launch
opens a new **instance** in a window of its own, and the same app can run several times at once.

- **Make one:** **Apps → + App** adds the app and an **App launcher** icon for it on the desktop.
- **Edit it:** **Edit app…** in the inspector, or a double-click on the app in the explorer, opens
  the **app editor** in place of the world, with a breadcrumb (**World › App**), **Back to world**
  and a window frame at the instance window's size. The canvas, explorer, inspector, ribbon,
  workspace and behaviors all work on the app, which has its own undo history. **F5** runs just the
  app and discards what the run changed. Saving the world saves its apps.
- **Launch it:** double-click the launcher in interact or run mode, use the inspector's **Launch**,
  or call `World.Find<AppObject>("Notes").Launch()` from a script. The window opens on the desktop
  or in the app's `launchTarget`.
- **Islands:** every instance is a separate world, with its own objects, scripts and data. It can't
  reach the world around it or other instances, and the world can only launch, count and close it.
  In its scripts the `App` global is the instance and its window (`App.Title`, `App.Close()`,
  `App.Minimize()`, `App.Maximize()`). It reads the same secrets. Its problems are listed under the
  window's ⋯ menu.
- **Lifetime and limits:** instances aren't saved, and closing the world closes them. At most
  `maxInstances` copies of an app (default 8) and 32 instances in all can run. After you edit an
  app, the editor offers to restart instances still running the older version.
- **Trust:** trusting a world trusts its apps. In an untrusted world or in safe mode an app still
  opens, with its behaviors off and a banner saying so.
- **Sample:** **File → Open sample world → Mini apps** (`samples/mini-apps.oworld.json`) has a
  Counter and a Stopwatch app. Help: **Apps**.

`scripts/uia-check-apps.ps1` checks apps in the real app: two Counter instances count on their own,
and closing one leaves the other running:

```
powershell.exe -NoProfile -File scripts\uia-check-apps.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\mini-apps.oworld.json -Work %TEMP%\ow-uia-apps
```

## The world library

All worlds live in one library folder, `Documents\ObjectWorld`
([docs/archive/spec-0001-01-world-library.md](docs/archive/spec-0001-01-world-library.md)). You never choose where to save.

- **New world** (Ctrl+N) creates "Untitled world" in the library. Rename it with **File → Rename
  world…**, or with the Title in the inspector when nothing is selected. An untitled world you leave
  empty is discarded when you move on.
- **Saving is automatic:**
  - a world saves itself 3 seconds after your last change, and whenever you switch worlds or close
    the app; **Ctrl+S** saves right away;
  - the status bar shows Saved / Saving… / Not saved;
  - there are no unsaved-changes prompts.
- **History:** up to 10 earlier versions per world, kept at least 5 minutes apart. Get one back with
  **File → Restore an earlier version…**.
- **Open world…** (Ctrl+O) lists your worlds, most recently opened first, with search.
  - Open, Rename, Duplicate, Export and Delete are available from the list.
  - **Delete** moves a world to the **Trash** tab, where you can restore it, delete it permanently or
    empty the trash.
- **File → Recent worlds** lists the last 10.
- **Import world…** copies a `.oworld.json` file into the library. **Export world…** writes a copy out.
  Loose files are never opened directly.
- **Trust is remembered per world:**
  - worlds you create, duplicate or open as samples are trusted;
  - imported worlds start untrusted until you trust them once;
  - if a world's behavior code is changed outside ObjectWorld, it becomes untrusted again.
- **Samples:** **File → Open sample world** opens the library's copy of a sample. A fresh copy is only
  made if you renamed yours.
- **Files:** each world is a versioned JSON file, `Worlds\<world id>.oworld.json`, holding every
  object's ID, type, name, hierarchy, properties, references and behavior source, plus the workspace
  text. No compiled code, UI state or timers are stored.
  - Saves are atomic: a temporary file is flushed and then swapped in.
  - Opening never runs code.
  - Unknown types and properties from newer builds are kept, read-only, and saved back unchanged.

## Known limitations

- Each distinct compiled source loads a small assembly that is not unloaded until the process exits.
- Two ObjectWorld windows on the same library at once are not coordinated; the last save wins.
- The inspector edits built-in schema properties and behaviors. References are read-only there:
  set them from the workspace.
- Objects can't be dragged from one container into another yet.
- No undo, completion or syntax highlighting.

## Taskbar

Set the world's **Taskbar** setting (select nothing; it is in the inspector with the other world settings) to
show a bar along the bottom of the desktop in interact and run mode, with a dimmed placeholder in design mode.
It lists every open window (app instances and the world's own Windows) in the order they opened, with icon and
title; the active one is highlighted. Click a button to bring the window to front, minimize it if it is already
active, or restore it if minimized; right-click for Restore, Minimize, Maximize and Close. With the bar on,
minimized windows live on the bar and make no desktop icon. Buttons shrink to a minimum width, then the bar
scrolls. The bar takes its height from the desktop, so docked objects stay above it. The clock is at the right.

The **Mini apps** sample has the taskbar on, and the help topic is *The taskbar* (`shell/taskbar`). Check it in the real
app with `powershell.exe -NoProfile -File scripts\uia-check-taskbar.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\mini-apps.oworld.json -Work %TEMP%\ow-uia-taskbar`.

## Sharing apps

Select an app and choose **Save to library** in the inspector to write it to the `Apps` folder of your world
library (`Notes.oapp.json`-style files, one per app, the latest version). Saving again raises the version.
**World → App library…** lists the apps: **Insert into this world** adds a copy with a launcher (one undo step),
**Import…** and **Export…** move app files in and out. A world always holds its own copy. When the library has a
newer version, the app's inspector shows **Update to version N**; updating replaces the app's contents, keeps the
launchers and window settings, asks first if the copy was edited, and can be undone.

The world's shared code files are copied into the saved app (unless it has its own), so it works elsewhere with its
own copy. An app from your own library keeps its behaviors on (they run if the world is trusted); an app imported
from a file arrives with them off. Only secret names travel; inserting lists the ones the world lacks, creates the
queues the app's code names, and names any extension that is missing. Help topic: *Sharing apps* (`shell/app-library`).

Check the app library in the real app with
`powershell.exe -NoProfile -File scripts\uia-check-app-library.ps1 -Exe src\ObjectWorld.Desktop\bin\Debug\net10.0\ObjectWorld.Desktop.exe -Sample samples\mini-apps.oworld.json -Work %TEMP%\ow-uia-applib`.

## License

ObjectWorld is free software, released under the [GNU General Public License, version 3](LICENSE). You can use, study, change and share it, and anything you distribute that is based on it must be released under the same license, with its source.

The third-party material it includes keeps its own licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
