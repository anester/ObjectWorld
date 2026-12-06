using ObjectWorld.Hosting.Documentation;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 5 §8: help coverage that fails the build when documentation is missing.</summary>
public sealed class HelpCoverageTests
{
    [Fact]
    public void EveryProperty_HasADescription()
    {
        var registry = ExtensionHelpTests.Environment.Value.Catalog.CreateTypeRegistry();
        var missing = registry.All.Where(t => !t.IsPlaceholder)
            .SelectMany(t => t.Properties.Values.Where(p => string.IsNullOrWhiteSpace(p.Description)).Select(p => $"{t.Key}.{p.Name}"))
            .ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} properties have no Description:\n{string.Join("\n", missing)}");
    }

    [Fact]
    public void EveryScriptHandleMember_HasAnXmlSummary()
    {
        var catalog = ExtensionHelpTests.Environment.Value.Catalog;
        var registry = catalog.CreateTypeRegistry();
        var missing = registry.All
            .Select(t => catalog.Handles.TryGetHandleType(t.Key, out var handle) ? handle : null)
            .OfType<Type>().Distinct()
            .SelectMany(h => HandleMembers.Of(h).Where(m => XmlDocs.Summary(m) is null).Select(m => $"{m.DeclaringType?.Name}.{m.Name}"))
            .Distinct().Order().ToList();
        Assert.True(missing.Count == 0, $"{missing.Count} handle members have no summary:\n{string.Join("\n", missing)}");
    }
}
