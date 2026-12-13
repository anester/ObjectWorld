---
id: promalerts
types: obs.promalerts
path: Observability
keywords: promalerts, monitoring, observability, alerts, logs, queues
order: 402
---
# Prometheus alerts

Shows Prometheus's own alerts in the alerts list while they fire. `critical` ones pop up and the others are listed, unless you set `critical` or `others` to popup, list or off.

Set `address` to the server (a port-forward address works). `authSecret` names a secret holding
`user:password` or a token. It only reads, and only connects in a trusted world.
