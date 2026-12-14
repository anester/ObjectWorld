# Spec 23: Docker

**Status:** agreed 2026-12-14. Depends on Spec 17.
**Idea:** see and handle local containers without the command line.

An extension, `objectworld.docker`, talking to the Docker Engine API directly (the named pipe on
Windows, or a `DOCKER_HOST` address). No new package.

| Task | State |
|---|---|
| 23.1 Connection object | Not started |
| 23.2 Containers, images and volumes as live tables | Not started |
| 23.3 Container logs and details | Not started |
| 23.4 Start, stop, restart, remove | Not started |
| 23.5 Health and alerts | Not started |
| 23.6 Sample, help, checks | Not started |

## 1. Objects

| Object | What it is |
|---|---|
| **Docker** | The connection. One per world or app. Read-only by default |
| **Containers** | A live table: containers (with Compose project), images or volumes, filtered by label |
| **Container logs** | A source for the log viewer |
| **Container details** | Settings, ports, mounts, CPU and memory. Environment values are hidden |

## 2. Changes

Start, stop, restart and remove, from a row's menu, under the rules of Spec 19 §1: read-only until
turned off, each change confirmed and written to the activity log.

## 3. Health

A container that exited with an error or keeps restarting pops up; an unhealthy one is listed.

## 4. Not included

Building or pulling images, running new containers, Compose up and down, and `exec`.
