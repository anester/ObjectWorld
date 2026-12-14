---
id: github-logs
types: github.joblog
path: GitHub Actions
keywords: github, actions, job, log, artifacts, download
order: 332
---
# Job logs and artifacts

Both need a token.

**Job log** is a source for a log viewer's `source`. Give it the `repository` and the `job`, e.g.
`{JobGrid.row.jobId}`. GitHub has a job's log once the job has ended; until then it looks again every
30 seconds.

A script can save a run's artifacts, as the zip files GitHub gives, into a folder:

```csharp
var github = World.Find<GitHubObject>("GitHub");
var files = await github.DownloadArtifactsAsync("example/shop", 123456, @"C:\Temp\shop");
```

Nothing is unpacked and no file is written over. The token is sent to GitHub only, not to the server
GitHub sends the download to.
