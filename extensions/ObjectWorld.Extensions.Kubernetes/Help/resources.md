---
id: resources
types: k8s.resources
path: Kubernetes
keywords: kubernetes, resources, live, watch, pods, deployments, services, events, nodes, secrets, table
order: 301
---
# Resources

A live table of one `kind` of resource in the world's **Cluster**, optionally in one `namespace` and
filtered by `labels` (such as `app=shop`). Point a data grid, chart or list at it with `source`. It
follows changes as the cluster reports them; `state` shows off, connecting, live, stale or failed.

Kinds: `pods`, `deployments`, `services`, `events`, `nodes`, `namespaces`, `configmaps`, `secrets`, `statefulsets`,
`daemonsets`, `jobs`, `ingresses` and `applications` (Argo CD). For secrets and config maps only the
key names are shown, never values.

The filters can be bound, e.g. `namespace` to `{Namespaces.selected}`.
