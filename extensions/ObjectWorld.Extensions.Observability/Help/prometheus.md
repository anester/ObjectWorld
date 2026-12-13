---
id: prometheus
types: obs.prometheus
path: Observability
keywords: prometheus, monitoring, observability, alerts, logs, queues
order: 401
---
# Prometheus query

Runs a PromQL query every few seconds. With `mode` instant it is a table (a column per label, and the value); with range it has time, series and value rows: set a time-series chart's `seriesColumn` to series. A `threshold` such as `> 1000`, crossed for `forMinutes`, raises an alert.

Set `address` to the server (a port-forward address works). `authSecret` names a secret holding
`user:password` or a token. It only reads, and only connects in a trusted world.
