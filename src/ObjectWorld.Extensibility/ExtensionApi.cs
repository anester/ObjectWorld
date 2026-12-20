using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Extensibility;

/// <summary>
/// Entry point of an extension. The host creates one instance at startup and calls
/// <see cref="Register"/> once, before any world exists.
/// </summary>
public interface IObjectWorldExtension
{
    /// <summary>
    /// Describes what the extension contributes. Must not perform IO, start threads or keep static
    /// state about worlds. Registration is all-or-nothing: if any part is invalid, none of it applies.
    /// </summary>
    void Register(IExtensionBuilder builder);
}

/// <summary>Marks the extension entry point in an extension assembly.</summary>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = false)]
public sealed class ObjectWorldExtensionAttribute(Type extensionType) : Attribute
{
    public Type ExtensionType { get; } = extensionType;
}

public interface IExtensionBuilder
{
    /// <summary>The extension's ID from its manifest, e.g. <c>acme.data</c>.</summary>
    string ExtensionId { get; }

    /// <summary>
    /// Adds an object type. Extension type keys must be namespaced (<c>vendor.name</c>, lower case);
    /// unprefixed keys are reserved for built-in types.
    /// </summary>
    ITypeRegistration AddType(ObjectTypeDefinition definition);

    /// <summary>Adds a namespace that workspace and behavior scripts import by default.</summary>
    IExtensionBuilder AddScriptImport(string @namespace);

    /// <summary>
    /// Adds help topics (SDK 1.4). The provider is called when help is first opened, never during
    /// registration. Topic IDs must start with the extension's ID. Embedded Markdown files are the
    /// usual way: <see cref="Help.HelpRegistration.AddHelpResources"/>.
    /// </summary>
    IExtensionBuilder AddHelp(Help.IHelpProvider provider);

    /// <summary>
    /// Registration data contributed through optional SDK packages, e.g. renderers from
    /// <c>ObjectWorld.Extensibility.Avalonia</c>. One instance per feature type per extension.
    /// </summary>
    T GetFeature<T>() where T : class, new();
}

public interface ITypeRegistration
{
    ObjectTypeDefinition Definition { get; }

    /// <summary>Registers the typed handle scripts use for this type (<c>World.Get&lt;T&gt;</c>, <c>World.Create&lt;T&gt;</c>).</summary>
    ITypeRegistration WithHandle<THandle>(Func<WorldRuntime, ObjectId, THandle> factory) where THandle : ObjectHandle;

    /// <summary>Registers the runtime companion created lazily for each object of this type.</summary>
    ITypeRegistration WithRuntime(Func<ObjectRuntimeContext, IObjectRuntime> factory);

    /// <summary>Adds an inspector action. Ids must be unique per type.</summary>
    ITypeRegistration WithAction(ObjectActionDefinition action);

    /// <summary>Adds a command to the object menu (Spec 40.16). Ids must be unique per type.</summary>
    ITypeRegistration WithCommand(ObjectCommandDefinition command);
}

public static class TypeRegistrationExtensions
{
    /// <summary>Adds an object-menu command that receives the object's typed handle; <paramref name="when"/> says where it applies.</summary>
    public static ITypeRegistration WithCommand<THandle>(
        this ITypeRegistration registration, string id, string label, Func<THandle, Task> run, Func<THandle, bool>? when = null, string? icon = null)
        where THandle : ObjectHandle =>
        registration.WithCommand(new ObjectCommandDefinition(id, label,
            handle => handle is THandle typed ? run(typed) : Task.CompletedTask,
            when is null ? null : handle => handle is THandle typed && when(typed), icon));

    /// <summary>Adds an inspector action that receives the object's typed handle.</summary>
    public static ITypeRegistration WithAction<THandle>(
        this ITypeRegistration registration, string id, string label, Func<THandle, CancellationToken, Task<object?>> run)
        where THandle : ObjectHandle =>
        registration.WithAction(new ObjectActionDefinition(id, label, (handle, ct) =>
            handle is THandle typed
                ? run(typed, ct)
                : throw new InvalidOperationException($"Action '{id}' expects a {typeof(THandle).Name}, got {handle.GetType().Name}.")));
}
