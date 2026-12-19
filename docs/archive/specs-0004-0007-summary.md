# Specs 6, 7, 5 and 4: summary

Finished 2026-12-06 by the scheduled autopilot runs. Each step is in `docs/autopilot-log.md`, with
its commit. The build is clean (warnings are errors) and all 15 test assemblies pass. The only
skipped tests are the SQL and Redis integration tests, which need the k3s test databases and were
skipped before this work too. Every spec's UI Automation check passes in the real app. Each run used
a scratch library and settings under %TEMP% and touched no user instance of the app. (Specs 2 and 3
are summarized in `docs/archive/specs-0002-0003-summary.md`.)

## Spec 6: collapsible explorer (`docs/archive/spec-0006-00-explorer-tree.md`)

- Chevrons with child counts, Collapse all / Expand all, keyboard navigation, and revealing the
  selection.
- The expand state is remembered per world, in `ShellLayout` (up to 200 worlds).
- **6.4 drag and drop was done, not deferred.** It fitted in two steps. It uses pointer capture
  inside the list rather than system drag and drop, and drops become a `ReparentCommand`.
- `scripts/uia-check-explorer.ps1`: 11 of 11 checks pass.

## Spec 7: files and folders extension (`docs/archive/spec-0007-00-files-extension.md`)

- Inspector path hints with a Browse… button.
- `extensions/ObjectWorld.Extensions.Files` (SDK 1.3) adds:
  - File and Folder types and handles;
  - a folder listing as a data source;
  - CSV and JSON files as tables;
  - debounced change watching, only in trusted worlds;
  - the Image `file` slot;
  - the Photo folder sample and help topics.
- SDK 1.3 adds `IExtensionServices.IsTrusted` and `TrustChanged`.
- The tests use only files under %TEMP%. `scripts/uia-check-files.ps1`: 10 of 10 checks pass.
- **Deviation:** the File handle uses `FileName` and `FileExists`, because `ObjectHandle` already
  defines `Name` and `Exists`.

## Spec 5: help (`docs/archive/spec-0005-00-help.md`)

- SDK 1.4 adds `HelpTopic`, `IHelpProvider`, `AddHelp` and embedded Markdown resources.
- `HelpCatalog : IHelp` collects the topics, searches them, and generates a reference topic per type
  with handle members from the XML docs.
- An in-house Markdown renderer.
- The help pane, with a topic tree, search, F1, Back, and its state saved in the settings.
- Written topics for getting started, the shell, scripting and every built-in type and extension.
- `Help` in scripts, Help → Export, and coverage tests.
- `scripts/uia-check-help.ps1`: 15 of 15 checks pass.
- **Deviation:** `help-image:` images aren't resolved, because nothing ships images yet. Their alt
  text is shown instead.

## Spec 4: IntelliSense (`docs/archive/spec-0004-00-intellisense.md`)

- **Editor:** AvaloniaEdit 12.0.0 (`CodeEditor`) in the workspace, the behavior editors and
  Multiline properties.
- **Language service:** `ScriptLanguageService`, a Roslyn workspace built from the compiler's own
  setup.
- **Editor features:**
  - a completion list;
  - signature help;
  - live error and warning squiggles;
  - hover info;
  - F1 on a symbol opens its type's help topic.
- **World-aware completion inside strings (§7):**
  - object names, filtered by `Find<T>`;
  - property keys;
  - secret names, never values;
  - SQL parameter names.

  It is driven by `[WorldObjectName]`, `[PropertyKey]`, `[SecretName]` and `[CompletionNames]` on
  the handle API, so extensions get it for their own methods too.
- **Automation:** `CodeEditorAutomationPeer` gives the editor ValuePattern and ExpandCollapsePattern.
  `scripts/uia-check-intellisense.ps1`: 9 of 9 checks pass.
- **Packages added:** `Avalonia.AvaloniaEdit` 12.0.0 and the Roslyn `Features`/`Workspaces` 5.12.0,
  all MIT, listed in `THIRD-PARTY-NOTICES.md`.
- **Deviations:**
  - SQL boxes have no highlighting.
  - Bracket matching doesn't skip strings or comments.
  - Auto-indent is AvaloniaEdit's default.
  - List filtering is AvaloniaEdit's prefix and substring matching, not Roslyn's.
  - The kind icons are letter glyphs.
  - The 200 ms target isn't measured. The speed test checks under 500 ms as §8 says; it measured
    about 90 ms.
  - XML summaries show only where Roslyn's references carry docs, so most framework members have
    none.
  - F1 maps only to handle types. Other symbols open the scripting topic.
  - In-string completion resolves a receiver only from `Self`/`Selected`, a lookup by a literal name,
    or a variable set from one. Its cache is per snapshot.
  - The UIA check reads items near the top of the list, because the list is virtualized.
