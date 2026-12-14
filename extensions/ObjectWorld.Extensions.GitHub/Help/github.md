---
id: github
types: github.connection
path: GitHub Actions
keywords: github, actions, ci, builds, workflow, token, rate limit
order: 330
---
# GitHub

The connection to GitHub. A world (and an app) has at most one GitHub object, and the other GitHub
objects use it without being told which. It talks to `api.github.com` only, and only when the world is
trusted.

- `tokenSecret`: the name of a secret holding a token (Edit → Secrets). The token itself is never in
  the world. A fine-grained token needs *Actions* read access, and write access to re-run or cancel.
  Without one only public repositories work, within GitHub's limit of 60 requests an hour.
- `readOnly`: on by default; while on, nothing can be re-run or cancelled.

**Test connection** says how many requests are left.

## Re-running and cancelling

Turn `readOnly` off first; the token needs write access to *Actions*. Every change asks, naming the run
and repository, and is recorded in `activity.log` in the data folder.

```csharp
var github = World.Find<GitHubObject>("GitHub");
await github.RerunFailedAsync("example/shop", 123456);   // RerunAsync and CancelAsync too
```

From a grid over the runs, give it `rowActions` such as `Re-run failed, Re-run all, Cancel`, and on
**RowAction**:

```csharp
var data = (MapValue)Event.Data!;
var row = (MapValue)data.Entries["row"];
var repository = row.Entries["repository"].ToString()!;
var run = long.Parse(row.Entries["id"].ToString()!);
var github = World.Find<GitHubObject>("GitHub");
switch (data.Entries["action"].ToString())
{
    case "Re-run failed": await github.RerunFailedAsync(repository, run); break;
    case "Re-run all": await github.RerunAsync(repository, run); break;
    case "Cancel": await github.CancelAsync(repository, run); break;
}
```
