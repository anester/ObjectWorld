You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order. Each spec has a numbered task table at the top; work through
the tasks in order, one or more commits per task, and update the table's State column as you go
(`Not started` → `In progress` → `Done`, or `Deferred: <reason>`).

1. `docs/spec-13-shared-code.md`: shared code, Variables and code library extensions. Task 13.1 is a
   spike: prove a library compiled by Roslyn can be used from scripts and replaced after an edit,
   and check whether a static field in a class declared inside a behavior leaks between app
   instances (§3). If it does, fix that too and add a test. If replacing the library can't be made
   to work after two attempts, log what you found and apply edits when the world is next opened.
   The extension SDK is now 1.6, so code libraries (§9) need the next minor version, whatever the
   example manifest says.
2. `docs/spec-14-message-bus.md`: queues, `Bus.Publish` and `Bus.Subscribe`, app storage and the Bus
   pane. Shared code gets no `Bus` or `Vars` globals (Spec 13 §2); callers pass what it needs.
3. `docs/spec-15-taskbar.md`: the taskbar.
4. `docs/spec-16-sharing-apps.md`: the app library, export, import and update.

Specs 1 to 12 are done (`docs/specs-2-3-summary.md`, `docs/specs-4-7-summary.md`,
`docs/specs-8-12-summary.md`); don't rework them unless a step needs it. Keep the order: 16 needs
13 and 14.

The island rule (Spec 12 §6) still holds. Only the message bus crosses between the world and an
app, and every new feature that could cross it (shared code, Variables, app storage) needs a test
that it doesn't.

Where a spec leaves a detail open, take the simplest choice that fits it, and say so in the log and
the final summary.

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

When **all four** specs (13 to 16) are fully implemented, tested, documented and committed, create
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
(for these specs probably none; `Microsoft.Data.Sqlite`, MIT and already pinned, may be used for
Spec 14's durable store), pin
exact versions in `Directory.Packages.props`, update lock files, and add each to
`THIRD-PARTY-NOTICES.md` with its license. Only MIT, Apache-2.0 or BSD licenses; anything else, stop
and log it.

Spec 7's files extension reads the file system. Its tests and checks use files **only** under
`%TEMP%`; never point it at the user's folders.

**Spec 14's durable store** (queue messages and app storage) lives under `%LOCALAPPDATA%` by
default, which is off limits to you. Add a `--data <folder>` option as part of 14.2, point every
test and check at a folder under `%TEMP%`, and don't run the real app with queues before that
option exists.

**Spec 16's app library** is the `Apps` folder in the world library. Tests and checks use only a
library under `%TEMP%`.

**The browser:**
- **Loopback only.** Tests and checks may serve pages from an `HttpListener` on `127.0.0.1` (a
  random free port) and navigate only to those pages or `about:blank`. Never navigate to an internet
  address, not even in a spike. Stop every listener you start.
- **Its profile is off limits.** Never use the WebView2 user-data folder under `%LOCALAPPDATA%`.
  Tests use a folder under `%TEMP%`, and every real-app check passes `--browser-data <folder in
  %TEMP%>` (once that option exists; before it exists, don't start a browser in the real app).
- Don't install the WebView2 Runtime. If it's missing, skip the integration tests with a reason and
  log it.

**Full screen (Spec 8)** checks take over the monitor: always leave full screen and close the app
before the script ends, even when a check fails (use `try`/`finally`).

If a step seems to need something outside the boundary, don't do it. Write down why in
`docs/autopilot-log.md` and choose another step.

## Safety rules (never break these)

- **The user's app:** never stop, kill or change an `ObjectWorld.Desktop` process you did not start
  yourself. If one is running, skip real-app checks for this run, because the build may be locked
  too; note it in the log.
  - **Exception:** a process running from `artifacts\publish` is the user's published copy
    (`publish.bat`). It locks nothing the build uses, so carry on with real-app checks, driving only
    the process you started (by its ID). Never stop it, and never change or delete
    `artifacts\publish`.
- **Checks in the running app:**
  - drive it only through Windows UI Automation (InvokePattern and similar, from
    `powershell.exe -File <script in %TEMP%>`);
  - never send keystrokes and never use SendKeys;
  - always start it with `--library <folder in %TEMP%>`, `--settings <file in %TEMP%>` and
    `--browser-data <folder in %TEMP%>` (and `--data <folder in %TEMP%>` once it exists), so it
    never reads or writes the user's own library, `%LOCALAPPDATA%` settings, browser profile or
    queue data;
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
