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
