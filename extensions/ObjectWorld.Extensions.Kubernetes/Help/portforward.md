---
id: portforward
types: k8s.portforward
path: Kubernetes
keywords: kubernetes, port-forward, forward, local address, service, tunnel, localhost
order: 304
---
# Port-forward

A local address for a service in the cluster: set `namespace`, `service` (or `pod`) and its `port`.
`address` is then `http://127.0.0.1:…`; bind an HTTP endpoint's `baseUrl` or a browser's `url` to it,
e.g. `{Grafana.address}`. It listens only on this computer, and only in a trusted world.
`localPort` fixes the local port; 0 picks a free one.
