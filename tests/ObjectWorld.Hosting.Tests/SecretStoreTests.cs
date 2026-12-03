using System.Runtime.Versioning;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting.Tests;

[SupportedOSPlatform("windows")]
public sealed class SecretStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "objectworld-tests", "dpapi", Guid.NewGuid().ToString("N"));

    public SecretStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string StorePath => Path.Combine(_dir, "secrets.json");

    [Fact]
    public void Dpapi_RoundTrips_AcrossInstances_AndNeverStoresPlaintext()
    {
        var store = new DpapiSecretStore(StorePath);
        store.Set("orders-db", "Server=x;Password=Plain-Text-Value");

        var reloaded = new DpapiSecretStore(StorePath);
        Assert.Equal(["orders-db"], reloaded.Names);
        Assert.True(reloaded.TryGet("orders-db", out var value));
        Assert.Equal("Server=x;Password=Plain-Text-Value", value);

        var file = File.ReadAllText(StorePath);
        Assert.Contains("orders-db", file);
        Assert.DoesNotContain("Plain-Text-Value", file);
        Assert.DoesNotContain("Password", file);
    }

    [Fact]
    public void RemoveAndChangeNotifications()
    {
        var store = new DpapiSecretStore(StorePath);
        var changes = 0;
        store.Changed += () => changes++;

        store.Set("a", "1");
        store.Set("a", "2");
        Assert.True(store.Remove("a"));
        Assert.False(store.Remove("a"));

        Assert.Equal(3, changes);
        Assert.Empty(new DpapiSecretStore(StorePath).Names);
    }

    [Theory]
    [InlineData("")]
    [InlineData("has space")]
    [InlineData("-leading-dash")]
    [InlineData("semi;colon")]
    public void InvalidNames_AreRejected(string name) =>
        Assert.Throws<ArgumentException>(() => new DpapiSecretStore(StorePath).Set(name, "v"));

    [Fact]
    public void DamagedEntry_ReadsAsNotSet()
    {
        File.WriteAllText(StorePath, """{ "broken": "not-base64-ciphertext!!" }""");
        var store = new DpapiSecretStore(StorePath);

        Assert.Equal(["broken"], store.Names);
        Assert.False(store.TryGet("broken", out _));
    }

    [Fact]
    public void Redactor_MasksCurrentValues_AndFollowsChanges()
    {
        var store = new DpapiSecretStore(StorePath);
        store.Set("key", "sk-ABCDEF");
        store.Set("pin", "123"); // too short to mask safely
        var redactor = SecretRedactor.For(store);

        Assert.Equal("token=•••••• pin=123", redactor.Redact("token=sk-ABCDEF pin=123"));

        store.Set("key", "sk-NEWVALUE");
        Assert.Equal("old sk-ABCDEF new ••••••", redactor.Redact("old sk-ABCDEF new sk-NEWVALUE"));
    }

    [Fact]
    public void DiagnosticsLog_AppliesRedactor_ToMessagesAndExceptions()
    {
        var store = new InMemorySecretStore();
        store.Set("k", "TopSecretValue");
        var log = new DiagnosticsLog { Redactor = store.CreateRedactor().Redact };

        var entry = log.Log(DiagnosticSeverity.Error, "x", "using TopSecretValue", exception: new Exception("bad TopSecretValue"));

        Assert.Equal("using ••••••", entry.Message);
        Assert.Equal("Exception: bad ••••••", entry.ExceptionSummary);
    }

    [Fact]
    public void GetRequired_ExplainsWithoutRevealing()
    {
        var store = new InMemorySecretStore();
        Assert.Contains("No secret is selected", Assert.Throws<InvalidOperationException>(() => store.GetRequired("", "the database")).Message);
        Assert.Contains("'prod' (used for the database) is not set", Assert.Throws<InvalidOperationException>(() => store.GetRequired("prod", "the database")).Message);
    }
}
