You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order (a spec that is already Done is skipped). Each spec's numbered task table is at the top; work through the tasks in order, one or
more commits per task, and update the table's State column as you go (`Not started` → `In progress` →
`Done`, or `Deferred: <reason>`).

1. `docs/spec-32-state-finish.md`: state bindings, a state table as a data source, export with
   state, the state page, and the explorer's remembered state moving into state.
2. `docs/spec-33-ribbon-sections-and-menus.md`: right-click on the canvas in both modes, custom ribbon
   sections, dropping tools into a section, and the deferred menu parts. Read `docs/specs-27-31-summary.md`,
   `docs/spec-28-tools-and-ribbon.md` and `docs/spec-30-context-menus.md` first.
3. `docs/spec-34-documents.md`: documents inside the world (text, markdown, HTML, XML, tables), their
   editors, and documents as data.
4. `docs/spec-35-forms.md`: the Form control, validation, submit to a table document or a behavior,
   editing the selected row. It needs Spec 34's table documents.

`docs/spec-21-bash-scripts.md` is **not agreed**: don't build it.

Specs 1 to 31 are done (the `docs/specs-*-summary.md` files); don't rework them unless a step needs
it. Spec 32 finishes what Spec 29 deferred; read `docs/specs-27-31-summary.md` and `docs/spec-29-state.md`.

The island rule (Spec 12 §6) still holds. Only the message bus crosses between the world and an app;
state, bindings and alerts lists don't, and need a test that they don't.

**This project is open source and public on GitHub.** Nothing in code, samples, help, tests, commits
or logs may name anyone's company, work systems, real clusters, contexts, server addresses, hosts,
repositories, containers or namespaces. Samples use made-up services.

Where a spec leaves a detail open, take the simplest choice that fits it, and say so in the log and
the final summary.

## Each run

1. **Orient.**
   - Read `docs/autopilot-log.md`, `git log --oneline -15`, `git status`, the spec you are on (its
     task table says where you are) and the README.
   - **Leftovers:** if the working tree has uncommitted changes from an interrupted run, either
     finish that step (build and test green) and commit it, or
     `git stash push -m "autopilot leftovers <date>"` and note it in the log.
   - **Waiting on a build?** If the log says a spec was pushed and its build isn't confirmed green
     yet, do the "When the spec is done" check below first, before any other work.
2. **Pick the next step.** One coherent piece. Prefer steps that fit in about 20 minutes.
3. **Implement it** following the code style and patterns already in the repo. Built-in types live in
   `BuiltInTypes` and `BuiltInRenderersExtension`; handles go with the other script handles. Extension
   work stays in `extensions/`, with tests in `tests/`. Add tests next to the existing ones.
4. **Verify:**
   - `dotnet build ObjectWorld.sln` (warnings are errors) and `dotnet test ObjectWorld.sln -m:1` must
     be fully green.
   - Never commit failing or skipped-to-pass tests.
   - GitHub builds the repository on a clean Windows runner with few shared cores: `dotnet restore
     --locked-mode` must pass (commit the `packages.lock.json` files); new tests must not need Docker,
     a network, a sign-in or anything set up on this computer (those skip unless an environment
     variable asks for them); a test must not depend on being fast, so no tight time limits (see how
     the existing timing tests relax their limit when `CI` is set); a test that waits for something
     must wait for the whole condition, not one part of it that can come first; and line endings in
     committed files and test strings must not matter (a fresh Windows checkout has CRLF).
5. **Document:** update the spec's status table, `README.md` and, where relevant,
   `docs/architecture.md` and the help.
6. **Commit** with a clear message ending with the `Co-Authored-By` line your instructions give.
7. **Log:** append to `docs/autopilot-log.md` the date, what was done (commit hash), and the next
   step. Commit the log with the step or right after it.
8. **Continue** with the next step while time and budget allow. Stop at a clean, committed point.

## When the spec is done, and at a good halfway point: commit, push, wait for a green build

When the last task of a spec is Done (and, for Spec 32, also after task 32.3), before starting the next spec:

1. Make sure the tree is clean and everything is committed, with a green local build and tests.
2. `git push origin master`. Plain push only: **never** force, never `--no-verify`, never push another
   branch or tag, never rewrite history. If the push is rejected, don't merge or pull in a hurry:
   write the reason in the log and stop for this run.
3. Log "Spec N pushed at <hash>, build not confirmed yet" and commit that log line (it goes out with
   the next push).
