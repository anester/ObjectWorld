# Spec 24: Git repositories

**Status:** agreed 2026-12-14. Depends on Spec 17.
**Idea:** one view of all your repositories: what is uncommitted, unpushed or behind.

An extension, `objectworld.git`, running the installed `git`, so your own credentials and settings
apply. No new package.

| Task | State |
|---|---|
| 24.1 Repositories table | Not started |
| 24.2 Changes, history and diffs | Not started |
| 24.3 Fetch and pull | Not started |
| 24.4 Sample, help, checks | Not started |

## 1. Objects

| Object | What it is |
|---|---|
| **Repositories** | A live table of every repository under a folder you choose: branch, uncommitted, ahead, behind |
| **History** | Commits of one repository |
| **Changes** | Changed files of one repository, and the diff of one file |

## 2. Changes

- **Fetch** and **Pull** (fast-forward only), from a row's menu or for all rows.
- Pull is refused when there are uncommitted changes or the branches have diverged.
- Each is written to the activity log.
- A repository's hooks can run on pull, so fetch and pull work only in a trusted world.
- Git never prompts in the background: a repository needing a password reports that it does.

## 3. Not included

Commit, push, merge, rebase, branch switching and anything that discards work.
