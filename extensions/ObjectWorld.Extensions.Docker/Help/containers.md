---
id: docker-containers
types: docker.containers
path: Docker
keywords: docker, containers, images, volumes, compose, project, labels, grid, table
order: 321
---
# Containers

A live table of the engine's containers, images or volumes. It needs a Docker object in the same world.

- `kind`: `containers` (running and stopped, with their Compose `project` and `service`), `images` or
  `volumes`.
- `labels`: only what has these labels, e.g. `com.docker.compose.project=shop`; several are separated
  by commas, and all must match.

Point a data grid's `source` at it. It follows the engine's events, so it changes as containers do.

```csharp
var containers = World.Find<ContainersObject>("Containers");
Print(containers.Result?.RowCount);
```
