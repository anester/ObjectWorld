using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Ssh.SshExtension))]

namespace ObjectWorld.Extensions.Ssh;

public sealed class SshExtension : IObjectWorldExtension
{
    public const string HostType = "ssh.host";
    public const string StatusType = "ssh.status";
    public const string HostSlot = "host";

    private readonly ISsh _ssh;

    public SshExtension() : this(new OpenSsh(() => Environment.GetEnvironmentVariable(OpenSsh.ProgramVariable)))
    {
    }

    /// <param name="ssh">What reaches hosts; tests pass a fake one.</param>
    public SshExtension(ISsh ssh) => _ssh = ssh;

    private static ReferenceSlotDefinition HostReference() => new(HostSlot) { Description = "The SSH host.", TargetTypes = [HostType] };

    public static readonly ObjectTypeDefinition Host = new(HostType, "SSH host", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("host", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(255))
            {
                Description = "A name from your SSH config, or user@host.",
            },
            new PropertyDefinition("readOnly", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "While on, no saved command runs and no service is restarted.",
            },
        ])
    {
        Category = "SSH",
        Icon = "Server",
    };

    public static readonly ObjectTypeDefinition Status = new(StatusType, "Host status", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("kind", ValueKind.String, WorldValue.Of(StatusTables.Disks), validator: PropertyDefinition.MaxLength(20))
            {
                Description = "disks, memory (with load) or services.",
            },
            new PropertyDefinition("intervalSeconds", ValueKind.Int, WorldValue.Of(30L), validator: v => v is IntValue { Value: >= 5 and <= 86400 } ? null : "Between 5 and 86400.")
            {
                Description = "How often to look again.",
            },
            .. DataSources.LiveProperties,
        ])
    {
        Category = "SSH",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
        ReferenceSlots = [HostReference()],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Host)
            .WithHandle((world, id) => new SshHostObject(world, id))
            .WithRuntime(context => new SshHostRuntime(context, _ssh))
            .WithAction<SshHostObject>("test", "Test connection", async (host, ct) => await host.TestAsync(ct));
        builder.AddType(Status)
            .WithHandle((world, id) => new HostStatusObject(world, id))
            .WithRuntime(context => new HostStatusRuntime(context));
        builder.AddScriptImport("ObjectWorld.Extensions.Ssh");
        builder.AddHelpResources(typeof(SshExtension).Assembly);
    }
}

/// <summary>One host. Nothing connects while the world isn't trusted.</summary>
public sealed class SshHostRuntime(ObjectRuntimeContext context, ISsh ssh) : ObjectRuntime(context)
{
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(60);

    /// <summary>The host another object refers to, in its own world.</summary>
    public static SshHostRuntime Of(WorldRuntime world, ObjectId from) =>
        world.TryGetSnapshot(from) is { } snapshot && snapshot.References.TryGetValue(SshExtension.HostSlot, out var id) && world.TryGetSnapshot(id) is not null
            ? world.GetRuntime<SshHostRuntime>(id)
            : throw new InvalidOperationException("Set its host to an SSH host object.");

    public bool IsTrusted => Context.Services.IsTrusted;

    public ObjectId HostId => Context.Id;

    public string Host => Context.World.GetSnapshot(Context.Id).GetProperty("host").AsString().Trim();

    private ISsh Ssh => IsTrusted ? ssh : throw new InvalidOperationException("The world isn't trusted, so it doesn't connect to a host.");

    public Task<SshResult> RunAsync(string script, CancellationToken cancellationToken) =>
        Ssh.RunAsync(OpenSsh.Host(Host), script, Limit, cancellationToken);

    /// <summary>What the script printed; a failure is thrown in words.</summary>
    public async Task<string> ReadAsync(string script, CancellationToken cancellationToken)
    {
        var result = await RunAsync(script, cancellationToken).ConfigureAwait(false);
        return result.ExitCode == 0 ? result.Output : throw new InvalidOperationException(OpenSsh.Problem(result));
    }

    public IAsyncEnumerable<string> LinesAsync(string script, CancellationToken cancellationToken) =>
        Ssh.LinesAsync(OpenSsh.Host(Host), script, cancellationToken);
}

/// <summary>A Linux server. It changes nothing while <see cref="ReadOnly"/>, and asks before every change.</summary>
public sealed partial class SshHostObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>A name from your SSH config, or <c>user@host</c>.</summary>
    public string Host
    {
        get => GetString("host");
        set => Set("host", WorldValue.Of(value));
    }

    /// <summary>While on, no saved command runs and no service is restarted.</summary>
    public bool ReadOnly
    {
        get => GetBool("readOnly");
        set => Set("readOnly", WorldValue.Of(value));
    }

    /// <summary>Connects, and says what runs there.</summary>
    public async Task<string> TestAsync(CancellationToken cancellationToken = default) =>
        (await Runtime.ReadAsync("uname -sr", cancellationToken).ConfigureAwait(false)).Trim();

    private SshHostRuntime Runtime => World.GetRuntime<SshHostRuntime>(Id);
}
