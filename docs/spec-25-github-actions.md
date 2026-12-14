# Spec 25: GitHub Actions

**Status:** agreed 2026-12-14. Depends on Spec 17.
**Idea:** see which builds pass or fail, and why, without opening GitHub.

An extension, `objectworld.github`, on GitHub's REST API. No new package.

| Task | State |
|---|---|
| 25.1 Connection, token and rate limit | Not started |
| 25.2 Runs and jobs | Not started |
| 25.3 Logs and downloads | Not started |
| 25.4 Re-run and cancel | Not started |
| 25.5 Alerts | Not started |
| 25.6 Sample, help, checks | Not started |

## 1. Objects

| Object | What it is |
|---|---|
| **GitHub** | The connection: a token held as a secret. Read-only by default. Public repositories work without a token, within GitHub's low limit |
| **Workflow runs** | A live table across the repositories you list: workflow, branch, result, duration |
| **Jobs** | The jobs and steps of a run |
| **Job log** | A source for the log viewer |

Downloading a run's artifacts and reading logs need a token.

## 2. Changes

Re-run failed jobs, re-run all and cancel, under the rules of Spec 19 §1.

## 3. Alerts

A run that fails on a watched branch pops up. Polling slows down as the rate limit gets low, and
the source says so.

## 4. Not included

Pull requests, issues, releases, starting a workflow and editing workflow files.
