# Spec 5: Help documentation and `IHelp`

**Status:** agreed 2026-12-06. Extensions supply topics; the host owns search. Much of the reference is
generated from what types already declare, so it can't drift from the code.

| Task | State |
|---|---|
| 5.1 SDK: `HelpTopic`, `IHelpProvider`, `AddHelp`, embedded Markdown resources | Not started |
| 5.2 Host: `HelpCatalog` (`IHelp`): collect, search, generate the type reference | Not started |
| 5.3 XML doc comments on, and handle members in the reference | Not started |
| 5.4 Markdown renderer (our own, for a subset) | Not started |
| 5.5 Help pane: topic tree, search, F1 | Not started |
| 5.6 Written topics: getting started, the shell, scripting, built-in types | Not started |
| 5.7 Topics for every extension | Not started |
| 5.8 `Help` in scripts, Help → Export, coverage tests | Not started |
| 5.9 UI Automation check in the running app | Not started |

## 1. SDK (5.1)

In `ObjectWorld.Extensibility`, namespace `ObjectWorld.Extensibility.Help`:

```csharp
/// <param name="Id">Unique across all help, e.g. "objectworld.http/endpoint". Built-in topics use "shell/…", "scripting/…".</param>
/// <param name="Path">Where the topic sits in the tree, e.g. ["Extensions", "HTTP / REST"].</param>
/// <param name="TypeKeys">Object types this topic documents; F1 on such an object opens it.</param>
public sealed record HelpTopic(
    string Id, string Title, string Markdown,
    IReadOnlyList<string>? Path = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<string>? TypeKeys = null,
    int Order = 0);

public interface IHelpProvider
{
    IEnumerable<HelpTopic> GetTopics();
}
```

**Registering:**
- `IExtensionBuilder.AddHelp(IHelpProvider provider)`.
- **Without code:** `AddHelpResources(Assembly assembly, string prefix = "Help.")` turns embedded
  `.md` resources into topics.
  - A file's first `# Heading` is its title.
  - Optional front matter sets the other fields:
    ```
    ---
    id: objectworld.http/endpoint
    types: http.endpoint
    keywords: rest, api, get
    order: 10
    ---
    ```
  - This is the expected way for extensions; `IHelpProvider` is for generated help.
- **Rules:**
  - Topic IDs must start with the extension's ID (`objectworld.http/…`). `shell/`, `scripting/`
    and `types/` are reserved for the host.
  - **Lazy:** providers are called when help is first opened, not at startup, and nothing is called
    during `Register`.
  - **A bad provider:** one that throws or returns duplicate IDs is logged to diagnostics, and its
    topics are skipped; it never breaks help.
- This is an SDK change: bump the SDK minor version and note it in `docs/extensibility-spec.md`.

## 2. Host: `HelpCatalog` (5.2)

`ObjectWorld.Hosting` gets `HelpCatalog : IHelp`:

```csharp
public interface IHelp
{
    IReadOnlyList<HelpTopic> Topics { get; }
    HelpTopic? Get(string id);
    HelpTopic? ForType(string typeKey);
    IReadOnlyList<HelpHit> Search(string query, int max = 20);   // HelpHit(Topic, Score, Snippet)
    string All();                                                // the whole help as one Markdown document
}
```

**Topics come from:**
- the host's own embedded Markdown (shell, scripting, built-in types);
- extension providers;
- **generated type reference topics**, one per type:
  - ID `types/<key>`;
  - display name, category and description;
  - a properties table: name, kind, default, allowed values, description;
  - behavior slots, reference slots (with their target), and inspector actions;
  - the script handle's public members (§3).

  A hand-written topic that names the type in `TypeKeys` is shown first, with the generated
  reference appended under "Reference".

**Search:**
- An in-memory index: lower-cased tokens from the title (weight 5), keywords (3), headings (2) and
  body (1). Prefix matches count; all query terms must match.
- Results are ranked by score, then by order. A snippet of about 160 characters around the first
  body match has the terms marked.
- **Speed:** searching about 300 topics must take under 20 ms. No package.

**`All()`:** the topics in tree order, each heading shifted down a level under its path, with a
generated table of contents.

## 3. XML documentation (5.3)

- Turn on `GenerateDocumentationFile` for `ObjectWorld.Core`, `ObjectWorld.Extensibility` and the
  extensions. With warnings as errors, missing comments will break the build. So suppress `CS1591`
  globally, and add a test that requires comments on handle members instead (§8).
