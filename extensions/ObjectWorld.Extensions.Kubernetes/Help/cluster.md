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

## Changing things

A cluster is read-only until you turn `readOnly` off. Every change then asks first, naming the cluster,
namespace and object; with `confirmByName` on (for production) you also type the cluster's name (its
title). Each change is recorded in `activity.log` in the data folder.

```csharp
await cluster.RestartAsync("demo", "shop");
await cluster.ScaleAsync("demo", "shop", 3);
await cluster.DeleteAsync("pods", "demo", "shop-1");
await cluster.ApplyAsync(@"C:\work\shop.yaml", "demo");   // or a folder; shows the differences first
```

## From a row's menu

Give a grid over Resources `rowActions` such as `Restart, Scale, Delete`, and on **RowAction**:

```csharp
var data = (MapValue)Event.Data!;
var row = (MapValue)data.Entries["row"];
var name = row.Entries["name"].ToString()!;
var cluster = World.Find<ClusterObject>("Cluster");
switch (data.Entries["action"].ToString())
{
    case "Restart": await cluster.RestartAsync("demo", name); break;                  // a deployment
    case "Scale": await cluster.ScaleAsync("demo", name, int.Parse(await Alerts.PromptAsync("Replicas?") ?? "1")); break;
    case "Delete": await cluster.DeleteAsync("deployments", "demo", name); break;
}
```
