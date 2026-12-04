# Ribbons: favorites bar and tool groups

**Status:** implemented 2026-12-04 (decisions in §9). Replaced the two-row toolbar.

Implemented in:

- `ShellCommand`, `RibbonGroups` and `RibbonViewModel`, in `Desktop/ViewModels/RibbonViewModel.cs`;
- `RibbonView`;
- `UserSettingsStore` (Hosting);
- host commands in `MainWindow.BuildHostCommands`.

Tests are in `Desktop.Tests/RibbonTests` and `Hosting.Tests/UserSettingsStoreTests`.
**Builds on:** [architecture.md](architecture.md) (shell, host UI) and [extensibility-spec.md](extensibility-spec.md).

## 1. Problem

The toolbar is one flat `WrapPanel` of every action and every creatable type, in creation order:

```
New  Open…  Save | Interact mode  Safe mode | + Button  + Clock  + Data grid  + Label  + Note  + Panel
+ Text box  + Counter  + HTTP endpoint  + HTTP request  + PostgreSQL connection  + PostgreSQL query
+ Redis command  + Redis connection  + SQL Server connection  + SQL Server query | Bring to front …
```

With five extensions loaded it is 21 buttons in two rows. It grows with every extension, related
things aren't together (a connection and its query are far apart), and it wraps differently with the
window width, so nothing has a fixed place.

## 2. Goals

- **Two ribbons** below the menu bar:
  - **Top: favorites.** A short row of the tools you use most, chosen by you.
  - **Bottom: tool groups.** A fixed row of dropdown buttons, one per logical group. Every tool lives
    in exactly one group.
- **Grouping is automatic for new types.** An extension's types land in a sensible dropdown without
  host changes.
- **Favorites are personal.** They are per user, not stored in world files, and survive restarts.
- **One command model** feeds the ribbons, the menus and favorites, so a tool is defined once.

Non-goals for this version:

- Icons. Labels only; icons can come later through the same command model.
- Customizing the bottom ribbon (reordering or renaming groups).
- Keyboard-shortcut editing.
- Extensions adding whole new groups or ribbon tabs. They contribute types and commands, which
  land in groups by category (§5).

## 3. Layout

```
┌──────────────────────────────────────────────────────────────────────────────────────┐
│ File  View  Tools  Help                                                  (menu bar)  │
├──────────────────────────────────────────────────────────────────────────────────────┤
│ ★ New  Open…  Save │ Interact │ Safe mode │ + Panel  + Label  + Button  + Text box  …  Delete  » │
├──────────────────────────────────────────────────────────────────────────────────────┤
│ World ▾  Mode ▾  Controls ▾  Time & logic ▾  Data views ▾  Connections ▾  Queries ▾  Arrange ▾  Panels ▾  Tools ▾ │
└──────────────────────────────────────────────────────────────────────────────────────┘
```

- **Single row each, no wrapping.**
  - When favorites don't fit, the rest go into a trailing **»** overflow dropdown.
  - The groups row scrolls horizontally if the window is very narrow.
- **Favorites ribbon.**
  - Toggles (Interact, Safe mode) show their state: pressed when on.
  - Commands that can't run right now are disabled, not hidden. Examples are Delete with nothing
    selected, and Trust when the world is already trusted.
- **Group dropdowns.**
  - Each opens a menu of items with a description as a tooltip.
  - Every item has a **☆/★** at its right edge to add it to favorites or remove it.
  - Toggle items show a check mark.
