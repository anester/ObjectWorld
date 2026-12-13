# Spec 20: Prometheus, Loki and RabbitMQ

**Status:** draft 2026-12-13. Not agreed. Depends on Spec 17.
**Idea:** native controls for numbers, logs and queues. Until then, each tool's web page works in an
app with a Browser.

| Task | State |
|---|---|
| 20.1 Prometheus queries and alerts | Not started |
| 20.2 Loki log queries and tail | Not started |
| 20.3 RabbitMQ queues | Not started |
| 20.4 Sample, help, checks | Not started |

## 1. Prometheus

- **Query:** PromQL, instant (a table: one column per label, and the value) or range (series for the
  time-series chart).
- **Alerts:** firing alerts go to the alerts list.

## 2. Loki

LogQL over a time range, or followed live, into the log viewer.

## 3. RabbitMQ

A table of queues with depth, consumers and rates, from the management API, with a warning threshold
per queue. Watching only.

## 4. Questions

- Prometheus's own alerts, or thresholds you set in ObjectWorld, or both?
