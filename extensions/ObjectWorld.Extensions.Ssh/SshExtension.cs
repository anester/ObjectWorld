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

    public const string LogType = "ssh.log";
    public const string CommandType = "ssh.command";
    public const string HealthType = "ssh.health";

    private static PropertyDefinition Setting(string name, string description, string initial = "", int length = 1000) =>
        new(name, ValueKind.String, WorldValue.Of(initial), validator: PropertyDefinition.MaxLength(length)) { Description = description };

    private static PropertyDefinition Number(string name, string description, long initial, long min, long max) =>
        new(name, ValueKind.Int, WorldValue.Of(initial), validator: v => v is IntValue i && i.Value >= min && i.Value <= max ? null : $"Between {min} and {max}.")
        {
            Description = description,
        };

    public static readonly ObjectTypeDefinition Log = new(LogType, "Host log", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("service", "A systemd service whose journal to follow; or leave empty and name a file."),
            Setting("file", "A file on the host to follow, as a full path."),
            Number("tail", "How many earlier lines to start with.", 200, 0, 5000),
        ])
    {
        StartsWithWorld = true,
        Category = "SSH",
        Icon = "TextBulletList",
        Capabilities = [BuiltInTypes.LogSourceCapability],
        ReferenceSlots = [HostReference()],
    };

    public static readonly ObjectTypeDefinition Command = new(CommandType, "SSH command", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("command", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(10_000))
            {
                Multiline = true,
                Description = "Shell commands; a field is read as a variable, e.g. du -sh \"$folder\".",
            },
            new PropertyDefinition("values", ValueKind.Map, WorldValue.Map([])) { Description = "The fields (name → value), quoted for the remote shell." },
            new PropertyDefinition("output", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "What the last run printed." },
        ])
    {
        Category = "SSH",
        Icon = "Send",
        ReferenceSlots = [HostReference()],
    };

    public static readonly ObjectTypeDefinition Health = new(HealthType, "Host health", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("services", "Services that must be running, separated by commas."),
            Number("diskPercent", "A disk this full is a problem.", 90, 1, 100),
            Number("memoryPercent", "Memory this used is listed.", 90, 1, 100),
            new PropertyDefinition("color", ValueKind.String, WorldValue.Of("gray"), persisted: false) { Description = "green, orange or red." },
            new PropertyDefinition("reasons", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "One line per problem." },
        ])
    {
        StartsWithWorld = true,
        Category = "SSH",
        Icon = "ShieldCheckmark",
        ReferenceSlots = [HostReference()],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Log)
            .WithHandle((world, id) => new HostLogObject(world, id))
            .WithRuntime(context => new HostLogRuntime(context));
        builder.AddType(Command)
            .WithHandle((world, id) => new CommandObject(world, id))
            .WithRuntime(context => new CommandRuntime(context))
            .WithAction<CommandObject>("run", "Run", async (command, ct) => await command.RunAsync(cancellationToken: ct) ?? "Not run.");
        builder.AddType(Health)
            .WithHandle((world, id) => new HostHealthObject(world, id))
            .WithRuntime(context => new HostHealthRuntime(context));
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
