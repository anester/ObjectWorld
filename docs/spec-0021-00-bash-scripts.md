# Spec 21: Bash scripts in the script runner

**Status:** draft 2026-12-13. Not agreed. Depends on Spec 19.
**Idea:** the script runner (Spec 19 §5) runs bash scripts as well as PowerShell ones.

| Task | State |
|---|---|
| 21.1 Choosing the shell: Git Bash or WSL | Not started |
| 21.2 Fields from a script's parameters | Not started |
| 21.3 Running and streaming output | Not started |
| 21.4 Help and checks | Not started |

## 1. Shell

Uses Git Bash or WSL, chosen on the runner. Windows paths are converted for the one in use. If
neither is installed, it says so.

## 2. Parameters

Bash scripts don't declare parameters, so fields come from an optional comment block at the top:

```bash
# @param env  Environment to deploy to (dev|test)
# @param tag  Image tag
```

Values are passed as positional arguments, in that order, never pasted into the command text.
Without a block there is one box for arguments.

## 3. Same rules as PowerShell

Trusted worlds only, the full command shown before running, and each run in the activity log.
