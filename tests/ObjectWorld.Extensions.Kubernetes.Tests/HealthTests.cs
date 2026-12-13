namespace ObjectWorld.Extensions.Kubernetes.Tests;

/// <summary>Spec 18.4: the health rules, on made-up data.</summary>
public class HealthTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private static PodInfo Pod(string name, string status = "Running", string reason = "", long restarts = 0, string space = "demo") =>
        new(space, name, reason.Length == 0, status, reason, restarts, "", Now.AddHours(-1));

    [Fact]
    public void EachProblem_IsFound_AndIgnoredNamespacesAreNot()
    {
        var restarts = new Dictionary<string, (long, DateTimeOffset?)> { ["demo/web"] = (1, null) };
        var state = new ClusterState(
            [Pod("mail", reason: "CrashLoopBackOff"), Pod("job", "Pending"), Pod("img", reason: "ErrImagePull"), Pod("web", restarts: 2), Pod("loop", reason: "Error", restarts: 4), Pod("noise", reason: "CrashLoopBackOff", space: "other")],
            [new("demo", "shop", 2, 0, 0, null), new("demo", "api", 2, 1, 2, null), new("demo", "fine", 1, 1, 1, null)],
            [new("node-a", false, "", null)],
            [new("demo", "e", "Warning", "BackOff", "Pod/mail", "Back-off", 3, Now), new("demo", "old", "Warning", "Old", "Pod/x", "", 1, Now.AddHours(-1))],
            [new("argocd", "shop", "OutOfSync", "Healthy"), new("argocd", "ok", "Synced", "Healthy")]);

        var found = HealthRules.Evaluate(state, TimeSpan.FromMinutes(5), new HashSet<string> { "other" }, restarts, Now);

        Assert.Equal(
            ["crashLooping:demo/mail", "podPending:demo/job", "imagePull:demo/img", "podRestarted:demo/web", "crashLooping:demo/loop", "noReadyReplicas:demo/shop",
                "partlyReady:demo/api", "nodeNotReady:node-a", "warningEvents:demo/Pod/mail/BackOff", "argoCd:argocd/shop"],
            found.Select(f => f.Key));
    }
}
