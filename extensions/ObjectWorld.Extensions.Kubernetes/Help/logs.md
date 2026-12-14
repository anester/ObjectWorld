---
id: logs
types: k8s.logs, k8s.details
path: Kubernetes
keywords: kubernetes, logs, pod logs, deployment, follow, yaml, events, details, describe
order: 302
---
# Pod logs and details

**Pod logs** is a source for a **Log viewer**: set the viewer's `source` to it. Give it a `namespace`
and either a `pod` or a `deployment` (every pod's lines, each starting with the pod's name).

With `container` empty, a pod's default container is followed (its
`kubectl.kubernetes.io/default-container` annotation), otherwise its first. When the pod has more
than one, the log viewer has a container list, init containers marked. Choosing there changes only
what is shown, and another pod goes back to the default.

**Resource details** keeps one object's `yaml` and `events` to bind a text box to. Secret values are
hidden.

To follow a grid's selection, bind their settings: `pod` to `{PodGrid.row.name}` and `namespace` to
`{PodGrid.row.namespace}`.
