using System.Diagnostics;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;
using ObjectWorld.Hosting.Help;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 5 §2 and §8: the help catalog.</summary>
public class HelpCatalogTests
{
    private sealed class Provider(Func<IEnumerable<HelpTopic>> topics) : IHelpProvider
    {
        public int Calls;

        public IEnumerable<HelpTopic> GetTopics()
        {
            Calls++;
            return topics();
        }
    }

    private sealed class HelpExtension(params IHelpProvider[] providers) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder)
        {
            foreach (var provider in providers)
                builder.AddHelp(provider);
        }
    }

    private static Provider Topics(params HelpTopic[] topics) => new(() => topics);

    private static HelpCatalog Catalog(IEnumerable<IHelpProvider>? host = null, DiagnosticsLog? log = null, params (string Id, IHelpProvider Provider)[] extensions) =>
        new(ExtensionCatalog.Build([BuiltInTypesExtension.Source, .. extensions.Select(e => new ExtensionSource(e.Id, new HelpExtension(e.Provider)))]),
            host, new Dictionary<string, string> { ["acme"] = "Acme tools" }, log);

    [Fact]
    public void Providers_AreCalledOnFirstUse_Once()
    {
        var provider = Topics(new HelpTopic("acme/a", "A", "# A"));
        var help = Catalog(null, null, ("acme", provider));
        Assert.Equal(0, provider.Calls);
        Assert.NotNull(help.Get("acme/a"));
        _ = help.Topics;
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public void ExtensionTopics_DefaultToTheExtensionsBranch()
    {
        var help = Catalog(null, null, ("acme", Topics(new HelpTopic("acme/a", "A", "# A"), new HelpTopic("acme/b", "B", "# B", Path: ["Elsewhere"]))));
        Assert.Equal(["Extensions", "Acme tools"], help.Get("acme/a")!.Path);
        Assert.Equal(["Elsewhere"], help.Get("acme/b")!.Path);
    }

    [Fact]
    public void BadProviders_AreLoggedAndSkipped_OthersStillWork()
    {
        var log = new DiagnosticsLog();
        var help = Catalog(
            [Topics(new HelpTopic("acme/x", "Host using an extension ID", "x"))],
            log,
            ("acme", new Provider(() => throw new InvalidOperationException("boom"))),
            ("acme", Topics(new HelpTopic("acme/d", "D", "d"), new HelpTopic("acme/d", "D again", "d"))),
            ("acme", Topics(new HelpTopic("shell/steal", "Reserved", "x"))),
            ("acme", Topics(new HelpTopic("other/x", "Wrong prefix", "x"))),
            ("acme", Topics(new HelpTopic("acme/ok", "OK", "fine"))));

        Assert.NotNull(help.Get("acme/ok"));
        Assert.Null(help.Get("acme/d"));
        Assert.Null(help.Get("shell/steal"));
        Assert.Null(help.Get("other/x"));
        Assert.Null(help.Get("acme/x"));
        var warnings = log.Entries.Where(e => e.Category == "Help").Select(e => e.Message).ToList();
        Assert.Equal(5, warnings.Count);
        Assert.Contains(warnings, w => w.Contains("boom"));
        Assert.Contains(warnings, w => w.Contains("duplicate topic ID 'acme/d'"));
    }

    [Fact]
    public void DuplicateIds_AcrossProviders_SkipTheLaterProvider()
    {
        var help = Catalog(null, null, ("acme", Topics(new HelpTopic("acme/a", "First", "1"))), ("acme", Topics(new HelpTopic("acme/a", "Second", "2"), new HelpTopic("acme/b", "B", "b"))));
        Assert.Equal("First", help.Get("acme/a")!.Title);
        Assert.Null(help.Get("acme/b"));
    }

    [Fact]
    public void EveryType_GetsAGeneratedReference()
    {
        var help = Catalog();
        var label = help.ForType(TypeKeys.Label);
        Assert.NotNull(label);
        Assert.Equal("types/label", label.Id);
        Assert.Equal(["Built-in types"], label.Path);
        Assert.Contains("| Property | Kind | Default | Allowed values | Description |", label.Markdown);
        Assert.Contains("`text`", label.Markdown);

        var image = help.ForType(TypeKeys.Image)!;
        Assert.Contains("one of: ", image.Markdown); // the stretch property's OneOf rule
        Assert.Contains("| `file` |", image.Markdown); // a reference slot
    }

    [Fact]
    public void HandWrittenTopic_NamingAType_GetsTheReferenceAppended_AndReplacesTheGeneratedOne()
    {
        var help = Catalog([Topics(new HelpTopic("types/label-guide", "Labels", "# Labels\n\nShow text.", Path: ["Built-in types"], TypeKeys: [TypeKeys.Label]))]);
        var topic = help.ForType(TypeKeys.Label)!;
        Assert.Equal("types/label-guide", topic.Id);
        Assert.StartsWith("# Labels\n\nShow text.\n\n## Reference\n\n", topic.Markdown);
        Assert.Null(help.Get("types/label"));
    }

    [Fact]
    public void Topics_AreInTreeOrder()
    {
        var help = Catalog(
            [Topics(
                new HelpTopic("scripting/a", "Scripting B", "x", Path: ["Scripting"], Order: 2),
                new HelpTopic("scripting/b", "Scripting A", "x", Path: ["Scripting"], Order: 1),
                new HelpTopic("shell/a", "Ribbon", "x", Path: ["The shell"]),
                new HelpTopic("start/a", "Welcome", "x", Path: ["Getting started"]))],
            null,
            ("acme", Topics(new HelpTopic("acme/a", "Acme", "x"))));
        var ids = help.Topics.Select(t => t.Id).ToList();
        Assert.Equal(["start/a", "shell/a", "scripting/b", "scripting/a"], ids.Take(4));
        Assert.True(ids.IndexOf("types/label") < ids.IndexOf("acme/a"));
    }

    [Fact]
    public void Search_RanksTitleOverBody_AndRequiresEveryTerm()
    {
        var help = Catalog(null, null, ("acme", Topics(
            new HelpTopic("acme/body", "Other", "# Other\n\nThis mentions widgets in passing."),
            new HelpTopic("acme/title", "Widgets", "# Widgets\n\nAll about them."),
            new HelpTopic("acme/both", "Gadgets", "# Gadgets\n\nGadgets and widgets together."))));

        var hits = help.Search("widgets");
        Assert.Equal("acme/title", hits[0].Topic.Id);
        Assert.Contains(hits, h => h.Topic.Id == "acme/body");

        var both = help.Search("widget gadg");
        Assert.Equal("acme/both", Assert.Single(both).Topic.Id); // prefixes count; every term must match
        Assert.Empty(help.Search("widgets nothinglikethis"));
        Assert.Empty(help.Search("   "));
    }

    [Fact]
    public void Search_KeywordsBeatBody_AndTiesFollowOrder()
    {
        var help = Catalog(null, null, ("acme", Topics(
            new HelpTopic("acme/body", "One", "about sql here", Order: 1),
            new HelpTopic("acme/kw", "Two", "nothing", Keywords: ["sql"], Order: 2),
            new HelpTopic("acme/tie2", "Three", "zebra", Order: 4),
            new HelpTopic("acme/tie1", "Four", "zebra", Order: 3))));
        // Built-in topics may mention SQL too; only the order of these matters.
        Assert.Equal(["acme/kw", "acme/body"], help.Search("sql").Select(h => h.Topic.Id).Where(id => id.StartsWith("acme/", StringComparison.Ordinal)));
        Assert.Equal(["acme/tie1", "acme/tie2"], help.Search("zebra").Select(h => h.Topic.Id));
    }

    [Fact]
    public void Snippet_SurroundsTheFirstBodyMatch_WithTermsMarked()
    {
        var filler = string.Join(" ", Enumerable.Repeat("lorem ipsum", 40));
        var help = Catalog(null, null, ("acme", Topics(new HelpTopic("acme/a", "A", $"# A\n\n{filler} the Connection string goes here. {filler}"))));
        var snippet = Assert.Single(help.Search("connection")).Snippet;
        Assert.Contains("**Connection**", snippet);
        Assert.StartsWith("…", snippet);
        Assert.EndsWith("…", snippet);
        Assert.InRange(snippet.Length, 100, 200);
    }

    [Fact]
    public void Search_300Topics_IsFast()
    {
        var words = new[] { "query", "button", "label", "folder", "chart", "grid", "redis", "http", "script", "event" };
        var topics = Enumerable.Range(0, 300).Select(i => new HelpTopic(
            $"acme/t{i}", $"Topic {i} {words[i % 10]}",
            $"# Topic {i}\n\n## Usage\n\n" + string.Join(" ", Enumerable.Range(0, 300).Select(j => words[(i + j) % 10] + j)))).ToArray();
        var help = Catalog(null, null, ("acme", Topics(topics)));
        _ = help.Search("warm up");

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < 10; i++)
            _ = help.Search(i % 2 == 0 ? "button lab" : "query 1");
        watch.Stop();
        // GitHub's runners (which set CI) have few, shared cores: there this only catches something badly slow.
        var limit = Environment.GetEnvironmentVariable("CI") is null ? 20 : 200;
        Assert.True(watch.ElapsedMilliseconds / 10.0 < limit, $"{watch.ElapsedMilliseconds / 10.0} ms per search");
    }

    [Fact]
    public void All_HasContents_AndShiftsHeadingsUnderTheirPath()
    {
        var help = Catalog([Topics(new HelpTopic("shell/ribbon", "Ribbon", "# Ribbon\n\n## Favorites\n\n```\n# not a heading\n```", Path: ["The shell"]))]);
        var all = help.All();
        Assert.StartsWith("# ObjectWorld help\n\n## Contents\n\n- The shell\n  - Ribbon\n", all);
        Assert.Contains("\n## The shell\n\n### Ribbon\n\n#### Favorites\n", all);
        Assert.Contains("\n# not a heading\n", all);
        Assert.True(all.IndexOf("### Ribbon", StringComparison.Ordinal) < all.IndexOf("## Built-in types", StringComparison.Ordinal));
    }

    [Fact]
    public void PropertyRule_DescribesTheBuiltInValidators()
    {
        Assert.Equal("one of: a, b", new PropertyDefinition("p", Core.Values.ValueKind.String, Core.Values.WorldValue.Of("a"), validator: PropertyDefinition.OneOf("a", "b")).Rule);
        Assert.Equal("0 to 10", new PropertyDefinition("p", Core.Values.ValueKind.Double, Core.Values.WorldValue.Of(1.0), validator: PropertyDefinition.Range(0, 10)).Rule);
        Assert.Null(new PropertyDefinition("p", Core.Values.ValueKind.String, Core.Values.WorldValue.Of("a"), validator: _ => null).Rule);
    }
}
