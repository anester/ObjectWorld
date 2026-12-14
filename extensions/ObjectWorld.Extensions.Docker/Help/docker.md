---
id: docker
types: docker.engine
path: Docker
keywords: docker, containers, images, volumes, engine, compose
order: 320
---
# Docker

The local Docker engine. A world (and an app) has at most one Docker object, and the other Docker
objects use it without being told which.

The engine is reached over its named pipe (`npipe:////./pipe/docker_engine`), or at the address in the
`DOCKER_HOST` environment variable (`npipe://`, `unix://` or `tcp://`). Docker contexts, TLS and SSH
addresses aren't read. The address is never a property, so a world can't point it somewhere else.

It connects only when the world is trusted. **Test connection** shows the engine's version.

- `readOnly`: on by default; while on, nothing can be changed.

## Changing containers

Turn `readOnly` off first. Every change asks, naming the container, and is recorded in `activity.log`
in the data folder. Removing is only for stopped containers, and leaves their volumes and image.

```csharp
var docker = World.Find<DockerObject>("Docker");
await docker.RestartAsync("shop-web-1");   // StartAsync, StopAsync and RemoveAsync too
```

## From a row's menu

Give a grid over Containers `rowActions` such as `Start, Stop, Restart, Remove`, and on **RowAction**:

```csharp
var data = (MapValue)Event.Data!;
var name = ((MapValue)data.Entries["row"]).Entries["name"].ToString()!;
var docker = World.Find<DockerObject>("Docker");
switch (data.Entries["action"].ToString())
{
    case "Start": await docker.StartAsync(name); break;
    case "Stop": await docker.StopAsync(name); break;
    case "Restart": await docker.RestartAsync(name); break;
    case "Remove": await docker.RemoveAsync(name); break;
}
```
