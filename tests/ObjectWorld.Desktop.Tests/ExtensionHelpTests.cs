using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Help;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.Views.Markdown;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Hosting;
using ObjectWorld.Hosting.Help;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §6 (5.7) and §8: every shipped extension's help, loaded the way the app loads it.</summary>
public sealed class ExtensionHelpTests
{
    private static readonly (string Project, string Id)[] Shipped =
    [
        ("ObjectWorld.Extensions.Browser", "objectworld.browser"),
        ("ObjectWorld.Extensions.Charts", "objectworld.charts"),
        ("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ("ObjectWorld.Extensions.Files", "objectworld.files"),
        ("ObjectWorld.Extensions.Http", "objectworld.http"),
        ("ObjectWorld.Extensions.MsSql", "objectworld.mssql"),
        ("ObjectWorld.Extensions.Music", "objectworld.music"),
        ("ObjectWorld.Extensions.Postgres", "objectworld.postgres"),
        ("ObjectWorld.Extensions.Redis", "objectworld.redis"),
        ("ObjectWorld.Extensions.SqlTools", "objectworld.sqltools"),
        ("ObjectWorld.Extensions.Spreadsheet", "objectworld.spreadsheet"),
    ];

    internal static readonly Lazy<WorldEnvironment> Environment = new(() =>
    {
        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "extension-help", Guid.NewGuid().ToString("N"));
        var sources = new List<ExtensionSource> { BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source };
        foreach (var (project, id) in Shipped)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            sources.Add(new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version, ExplorerTabs: manifest.ExplorerTabs));
        }
        var catalog = ExtensionCatalog.Build(sources);
        Assert.All(catalog.Extensions, e => Assert.Equal(ExtensionStatus.Registered, e.Status));
        return new WorldEnvironment(new ManualDispatcher(), catalog);
    });

    private static readonly Lazy<ScriptCompiler> Compiler = new(() => Environment.Value.CreateCompiler());

    private static IReadOnlyList<HelpTopic> TopicsOf(string extensionId) =>
        [.. Environment.Value.Catalog.HelpProviders.Where(p => p.ExtensionId == extensionId).SelectMany(p => p.Provider.GetTopics())];

    public static TheoryData<string> ExtensionIds() => [.. Shipped.Select(s => s.Id)];

    [Theory]
    [MemberData(nameof(ExtensionIds))]
    public void Extension_HasAnOverview_AndATopicPerType(string id)
    {
        var topics = TopicsOf(id);
        Assert.Contains(topics, t => t.Id == $"{id}/overview");
        var documented = topics.SelectMany(t => t.TypeKeys ?? []).ToHashSet();
        var registry = Environment.Value.Catalog.CreateTypeRegistry();
        var missing = registry.All.Where(t => t.IsUserCreatable && registry.OwnerOf(t.Key)?.ExtensionId == id && !documented.Contains(t.Key)).Select(t => t.Key).ToList();
        Assert.True(missing.Count == 0, $"{id} has no help topic for: {string.Join(", ", missing)}");
    }

    [Theory]
    [MemberData(nameof(ExtensionIds))]
    public void Extension_SamplesCompile_AndLinksResolve(string id)
    {
        var catalog = new HelpCatalog(Environment.Value.Catalog, HostHelp.Providers);
        foreach (var topic in TopicsOf(id))
        {
            var blocks = HelpTopicTests.Flatten(MarkdownParser.Parse(topic.Markdown)).ToList();
            foreach (var code in blocks.OfType<MdCodeBlock>().Where(c => c.Info.Split(' ')[0] == "csharp"))
            {
                var result = code.Info.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("workspace")
                    ? Compiler.Value.Compile<WorkspaceGlobals>(code.Code)
                    : Compiler.Value.Compile<BehaviorGlobals>(code.Code);
                Assert.True(result.Succeeded, $"{topic.Id}:\n{code.Code}\n{result.FormatErrors()}");
            }
            foreach (var target in HelpTopicTests.HelpLinks(blocks))
                Assert.True(catalog.Get(target) is not null, $"{topic.Id} links to missing topic {target}");
        }
    }
}
