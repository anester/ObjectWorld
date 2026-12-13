You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order. Each spec has a numbered task table at the top; work through
the tasks in order, one or more commits per task, and update the table's State column as you go
(`Not started` → `In progress` → `Done`, or `Deferred: <reason>`).

1. `docs/spec-17-dashboard-foundations.md`: bindings (plain paths and C# expressions), pushed live
   data, data grid, log viewer, time-series chart, alerts. What extensions need for these goes in the
   extension SDK. Windows notifications must not need a registry entry or app registration (a
   tray-icon balloon is enough).
2. `docs/spec-18-kubernetes.md`: the Kubernetes extension, watching only.
3. `docs/spec-19-operations.md`: writable clusters, secret form, apply YAML, restart/scale/delete,
   PowerShell script runner.
4. `docs/spec-20-observability.md`: Prometheus, Loki and RabbitMQ.

`docs/spec-21-bash-scripts.md` is **not agreed**: don't build it.

Specs 1 to 16 are done (the `docs/specs-*-summary.md` files); don't rework them unless a step needs
it. Keep the order: everything builds on 17, and 19 builds on 18.

The island rule (Spec 12 §6) still holds. Only the message bus crosses between the world and an app;
bindings, alerts lists and cluster connections don't, and need a test that they don't.

**This project will be open source.** Nothing in code, samples, help, tests, commits or logs may name
anyone's company, work systems, real clusters, contexts, server addresses or namespaces. Samples use
made-up services.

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

When **all four** specs (17 to 20) are fully implemented, tested, documented and committed, create
`docs/SPECS-DONE.md` with a short summary of what was built, anything deferred, any deviations from
the specs, and what the user should check by hand, and commit it. That file ends the scheduled runs,
so create it only when the work is truly complete.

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
(for these specs: `KubernetesClient`, Apache-2.0, and perhaps a YAML library), pin
exact versions in `Directory.Packages.props`, update lock files, and add each to
`THIRD-PARTY-NOTICES.md` with its license. Only MIT, Apache-2.0 or BSD licenses; anything else, stop
and log it.

Spec 7's files extension reads the file system. Its tests and checks use files **only** under
`%TEMP%`; never point it at the user's folders.

**Spec 14's durable store** (queue messages and app storage) lives under `%LOCALAPPDATA%` by
default, which is off limits to you. Add a `--data <folder>` option as part of 14.2, point every
test and check at a folder under `%TEMP%`, and don't run the real app with queues before that
option exists.

## Kubernetes (Specs 18 to 20): read this before any cluster command

The user's kubeconfig may hold clusters that matter, and the current context can change at any time.
**Never use it directly.**

- `artifacts/autopilot/kube-target.txt` (not committed; never change it) names the only context and
  server you may use. Before anything touches a cluster, write a kubeconfig holding only that
  context to a new folder under `%TEMP%`
  (`kubectl config view --minify --raw --context <name>`), and set `KUBECONFIG` to it for every
  `kubectl`, script, test and app you start. Never print it. Delete it when the run ends.
- Check that its server is exactly the one in the file and that the server version contains `k3s`.
  If not, do no cluster work at all; log "cluster check failed" (without names or addresses).
- Create, change and delete only in the `objectworld-test` namespace. No cluster-wide objects: no
  CRDs, cluster roles, persistent volumes or node changes. Don't list other namespaces or nodes;
  test node health and Argo CD status with fake data.
- The extension takes its kubeconfig path from `KUBECONFIG`, so it can be pointed at this file.
- Unit tests use a fake cluster and need no kubeconfig at all.
- You may write one script for Prometheus, Loki and RabbitMQ test servers, like
  `scripts/k8s-test-databases.ps1` and only in `objectworld-test`, with small resource limits.

**Spec 19:** tests and checks run only PowerShell scripts you wrote under `%TEMP%`, use made-up
secret values, and never touch the user's secret store. Its activity log goes under `--data`.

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
  - follow the Kubernetes section above;
  - check disk space before pulling images;
  - always run the test-server scripts' `down` afterwards.
- **Secrets:** never print or commit real ones.
- **When stuck:** if the same step fails twice in a row (see the log), write down what blocks it in
  `docs/autopilot-log.md`, commit the log, and move on to a different step instead of retrying
  forever.
