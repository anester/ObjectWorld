using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>The viewers, editors and thumbnails of every loaded file type (Spec 41 §6).</summary>
public sealed class FileViewRegistry
{
    private readonly Dictionary<string, Func<IFileContext, Control>> _viewers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IFileContext, Control>> _editors = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<IFileContext, int, CancellationToken, IImage?>> _thumbnails = new(StringComparer.Ordinal);

    private readonly Dictionary<string, FileSetViewDefinition> _setViews = new(StringComparer.Ordinal);
    private readonly List<FileSetViewDefinition> _sets = [];

    /// <summary>The views that show several files in one window (Spec 43 §6).</summary>
    public IReadOnlyList<FileSetViewDefinition> SetViews => _sets;

    public FileSetViewDefinition? SetViewFor(string? typeId) => typeId is null ? null : _setViews.GetValueOrDefault(typeId);

    private FileViewRegistry(FileTypeCatalog types) => Types = types;

    public FileTypeCatalog Types { get; }

    /// <summary>What was left out: a view for a type that the same extension didn't register.</summary>
    public List<string> Problems { get; } = [];

    public static FileViewRegistry FromCatalog(ExtensionCatalog catalog)
    {
        var registry = new FileViewRegistry(catalog.FileTypes);
        foreach (var (extensionId, views) in catalog.GetFeaturesByExtension<FileViewRegistrations>())
        {
            registry.Take(extensionId, views.Viewers, registry._viewers);
            registry.Take(extensionId, views.Editors, registry._editors);
            registry.Take(extensionId, views.Thumbnails, registry._thumbnails);
        }
        foreach (var (extensionId, sets) in catalog.GetFeaturesByExtension<FileSetViewRegistrations>())
            foreach (var view in sets.Views)
            {
                registry.Take(extensionId, view.TypeIds.Distinct().ToDictionary(t => t, _ => view), registry._setViews);
                if (registry._setViews.ContainsValue(view))
                    registry._sets.Add(view);
            }
        return registry;
    }

    private void Take<T>(string extensionId, Dictionary<string, T> from, Dictionary<string, T> into)
    {
        foreach (var (typeId, create) in from)
        {
            var own = Types.OwnerOf(typeId) == extensionId || (extensionId == BuiltInRenderersExtension.Id && Types.IsBuiltIn(typeId));
            if (!own || !into.TryAdd(typeId, create))
                Problems.Add($"Extension '{extensionId}' has a view for the file type '{typeId}', which it doesn't register.");
        }
    }

    public bool CanShow(string typeId) => _viewers.ContainsKey(typeId) || _editors.ContainsKey(typeId) || _setViews.ContainsKey(typeId);

    /// <summary>The types Open with… offers for a file: its own, then the others that claim the extension.</summary>
    public IReadOnlyList<FileTypeDefinition> Choices(string name, string? typeId) =>
        [.. new[] { Types.Find(typeId) }.Concat(Types.Claiming(name)).OfType<FileTypeDefinition>().DistinctBy(t => t.Id).Where(t => CanShow(t.Id))];

    /// <summary>The type to open a file as: the remembered choice when it still claims the file, or the file's own.</summary>
    public string? OpenAs(string name, string? typeId, IReadOnlyDictionary<string, string> remembered) =>
        remembered.TryGetValue(WorldPath.ExtensionOf(name), out var chosen) && Choices(name, typeId).Any(t => t.Id == chosen) ? chosen : typeId;

    public Func<IFileContext, Control>? Factory(string typeId, bool readOnly) =>
        !readOnly && _editors.TryGetValue(typeId, out var editor) ? editor
        : _viewers.GetValueOrDefault(typeId) ?? _editors.GetValueOrDefault(typeId);

    /// <summary>A small picture, made in the background; null when the type has none, it fails or it is cancelled.</summary>
    public Task<IImage?> ThumbnailAsync(IFileContext file, int pixels, CancellationToken cancel) =>
        file.TypeId is { } typeId && _thumbnails.TryGetValue(typeId, out var create)
            ? Task.Run(() =>
            {
                try { return cancel.IsCancellationRequested ? null : create(file, pixels, cancel); }
                catch (Exception ex) when (ex is not OutOfMemoryException) { return null; }
            }, CancellationToken.None)
            : Task.FromResult<IImage?>(null);

