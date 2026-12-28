using System.Collections.Immutable;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Persistence;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>What inserting an app from the library left for the user to do (Spec 16 §5).</summary>
public sealed record AppInsertResult(
    ObjectId App,
    IReadOnlyList<string> MissingSecrets,
    IReadOnlyList<string> MissingExtensions,
    IReadOnlyList<string> CreatedQueues,
    bool BehaviorsDisabled);

/// <summary>Whether a copy of an app can be updated from the library (Spec 16 §3).</summary>
public sealed record AppUpdateInfo(AppLibraryEntry Entry, bool Newer, bool Edited);

/// <summary>
/// Saving apps to the app library, inserting copies of them into the open world, and updating a copy
/// when the library has a newer version (Spec 16). A world always holds its own copy; nothing is linked.
/// </summary>
public sealed class AppSharingViewModel(
    ShellViewModel shell, AppLibrary library, IDialogService dialogs, Func<TypeRegistry> registryFactory, Func<ISecretStore?> secrets)
{
    public AppLibrary Library { get; } = library;

    private WorldRuntime World => shell.DocumentWorld;

    /// <summary>Saves an app of the open world to the library as the next version and records that on the app.</summary>
    public AppLibraryEntry? SaveToLibrary(ObjectId appId)
    {
        if (shell.IsEditingApp || World.TryGetSnapshot(appId) is not { TypeKey: TypeKeys.App, App: not null } app)
        {
            shell.ShowStatus("Close the app editor, then choose an app in the world to save.", isError: true);
            return null;
        }
        var id = Guid.TryParse(app.GetProperty(PropertyKeys.LibraryId).AsString(), out var known) ? known : Guid.NewGuid();
        var version = Library.NextVersion(id, (int)app.GetProperty(PropertyKeys.LibraryVersion).AsInt());
        var snapshot = World.CaptureSnapshot();
        var queues = snapshot.Objects.Values.Where(o => o.TypeKey == TypeKeys.Queue && o.Name is not null)
            .GroupBy(o => o.Name!).ToDictionary(g => g.Key, g => g.First().GetProperty(PropertyKeys.QueueType).AsString());
        try
        {
            var bytes = AppFiles.Write(app, snapshot.Root.Code, World.Types, id, version, DateTimeOffset.UtcNow, name => queues.GetValueOrDefault(name));
            var entry = Library.Save(id, bytes, World.Contents);
            // The world's copy now says which version it is; one undo step with the rest of the world's edits.
            shell.Run(new SetPropertiesCommand(appId, new Dictionary<string, WorldValue>
            {
                [PropertyKeys.LibraryId] = WorldValue.Of(id.ToString()),
                [PropertyKeys.LibraryVersion] = WorldValue.Of((long)version),
                [PropertyKeys.LibraryHash] = WorldValue.Of(AppFiles.ContentHash(app, World.Types)),
            }));
            shell.ShowStatus($"Saved '{entry.Title}' to the app library as version {version}.");
            return entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldLoadException or ArgumentException)
        {
            shell.ShowStatus($"Could not save the app to the library: {ex.Message}", isError: true);
            return null;
        }
    }

    /// <summary>Adds a copy of a library app, with a launcher, to the open world (one undo step).</summary>
    public AppInsertResult? Insert(AppLibraryEntry entry)
    {
        if (shell.IsEditingApp)
        {
            shell.ShowStatus("Close the app editor to add an app to the world.", isError: true);
            return null;
        }
        AppFile file;
        try
        {
            file = Library.Open(entry.AppId, registryFactory, World.Contents);
        }
        catch (Exception ex) when (ex is IOException or WorldLoadException)
        {
            shell.ShowStatus($"Could not read '{entry.Title}' from the library: {ex.Message}", isError: true);
            return null;
        }

        var disabled = !entry.IsOwn && file.App.App!.HasBehaviors;
        var document = entry.IsOwn ? file.App.App! : file.App.App!.WithBehaviorsDisabled();
        var app = file.App with
        {
            Id = ObjectId.New(),
            ParentId = World.RootId,
            Children = [],
            References = ImmutableSortedDictionary.Create<string, ObjectId>(StringComparer.Ordinal),
            Revision = 0,
            App = document,
        };
        var existing = World.CaptureSnapshot();
        using var group = shell.History.BeginGroup("Insert app from library");
        var result = shell.Run(new RestoreObjectsCommand([app], existing.Root.Children.Length));
        if (!result.Succeeded)
        {
            var needs = file.Extensions.Count > 0 ? $" It needs the extension{(file.Extensions.Count > 1 ? "s" : "")} {string.Join(", ", file.Extensions)}." : "";
            shell.ShowStatus($"Could not add '{entry.Title}': {result.Error}{needs}", isError: true);
            return null;
        }
        if (shell.CreateFromPalette(TypeKeys.AppLauncher).ObjectId is { } launcher)
            shell.Run(new SetReferenceCommand(launcher, BuiltInTypes.LaunchedAppSlot.Name, app.Id));

        var created = new List<string>();
        foreach (var queue in file.Queues)
        {
            if (existing.Objects.Values.Any(o => o.TypeKey == TypeKeys.Queue && o.Name == queue.Name) || created.Contains(queue.Name))
                continue;
            if (shell.Run(new CreateObjectCommand(TypeKeys.Queue, queue.Name, InitialProperties: new Dictionary<string, WorldValue>
            {
                [PropertyKeys.QueueType] = WorldValue.Of(queue.Type),
            })).Succeeded)
                created.Add(queue.Name);
        }
        var known = secrets()?.Names ?? [];
        var missing = file.Secrets.Where(s => !known.Contains(s, StringComparer.Ordinal)).ToList();
        var missingExtensions = file.Warnings.Where(w => w.Contains("need extension", StringComparison.Ordinal)).ToList();
        shell.SelectedId = app.Id;

        var notes = new List<string>();
        if (disabled)
            notes.Add("its behaviors are off until you enable them");
        // The one thing of the world an app can reach by itself (Spec 41 §9), so it is said when one arrives.
        if (shell.World.TryGetSnapshot(app.Id)?.GetProperty(PropertyKeys.FilesAccess).AsStringOrNull() is { } files)
            notes.Add(files switch
            {
                Core.Files.FileAccessLevels.None => "it may not use this world's files",
                Core.Files.FileAccessLevels.Read => "it may read this world's files",
                _ => "it may read and change this world's files (World files in the inspector)",
            });
        if (missing.Count > 0)
            notes.Add($"it needs secret{(missing.Count > 1 ? "s" : "")} {string.Join(", ", missing)} (Tools → Secrets)");
        if (missingExtensions.Count > 0)
            notes.Add($"it needs extensions that are not loaded ({string.Join("; ", missingExtensions)})");
        if (created.Count > 0)
            notes.Add($"created queue{(created.Count > 1 ? "s" : "")} {string.Join(", ", created)}");
        shell.ShowStatus($"Added '{entry.Title}' version {entry.Version}" + (notes.Count > 0 ? ": " + string.Join("; ", notes) : "."));
        return new AppInsertResult(app.Id, missing, missingExtensions, created, disabled);
    }

    /// <summary>The library's state for this copy of an app, or null if it didn't come from the library or the library lacks it.</summary>
    public AppUpdateInfo? UpdateInfo(ObjectId appId)
    {
        if (World.TryGetSnapshot(appId) is not { TypeKey: TypeKeys.App, App: not null } app
            || !Guid.TryParse(app.GetProperty(PropertyKeys.LibraryId).AsString(), out var id)
            || Library.Find(id) is not { } entry)
            return null;
        var hash = app.GetProperty(PropertyKeys.LibraryHash).AsString();
        return new AppUpdateInfo(entry, entry.Version > (int)app.GetProperty(PropertyKeys.LibraryVersion).AsInt(),
            hash.Length > 0 && hash != AppFiles.ContentHash(app, World.Types));
    }

    /// <summary>
    /// Replaces the app's contents with the library's newer version, keeping its launchers and window settings.
    /// Asks first when the copy was edited. One undo step.
    /// </summary>
    public async Task<bool> UpdateAsync(ObjectId appId)
    {
        if (shell.IsEditingApp || UpdateInfo(appId) is not { Newer: true } info)
            return false;
        if (info.Edited && !await dialogs.ConfirmAsync("Update app",
                $"This copy of '{info.Entry.Title}' was edited in this world. Updating to version {info.Entry.Version} replaces those edits (you can undo it).", "Update"))
            return false;
        AppFile file;
        try
        {
            file = Library.Open(info.Entry.AppId, registryFactory, World.Contents);
        }
        catch (Exception ex) when (ex is IOException or WorldLoadException)
        {
            shell.ShowStatus($"Could not read '{info.Entry.Title}' from the library: {ex.Message}", isError: true);
            return false;
        }
        var document = info.Entry.IsOwn ? file.App.App! : file.App.App!.WithBehaviorsDisabled();
        using var group = shell.History.BeginGroup("Update app");
        var result = shell.Run(new SetAppDocumentCommand(appId, document));
        if (!result.Succeeded)
        {
            shell.ShowStatus($"Could not update the app: {result.Error}", isError: true);
            return false;
        }
        shell.Run(new SetPropertiesCommand(appId, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.LibraryVersion] = WorldValue.Of((long)file.Version),
            [PropertyKeys.LibraryHash] = file.App.GetProperty(PropertyKeys.LibraryHash),
        }));
        shell.ShowStatus($"Updated '{info.Entry.Title}' to version {file.Version}. Windows already open keep running the old version.");
        return true;
    }

    /// <summary>Import…: adds an app file to the library.</summary>
    public async Task<AppLibraryEntry?> ImportAsync()
    {
        if (await dialogs.PickFilePathAsync("Import app", "App files|*.oapp.json;*.oapp.zip;*.json", null) is not { } path)
            return null;
        try
        {
            var entry = Library.Import(path);
            shell.ShowStatus($"Imported '{entry.Title}' version {entry.Version} into the app library. It arrives with behaviors off.");
            return entry;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldLoadException)
        {
            await dialogs.ShowErrorAsync("Import app", ex.Message);
            return null;
        }
    }

    /// <summary>Export…: writes an app's library file somewhere else, for sending to someone.</summary>
    public async Task<bool> ExportAsync(AppLibraryEntry entry)
    {
        string? depends = null;
        try
        {
            var file = Library.Open(entry.AppId, registryFactory, new Core.Files.InMemoryContentStore());
            depends = Core.Mounts.ComputerDependence.Of([file.App], file.Registry).Describe();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or WorldLoadException) { } // the export itself says what is wrong
        if (depends is not null && !await dialogs.ConfirmAsync("Export app", depends, "Export"))
            return false;
        if (await dialogs.PickAppSavePathAsync(SafeFileName(entry.Title) + (entry.Path.EndsWith(AppFiles.ZipExtension, StringComparison.OrdinalIgnoreCase) ? AppFiles.ZipExtension : AppFiles.FileExtension)) is not { } path)
            return false;
        try
        {
            Library.Export(entry.AppId, path);
            shell.ShowStatus($"Exported '{entry.Title}' to {path}.");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await dialogs.ShowErrorAsync("Export app", ex.Message);
            return false;
        }
    }

    private static string SafeFileName(string title)
    {
        var clean = new string([.. title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)]).Trim();
        return clean.Length == 0 ? "App" : clean;
    }
}
