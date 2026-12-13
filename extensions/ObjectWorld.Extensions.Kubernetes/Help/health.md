---
id: health
types: k8s.health
path: Kubernetes
keywords: kubernetes, health, alerts, crash loop, image pull, replicas, node, pending, restart, argo cd
order: 303
---
# Cluster health

Looks at the world's **Cluster** every 15 seconds. `color` is green, orange or red and `reasons` lists
the problems; bind a **Status light** to them. Problems also go to the **Alerts list** and clear when
resolved.

Each rule is `popup` (a critical alert with a message and Windows notification, and red), `list`
(orange) or `off`:

| Property | Problem | Default |
|---|---|---|
| `crashLooping` | Pod crash-looping | popup |
| `imagePull` | Image pull failed | popup |
| `noReadyReplicas` | Deployment with no ready replicas | popup |
| `nodeNotReady` | Node not ready | popup |
| `podRestarted` | Pod restarted in the last 10 minutes | list |
| `podPending` | Pod pending longer than `pendingMinutes` (5) | list |
| `partlyReady` | Deployment partly ready | list |
| `warningEvents` | Warning event in the last 10 minutes | list |
| `argoCd` | Argo CD application out of sync or degraded | list |

`namespace` limits it to one namespace; `ignoredNamespaces` leaves some out. Argo CD status is read
from the cluster's `Application` resources, when it has them.
