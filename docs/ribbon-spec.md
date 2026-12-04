# Ribbons: favorites bar and tool groups

**Status:** draft for review (2026-12-04). Replaces the current two-row toolbar.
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
│ ★  New  Open…  Save │ ⏵ Interact │ Safe mode │ + Button  + Data grid  + SQL Server query  … »│  favorites
├──────────────────────────────────────────────────────────────────────────────────────┤
│ World ▾  Mode ▾  Controls ▾  Data views ▾  Databases ▾  Web ▾  Arrange ▾  Panels ▾  Tools ▾ │  groups
└──────────────────────────────────────────────────────────────────────────────────────┘
```

- **Single row each, no wrapping.**
  - When favorites don't fit, the rest go into a trailing **»** overflow dropdown.
  - The groups row scrolls horizontally if the window is very narrow.
- **Favorites ribbon.**
  - Toggles (Interact, Safe mode) show their state: pressed when on.
  - Commands that can't run right now are disabled, not hidden: Delete with nothing selected, or
    Arrange with no visual selection.
- **Group dropdowns.**
  - Each opens a menu: item label, optional description as tooltip, and a **☆/★** at the right
    edge to add or remove it from favorites.
  - Long groups use section headers. Databases, for example, is split per connector (§4).
- **Right-click** any favorite for *Remove from favorites*, *Move left* and *Move right*.
- **Empty favorites:** if you remove them all, the top ribbon shows a gray hint ("Star a tool in the
  menus below to pin it here") rather than collapsing. That keeps the layout stable.

## 4. Groups (bottom ribbon)

Proposed groups and their contents with today's built-ins and extensions:

| Group | Contents | Source |
|---|---|---|
| **World** | New, Open…, Open in safe mode…, Open sample world, Save, Save as…, Open backup, Open recovery file | Host |
| **Mode** | Interact mode (toggle), Safe mode (toggle), Trust this world | Host |
| **Controls** | + Panel, + Label, + Button, + Text box, + Note | Built-in types, category *Controls* |
| **Time & logic** | + Clock, + Counter | Built-in types, category *Logic* |
| **Data views** | + Data grid (later: charts, forms) | Visual types, category *Data* |
| **Databases** | **SQL Server:** + connection, + query · **PostgreSQL:** + connection, + query · **Redis:** + connection, + command | Nonvisual types, category *Data* |
| **Web** | **HTTP:** + endpoint, + request | Category *Web* |
| **Arrange** | Bring to front, Send to back, Delete | Host (selection) |
| **Panels** | SQL schema, … (same as View menu) | Extension panels |
| **Tools** | Secrets…, Test all SQL connections, … | Host and extension commands |

Rules:

- **Type groups come from `ObjectTypeDefinition.Category`.**
  - The built-ins get categories they lack today: Panel, Label, Button, Text box and Note become
    *Controls*; Clock and Counter become *Logic*.
  - A category is split by kind: visual types go to a "views" group and nonvisual types to a
    "sources" group, when both exist. That is how *Data* becomes **Data views** and **Databases**.
  - A category with only one kind keeps its plain name (*Web*).
- **Known categories have a fixed order and display name** (table above). Unknown categories from
  extensions, e.g. *Test* or *Files*, appear after **Web**, alphabetically, named after the category.
- **Types without a category** go to **Other**, the last type group, shown only when non-empty.
- **Sections within a group** come from a new optional `ObjectTypeDefinition.Family`. Examples are
  "SQL Server", "PostgreSQL", "Redis" and "HTTP", set by the connectors. Items in a family are
  labelled by the rest of their display name ("connection", "query"). Without a family, items are
  listed flat, alphabetically.
- **Empty groups are hidden**, e.g. Panels when no extension contributes one.

Menus stay. **File** and **Tools** keep their items, and **View** keeps panels. The ribbon and the
menus show the same commands.

## 5. Command model

The host defines a `ShellCommand`:

| Field | Meaning |
|---|---|
| `Id` | Stable string, used for favorites |
| `Label`, `Description` | Shown in the ribbon, menus and tooltips |
| `Group`, `Section` | Where it appears in the bottom ribbon |
| `Execute` | What it does |
| `CanExecute` | Re-evaluated on selection, mode, trust or world changes |
| `IsToggle`, `IsChecked` | For Interact and Safe mode |

Command IDs:

- Host actions are `world.new`, `world.open`, `mode.interact`, `arrange.delete` and so on.
- Creating a type is `create:{typeKey}`, e.g. `create:mssql.query`.
- An extension panel is `panel:{extensionId}/{panelId}`, and an extension command is
  `tool:{extensionId}/{commandId}`.

A `CommandRegistry` builds the list from host actions, the type registry (user-creatable types),
and `HostToolsViewModel` (panels and commands). It is rebuilt when the world is replaced, because
a loaded world can carry placeholder types. Placeholders are never offered.

No new extension SDK API is needed. The only addition is `Family` on type definitions (SDK 1.3,
optional), so connectors can form sections.

## 6. Favorites

- **Storage:** `%LOCALAPPDATA%\ObjectWorld\settings.json`, next to the extension approvals, as
  `{"favorites": ["world.new", "world.open", …]}`. The list is in order. It is written on every
  change; a corrupt file is replaced by the defaults, with a diagnostics warning.
- **Defaults on first run:** New, Open…, Save, Interact mode, Safe mode, Delete.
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
- **Safe mode and trust.** Commands are never hidden for trust reasons. Running a behavior isn't a
  ribbon command.

## 8. Implementation plan

1. **`ShellCommand` and `CommandRegistry`** (Desktop/ViewModels), plus built-in categories and the
   optional `Family` field. Unit tests cover grouping, ordering, sections, placeholders, unknown
   categories and the CanExecute refresh.
2. **`FavoritesStore`** (Hosting, next to `ExtensionApprovalStore`). Tests cover defaults, order,
   corrupt files and unknown IDs being kept.
3. **Views:**
   - `RibbonView`, with a favorites row with overflow and a groups row of `DropDownButton`s, replacing
     `BuildToolbar`;
   - the menus rebuilt from the same registry.
   - Headless tests: starring adds a favorite, a favorite runs its command, toggles reflect state,
     Delete is disabled without a selection, and narrow widths overflow.
4. **Connectors set `Family`** (SQL Server, PostgreSQL, Redis, HTTP). Docs are updated, with
   screenshots checked in the running app.

## 9. Questions for you

1. **Groups:** do the ten groups in §4 match how you think about the tools? In particular:
   - should **Databases** and **Web** merge into one **Connections** group?
   - should **Time & logic** fold into **Controls**?
2. **Default favorites:** New, Open, Save, Interact, Safe mode, Delete. Would you rather start with
   some creation tools pinned (Button, Data grid, SQL Server query)?
3. **Menu bar:** keep it (recommended, for keyboard access and discoverability), or let the ribbons
   replace File/View/Tools, keeping only a ☰ menu?
4. **Favorites per world:** personal only (recommended), or should a world also be able to suggest
   favorites for whoever opens it?
