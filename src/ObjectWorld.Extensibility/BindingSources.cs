using ObjectWorld.Core.Schema;

namespace ObjectWorld.Extensibility;

/// <summary>Binding sources an extension adds (Spec 40.3). One instance per extension; use <see cref="BindingSourceRegistration.AddBindingSource"/>.</summary>
public sealed class BindingSourceFeature
{
    public Dictionary<string, BindingSourceReader> Sources { get; } = new(StringComparer.Ordinal);
}

public static class BindingSourceRegistration
{
    /// <summary>
    /// Lets bindings read from this extension's objects with <c>{prefix:Object!rest}</c>, read-only like <c>{doc:…}</c>.
    /// The reader gets the object and the text after the <c>!</c>, and returns the value to show.
    /// </summary>
    public static IExtensionBuilder AddBindingSource(this IExtensionBuilder builder, string prefix, BindingSourceReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        if (!ObjectWorld.Core.Runtime.BindingTemplate.IsSourcePrefix(prefix))
            throw new ArgumentException($"'{prefix}' can't be a binding source prefix: use lower case letters and digits, and not 'state' or 'doc'.", nameof(prefix));
        if (!builder.GetFeature<BindingSourceFeature>().Sources.TryAdd(prefix, reader))
            throw new ArgumentException($"Binding source '{prefix}' is already added.", nameof(prefix));
        return builder;
    }
}
