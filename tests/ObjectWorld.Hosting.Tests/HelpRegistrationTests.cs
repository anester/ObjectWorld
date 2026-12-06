using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Help;

namespace ObjectWorld.Hosting.Tests;

/// <summary>Spec 5 §1: help topics from extensions, registered lazily.</summary>
public class HelpRegistrationTests
{
    private sealed class CountingProvider : IHelpProvider
    {
        public int Calls;

        public IEnumerable<HelpTopic> GetTopics()
        {
            Calls++;
            return [new HelpTopic("acme.help/a", "A", "# A")];
        }
    }

    private sealed class HelpfulExtension(IHelpProvider provider) : IObjectWorldExtension
    {
        public void Register(IExtensionBuilder builder) => builder.AddHelp(provider);
    }

    [Fact]
    public void Providers_AreKeptByExtension_AndNotCalledWhileRegistering()
    {
        var provider = new CountingProvider();
        var catalog = ExtensionCatalog.Build([BuiltInTypesExtension.Source, new ExtensionSource("acme.help", new HelpfulExtension(provider))]);
        var (id, registered) = Assert.Single(catalog.HelpProviders);
        Assert.Equal("acme.help", id);
        Assert.Same(provider, registered);
        Assert.Equal(0, provider.Calls);
    }

    [Fact]
    public void Markdown_FrontMatterAndTitle()
    {
        var topic = EmbeddedHelpProvider.Parse("endpoint", """
            ---
            id: objectworld.http/endpoint
            types: http.endpoint, http.request
            keywords: rest, api
            path: Extensions/HTTP / REST
            order: 10
            ---
            # HTTP endpoint

            Body text.
            """, "objectworld.http");
        Assert.Equal("objectworld.http/endpoint", topic.Id);
        Assert.Equal("HTTP endpoint", topic.Title);
        Assert.Equal(["http.endpoint", "http.request"], topic.TypeKeys);
        Assert.Equal(["rest", "api"], topic.Keywords);
        Assert.Equal(["Extensions", "HTTP", "REST"], topic.Path);
        Assert.Equal(10, topic.Order);
        Assert.StartsWith("# HTTP endpoint", topic.Markdown);
        Assert.DoesNotContain("---", topic.Markdown);
    }

    [Fact]
    public void Markdown_WithoutFrontMatter_GetsADefaultId()
    {
        var topic = EmbeddedHelpProvider.Parse("getting-started", "Intro without a heading.", "acme.x");
        Assert.Equal(("acme.x/getting-started", "getting-started", 0), (topic.Id, topic.Title, topic.Order));
        Assert.Null(topic.TypeKeys);
    }
}
