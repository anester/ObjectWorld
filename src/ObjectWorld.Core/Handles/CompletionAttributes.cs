using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Core.Handles;

/// <summary>
/// On a <c>string</c> parameter: the argument names an object in the world, so the code editor offers
/// the world's object names inside its quotes (spec 4 §7). On a generic method whose type parameter is
/// a handle class (<c>Find&lt;T&gt;</c>), only objects whose handle is a <c>T</c> are offered.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class WorldObjectNameAttribute : Attribute;

/// <summary>
/// On a <c>string</c> parameter of a handle method: the argument is a property key of the object the
/// method is called on, so the code editor offers that type's property keys with their kinds.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class PropertyKeyAttribute : Attribute;

/// <summary>
/// On a <c>string</c> parameter: the argument is the path of one of the world's files or folders (Spec 41 §9), so the code editor offers
/// them. After <c>App.Files</c> it offers the app's own.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class WorldFilePathAttribute : Attribute;

/// <summary>On a <c>string</c> parameter: the argument is a secret's name. The editor offers names, never values.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class SecretNameAttribute : Attribute;

/// <summary>
/// On a <c>string</c> parameter of a handle method: the argument is one of the names
/// <paramref name="source"/> lists for the object the method is called on, e.g. a query's parameter
/// names. <paramref name="source"/> must implement <see cref="ICompletionNameSource"/> and have a
/// public parameterless constructor.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class CompletionNamesAttribute(Type source) : Attribute
{
    public Type Source { get; } = source;
}

/// <summary>
/// On a <c>string</c> property or parameter: the fixed values it accepts, which the code editor offers
/// inside a string assigned to the property or passed as the argument, e.g. <c>label.Dock = "left"</c>.
/// </summary>
[AttributeUsage(AttributeTargets.Parameter | AttributeTargets.Property)]
public sealed class CompletionValuesAttribute(params string[] values) : Attribute
{
    public IReadOnlyList<string> Values { get; } = values;
}

/// <summary>A name the code editor offers inside a string, with an optional description.</summary>
public sealed record CompletionName(string Name, string? Description = null);

/// <summary>
/// Lists the names a <see cref="CompletionNamesAttribute"/> parameter accepts for one object. Called
/// off the UI thread with an immutable snapshot; it must not touch the world otherwise.
/// </summary>
public interface ICompletionNameSource
{
    IEnumerable<CompletionName> GetNames(ObjectSnapshot target);
}
