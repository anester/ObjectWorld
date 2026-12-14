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
