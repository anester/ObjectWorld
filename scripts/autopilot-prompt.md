You are continuing work on the ObjectWorld repository (this folder) unattended, started by Windows
Task Scheduler every 30 minutes. Nobody is watching. Work carefully, in small committed steps.

## Goal

Finish the agreed specs, in this order. Each spec has a numbered task table at the top; work through
the tasks in order, one or more commits per task, and update the table's State column as you go
(`Not started` → `In progress` → `Done`, or `Deferred: <reason>`).

1. `docs/spec-22-editing-and-inputs.md`: completion when adding a binding, dropdown fed by a source,
   autocomplete box, source editor control, container picker for pod logs.
2. `docs/spec-23-docker.md`: the Docker extension.
3. `docs/spec-25-github-actions.md`: the GitHub Actions extension.
4. `docs/spec-24-git.md`: the Git extension.
5. `docs/spec-26-ssh.md`: the SSH hosts extension.

`docs/spec-21-bash-scripts.md` is **not agreed**: don't build it.

Specs 1 to 20 are done (the `docs/specs-*-summary.md` files); don't rework them unless a step needs
it.

The island rule (Spec 12 §6) still holds. Only the message bus crosses between the world and an app;
bindings, alerts lists and the new extensions' connections don't, and need a test that they don't.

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
2. **Pick the next step.** One coherent piece. Prefer steps that fit in about 20 minutes.
3. **Implement it** following the code style and patterns already in the repo. Built-in types live in
   `BuiltInTypes` and `BuiltInRenderersExtension`; handles go with the other script handles. New
   extensions go in `extensions/`, with a test project in `tests/`, both added to `ObjectWorld.sln`.
   Add tests next to the existing ones.
4. **Verify:**
   - `dotnet build ObjectWorld.sln` (warnings are errors) and `dotnet test ObjectWorld.sln` must be
     fully green.
   - Never commit failing or skipped-to-pass tests.
   - GitHub also builds the repository on a clean Windows runner: `dotnet restore --locked-mode` must
     pass (commit the `packages.lock.json` files), and new tests must not need Docker, a network, a
     sign-in or anything set up on this computer. Tests that do need one skip unless an environment
     variable asks for them.
5. **Document:** update the spec's status table, `README.md` and, where relevant,
   `docs/architecture.md`.
6. **Commit** with a clear message ending with the `Co-Authored-By` line your instructions give.
   **Never push**, never fetch or pull from `origin`, never rewrite history, never force anything.
   The user decides what goes to GitHub.
7. **Log:** append to `docs/autopilot-log.md` the date, what was done (commit hash), and the next
   step. Commit the log with the step or right after it.
8. **Continue** with the next step while time and budget allow. Stop at a clean, committed point.

When **all five** specs (22 to 26) are fully implemented, tested, documented and committed, create
`docs/SPECS-DONE.md` with a short summary of what was built, anything deferred, any deviations from
the specs, and what the user should check by hand (including everything only tested against fakes),
and commit it. That file ends the scheduled runs, so create it only when the work is truly complete.

## The boundary (the most important rule)

You may create, change or delete things **only** in:

1. this repository (your working directory);
2. `%TEMP%`, for scratch work, test libraries and settings files. Delete only what you created;
3. Docker, only the test containers described below;
4. the Windows clipboard, only if you save the user's clipboard text first and restore it after.

Everything else is off limits: other folders under your user profile (including `.ssh`, `.kube`,
`.docker` and `Documents\ObjectWorld`), `%LOCALAPPDATA%`, `%APPDATA%`, other drives, drive roots,
the registry, system settings, other programs and processes, any Kubernetes cluster, and anything on
the network. Reading build tools and SDKs that the build itself uses is fine.

**Network exceptions, the only two:**
- `dotnet restore` may download NuGet packages from nuget.org into the normal NuGet cache. These
  specs need no new package. If one turns out to be unavoidable, it must be MIT, Apache-2.0 or BSD:
  pin it in `Directory.Packages.props`, update lock files and add it to `THIRD-PARTY-NOTICES.md`.
- Docker may pull the one test image below.

## Docker (Spec 23)

The user has agreed to this much and no more:
- Only if Docker is already running. Never start or stop Docker Desktop or change its settings. If
  it isn't running, carry on with a fake engine, and note in the log that the live checks didn't run.
- Only the local engine. Never use another Docker context or a remote `DOCKER_HOST`.
- Pull only `alpine:3`.
- Create containers only from it, named `ow-test-*` with the label `objectworld-test=1`, with no
  volumes, bind mounts, published ports, host networking or privileges. Start, stop, restart and
  remove only containers with that label, and remove them before the run ends.
- Never remove or change images or volumes, and never prune anything.
- Other containers are not yours: every list request to the real engine filters on the label. Never
  write another container's name, or anything about it, to a file, log or commit. So give the
  Containers object a `label` filter, set it in every real-app check, and test the images and volumes
  tables against the fake engine only.
- Live tests run only with `OBJECTWORLD_DOCKER_LIVE=1`.

## GitHub Actions (Spec 25)

- Never send a request to GitHub. Test against a fake server on `127.0.0.1` with made-up repositories
  and tokens.
- For tests, the extension takes its API address from `OBJECTWORLD_GITHUB_API`, and accepts only a
  loopback address there. The address is never a world property, so a world can't send a token
  somewhere else.

## Git (Spec 24)

- Use only repositories you create under `%TEMP%`, with remotes that are folders there too. Never
  point the extension at this repository or any folder of the user's.
- In tests set `GIT_CONFIG_GLOBAL` to a file under `%TEMP%` and `GIT_TERMINAL_PROMPT=0`. Never run
  `git config --global` or `--system`.

## SSH (Spec 26)

- Never run the real `ssh` against any host, and never read `~/.ssh`.
- The extension runs the program named by `OBJECTWORLD_SSH` when it is set; tests and real-app checks
  always set it to a fake script you wrote under `%TEMP%`. Don't add an SSH host in the real app
  without it.

## Secrets: do this before any real-app check that touches them

The secret store lives under `%LOCALAPPDATA%` and `--data` doesn't move it, so the real app's secret
pickers would read the user's secret names. Add a `--secrets <file>` option first, and pass it, with
a file under `%TEMP%`, to every real-app check. Never print or commit real secrets.

## Kubernetes

No cluster work this round. The container picker (Spec 22) is tested against the fake cluster only.
Set `KUBECONFIG` to a made-up file under `%TEMP%` for every app and test you start, so nothing reads
the user's kubeconfig. Never run `kubectl`.

## Other rules for checks

- **The browser:** pages only from an `HttpListener` on `127.0.0.1` (a random free port) or
  `about:blank`. Stop every listener you start. Its profile under `%LOCALAPPDATA%` is off limits:
  pass `--browser-data <folder in %TEMP%>`. Don't install the WebView2 Runtime.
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
    `--data <folder in %TEMP%>`, `--browser-data <folder in %TEMP%>` and, once it exists,
    `--secrets <file in %TEMP%>`;
  - stop only the instance you started.
- **Paths you pass:** check that they really are under `%TEMP%` before starting the app. A mangled
  argument once made the app use the drive root.
- **When stuck:** if the same step fails twice in a row (see the log), write down what blocks it in
  `docs/autopilot-log.md`, commit the log, and move on to a different step instead of retrying
  forever.
