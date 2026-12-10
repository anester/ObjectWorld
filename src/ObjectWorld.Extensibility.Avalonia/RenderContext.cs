using System.ComponentModel;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Extensibility.Avalonia;

public enum CanvasMode
{
    /// <summary>Pointer input selects, drags and resizes objects. Buttons do not fire.</summary>
    Design,

    /// <summary>Pointer input goes to the objects themselves: buttons click, text boxes edit.</summary>
    Interact,
}

/// <summary>An event the host raises for an object, e.g. a clock tick, delivered on the UI thread.</summary>
public sealed record HostObjectEvent(ObjectId Target, string Slot, DateTimeOffset Timestamp);

/// <summary>
/// What a renderer may use from the host. Raises <see cref="INotifyPropertyChanged.PropertyChanged"/>
/// for <see cref="Mode"/> and <see cref="SelectedId"/>. All members are UI-thread only.
/// </summary>
public interface IRenderContext : INotifyPropertyChanged
{
    WorldRuntime World { get; }

    CanvasMode Mode { get; }

    ObjectId? SelectedId { get; set; }

    /// <summary>Executes a command; a failure is reported to the user rather than thrown.</summary>
    CommandResult Run(WorldCommand command);

    void ReportError(string message, ObjectId? objectId = null);

    /// <summary>
    /// Executes a user's edit made in interact mode that should be undoable in the editor, such as
    /// moving a Window by its title bar (Spec 10 §3). By default the same as <see cref="Run"/>.
    /// </summary>
    CommandResult RunUserEdit(WorldCommand command) => Run(command);

    /// <summary>
    /// Raises a slot whose behavior may cancel, such as a Window's Closing, and completes with true when
    /// it did. False when nothing is bound or behaviors are off.
    /// </summary>
    Task<bool> RaiseCancellableAsync(ObjectId target, string slot) => Task.FromResult(false);

    /// <summary>Shows information in the status bar, e.g. why a docked object can't be dragged.</summary>
    void ShowInfo(string message) { }

    /// <summary>Fires a behavior slot from user input, e.g. a click. Only meaningful in interact mode.</summary>
    /// <param name="data">Payload for <c>Event.Data</c>, e.g. the selected row as a map.</param>
    void RaiseObjectEvent(ObjectId target, string slot, Core.Values.WorldValue? data = null);

    /// <summary>
    /// The folder relative file paths (such as an image's) resolve against: the folder of the world's
    /// file. Null when the world has not been saved yet.
    /// </summary>
    string? WorldFolder => null;

    /// <summary>
    /// Opens an <c>http</c> or <c>https</c> link in the user's default browser. Other schemes are refused
    /// and reported. Returns whether the link was handed to the browser.
    /// </summary>
    bool OpenUrl(string url) => false;

    /// <summary>
    /// The folder a web browser control keeps its profile in (SDK 1.5, Spec 11 §4): the app's, or the
    /// one <c>--browser-data</c> names. Null when the host has none, and then no browser starts.
    /// </summary>
    string? BrowserDataFolder => null;

    /// <summary>
    /// Whether the world is trusted (SDK 1.5). Things that reach outside the app on their own, such
    /// as loading web pages, wait until it is. Raises PropertyChanged. Hosts without trust leave it true.
    /// </summary>
    bool IsTrusted => true;

    /// <summary>Safe mode (SDK 1.5): nothing outside the app is reached at all. Raises PropertyChanged.</summary>
    bool IsSafeMode => false;

    /// <summary>Host-originated object events such as clock ticks.</summary>
    event EventHandler<HostObjectEvent>? HostEventRaised;

    /// <summary>
    /// The data source published by an object's runtime companion, or null when the object does not
    /// exist, has no runtime, its runtime is not a data source, or the world is closing.
    /// </summary>
    Data.IDataSource? GetDataSource(ObjectId id);
}

/// <summary>Renderer registrations an extension contributes; collected by the host at startup.</summary>
public sealed class RendererRegistrations
{
    private readonly Dictionary<string, Func<IRenderContext, ObjectId, ObjectView>> _factories = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, Func<IRenderContext, ObjectId, ObjectView>> Factories => _factories;

    public void Add(string renderKey, Func<IRenderContext, ObjectId, ObjectView> factory)
    {
        if (!_factories.TryAdd(renderKey, factory))
            throw new InvalidOperationException($"A renderer is already registered for '{renderKey}'.");
    }
}

public static class RendererBuilderExtensions
{
    /// <summary>Registers the view for a visual type's render key (by default the type key).</summary>
    public static IExtensionBuilder AddRenderer(this IExtensionBuilder builder, string renderKey, Func<IRenderContext, ObjectId, ObjectView> factory)
    {
        builder.GetFeature<RendererRegistrations>().Add(renderKey, factory);
        return builder;
    }
}
