---
id: cluster
types: k8s.cluster
path: Kubernetes
keywords: kubernetes, k8s, cluster, kubeconfig, context, pods, deployments, services, events, nodes
order: 300
---
# Cluster

The world's Kubernetes cluster. A world (and an app) has at most one, and the other Kubernetes objects
use it without being told which. It only reads: nothing in the cluster can be changed.

- `context`: the kubeconfig context; empty for the file's current one. The file is the one `KUBECONFIG`
  names, else `.kube/config` in your profile. Its credentials are never copied into the world.
- `title` and `color`: shown in the window's title and as a band under the toolbar, so test and
  production don't look alike.

It connects only when the world is trusted. **Test connection** shows the server's version.

```csharp
var cluster = World.Find<ClusterObject>("Cluster");
var bad = (await cluster.PodsAsync("demo")).Where(p => !p.Ready || p.Restarts > 3);
foreach (var pod in bad)
    Print($"{pod.Name}: {pod.Reason}");
```

`PodsAsync`, `DeploymentsAsync`, `ServicesAsync` and `EventsAsync` take a namespace (empty for all);
`NodesAsync` lists the nodes.
