---
id: github-runs
types: github.runs, github.jobs
path: GitHub Actions
keywords: github, actions, workflow, runs, jobs, steps, branch, build, rate limit
order: 331
---
# Workflow runs and jobs

Both need a GitHub object in the same world, and are sources for a data grid.

**Workflow runs** lists the latest runs of the `repositories` (`owner/name`, separated by commas):
workflow, branch, result (the status until it ends), title, event, seconds, start and `id`. `branch`
shows one branch only; `perRepository` says how many runs of each.

It asks every `intervalSeconds`, and less often when GitHub's rate limit gets low, so that what is left
lasts until it is renewed; `rateLimit` says how things stand.

**Jobs** lists one run's jobs, each followed by its steps (`number` 0 is the job itself). Give it the
`repository` and the `run`, e.g. `{Grid.row.repository}` and `{Grid.row.id}` of a grid over the runs.