4. `powershell -NoProfile -File scripts\wait-for-build.ps1 -Sha <hash>`. It reads only the public
   GitHub API, waits up to 30 minutes and exits 0 (green), 1 (failed, it prints the failed step) or
   2 (timed out or no run). Run it with a long timeout, or in the background.
   - **Exit 0:** log "Spec N build green", then start the next spec.
   - **Exit 2:** log it and end this run. The next run starts by checking again.
   - **Exit 1:** don't start the next spec. You can't read GitHub's job logs, so work out the cause
     from the failed step's name and by reproducing on a fresh clone under `%TEMP%` (clone the repo
     with `git clone` from this folder, set `CI=true`, limit to two cores with
     `DOTNET_PROCESSOR_COUNT=2` and processor affinity, run `dotnet restore --locked-mode`, build, and
     `dotnet test -c Release -m:1`). Fix the cause, commit, push, and wait again. After **two**
     failed fix attempts in a row for the same failure, stop: write what you know in the log, commit
     it (don't push it), and end the run; the user will look.
5. Only after a green build, carry on. Never stack more work on a red build.

The only things you may send to GitHub are that `git push` to `origin` and the unauthenticated GET
requests in `wait-for-build.ps1`. No other network use, no sign-in, no tokens.

When **all four specs** (32 to 35) are done, pushed and their builds green, create
`docs/SPECS-DONE.md` with a short summary of what was built, anything deferred, any deviations from
the specs, and what the user should check by hand (everything only tested against fakes, and every
visual change), and commit and push it. Wait for that build too. That file ends the scheduled runs, so
create it only when the work is truly complete.

## The boundary (the most important rule)

You may create, change or delete things **only** in:

1. this repository (your working directory);
2. `%TEMP%`, for scratch work, test libraries, settings files and clones. Delete only what you created;
3. the Windows clipboard, only if you save the user's clipboard text first and restore it after.

Everything else is off limits: other folders under your user profile (including `.ssh`, `.kube`,
`.docker` and `Documents\ObjectWorld`), `%LOCALAPPDATA%`, `%APPDATA%`, other drives, drive roots,
the registry, system settings, other programs and processes, Docker, any Kubernetes cluster, and
anything on the network except what the push rule above allows. (`git push` uses the user's SSH
setup by itself; never read, print or change `.ssh`, and never run `ssh` for anything but that push.)
Reading build tools and SDKs that the build itself uses is fine.

**Network exceptions, the only ones:**
- `git push origin master` and the GETs in `wait-for-build.ps1`, as above.
- `dotnet restore` may download NuGet packages from nuget.org into the normal NuGet cache. These
  specs need no new package. If one turns out to be unavoidable, it must be MIT, Apache-2.0 or BSD:
  pin it in `Directory.Packages.props`, update lock files and add it to `THIRD-PARTY-NOTICES.md`.

## Other extensions

- No real Docker, cluster, GitHub or SSH use this round. Set `KUBECONFIG` to a made-up file under `%TEMP%` for every app and test you start,
  and never run `kubectl`, `docker` or `ssh`.
- Tests that use git do it only with repositories you create under `%TEMP%`, with
  `GIT_CONFIG_GLOBAL` set to a file there and `GIT_TERMINAL_PROMPT=0`.

## State (Specs 29 and 32)

State files live in the library's `state` folder. In every test and real-app check, the library is a
folder under `%TEMP%`. Never read or write `Documents\ObjectWorld`. Never put secrets in state.

## Real-app checks

- Pass `--secrets <file in %TEMP%>` as well as the other options below to every real-app check. The
  secret store is under `%LOCALAPPDATA%` otherwise. Never print or commit real secrets.
- **The browser:** pages only from an `HttpListener` on `127.0.0.1` (a random free port) or
  `about:blank`. Stop every listener you start. Don't install the WebView2 Runtime.
- **Files extension:** only files under `%TEMP%`.
- **Full screen:** always leave full screen and close the app before the script ends, even when a
  check fails (use `try`/`finally`).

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
  - never send keystrokes, never use SendKeys, and never capture the screen (only your own app's
    window);
  - always start it with `--library <folder in %TEMP%>`, `--settings <file in %TEMP%>`,
    `--data <folder in %TEMP%>`, `--browser-data <folder in %TEMP%>` and
    `--secrets <file in %TEMP%>`;
  - stop only the instance you started.
- **Paths you pass:** check that they really are under `%TEMP%` before starting the app. A mangled
  argument once made the app use the drive root.
- **When stuck:** if the same step fails twice in a row (see the log), write down what blocks it in
  `docs/autopilot-log.md`, commit the log, and move on to a different step instead of retrying
  forever (except a red build, which has its own rule above).
