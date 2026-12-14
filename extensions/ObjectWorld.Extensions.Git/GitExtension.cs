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

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Repositories)
            .WithHandle((world, id) => new RepositoriesObject(world, id))
            .WithRuntime(context => new RepositoriesRuntime(context));
        builder.AddScriptImport("ObjectWorld.Extensions.Git");
        builder.AddHelpResources(typeof(GitExtension).Assembly);
    }
}