- **Reading:** the reference reads the `.xml` files next to the assemblies (`summary`, `param`,
  `returns`, with `<see cref>` turned into code). The reader is shared with Spec 4's hover info, so
  put it in a place both can use (e.g. `ObjectWorld.Hosting/Documentation/XmlDocs.cs`).
- **Packaging:** the `.xml` files must be copied to the app's output and published with it.

## 4. Markdown renderer (5.4)

Our own, in `ObjectWorld.Desktop/Views/Markdown/`: a parser to a small block model, and an Avalonia
renderer. Use a library instead only if one supports Avalonia 12 *and* saves real work (e.g. a
Markdown parser such as Markdig, MIT, for the parsing half). Record the choice in the log.

**Supported:**
- headings 1–4, paragraphs, **bold**, *italic*, `inline code`;
- fenced code blocks, monospaced, with a Copy button. Spec 4 can add syntax colors later;
- bullet and numbered lists, nested;
- tables (GitHub style), block quotes, horizontal rules;
- links: `help:<topic id>` opens a topic, `http(s)` opens the browser through the existing
  `OpenUrl` rules, and anything else is shown as text;
- images: only `help-image:<resource>` embedded in the same assembly. There are no file or web
  images.

**Unsupported syntax** renders as plain text, never as an error. Text is selectable.

## 5. Help pane (5.5)

A **pane**, like the others (PaneFrame, collapsible, remembered in ShellLayout). It's **hidden by
default**, so it doesn't clutter the UI.

- **Opening:** **F1** or Help → Help topics opens it.
  - **F1 with an object selected** opens that type's topic.
  - **F1 in a code editor** opens the topic for the symbol under the cursor, if any. This needs
    Spec 4's symbol lookup; until then it opens the scripting topic.
- **Layout:**
  - a search box at the top;
  - a topic tree (Getting started, The shell, Scripting, Built-in types, Extensions → each
    extension);
  - the rendered topic below it, or beside it when the pane is wide.
- **Navigation:** Back and Forward buttons, plus the mouse's back and forward buttons.
- **Run mode:** the pane isn't shown. The ☰ menu gets a Help item that opens it in a separate
  window.

## 6. Written topics (5.6, 5.7)

Under `src/ObjectWorld.Desktop/Help/` (or the host's resources), as `.md` files with front matter:

- **Getting started:** the library, creating a world, adding objects, your first behavior,
  interact and design modes, run mode.
- **The shell:**
  - the ribbon and favorites, the panes, the explorer, the inspector;
  - undo, the clipboard and snapping;
  - the library (trash, versions, import and export);
  - trust and safe mode, secrets, run mode, the command line, keyboard shortcuts.
- **Scripting:** globals (`World`, `Self`, `Event`, `Secrets`, `Help`), handles, values, events
  and slots, async and cancellation, the workspace, common recipes (the bindings recipe from Spec 2
  §6), and limits.
- **Built-in types:** a short hand-written topic for each, with the generated reference appended.
- **Each extension (5.7):** an overview topic (what it's for, the connection setup, the `uses`
  permissions), one topic per type with at least one example, and a troubleshooting section where
  it's useful (e.g. SQL TLS errors).

Write in plain, direct language, with short paragraphs and real examples that compile. Every code
sample in a topic marked ```` ```csharp ```` is compiled by a test (§8).

## 7. Help in scripts and export (5.8)

- **Scripts** get a read-only `Help` global:
  - `Help.Search(query, max)` returns a list of `{ Id, Title, Snippet }`;
  - `Help.Get(id)` returns the Markdown, or null.

  For example, a world can build its own help panel with a text box, a list and a label. Nothing
  more is exposed.
- **Help → Export help…** writes `All()` to a `.md` file the user picks.

## 8. Tests

- **Catalog:**
  - resource loading and front matter;
  - ID rules;
  - a bad provider is isolated;
  - search ranking and snippets;
  - `ForType`;
  - `All()` ordering.
- **Coverage (these fail the build when docs are missing):**
  - every user-creatable type has a hand-written topic;
  - every property of every type has a `Description`;
  - every public member of every script handle has an XML `summary`.
- **Samples:** every ```` ```csharp ```` block in a topic compiles as a behavior script, or as a
  workspace script if it's marked ```` ```csharp workspace ````.
- **Markdown:** parser unit tests per construct, and a headless render test.
- **The pane:** F1 on a selected object opens its topic, search shows hits, and links navigate.
- **UI Automation** (`scripts/uia-check-help.ps1`): open help with F1 through the menu's UIA pattern
  (no keystrokes), search, and open a hit.
