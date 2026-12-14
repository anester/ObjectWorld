---
id: docker-health
types: docker.health
path: Docker
keywords: docker, health, alerts, restarting, exited, unhealthy, crash
order: 323
---
# Docker health

Looks at the containers every 15 seconds, and raises alerts that clear when the problem goes away.

- A container that **exited with an error** pops up. Exit codes 137 and 143, the usual end of a
  container told to stop, don't count, unless it ran out of memory.
- One that **keeps restarting** pops up: three or more automatic restarts, and still restarting or
  started in the last ten minutes.
- An **unhealthy** one (its health check fails) is listed.

`color` is green, orange or red and `reasons` says why, for bindings. `labels` watches only containers
with those labels; `ignored` leaves names out.
