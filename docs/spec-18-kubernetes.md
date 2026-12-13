# Spec 18: Kubernetes (watching)

**Status:** draft 2026-12-13. Main decisions made; not yet agreed as a whole. Depends on Spec 17.
**Idea:** build the Kubernetes views you want, instead of using a generic tool. This spec only
watches; changing things is Spec 19.

All of it is an extension, `objectworld.kubernetes`, on the official .NET client
(`KubernetesClient`, Apache-2.0). Anything it needs from the app itself is added to the extension
SDK, not special-cased for Kubernetes.

| Task | State |
|---|---|
| 18.1 Cluster object and typed queries | Not started |
| 18.2 Resources: live tables | Not started |
| 18.3 Logs and details | Not started |
| 18.4 Health and alerts, including Argo CD status | Not started |
| 18.5 Port-forward | Not started |
| 18.6 Sample, help, checks | Not started |

## 1. One cluster per world or app

A world has at most one **Cluster** object, and so does an app; adding a second is refused. The
other objects use it without being told which. The window title names the cluster, with a colour you
choose, so test and production don't look alike.

To watch another cluster, use another world, or an app with its own Cluster. An app's alerts pop up
while it's running; to list them on the desktop too, it publishes them on a queue (Spec 14).

## 2. Objects

| Object | What it is |
|---|---|
| **Cluster** | A kubeconfig context. Read-only: this spec can't change anything |
| **Resources** | A live table of one kind (pods, deployments, services, events, nodes, …), by namespace and label |
| **Pod logs** | A source for the log viewer: a pod, or every pod of a deployment |
| **Cluster health** | Green, amber or red, with the reasons |
| **Port-forward** | A local address for a service in the cluster, for HTTP endpoints and browsers |

## 3. In scripts

```csharp
var cluster = World.Find<ClusterObject>("Cluster");
var bad = (await cluster.PodsAsync("demo")).Where(p => !p.Ready || p.Restarts > 3);
foreach (var pod in bad)
    Print($"{pod.Name}: {pod.Reason}");
```

Names and shapes are a sketch.

## 4. Details

Selecting a row can show the object's YAML, its events and its logs, through bindings (Spec 17 §1).
Secret values are never shown; only names and keys.

## 5. Health and alerts

Each problem is a **rule** set to **Pop up**, **List** or **Off**, on the Cluster health object.
Thresholds and ignored namespaces can be changed too.

| Rule | Default |
|---|---|
| Pod crash-looping | Pop up |
| Image pull failed | Pop up |
| Deployment with no ready replicas | Pop up |
| Node not ready | Pop up |
| Pod restarted | List |
| Pod pending longer than 5 minutes | List |
| Deployment partly ready | List |
| Warning event | List |
| Argo CD application out of sync or degraded | List |

**Argo CD:** if the cluster has Argo CD `Application` resources, their sync and health status are
read through the same connection. They follow the Argo CD rule above. No separate sign-in.

## 6. Safety

- The kubeconfig is read where it is; its credentials are never copied into a world.
- A world only connects when trusted, like a database.
- Tests run against a local test cluster, in one namespace.