    /// <summary>What to say instead of showing a file no loaded extension can show.</summary>
    public static string Missing(string name, string? typeId, TypeRegistry types) =>
        types.FileType(typeId) is { Owner: { } owner } type
            ? $"'{name}' ({type.Name}) needs the extension '{owner.ExtensionId}' {owner.Version}, which isn't loaded. The file is kept unchanged."
            : $"There is no viewer for '{name}'. The file can be moved, copied and exported.";
}

/// <summary>One file as it was when this was made, for work in the background such as thumbnails.</summary>
public sealed class FileSnapshotContext(FileEntry entry, IContentStore contents) : IFileContext
{
    public string Name => entry.Name;
    public string? TypeId => entry.TypeId;
    public long Size => entry.Size;
    public bool IsReadOnly => true;
    public Stream OpenRead() => contents.Open(entry.Content ?? throw new IOException("A folder has no contents."));

    public bool Save(byte[] contents, out string? error)
    {
        error = "This file is read-only here.";
        return false;
    }

    public event EventHandler? Changed { add { } remove { } }
}

/// <summary>An open file of a world, live: it follows renames and changes, and saves through <paramref name="run"/>, so undo works.</summary>
public sealed class WorldFileContext : HostFileContext
{
    // One text model per open file of a world.
    private static readonly ConditionalWeakTable<WorldRuntime, Dictionary<FileId, TextFileModel>> s_texts = [];

    private readonly WorldRuntime _world;
    private readonly Func<WorldCommand, CommandResult> _run;
    private readonly bool _readOnly;
    private readonly TimeProvider _time;
    private FileEntry _entry;

    public WorldFileContext(WorldRuntime world, FileId id, Func<WorldCommand, CommandResult> run, bool readOnly = false, TimeProvider? time = null)
    {
        _world = world;
        _run = run;
        _readOnly = readOnly;
        _time = time ?? TimeProvider.System;
        _entry = world.Files.Find(id) is { IsFolder: false } entry ? entry : throw new IOException("The file no longer exists.");
        world.Changed += OnWorldChanged;
    }

    public FileId Id => _entry.Id;
    public override string Name => _entry.Name;
    public override string? TypeId => _entry.TypeId;
    public override long Size => _entry.Size;
    public override WorldRuntime? World => _world;
    public override long MaxEditorBytes => _world.FileLimits.MaxEditorBytes;

    /// <summary>Opens another file of the world, for a view that made one.</summary>
    public Action<FileId>? OpenFile { get; init; }

    /// <summary>The file was deleted (it may be in the recycle bin) or its world was closed.</summary>
    public bool IsGone => _world.IsClosed || _world.Files.Find(Id) is null || _world.Files.IsDeleted(Id);

    public override bool IsReadOnly => _readOnly || _entry.ReadOnly || IsGone;

    public override Stream OpenRead() => _world.Contents.Open(_entry.Content!.Value);

    public override bool Save(byte[] contents, out string? error)
    {
        ArgumentNullException.ThrowIfNull(contents);
        error = IsGone ? $"'{Name}' no longer exists." : IsReadOnly ? $"'{Name}' is read-only." : null;
        if (error is not null)
            return false;
        try
        {
            var stored = _world.Contents.Add(contents);
            if (stored == _entry.Content)
                return true;
            var result = _run(new WriteFileCommand(Id, stored, _time.GetUtcNow()));
            error = result.Succeeded ? null : result.Error;
            return result.Succeeded;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = $"'{Name}' couldn't be saved: {ex.Message}";
            return false;
        }
    }

    public override event EventHandler? Changed;

    public override TextFileModel ShareText()
    {
        var texts = s_texts.GetOrCreateValue(_world);
        if (_readOnly)
            return new TextFileModel(this);
        if (!texts.TryGetValue(Id, out var shared))
        {
            // The model outlives the editor that opened the file first, so it has its own context.
            var own = new WorldFileContext(_world, Id, _run, time: _time);
            texts[Id] = shared = new TextFileModel(own);
            void Flush(FileId? id, bool closing)
            {
                if (closing)
                    shared.WriteBeforeClosing();
                else if (id is null || id == own.Id)
                    shared.Write();
            }
            _world.FlushingFiles += Flush;
            shared.Closed = () =>
            {
                _world.FlushingFiles -= Flush;
                texts.Remove(own.Id);
                own.Dispose();
            };
        }
        shared.Users++;
        return shared;
    }

