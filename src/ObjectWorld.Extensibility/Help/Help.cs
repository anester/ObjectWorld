using System.Reflection;

namespace ObjectWorld.Extensibility.Help;

/// <summary>One help topic (SDK 1.4, spec 5 §1). The host owns the tree, search and display.</summary>
/// <param name="Id">Unique across all help, e.g. "objectworld.http/endpoint". Built-in topics use "shell/…", "scripting/…".</param>
/// <param name="Path">Where the topic sits in the tree, e.g. ["Extensions", "HTTP / REST"].</param>
/// <param name="TypeKeys">Object types this topic documents; F1 on such an object opens it.</param>
public sealed record HelpTopic(
    string Id, string Title, string Markdown,
    IReadOnlyList<string>? Path = null,
    IReadOnlyList<string>? Keywords = null,
    IReadOnlyList<string>? TypeKeys = null,
    int Order = 0);

/// <summary>Supplies topics. Called when help is first opened, never during <c>Register</c>.</summary>
public interface IHelpProvider
{
    IEnumerable<HelpTopic> GetTopics();
}

public static class HelpRegistration
{
    /// <summary>
    /// Turns embedded <c>.md</c> resources whose names start with <paramref name="prefix"/> into
    /// topics, read lazily. See <see cref="EmbeddedHelpProvider"/> for the file format.
    /// </summary>
    public static IExtensionBuilder AddHelpResources(this IExtensionBuilder builder, Assembly assembly, string prefix = "Help.") =>
        builder.AddHelp(new EmbeddedHelpProvider(assembly, prefix, builder.ExtensionId));
}

/// <summary>
/// Help from embedded Markdown resources. A file's first <c># Heading</c> is its title; optional
/// front matter between <c>---</c> lines sets <c>id</c> (default: <c>extensionId/file-name</c>),
/// <c>types</c>, <c>keywords</c> (comma-separated), <c>path</c> (segments separated by <c>/</c>)
/// and <c>order</c>.
/// </summary>
public sealed class EmbeddedHelpProvider(Assembly assembly, string prefix, string extensionId) : IHelpProvider
{
    public IEnumerable<HelpTopic> GetTopics()
    {
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith(prefix, StringComparison.Ordinal) && n.EndsWith(".md", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            yield return Parse(name[prefix.Length..^3], reader.ReadToEnd(), extensionId);
        }
    }

    /// <summary>Parses one Markdown file; <paramref name="fileName"/> is without the extension.</summary>
    public static HelpTopic Parse(string fileName, string text, string extensionId)
    {
        var lines = text.ReplaceLineEndings("\n").Split('\n').ToList();
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (lines.Count > 0 && lines[0].Trim() == "---" && lines.Skip(1).ToList().FindIndex(l => l.Trim() == "---") is var end and >= 0)
        {
            foreach (var line in lines.Skip(1).Take(end))
            {
                var colon = line.IndexOf(':');
                if (colon > 0)
                    fields[line[..colon].Trim()] = line[(colon + 1)..].Trim();
            }
            lines = lines.Skip(end + 2).ToList();
        }
        var markdown = string.Join("\n", lines).Trim('\n');
        var heading = lines.FirstOrDefault(l => l.StartsWith("# ", StringComparison.Ordinal));
        static IReadOnlyList<string>? List(string? value, char separator) =>
            value is null ? null : [.. value.Split(separator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];
        return new HelpTopic(
            fields.GetValueOrDefault("id") ?? $"{extensionId}/{fileName}",
            heading is null ? fileName : heading[2..].Trim(),
            markdown,
            List(fields.GetValueOrDefault("path"), '/'),
            List(fields.GetValueOrDefault("keywords"), ','),
            List(fields.GetValueOrDefault("types"), ','),
            int.TryParse(fields.GetValueOrDefault("order"), out var order) ? order : 0);
    }
}
