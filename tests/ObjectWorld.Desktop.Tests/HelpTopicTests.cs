using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Help;
using ObjectWorld.Desktop.Views.Markdown;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Hosting.Help;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §6 and §8: the host's written topics load, link to real topics, and their C# compiles.</summary>
public sealed class HelpTopicTests
{
    private static readonly IReadOnlyList<HelpTopic> Host = [.. HostHelp.Providers.SelectMany(p => p.GetTopics())];

    public static IEnumerable<MdBlock> Flatten(IEnumerable<MdBlock> blocks) => blocks.SelectMany(b => b switch
    {
        MdList l => l.Items.SelectMany(Flatten),
        MdQuote q => Flatten(q.Blocks),
        _ => [b],
    });

    private static IEnumerable<MdInline> Inlines(MdBlock block) => block switch
    {
        MdParagraph p => All(p.Inlines),
        MdHeading h => All(h.Inlines),
        MdTable t => t.Header.Concat(t.Rows.SelectMany(r => r)).SelectMany(All),
        _ => [],
    };

    private static IEnumerable<MdInline> All(IEnumerable<MdInline> inlines) => inlines.SelectMany(i => i switch
    {
        MdBold b => All(b.Inlines).Prepend(i),
        MdItalic it => All(it.Inlines).Prepend(i),
        MdLink l => All(l.Inlines).Prepend(i),
        _ => [i],
    });

    /// <summary>The topic IDs of every <c>help:</c> link in the blocks.</summary>
    public static IEnumerable<string> HelpLinks(IEnumerable<MdBlock> blocks) =>
        blocks.SelectMany(Inlines).OfType<MdLink>().Where(l => l.Target.StartsWith("help:", StringComparison.Ordinal)).Select(l => l.Target[5..]);

    public static TheoryData<string> TopicIds() => [.. Host.Select(t => t.Id)];

    [Fact]
    public void HostTopics_HaveReservedIds_PathsAndTitles()
    {
        Assert.True(Host.Count >= 15);
        Assert.Equal(Host.Count, Host.Select(t => t.Id).Distinct().Count());
        Assert.All(Host, t =>
        {
            Assert.Contains(HelpCatalog.ReservedPrefixes, p => t.Id.StartsWith(p, StringComparison.Ordinal));
            Assert.NotNull(t.Path);
            Assert.Contains(t.Path![0], HelpCatalog.RootOrder);
            Assert.False(string.IsNullOrWhiteSpace(t.Title), t.Id);
            Assert.StartsWith("# ", t.Markdown);
        });
    }

    [Fact]
    public void EveryUserCreatableBuiltInType_HasAHandWrittenTopic()
    {
        var registry = WorldEnvironment.BuiltIn(new ManualDispatcher()).Catalog.CreateTypeRegistry();
        var documented = Host.SelectMany(t => t.TypeKeys ?? []).ToHashSet();
        var missing = registry.All.Where(t => t.IsUserCreatable && !documented.Contains(t.Key)).Select(t => t.Key).ToList();
        Assert.True(missing.Count == 0, $"No help topic for: {string.Join(", ", missing)}");
    }

    [Theory]
    [MemberData(nameof(TopicIds))]
    public void Links_PointAtExistingTopics(string id)
    {
        var catalog = new HelpCatalog(WorldEnvironment.BuiltIn(new ManualDispatcher()).Catalog, HostHelp.Providers);
        var topic = catalog.Get(id)!;
        var links = HelpLinks(Flatten(MarkdownParser.Parse(topic.Markdown))).ToList();
        Assert.All(links, target => Assert.True(catalog.Get(target) is not null, $"{id} links to missing topic {target}"));
    }

    [Theory]
    [MemberData(nameof(TopicIds))]
    public void CSharpSamples_Compile(string id)
    {
        var topic = Host.Single(t => t.Id == id);
        var blocks = Flatten(MarkdownParser.Parse(topic.Markdown)).OfType<MdCodeBlock>().Where(c => c.Info.Split(' ')[0] == "csharp").ToList();
        // "csharp shared" is a shared code file; the topic's other samples compile against those.
        var files = blocks.Where(c => c.Info.Split(' ').Contains("shared")).Select((c, i) => new CodeFile($"Sample{i + 1}", c.Code)).ToList();
        var library = TestApp.Compiler.CompileLibrary(files);
        Assert.True(library.Succeeded, $"{id}: {library.FormatErrors()}");
        foreach (var code in blocks.Where(c => !c.Info.Split(' ').Contains("shared")))
        {
            var workspace = code.Info.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains("workspace");
            var result = workspace
                ? TestApp.Compiler.Compile<WorkspaceGlobals>(code.Code, library: library.Library)
                : TestApp.Compiler.Compile<BehaviorGlobals>(code.Code, library: library.Library);
            Assert.True(result.Succeeded, $"{id}:\n{code.Code}\n{result.FormatErrors()}");
        }
    }
}
