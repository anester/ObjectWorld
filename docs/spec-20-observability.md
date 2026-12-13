# Spec 20: Prometheus, Loki and RabbitMQ

**Status:** draft 2026-12-13. Main decisions made; not yet agreed as a whole. Depends on Spec 17.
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
per queue (§4). Watching only.

## 4. Alerts and thresholds

Both, into Spec 17's alerts list:

- **Prometheus's own alerts** show automatically while firing, and clear when they stop.
- **Your thresholds** on a Prometheus query or a RabbitMQ queue, e.g. depth above 1,000 for 5
  minutes.

Each alert rule is set to **Pop up**, **List** or **Off**, like the Kubernetes rules (Spec 18 §5).
By default, Prometheus `critical` alerts pop up and the rest are listed; a new threshold is listed.
