using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensions.Ssh.Tests;

/// <summary>Spec 26.1 and 26.2: the host, the ssh it runs, and the status tables.</summary>
public sealed class HostTests : IAsyncDisposable
{
    private readonly SshWorld _ssh = new();

    public ValueTask DisposeAsync() => _ssh.DisposeAsync();

    [Fact]
    public async Task Test_AsksTheHost_AndItIsReadOnlyByDefault()
    {
        _ssh.Fake.Answer("uname", "Linux 6.1\n");
        var host = _ssh.Host();

        Assert.True(host.ReadOnly);
        Assert.Equal("Linux 6.1", await host.TestAsync());
        Assert.Equal("web-test", Assert.Single(_ssh.Fake.Ran).Host);
    }

    [Fact]
    public async Task AnUntrustedWorld_DoesNotConnect()
    {
        _ssh.Trusted = false;
        var host = _ssh.Host();

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.TestAsync());
        Assert.Empty(_ssh.Fake.Ran);
    }

    [Theory]
    [InlineData("-oProxyCommand=calc")]
    [InlineData("web test")]
    [InlineData("user@-web")]
    [InlineData("")]
    public void WhatCouldBeAnOption_IsNoHost(string text) => Assert.Throws<InvalidOperationException>(() => OpenSsh.Host(text));

    [Theory]
    [InlineData("web-test")]
    [InlineData("deploy@web-test.example.invalid")]
    [InlineData("root@[fe80::1%eth0]")]
    public void NamesAndUsersAtHosts_AreHosts(string text) => Assert.Equal(text, OpenSsh.Host(text));

    [Fact]
    public void Values_AreOneQuotedWord() => Assert.Equal("'it'\\''s; $(rm -rf x)'", OpenSsh.Quote("it's; $(rm -rf x)"));

    [Theory]
    [InlineData("Host key verification failed.", "Connect once with ssh")]
    [InlineData("deploy@web: Permission denied (publickey).", "SSH agent")]
    public void SshsFailures_AreSaidInWords(string error, string expected) =>
        Assert.Contains(expected, OpenSsh.Problem(new(255, "", error)));

    [Fact]
    public async Task TheProgram_GetsSafeOptions_AndTheScriptOnStandardInput()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "The stand-in is a .cmd file.");
        var folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "objectworld-tests", "ssh", Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            // A stand-in for ssh: prints its arguments, then what it reads.
            var fake = Path.Combine(folder, "ssh.cmd");
            File.WriteAllText(fake, "@echo off\r\necho %*\r\nfindstr \"^\"\r\n");

            var result = await new OpenSsh(() => fake).RunAsync("web-test", "echo one\r\necho two", TimeSpan.FromSeconds(30), CancellationToken.None);

            Assert.Equal(0, result.ExitCode);
            Assert.Contains("BatchMode=yes", result.Output);
            Assert.Contains("StrictHostKeyChecking=yes", result.Output);
            Assert.Contains("-- web-test \"sh -s\"", result.Output);
            Assert.Contains("echo one\r\necho two", result.Output.ReplaceLineEndings("\r\n"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private const string Df = """
        Filesystem     1024-blocks    Used Available Capacity Mounted on
        /dev/sda1        102400000 92160000  10240000      90% /
        tmpfs              4000000        0   4000000       0% /dev/shm
        /dev/sdb1         20480000  1024000  19456000       5% /srv/my data
        """;

    [Fact]
    public void Answers_AreRead()
    {
        var disks = StatusTables.ParseDisks(Df);
        Assert.Equal(["/", "/srv/my data"], disks.Select(d => d.Mount));
        Assert.Equal((100000, 90000, 90), (disks[0].SizeMb, disks[0].UsedMb, disks[0].Percent));

        var memory = StatusTables.ParseMemory("MemTotal: 8192000 kB\nMemFree: 1 kB\nMemAvailable: 2048000 kB\n0.50 0.25 0.10 1/200 999\n");
        Assert.Equal((8000, 2000, 75.0, 0.5), (memory.TotalMb, memory.AvailableMb, memory.UsedPercent, memory.Load1));

        var service = Assert.Single(StatusTables.ParseServices("● shop.service loaded failed failed The shop\nshop.socket loaded active listening x\n"));
        Assert.Equal(("shop.service", "failed", "The shop"), (service.Unit, service.Active, service.Description));
    }

    [Fact]
    public async Task Status_IsATable_OfTheReferredHost_InItsOwnWorld()
    {
        _ssh.Fake.Answer("df -P", Df);
        var host = _ssh.Host();
        var id = _ssh.Add(SshExtension.StatusType, "Disks", host.Id);
        var status = new HostStatusObject(_ssh.World, id);
        // An app's status can't see the world's host. Made before any await, on the test's own thread.
        var app = new SshWorld();
        try
        {
            var appStatus = app.Add(SshExtension.StatusType, "Disks");

            _ssh.World.GetRuntime<HostStatusRuntime>(id).Connect();
            app.World.GetRuntime<HostStatusRuntime>(appStatus).Connect();

            Assert.True(_ssh.RunUntil(() => status.Result is { RowCount: 2 }));
            Assert.True(app.RunUntil(() => app.World.GetRuntime<HostStatusRuntime>(appStatus).State == LiveState.Failed));
            Assert.Empty(app.Fake.Ran);
        }
        finally
        {
            await app.DisposeAsync();
        }
    }
}
