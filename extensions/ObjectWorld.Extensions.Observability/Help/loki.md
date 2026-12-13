---
id: loki
types: obs.loki
path: Observability
keywords: loki, monitoring, observability, alerts, logs, queues
order: 403
---
# Loki logs

A LogQL query over the last `minutes`; with `follow` new lines keep arriving. Set a log viewer's `source` to it, or a data grid's for time, line and labels.

Set `address` to the server (a port-forward address works). `authSecret` names a secret holding
`user:password` or a token. It only reads, and only connects in a trusted world.
