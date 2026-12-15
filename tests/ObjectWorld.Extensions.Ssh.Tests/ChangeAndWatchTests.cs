using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Extensions.Ssh.Tests;

/// <summary>Spec 26.3 to 26.5: logs, saved commands and restarts, health and alerts.</summary>
public sealed class ChangeAndWatchTests : IAsyncDisposable
{
    private readonly SshWorld _ssh = new();
    private readonly List<string> _questions = [];
    private bool _answer = true;

    public ChangeAndWatchTests() => _ssh.World.Alerts.Confirmer = (_, message, _) =>
    {
        _questions.Add(message);
        return Task.FromResult(_answer);
    };

    public ValueTask DisposeAsync() => _ssh.DisposeAsync();

    private CommandObject Command(SshHostObject host, string command)
    {
        var id = _ssh.Add(SshExtension.CommandType, "Size", host.Id, ("command", command));
        _ssh.World.ExecuteOrThrow(new SetPropertyCommand(id, "values", WorldValue.Map([new("folder", WorldValue.Of("/var/log"))])));
        _ssh.Dispatcher.RunPending();
        return new CommandObject(_ssh.World, id);
    }

    [Fact]
    public void Fields_AreQuotedVariables_NeverPartOfTheCommand()
    {
        var script = CommandObject.Script("du -sh \"$folder\"", new Dictionary<string, string> { ["folder"] = "a'; reboot; '" });

        Assert.Equal("folder='a'\\''; reboot; '\\'''\ndu -sh \"$folder\"", script);
        Assert.Throws<InvalidOperationException>(() => CommandObject.Script("x", new Dictionary<string, string> { ["a b"] = "" }));
        Assert.Throws<InvalidOperationException>(() => CommandObject.Script("x", new Dictionary<string, string> { ["PATH"] = "/tmp" }));
    }

    [Fact]
    public async Task AReadOnlyHost_RunsNothing()
    {
        var host = _ssh.Host();
        var command = Command(host, "du -sh \"$folder\"");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => command.RunAsync());

        Assert.Contains("read-only", error.Message);
        Assert.Empty(_questions);
        Assert.Empty(_ssh.Fake.Ran);
    }

    [Fact]
    public async Task ACommand_IsShownInFull_AndRecorded()
    {
        _ssh.Fake.Answer("du -sh", "4.0K\n");
        var host = _ssh.Host();
        host.ReadOnly = false;
        var command = Command(host, "du -sh \"$folder\"");

        // No await before the run has started, so the world is still on the test's thread.
        var run = command.RunAsync();

        Assert.Equal("Run Size on web-test?\n\nfolder='/var/log'\ndu -sh \"$folder\"", Assert.Single(_questions));
        Assert.True(_ssh.RunUntil(() => run.IsCompleted));
        Assert.Equal("4.0K\n", await run);
        Assert.Single(_ssh.World.Activity.Entries);
    }

    [Fact]
    public async Task ARestart_AsksFirst_AndANoDoesNothing()
    {
        _ssh.Fake.Answer("systemctl restart", "");
        var host = _ssh.Host();
        host.ReadOnly = false;

        _answer = false;
        var declined = host.RestartServiceAsync("shop.service");
        _answer = true;
        var restarted = host.RestartServiceAsync("shop.service");
        var bad = host.RestartServiceAsync("x; reboot");

        Assert.False(await declined);
        Assert.True(await restarted);
        await Assert.ThrowsAsync<InvalidOperationException>(() => bad);
        Assert.Contains("sudo -n systemctl restart -- 'shop.service'", Assert.Single(_ssh.Fake.Ran).Script);
    }

    [Fact]
    public void Logs_AreFollowed_AndTheirNamesChecked()
    {
        Assert.Equal("exec journalctl --no-pager -f -n 5 -u 'shop.service'", HostLogRuntime.Script("shop.service", "", 5));
        Assert.Equal("exec tail -n 0 -F -- '/var/log/a b'", HostLogRuntime.Script("", "/var/log/a b", 0));
        Assert.Null(HostLogRuntime.Script("", "", 5));
        Assert.Throws<InvalidOperationException>(() => HostLogRuntime.Script("-x", "", 5));
        Assert.Throws<InvalidOperationException>(() => HostLogRuntime.Script("", "relative", 5));

        _ssh.Fake.Answer("journalctl", "started\nready");
        var host = _ssh.Host();
        var id = _ssh.Add(SshExtension.LogType, "Log", host.Id, ("service", "shop.service"));
        var log = new HostLogObject(_ssh.World, id);

        Assert.True(_ssh.RunUntil(() => log.Lines.Count >= 2));
        Assert.Equal(["started", "ready"], log.Lines.Take(2));
    }

    private const string Unwell = """
        Filesystem 1024-blocks Used Available Capacity Mounted on
        /dev/sda1 1000000 950000 50000 95% /
        === part ===
        MemTotal: 1024000 kB
        MemAvailable: 51200 kB
        9.00 9.00 9.00 1/2 3
        === part ===
        2
        === part ===
        mail.service loaded failed failed Mail
        === part ===
        inactive
        """;

    [Fact]
    public void Health_SaysWhatIsWrong()
    {
        var found = HealthRules.Evaluate("web-test", Unwell, ["shop.service"], 90, 90);

        Assert.Equal(["disk:/", "memory", "load", "failed:mail.service", "inactive:shop.service"], found.Select(f => f.Key));
        Assert.Equal([true, false, false, true, true], found.Select(f => f.PopUp));
        Assert.Throws<InvalidOperationException>(() => HealthRules.Evaluate("web-test", "", [], 90, 90));
    }

    [Fact]
    public void Health_RaisesAlerts_AndKeepsTheColour()
    {
        _ssh.Fake.Answer("nproc", Unwell);
        var host = _ssh.Host();
        var id = _ssh.Add(SshExtension.HealthType, "Health", host.Id, ("services", "shop.service"));
        var health = new HostHealthObject(_ssh.World, id);

        // The watcher can start over once as the settings settle, clearing and raising the alerts again,
        // so the colour alone doesn't say they are all there.
        Assert.True(_ssh.RunUntil(() => health.Color == "red" && _ssh.World.Alerts.All.Count == 5));
    }
}
