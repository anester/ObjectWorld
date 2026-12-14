---
id: git-repositories
types: git.repositories
path: Git
keywords: git, repositories, branch, uncommitted, ahead, behind, pull, fetch
order: 340
---
# Repositories

A live table of every Git repository under `folder` (up to four folders down): branch, how many files
are uncommitted, and how far it is ahead of and behind its upstream. It runs your installed `git`, so
your own credentials and settings apply, and only in a trusted world. Links aren't followed.

It looks again every `intervalSeconds`. `ahead` and `behind` are as of the last fetch.

## Fetch and pull

From a script, for one repository (by `name` or `path` in the table) or all of them:

```csharp
var repositories = World.Find<RepositoriesObject>("Repositories");
await repositories.FetchAsync("shop");
await repositories.PullAsync("shop");
foreach (var line in await repositories.PullAllAsync())
    Print(line);                         // what couldn't be pulled, and why
```

Pull only fast-forwards. It is refused with uncommitted changes, when the branches have diverged, or
without an upstream. A repository's hooks can run, so this works only in a trusted world. git never
asks for a password here: a repository that needs one says so. Each fetch and pull is written to
`activity.log`.

From a grid, give it `rowActions` such as `Fetch, Pull`, and on **RowAction**:

```csharp
var data = (MapValue)Event.Data!;
var path = ((MapValue)data.Entries["row"]).Entries["path"].ToString()!;
var repositories = World.Find<RepositoriesObject>("Repositories");
if (data.Entries["action"].ToString() == "Pull")
    await repositories.PullAsync(path);
else
    await repositories.FetchAsync(path);
```