- **Right-click** any favorite for *Remove from favorites*, *Move left* and *Move right*.
- **Empty favorites:** if you remove them all, the top ribbon shows a gray hint ("Star a tool in the
  menus below to pin it here") rather than collapsing. That keeps the layout stable.

## 4. Groups (bottom ribbon)

| Group | Contents today | Rule |
|---|---|---|
| **World** | New, Open…, Open in safe mode…, Open sample world, Save, Save as…, Open backup, Open recovery file | Host |
| **Mode** | Interact mode (toggle), Safe mode (toggle), Trust this world | Host |
| **Controls** | + Panel, + Label, + Button, + Text box, + Note | Category *Controls* |
| **Time & logic** | + Clock, + Counter | Category *Logic* |
| **Data views** | + Data grid (later: charts, forms) | Visual types in category *Data* |
| **Connections** | + SQL Server connection, + PostgreSQL connection, + Redis connection, + HTTP endpoint | Capability `connection` |
| **Queries** | + SQL Server query, + PostgreSQL query, + Redis command, + HTTP request | Capability `data-source` (nonvisual) |
| **Arrange** | Bring to front, Send to back, Delete | Host (selection) |
| **Panels** | SQL schema, … (same as View menu) | Extension panels |
| **Tools** | Secrets…, Test all SQL connections, … | Host and extension commands |

Rules for types, applied in order (first match wins):

1. **Queries:** nonvisual types with the `data-source` capability (`DataSources.Capability`). These
   produce data for a grid.
2. **Connections:** types with the new `connection` capability (`DataSources.ConnectionCapability`).
   These are what queries run against. The SQL connections, the Redis connection and the HTTP
   endpoint declare it.
3. **By category:**
   - *Controls* goes to **Controls** and *Logic* to **Time & logic**. The built-ins get these
     categories, which they lack today.
   - Visual types in *Data* go to **Data views**.
   - Any other category (e.g. *Test* or *Files* from an extension) gets its own group, named after
     the category. These groups follow **Queries**, alphabetically.
4. **Other:** types without a category. This is the last type group, shown only when non-empty.

Within a group, items are sorted alphabetically by label. Empty groups are hidden, e.g. Panels when
no extension contributes one.

The menu bar stays as it is: File, View (panels), Tools and Help.

## 5. Command model

The host defines a `ShellCommand`:

| Field | Meaning |
|---|---|
| `Id` | Stable string, used for favorites |
| `Label`, `Description` | Shown in the ribbon and in tooltips |
| `Group` | Which dropdown it appears in |
| `Execute` | What it does |
| `CanExecute` | Re-evaluated on selection, mode, trust or world changes |
| `IsToggle`, `IsChecked` | For Interact, Safe mode and panels |

Command IDs:

- Host actions are `world.new`, `world.open`, `mode.interact`, `arrange.delete` and so on.
- Creating a type is `create:{typeKey}`, e.g. `create:mssql.query`.
- An extension panel is `panel:{extensionId}/{panelId}`, and an extension command is
  `tool:{extensionId}/{commandId}`.

A `RibbonViewModel` builds the list from host actions (supplied by the window), the world's types
(user-creatable, never placeholders) and `HostToolsViewModel` (panels and commands). It is rebuilt
when the world is replaced.

No new SDK API is needed. The only addition is the `connection` capability string, which any type
can declare.

## 6. Favorites

- **Personal only.** Favorites are never stored in or suggested by world files.
- **Storage:** `%LOCALAPPDATA%\ObjectWorld\settings.json`, next to the extension approvals, as
  `{"favorites": ["world.new", "world.open", …]}`. The list is in order and written on every change.
  A corrupt file is replaced by the defaults, with a diagnostics warning.
- **Defaults on first run:**
  - New, Open…, Save;
  - Interact mode, Safe mode;
  - the basic set of built-in tools: + Panel, + Label, + Button, + Text box, + Note, + Clock,
    + Counter;
  - Delete.

  Any of them can be unpinned.
- **Unavailable favorites are kept but hidden.** If an extension isn't loaded this session, its
  favorites stay in the file and reappear when it loads, matching how missing extensions never
  destroy data.
- **Duplicates are ignored.** No limit on the number; overflow handles long lists.

## 7. Behavior details

- **Creating from a dropdown** works like today's palette buttons. Visual objects go into the
  selected panel or onto the desktop at a cascading position. Nonvisual objects go under the world
  root and are selected so the inspector shows them.
- **Keyboard.** The existing shortcuts stay: Ctrl+N, Ctrl+O, Ctrl+S, Ctrl+Shift+S and Delete.
  Dropdowns open with Enter or Space when focused. Alt access keys stay on the menu bar.
- **Theming.** Both ribbons use the app theme. The canvas remains light.
- **Safe mode and trust.** Commands are never hidden for trust reasons.

## 8. Implementation plan

1. **The connection capability** on the SQL connections, the Redis connection and the HTTP
   endpoint, plus the built-in categories.
2. **`UserSettingsStore`** (Hosting, next to `ExtensionApprovalStore`). Tests cover defaults, order,
   corrupt files and unknown IDs being kept.
3. **`ShellCommand` and `RibbonViewModel`** (Desktop/ViewModels). Tests cover grouping, ordering,
   placeholders, unknown categories, favorites and the CanExecute refresh.
4. **`RibbonView`**, replacing `BuildToolbar`. It has a favorites row with overflow and a groups row
   of dropdown buttons. Headless tests: starring adds a favorite, a favorite runs its command,
   toggles reflect state, Delete is disabled without a selection, and narrow widths overflow.
5. **Docs**, checked in the running app.

## 9. Decisions (2026-12-04)

1. **Groups:** all connections go in one group and all queries in another (§4), rather than grouping
   by technology.
2. **Default favorites** include the basic built-in tools; the user can unpin them.
3. **The menu bar stays.**
4. **Favorites are personal only.**
