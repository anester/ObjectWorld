---
id: git-history
types: git.history, git.changes
path: Git
keywords: git, history, log, commits, changes, diff, status
order: 341
---
# History and changes

Both take `repository`, a repository's folder. Bind it to a grid over Repositories, e.g.
`{Grid.row.path}`.

**Git history** lists the latest `count` commits: hash, date, author, subject and refs.

**Git changes** lists the changed files with git's two status letters (`??` for a new one). Set `file`,
e.g. `{ChangeGrid.row.file}`, and `diff` holds its changes against the last commit. Outside diff and
text conversion programs aren't run.