    public override string? CreateBeside(string name, string typeId, byte[] contents)
    {
        if (IsGone)
            return $"'{Name}' no longer exists.";
        try
        {
            var parent = _entry.ParentId;
            var free = WorldPath.FreeName(name, n => _world.Files.Child(parent, n) is not null);
            var result = _run(new CreateFileCommand(parent, free, _world.Contents.Add(contents), typeId, _time.GetUtcNow()));
            if (result.FileId is { } made)
                OpenFile?.Invoke(made);
            return result.Succeeded ? null : result.Error;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The file couldn't be made: {ex.Message}";
        }
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (change.Kind != WorldChangeKind.FilesChanged)
            return;
        var now = _world.Files.Find(Id);
        if (now == _entry)
            return;
        _entry = now ?? _entry;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public override void Dispose() => _world.Changed -= OnWorldChanged;
}

/// <summary>
/// Shows one file with its viewer or editor. When there is none, or when the extension's code fails (making the control, laying it
/// out or handling an event), a message takes its place; nothing the extension does here ends the app.
/// </summary>
public sealed class FileView : Decorator, IDisposable
{
    private readonly IFileContext _file;
    private Assembly? _extension;
    private Control? _shown;

    /// <param name="openAs">The type to show it as, from <see cref="FileViewRegistry.OpenAs"/> or Open with….</param>
    public FileView(FileViewRegistry registry, IFileContext file, string? openAs, TypeRegistry types)
    {
        _file = file;
        var factory = openAs is null ? null : registry.Factory(openAs, file.IsReadOnly);
        if (factory is null)
        {
            Say(FileViewRegistry.Missing(file.Name, openAs, types), isError: false);
            return;
        }
        // The app's own viewers aren't guarded for later failures: that would hide faults of the app itself.
        _extension = factory.Method.Module.Assembly is var assembly && assembly != typeof(FileView).Assembly ? assembly : null;
        try
        {
            Child = _shown = factory(file) ?? throw new InvalidOperationException("It made no control.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Fail(ex);
        }
    }

    /// <summary>The message shown instead of the file; null when the viewer is there.</summary>
    public string? Message { get; private set; }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (_extension is not null)
            Dispatcher.UIThread.UnhandledException += OnUnhandled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Dispatcher.UIThread.UnhandledException -= OnUnhandled;
        base.OnDetachedFromVisualTree(e);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        try { return base.MeasureOverride(availableSize); }
        catch (Exception ex) when (_extension is not null && ex is not OutOfMemoryException)
        {
            // The tree can't change in the middle of a layout pass.
            Dispatcher.UIThread.Post(() => Fail(ex));
            return default;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        try { return base.ArrangeOverride(finalSize); }
        catch (Exception ex) when (_extension is not null && ex is not OutOfMemoryException)
        {
            Dispatcher.UIThread.Post(() => Fail(ex));
            return finalSize;
        }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_extension is null || e.Handled || e.Exception is OutOfMemoryException ||
            !new StackTrace(e.Exception).GetFrames().Any(f => f.GetMethod()?.Module.Assembly == _extension))
            return;
        e.Handled = true;
        Fail(e.Exception);
    }

    private void Fail(Exception ex)
    {
        _extension = null;
        Release();
        Say($"'{_file.Name}' can't be shown: {ex.Message} The file is unchanged.", isError: true);
    }

    private void Say(string message, bool isError)
    {
        Message = message;
        Child = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12), Foreground = isError ? Brushes.Firebrick : Brushes.Gray };
    }

    private void Release()
    {
        Child = null;
        try { (_shown as IDisposable)?.Dispose(); }
        catch (Exception ex) when (ex is not OutOfMemoryException) { }
        _shown = null;
    }

    /// <summary>Disposes the viewer and, when it can be, the context.</summary>
    public void Dispose()
    {
        Release();
        (_file as IDisposable)?.Dispose();
    }
}
