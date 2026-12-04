You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order:

1. `docs/spec-2-controls.md`: every control in §3, scrollable panels (§2), the Text box changes and
   their tests (§5). Behavior stays in scripts; bindings (§6) are out of scope.
2. `docs/spec-3-run-mode.md`: run mode as specified. Spec 1b (`docs/spec-1b-world-library.md`) is
   done, so `--run` takes a library world's title or ID, or a file, which it imports.

Spec 1 and Spec 1b are done; leave their "not done yet" notes alone unless a step needs them.

## Each run

1. **Orient.**
   - Read `docs/autopilot-log.md` (create it if missing), `git log --oneline -15`, `git status`, the
     two specs and the README.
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

When **both** specs are fully implemented, tested, documented and committed, create
`docs/SPECS-DONE.md` with a short summary of what was built and any deviations from the specs, and
commit it. That file ends the scheduled runs, so create it only when the work is truly complete.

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
