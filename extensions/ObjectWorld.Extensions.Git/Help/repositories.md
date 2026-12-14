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
