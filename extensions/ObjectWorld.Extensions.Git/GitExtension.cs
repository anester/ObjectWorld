using ObjectWorld.Core;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Git.GitExtension))]

namespace ObjectWorld.Extensions.Git;

public sealed class GitExtension : IObjectWorldExtension
{
    public const string RepositoriesType = "git.repositories";

    private static PropertyDefinition Interval(long initial) => new("intervalSeconds", ValueKind.Int, WorldValue.Of(initial),
        validator: v => v is IntValue { Value: >= GitPollingRuntime.MinInterval and <= 86400 } ? null : "Between 5 and 86400.")
    {
        Description = "How often to look again.",
    };

    private static PropertyDefinition Setting(string name, string description) =>
        new(name, ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(1000)) { Description = description };

    public static readonly ObjectTypeDefinition Repositories = new(RepositoriesType, "Repositories", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("folder", "The folder to look for repositories in, as a full path."),
            Interval(30),
            .. DataSources.LiveProperties,
        ])
    {
        Category = "Git",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
    };

    public const string HistoryType = "git.history";
    public const string ChangesType = "git.changes";

    public static readonly ObjectTypeDefinition History = new(HistoryType, "Git history", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("repository", "The repository's folder, as a full path; bind it to a grid's row."),
            new PropertyDefinition("count", ValueKind.Int, WorldValue.Of(100L), validator: v => v is IntValue { Value: >= 1 and <= 1000 } ? null : "Between 1 and 1000.")
            {
                Description = "How many commits to list.",
            },
            Interval(60),
            .. DataSources.LiveProperties,
        ])
    {
        Category = "Git",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
    };

    public static readonly ObjectTypeDefinition Changes = new(ChangesType, "Git changes", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            Setting("repository", "The repository's folder, as a full path; bind it to a grid's row."),
            Setting("file", "The changed file whose diff to show."),
            new PropertyDefinition("diff", ValueKind.String, WorldValue.Of(""), persisted: false) { Description = "The chosen file's diff." },
            Interval(15),
            .. DataSources.LiveProperties,
        ])
    {
        Category = "Git",
        Icon = "Table",
        Capabilities = [DataSources.Capability],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(History)
            .WithHandle((world, id) => new HistoryObject(world, id))
            .WithRuntime(context => new HistoryRuntime(context));
        builder.AddType(Changes)
            .WithHandle((world, id) => new ChangesObject(world, id))
            .WithRuntime(context => new ChangesRuntime(context));
        builder.AddType(Repositories)
            .WithHandle((world, id) => new RepositoriesObject(world, id))
            .WithRuntime(context => new RepositoriesRuntime(context));
        builder.AddScriptImport("ObjectWorld.Extensions.Git");
        builder.AddHelpResources(typeof(GitExtension).Assembly);
    }
}
