# Specs 22 to 26: done

Finished 2026-12-14. Every task in the five specs is `Done`, committed on `master`, and **nothing is pushed**. The last
full run was green: `dotnet build ObjectWorld.sln`, `dotnet test ObjectWorld.sln -m:1` (1564 passed, 27 skipped because
they need a server or cluster named by an environment variable), and `dotnet restore --locked-mode` before the last few
commits. No new package was added. Details of each step are in `docs/autopilot-log.md`.

## What was built

| Spec | What | Sample |
|---|---|---|
| 22 Editing and inputs | Completion when adding a binding, dropdown fed by a source, autocomplete box, source editor, container picker for pod logs, `--secrets <file>` | `inputs.oworld.json` |
| 23 Docker | `objectworld.docker`: connection, containers/images/volumes, logs, details, start/stop/restart/remove, health | `docker.oworld.json` |
| 25 GitHub Actions | `objectworld.github`: connection, runs, jobs, job log, artifact download, re-run/cancel, alerts | `github.oworld.json` |
| 24 Git | `objectworld.git`: repositories, history, changes and diffs, fetch and pull | `git.oworld.json` |
| 26 SSH hosts | `objectworld.ssh`: host, disks/memory/services, logs, saved commands, restart, health | `ssh.oworld.json` |

Nothing was deferred. Spec 21 was not agreed and was not built.

## Check by hand

Much of this has only met fakes. In order of how much I would want it checked:

1. **SSH:** the real `ssh` was never run, and none of the shell scripts has run on a real Linux. Try a host you don't
   mind about: the connection test, the three status tables, a journal and a file log, one saved command, and a service
   restart (it needs a `sudo` rule without a password unless you sign in as root). Also see that an unknown host key and
   a key with a password give a clear message rather than hanging.
2. **Docker:** Docker wasn't running, so nothing met a real engine. Run the tests once with `OBJECTWORLD_DOCKER_LIVE=1`
   (it makes and removes one `alpine:3` container), then open the sample: events updating the table, logs of a container
   with and without a terminal, CPU and memory.
3. **GitHub:** no request ever went to GitHub. Check runs and jobs of a real repository, a job log and an artifact
   download with a token (the redirect to GitHub's storage), and the rate-limit line without a token.
4. **Git:** only throwaway repositories with folder remotes. Check a remote that needs a sign-in (it should say so, not
   prompt or hang), one over SSH, and a large folder of repositories.
5. **Pod container picker:** fake cluster only.
6. **Ctrl+Enter** in the source editor: tested headless only; UI Automation can't press keys.

The other things above, and each sample, were driven in the running app through UI Automation.

## Choices made where a spec left things open

**Spec 22**
- Completion offers `world` and `desktop`, inserts `sum` and the like as `sum("")`, and leaves out duplicate names.
- A dropdown clears a selection that is no longer in its data (not a bound one), skips empty values and shows at most
  1,000. The autocomplete box has no `labelColumn`, never clears `selected`, and suggests at most 50.
- The source editor stores its text on a pause or on leaving, up to 1,000,000 characters.
- A picked pod container isn't saved; for a deployment the containers are those of its first pod. SDK 1.9.

**Spec 23**
- The engine's address comes only from `DOCKER_HOST` or the default pipe. No Docker contexts, TLS or SSH.
- Health rules are fixed. Exit codes 137 and 143 don't count unless out of memory. "Keeps restarting" is three or more
  automatic restarts and still restarting, or started in the last ten minutes. Removing never forces.

**Spec 25**
- One GitHub object per world, at most 20 repositories. Alerts look only at the runs listed; cancelled and skipped runs
  don't change them. Polling waits at most an hour for the rate limit.

**Spec 24**
- Repositories up to four folders down, at most 100. Untracked files count as uncommitted and refuse a pull. Fetch and
  pull ask no confirmation, as the spec asks for none.

**Spec 26**
- Other objects point at their SSH host with a `host` reference. Fields are quoted shell variables set before the
  command (`du -sh "$folder"`), not text put into it. A status table picks up a changed host address within 30 seconds.

**All**
- Row menus are a data grid's `rowActions` with a short script, as in the Kubernetes sample.

## Worth knowing

- During one test run another program (Wireshark, about 174 GB of committed memory) left so little memory that tests
  failed with `OutOfMemoryException`. It was left alone; running the test projects one at a time (`-m:1`) was green.
- Your published copy in `artifacts\publish` was running during the work and was not touched.
