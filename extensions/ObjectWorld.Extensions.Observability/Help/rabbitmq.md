---
id: rabbitmq
types: obs.rabbitmq
path: Observability
keywords: rabbitmq, monitoring, observability, alerts, logs, queues
order: 404
---
# RabbitMQ queues

Queues with depth, consumers and rates, from the management API. `thresholds` holds lines such as `orders > 1000 for 5`, in minutes; `*` is every queue without its own line.

Set `address` to the server (a port-forward address works). `authSecret` names a secret holding
`user:password` or a token. It only reads, and only connects in a trusted world.
