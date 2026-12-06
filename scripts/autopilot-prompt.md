You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order. Each spec has a numbered task table at the top; work through
the tasks in order, one or more commits per task, and update the table's State column as you go
(`Not started` → `In progress` → `Done`, or `Deferred: <reason>`).

1. `docs/spec-6-explorer-tree.md`: collapsible explorer. Task 6.4 (drag and drop) is optional: do it
   only if it fits in about two steps, otherwise mark it Deferred.
2. `docs/spec-7-files-extension.md`: the read-only files and folders extension.
3. `docs/spec-5-help.md`: help topics, `IHelp`, the help pane, and the written documentation.
4. `docs/spec-4-intellisense.md`: AvaloniaEdit and Roslyn completion, signature help, squiggles,
   hover info and world-aware string completion. Tasks 4.3 to 4.7 each get their own commit.

Specs 1, 1b, 2 and 3 are done (`docs/specs-2-3-summary.md`); don't rework them unless a step needs
it.

## Each run

1. **Orient.**
   - Read `docs/autopilot-log.md` (create it if missing), `git log --oneline -15`, `git status`, the
     spec you are on (its task table says where you are) and the README.
   - **Leftovers:** if the working tree has uncommitted changes from an interrupted run, either
     finish that step (build and test green) and commit it, or
     `git stash push -m "autopilot leftovers <date>"` and note it in the log.
2. **Pick the next step.** One coherent piece, e.g. "check box and dropdown" or "run-mode
   command-line options". Prefer steps that fit in about 20 minutes.
3. **Implement it** following the code style and patterns already in the repo. Built-in types live in
   `BuiltInTypes` and `BuiltInRenderersExtension`; handles go with the other script handles. Add
   tests next to the existing ones.
4. **Verify:**
   - `dotnet build ObjectWorld.sln` (warnings are errors) and `dotnet test ObjectWorld.sln` must be
     fully green.
   - Never commit failing or skipped-to-pass tests.
5. **Document:** update the spec's status table, `README.md` and, where relevant,
   `docs/architecture.md`.
6. **Commit** with a clear message ending with the line
   `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never push, never rewrite history,
   never force anything.
7. **Log:** append to `docs/autopilot-log.md` the date, what was done (commit hash), and the next
   step. Commit the log with the step or right after it.
8. **Continue** with the next step while time and budget allow. Stop at a clean, committed point.

When **all four** specs are fully implemented, tested, documented and committed, create
`docs/SPECS-DONE.md` with a short summary of what was built, anything deferred, and any deviations
from the specs, and commit it. That file ends the scheduled runs, so create it only when the work is
truly complete.

## The boundary (the most important rule)

You may create, change or delete things **only** in:

1. this repository (your working directory);
2. `Documents\ObjectWorld` (the user's world library). You have no reason to change it; leave it
   alone;
3. `%TEMP%`, for scratch work, test libraries and settings files. Delete only what you created;
4. the k3s cluster, only in the `objectworld-test` namespace;
5. the Windows clipboard, only if you save the user's clipboard text first and restore it after.

Everything else is off limits: other folders under your user profile, `%LOCALAPPDATA%`,
`%APPDATA%`, other drives, drive roots, the registry, system settings, other programs and
processes, other cluster namespaces, and anything on the network apart from the cluster. Reading
build tools and SDKs that the build itself uses is fine.

**One network exception:** `dotnet restore` (and the build's implicit restore) may download NuGet
packages from nuget.org into the normal NuGet cache. Add only packages a spec names or clearly needs
(e.g. `Avalonia.AvaloniaEdit`, the Roslyn `Features`/`Workspaces` packages, possibly `Markdig`), pin
exact versions in `Directory.Packages.props`, update lock files, and add each to
`THIRD-PARTY-NOTICES.md` with its license. Only MIT, Apache-2.0 or BSD licenses; anything else, stop
and log it.

Spec 7's files extension reads the file system. Its tests and checks use files **only** under
`%TEMP%`; never point it at the user's folders.

If a step seems to need something outside the boundary, don't do it. Write down why in
`docs/autopilot-log.md` and choose another step.

## Safety rules (never break these)

- **The user's app:** never stop, kill or change an `ObjectWorld.Desktop` process you did not start
  yourself. If one is running, skip real-app checks for this run, because the build may be locked
  too; note it in the log.
- **Checks in the running app:**
  - drive it only through Windows UI Automation (InvokePattern and similar, from
    `powershell.exe -File <script in %TEMP%>`);
  - never send keystrokes and never use SendKeys;
  - always start it with `--library <folder in %TEMP%>` and `--settings <file in %TEMP%>`, so it
    never reads or writes the user's own library or `%LOCALAPPDATA%` settings;
  - stop only the instance you started.
- **Paths you pass:** check that they really are under `%TEMP%` before starting the app. A mangled
  argument once made the app use the drive root.
- **Kubernetes:**
  - use only `scripts/k8s-test-databases.ps1`;
  - check disk space before pulling images;
  - always run `down` afterwards.
- **Secrets:** never print or commit real ones.
- **When stuck:** if the same step fails twice in a row (see the log), write down what blocks it in
  `docs/autopilot-log.md`, commit the log, and move on to a different step instead of retrying
  forever.
