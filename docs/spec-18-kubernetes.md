# Spec 18: Kubernetes (watching)

**Status:** draft 2026-12-13. Not agreed. Depends on Spec 17.
**Idea:** build the Kubernetes views you want, instead of using a generic tool. This spec only
watches; changing things is Spec 19.

An extension, `objectworld.kubernetes`, on the official .NET client (`KubernetesClient`,
Apache-2.0).

| Task | State |
|---|---|
| 18.1 Cluster object and typed queries | Not started |
| 18.2 Resources: live tables | Not started |
| 18.3 Logs and details | Not started |
| 18.4 Health and alerts, including Argo CD status | Not started |
| 18.5 Port-forward | Not started |
| 18.6 Sample, help, checks | Not started |

## 1. Objects

| Object | What it is |
|---|---|
| **Cluster** | A kubeconfig context. Read-only: this spec can't change anything |
| **Resources** | A live table of one kind (pods, deployments, services, events, nodes, …), by namespace and label |
| **Pod logs** | A source for the log viewer: a pod, or every pod of a deployment |
| **Cluster health** | Green, amber or red, with the reasons |
| **Port-forward** | A local address for a service in the cluster, for HTTP endpoints and browsers |

## 2. In scripts

```csharp
var cluster = World.Find<ClusterObject>("Test");
var bad = (await cluster.PodsAsync("demo")).Where(p => !p.Ready || p.Restarts > 3);
foreach (var pod in bad)
    Print($"{pod.Name}: {pod.Reason}");
```

Names and shapes are a sketch.

## 3. Details

Selecting a row can show the object's YAML, its events and its logs, through bindings (Spec 17 §1).
Secret values are never shown; only names and keys.

## 4. Health and alerts

Raised into Spec 17's alerts list: crash loops, failed image pulls, pods pending too long,
deployments short of replicas, nodes not ready, warning events.

**Argo CD:** if the cluster has Argo CD `Application` resources, their sync and health status are
read through the same connection. Out of sync or degraded raises an alert. No separate sign-in.

## 5. Safety

- The kubeconfig is read where it is; its credentials are never copied into a world.
- A world only connects when trusted, like a database.
- Tests run against a local test cluster, in one namespace.

## 6. Questions

- Which problems deserve a pop-up, and which only a place in the list?
- Are several clusters shown side by side on one desktop?
