---
id: docker-logs
types: docker.logs, docker.details
path: Docker
keywords: docker, container, logs, inspect, ports, mounts, cpu, memory, environment
order: 322
---
# Container logs and details

Both take `container`, a container's name or id. Bind it to a grid over Containers, e.g.
`{Grid.row.name}`.

**Container logs** is a source for a log viewer's `source`. It starts with the last `tail` lines of
both outputs, follows them, and carries on after the container restarts.

**Container details** has, every few seconds:

- `details`: image, state, restarts, command, ports, mounts, networks, labels and the names of the
  environment variables. Their values are never shown.
- `cpu`: percent of one processor, as `docker stats` counts it.
- `memory`: megabytes in use, without the file cache.
