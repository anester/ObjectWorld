using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility.Data;

namespace ObjectWorld.Extensibility.Avalonia;

/// <summary>
/// Connects a view to the data source named by one of its object's references (by default
/// <c>source</c>). Follows reference changes, delivers results on the UI thread, and unsubscribes on
/// dispose. Call <see cref="Update"/> from the view's <c>Update(snapshot)</c>.
/// </summary>
public sealed class DataSourceBinding(IRenderContext context, Action<DataResult?> onResult, string referenceName = "source") : IDisposable
{
    private IDataSource? _source;
    private ObjectId? _sourceId;
    private bool _initialized;
    private bool _disposed;

    /// <summary>The object currently bound, or null.</summary>
    public ObjectId? SourceId => _sourceId;

    /// <summary>Re-resolves the reference; rebinds only when it points somewhere new.</summary>
    public void Update(ObjectSnapshot snapshot)
    {
        if (_disposed)
            return;
        ObjectId? target = snapshot.References.TryGetValue(referenceName, out var id) ? id : null;
        // The first update always delivers (even "no source"); later ones only when the target changes,
        // or when an earlier attempt to connect found no data source yet.
        if (_initialized && target == _sourceId && (_source is not null || target is null))
            return;
        _initialized = true;

        Detach();
        _sourceId = target;
        _source = target is { } t ? context.GetDataSource(t) : null;
        if (_source is not null)
            _source.ResultChanged += OnResultChanged;
        onResult(_source?.Current);
    }

    private void OnResultChanged(object? sender, DataResultChangedEventArgs e)
    {
        // Sources publish from any thread; views update on the UI thread, and only for the current source.
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed && ReferenceEquals(sender, _source))
                onResult(e.Result);
        });
    }

    private void Detach()
    {
        if (_source is not null)
            _source.ResultChanged -= OnResultChanged;
        _source = null;
    }

    public void Dispose()
    {
        _disposed = true;
        Detach();
    }
}
