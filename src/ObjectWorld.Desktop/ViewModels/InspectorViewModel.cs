using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// Schema-driven view of the selected object. Rows are rebuilt when the selection changes and
/// refreshed in place when the object changes, so an edit in progress is not clobbered.
/// </summary>
public sealed class InspectorViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private ObjectSnapshot? _snapshot;

    public InspectorViewModel(ShellViewModel shell)
    {
        _shell = shell;
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedId))
                Load();
        };
        shell.WorldChanged += (_, change) =>
        {
            // A renamed or deleted file changes how a property that holds it is shown, not the object.
            if (change.ObjectId == _snapshot?.Id && change.Kind != WorldChangeKind.Deleted ||
                change.Kind == WorldChangeKind.FilesChanged && Properties.Any(p => p.WorldFiles is not null))
                Refresh();
        };
        shell.WorldReplaced += (_, _) => Load();
        Load();
    }

    public bool HasSelection => _snapshot is not null && !IsWorld;

    /// <summary>True when nothing is selected and the inspector shows the world's own settings instead.</summary>
    public bool IsWorld { get; private set; }

    /// <summary>The type's display name, e.g. "SQL Server query"; "World" for the world settings.</summary>
    public string TypeName => _snapshot is { } s && _shell.World.Types.TryGet(s.TypeKey, out var type) ? type.DisplayName : "";

    public ObjectSnapshot? Snapshot => IsWorld ? null : _snapshot;

    /// <summary>Icon name for the header: the type's icon, or a globe for the world settings.</summary>
    public string Icon => IsWorld ? "Globe"
        : _snapshot is { } s && _shell.World.Types.TryGet(s.TypeKey, out var type) ? RibbonGroups.IconFor(type) : "Cube";
    public string Id => _snapshot?.Id.ToString() ?? "";
    public string TypeKey => _snapshot?.TypeKey ?? "";
    public long Revision => _snapshot?.Revision ?? 0;

    public PropertyRow? NameRow { get; private set; }
    public IReadOnlyList<PropertyRow> Properties { get; private set; } = [];
    public LinkRow? Parent { get; private set; }

    /// <summary>References the type declares, each with a picker of suitable targets.</summary>
    public IReadOnlyList<ReferenceSlotRow> ReferenceSlots { get; private set; } = [];

    /// <summary>References set by scripts under names the type does not declare.</summary>
    public IReadOnlyList<LinkRow> References { get; private set; } = [];

    /// <summary>One editor per behavior slot the type declares, bound or not.</summary>
    public IReadOnlyList<BehaviorSlotRow> Behaviors { get; private set; } = [];

    /// <summary>
    /// Compiles and binds behavior source; returns diagnostics on failure. Installed by the scripting
    /// layer. Without it, behaviors can be viewed but not applied.
    /// </summary>
    public Func<ObjectId, string, string, Task<string?>>? BehaviorApplier { get; set; }

    /// <summary>The language service behavior editors use for completion; none in plain hosts and tests.</summary>
    public Func<ObjectWorld.Scripting.Language.ScriptLanguageService?>? LanguageProvider { get; set; }

    /// <summary>The world-aware completion context for a behavior of the given object, when scripting is on.</summary>
    public Func<ObjectId?, ObjectWorld.Scripting.Language.WorldCompletionContext?>? CompletionContextProvider { get; set; }

    /// <summary>Inspector actions declared by a type key; installed by the scripting layer.</summary>
    public Func<string, IReadOnlyList<ObjectActionDefinition>>? ActionsProvider { get; set; }

    /// <summary>The state of the world, for completing the keys of a state binding in the Bind dialog.</summary>
    public Func<Scripting.IWorldState?>? StateProvider { get; set; }

    /// <summary>Runs an action on the script worker; installed by the scripting layer.</summary>
    public Func<ObjectId, ObjectActionDefinition, Task<bool>>? ActionRunner { get; set; }

    /// <summary>Whether an object overlaps a native surface such as a browser; set by the canvas host.</summary>
    public Func<ObjectId, bool>? BehindNativeSurface { get; set; }

    /// <summary>Shown when the selected object overlaps a browser (Spec 11 §3).</summary>
    public const string BehindBrowserWarning = "Shown behind the browser in interact mode";

    /// <summary><see cref="BehindBrowserWarning"/> when it applies to the selection, else null.</summary>
    public string? AirspaceWarning { get; private set; }

    /// <summary>Re-checks <see cref="AirspaceWarning"/>, e.g. after the canvas moved views.</summary>
    public void RefreshAirspace()
    {
        var warning = _snapshot is { } obj && !IsWorld && !_shell.World.IsClosed && BehindNativeSurface?.Invoke(obj.Id) == true ? BehindBrowserWarning : null;
        if (warning == AirspaceWarning)
            return;
        AirspaceWarning = warning;
        OnPropertyChanged(nameof(AirspaceWarning));
    }

    /// <summary>Buttons for the selected object's type, e.g. "Test connection".</summary>
    public IReadOnlyList<ActionRow> Actions { get; private set; } = [];

    /// <summary>Names of the user's secrets, for secret property pickers; installed by the scripting layer.</summary>
    public Func<IReadOnlyList<string>>? SecretNamesProvider { get; set; }

    public IReadOnlyList<string> SecretNames => SecretNamesProvider?.Invoke() ?? [];

    /// <summary>Call after secrets are added or removed, so pickers show the current names.</summary>
    public void RefreshSecretNames() => OnPropertyChanged(nameof(SecretNames));

    internal ShellViewModel Shell => _shell;

    /// <summary>Raised when the row set is replaced (new selection), as opposed to refreshed.</summary>
    public event EventHandler? RowsReplaced;

    /// <summary>Asks the view to put the cursor in the name box, e.g. from the explorer's Rename.</summary>
    public event EventHandler? RenameRequested;

    public void RequestRename() => RenameRequested?.Invoke(this, EventArgs.Empty);

    /// <summary>Why a binding of an object last failed; installed by the scripting layer.</summary>
    public Func<ObjectId, string, string?>? BindingErrorProvider { get; set; }

    /// <summary>A note on a binding that isn't a failure, e.g. "no value yet"; installed by the scripting layer.</summary>
    public Func<ObjectId, string, string?>? BindingNoteProvider { get; set; }

    /// <summary>A binding started or stopped failing.</summary>
    public void RefreshBindingErrors()
    {
        if (_snapshot is not null)
            Refresh();
    }

    /// <summary>
    /// Asks for a binding of the row's property and makes it. For a map property the entry is asked
    /// first; with none given the whole map is bound. Returns false when cancelled or refused.
    /// </summary>
    public async Task<bool> BindAsync(PropertyRow row, IDialogService dialogs)
    {
        if (_snapshot is not { } obj)
            return false;
        var key = row.Key;
        if (row.Kind == ValueKind.Map)
        {
            var entry = await dialogs.PromptTextAsync($"Bind {row.Label}", "Entry to bind (empty for the whole value):", "");
            if (entry is null)
                return false;
            if (entry.Trim().Length > 0)
                key = $"{row.Key}.{entry.Trim()}";
        }
        var current = obj.Bindings.TryGetValue(key, out var existing) ? existing.Text : "";
        var text = await dialogs.PromptBindingAsync($"Bind {row.Label}", "A value from other objects, e.g. {Namespace.selected}:", current,
            (typed, caret) => BindingCompletion.At(_shell.World, typed, caret, StateProvider?.Invoke()));
        if (string.IsNullOrWhiteSpace(text))
            return false;
        return SetBinding(row, obj.Id, key, text);
    }

    /// <summary>Switches a binding that arrived switched off back on.</summary>
    public bool EnableBinding(PropertyRow row, string key) =>
        _snapshot is { } obj && obj.Bindings.TryGetValue(key, out var binding) && SetBinding(row, obj.Id, key, binding.Text);

    public bool RemoveBinding(PropertyRow row, string key) => _snapshot is { } obj && SetBinding(row, obj.Id, key, null);

    private bool SetBinding(PropertyRow row, ObjectId id, string key, string? text)
    {
        var result = _shell.Run(new SetBindingCommand(id, key, text));
        row.BindError = result.Succeeded ? null : result.Error;
        return result.Succeeded;
    }

    private void Load()
    {
        _snapshot = _shell.SelectedSnapshot;
        IsWorld = _snapshot is null && !_shell.World.IsClosed;
        if (IsWorld)
        {
            // Nothing selected: show the world's own settings (its title) rather than an empty pane.
            _snapshot = _shell.World.TryGetSnapshot(_shell.World.RootId);
            NameRow = null;
            Properties = _snapshot is null ? [] : Rows(_snapshot.Id, _shell.World.Types.Get(_snapshot.TypeKey));
            ReferenceSlots = [];
            // The world's one slot, Closing, only means something in an app.
            Behaviors = _snapshot is { } root && _shell.IsEditingApp
                ? [.. _shell.World.Types.Get(root.TypeKey).BehaviorSlots.Select(slot => new BehaviorSlotRow(this, root.Id, slot))]
                : [];
            Actions = [];
        }
        else if (_snapshot is null)
        {
            NameRow = null;
            Properties = [];
            ReferenceSlots = [];
            Behaviors = [];
            Actions = [];
        }
        else
        {
            var id = _snapshot.Id;
            NameRow = new PropertyRow("name", ValueKind.String, allowNull: true,
                commit: v => _shell.Run(new RenameCommand(id, v.AsStringOrNull()))) { Label = "Name" };
            var type = _shell.World.Types.Get(_snapshot.TypeKey);
            Properties = Rows(id, type);
            ReferenceSlots = [.. type.ReferenceSlots.Select(slot => new ReferenceSlotRow(this, id, slot))];
            Behaviors = [.. type.BehaviorSlots.Select(slot => new BehaviorSlotRow(this, id, slot))];
            Actions = type.IsPlaceholder ? []
                : [.. HostActions(type.Key, id), .. (ActionsProvider?.Invoke(type.Key) ?? []).Select(a => new ActionRow(a, () => ActionRunner?.Invoke(id, a) ?? Task.FromResult(false)))];
        }

        Refresh();
        RowsReplaced?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Actions the shell itself performs, on the UI thread rather than the script worker.</summary>
    private IEnumerable<ActionRow> HostActions(string typeKey, ObjectId id)
    {
        if (typeKey != TypeKeys.App)
            yield break;
        var edit = new Extensibility.ObjectActionDefinition("app.edit", "Edit app…", (_, _) => Task.FromResult<object?>(null));
        // Posted: opening the editor replaces the rows, including the button being clicked.
        yield return new ActionRow(edit, () =>
        {
            _shell.World.Dispatcher.Post(() => _shell.EditApp(id));
            return Task.FromResult(true);
        });
        if (!_shell.IsEditingApp && _shell.AppSharing is { } sharing)
        {
            var save = new Extensibility.ObjectActionDefinition("app.save-to-library", "Save to library", (_, _) => Task.FromResult<object?>(null));
            yield return new ActionRow(save, () => Task.FromResult(sharing.SaveToLibrary(id) is not null));
            if (sharing.UpdateInfo(id) is { Newer: true } info)
            {
                var update = new Extensibility.ObjectActionDefinition("app.update", $"Update to version {info.Entry.Version}", (_, _) => Task.FromResult<object?>(null));
                yield return new ActionRow(update, () => sharing.UpdateAsync(id));
            }
        }
        if (_shell.IsEditingApp || _shell.AppLauncher is not { } launcher)
            yield break;
        var launch = new Extensibility.ObjectActionDefinition("app.launch", "Launch", (_, _) => Task.FromResult<object?>(null));
        yield return new ActionRow(launch, () => Task.FromResult(launcher(id)));
    }

    /// <summary>Shown under a path of this computer (Spec 42 §7).</summary>
    public const string DependsNote = "Depends on this computer: another one won't have this file or folder.";

    private void Refresh()
    {
        if (_snapshot is { } previous)
            _snapshot = _shell.World.IsClosed ? null : _shell.World.TryGetSnapshot(previous.Id);

        if (_snapshot is { } obj)
        {
            foreach (var row in Properties)
            {
                row.Bindings = [.. obj.Bindings
                    .Where(b => b.Key == row.Key || b.Key.StartsWith(row.Key + ".", StringComparison.Ordinal))
                    .Select(b => new BindingInfo(b.Key, b.Value.Text, b.Value.Enabled, BindingErrorProvider?.Invoke(obj.Id, b.Key), BindingNoteProvider?.Invoke(obj.Id, b.Key)))];
                row.Refresh(obj.GetProperty(row.Key));
                if (row.PathHint != PathHint.None)
                    row.Note = _shell.World.Types.TryGet(obj.TypeKey, out var type) && type.Properties.TryGetValue(row.Key, out var definition)
                        && Core.Mounts.ComputerDependence.Uses(obj, type, definition) ? DependsNote : null;
            }
            if (Properties.FirstOrDefault(r => r.Key == PropertyKeys.Dock) is { } dockRow)
                dockRow.Note = HasNoRoom(obj) ? Extensibility.Avalonia.DockLayout.NoRoomMessage : null;
            if (IsWorld && Properties.FirstOrDefault(r => r.Key == PropertyKeys.RunScale) is { } runScale)
                runScale.DisabledHint = DesktopSizing.Stretches(obj.GetProperty(PropertyKeys.DesktopSize).AsString())
                    ? RunScaleUnusedHint : null;
            NameRow?.Refresh(WorldValue.Of(obj.Name));
            AirspaceWarning = !IsWorld && BehindNativeSurface?.Invoke(obj.Id) == true ? BehindBrowserWarning : null;
            Parent = obj.ParentId is { } parentId && !IsWorld ? Link("parent", parentId) : null;
            foreach (var row in ReferenceSlots)
                row.Refresh(obj.References.TryGetValue(row.Name, out var target) ? target : null);
            References = [.. obj.References
                .Where(r => !ReferenceSlots.Any(s => s.Name == r.Key))
                .Select(r => Link(r.Key, r.Value))];
            foreach (var row in Behaviors)
                row.Refresh(obj.Behaviors.GetValueOrDefault(row.Slot));
        }
        else
        {
            Parent = null;
            References = [];
            AirspaceWarning = null;
        }

        OnPropertyChanged(null);
    }

    /// <summary>
    /// Docked to an edge or fill after a sibling (on the same Tabs page) that fills the container, so
    /// it gets no space (Spec 9 §3). Depends only on the order, not on the container's size.
    /// </summary>
    private bool HasNoRoom(ObjectSnapshot obj)
    {
        var dock = obj.GetProperty(PropertyKeys.Dock).AsString();
        if (dock is DockModes.None or DockModes.Center || obj.ParentId is not { } parentId || _shell.World.TryGetSnapshot(parentId) is not { } parent)
            return false;
        var perPage = parent.TypeKey == TypeKeys.Tabs;
        long Page(ObjectSnapshot o) => perPage && o.Properties.TryGetValue(PropertyKeys.Tab, out var t) ? t.AsInt() : 0;
        foreach (var siblingId in parent.Children)
        {
            if (siblingId == obj.Id)
                return false;
            if (_shell.World.TryGetSnapshot(siblingId) is { } sibling && Page(sibling) == Page(obj) &&
                sibling.Properties.TryGetValue(PropertyKeys.Dock, out var d) && d.AsString() == DockModes.Fill)
                return true;
        }
        return false;
    }

    /// <summary>Shown under <c>runScale</c> while the desktop stretches (Spec 8 §3).</summary>
    public const string RunScaleUnusedHint = "Not used while the desktop stretches";

    private IReadOnlyList<PropertyRow> Rows(ObjectId id, ObjectTypeDefinition type) =>
        [.. type.Properties.Values.Where(p => p.Name != PropertyKeys.Tab || IsInTabs(id))
            // An app's desktop always fills its window, so there is nothing to choose.
            .Where(p => p.Name != PropertyKeys.DesktopSize || !_shell.IsEditingApp)
            // An app's mounts are its App object's (Spec 42 §4); those of the world inside it would do nothing.
            .Where(p => p.Name != PropertyKeys.Mounts || !_shell.IsEditingApp).Select(p =>
            new PropertyRow(p.Name, p.Kind, p.AllowNull, v => _shell.Run(new SetPropertyCommand(id, p.Name, v)))
            {
                IsRuntimeOnly = !p.Persisted,
                IsSecret = p.Secret,
                IsMultiline = p.Multiline,
                PathHint = p.PathHint,
                FileFilter = p.FileFilter,
                Settle = p.Name == PropertyKeys.Mounts ? json => _shell.SettleMountsAsync(id, json) : null,
                WorldFiles = p.WorldFile ? FileChoices(p, type.LinkedFile is not null) : null,
                Description = p.Description,
                Label = p.Label,
                Section = InspectorSections.For(p),
            })];

    /// <summary>In front of the paths of the world's files, where an app's own are listed too (Spec 41 §9).</summary>
    private const string OfWorld = "World: ";

    /// <param name="linked">A link to a file keeps its contents in it, so in an app it takes only the app's own.</param>
    private WorldFileChoices FileChoices(PropertyDefinition property, bool linked) => new(
        text =>
        {
            var ofWorld = Core.Files.FileReference.TryParse(text, out var named) && named.OfWorld;
            var files = (ofWorld ? _shell.DocumentWorld : _shell.World).CaptureSnapshot().Files;
            return (ofWorld ? OfWorld : "") + (!Core.Files.FileReference.TryParse(text, out var reference) ? ""
                : files.Find(reference.Id) is not { } entry ? "(missing file)"
                : files.IsDeleted(entry.Id) ? $"{files.PathOf(entry.Id)} (in the recycle bin)" : files.PathOf(entry.Id));
        },
        () =>
        {
            var choices = new Dictionary<string, string>(Core.Files.WorldPath.Comparer);
            void Add(Core.Files.FileTree files, bool ofWorld)
            {
                foreach (var e in files.Entries.Values.Where(e => !e.IsFolder && !files.IsDeleted(e.Id) && (property.WorldFileTypes.Count == 0 || property.WorldFileTypes.Contains(e.TypeId))))
                    choices[(ofWorld ? OfWorld : "") + files.PathOf(e.Id)] = new Core.Files.FileReference(e.Id, ofWorld).ToString();
            }
            Add(_shell.World.CaptureSnapshot().Files, ofWorld: false);
            if (_shell.IsEditingApp && !linked)
                Add(_shell.DocumentWorld.CaptureSnapshot().Files, ofWorld: true);
            return choices;
        });

    /// <summary>The <c>tab</c> property matters (and is shown) only for children of a Tabs container.</summary>
    private bool IsInTabs(ObjectId id) =>
        _shell.World.TryGetSnapshot(id)?.ParentId is { } parent && _shell.World.TryGetSnapshot(parent)?.TypeKey == TypeKeys.Tabs;

    private LinkRow Link(string label, ObjectId target) =>
        new(label, target, Describe(target), () => _shell.SelectedId = target);

    internal string Describe(ObjectId target) => _shell.World.TryGetSnapshot(target) is { } t
        ? t.Name is null ? $"{t.TypeKey} {t.Id}" : $"{t.Name} ({t.TypeKey})"
        : $"<missing {target}>";

    /// <summary>Objects a slot accepts, by display name; never the object itself, the root or the desktop.</summary>
    internal IReadOnlyList<ReferenceCandidate> Candidates(ObjectId self, ReferenceSlotDefinition slot)
    {
        var world = _shell.World;
        return [.. world.CaptureSnapshot().Objects.Values
            .Where(o => o.Id != self && o.Id != world.RootId && o.Id != world.DesktopId)
            .Where(o => world.Types.TryGet(o.TypeKey, out var type) && slot.Accepts(type))
            .Select(o => new ReferenceCandidate(o.Id, Describe(o.Id)))
            .OrderBy(c => c.Display, StringComparer.CurrentCultureIgnoreCase)];
    }
}

/// <summary>A choice in a reference picker. A null <see cref="Id"/> clears the reference.</summary>
public sealed record ReferenceCandidate(ObjectId? Id, string Display)
{
    public static ReferenceCandidate None { get; } = new(null, "(none)");

    public override string ToString() => Display;
}

/// <summary>One declared reference: shows its target and sets or clears it with a picker.</summary>
public sealed class ReferenceSlotRow(InspectorViewModel owner, ObjectId self, ReferenceSlotDefinition slot) : ObservableObject
{
    private ObjectId? _target;
    private string? _error;

    public string Name => slot.Name;
    public string? Description => slot.Description;
    public ObjectId? Target => _target;
    public string Display => _target is { } t ? owner.Describe(t) : ReferenceCandidate.None.Display;

    public string? Error
    {
        get => _error;
        private set => SetField(ref _error, value);
    }

    /// <summary>"(none)" followed by every suitable object, computed when asked so it is never stale.</summary>
    public IReadOnlyList<ReferenceCandidate> Candidates() => [ReferenceCandidate.None, .. owner.Candidates(self, slot)];

    internal void Refresh(ObjectId? target)
    {
        _target = target;
        OnPropertyChanged(null);
    }

    public bool Set(ObjectId? target)
    {
        if (target == _target)
            return true;
        var result = owner.Shell.Run(new SetReferenceCommand(self, Name, target));
        Error = result.Succeeded ? null : result.Error;
        return result.Succeeded;
    }

    public void Navigate()
    {
        if (_target is { } t)
            owner.Shell.SelectedId = t;
    }
}

/// <summary>The world's files as the choices of one property.</summary>
/// <param name="Describe">The path of a stored reference.</param>
/// <param name="List">What can be chosen: the reference by path.</param>
public sealed record WorldFileChoices(Func<string?, string> Describe, Func<IReadOnlyDictionary<string, string>> List);

/// <summary>One editable value. <see cref="Text"/> is the edit buffer; <see cref="Error"/> shows inline validation.</summary>
public sealed class PropertyRow(string key, ValueKind kind, bool allowNull, Func<WorldValue, CommandResult> commit) : ObservableObject
{
    private string _text = "";
    private string? _error;
    private WorldValue _value = WorldValue.Null;
    private bool _loaded;

    public string Key { get; } = key;
    public ValueKind Kind { get; } = kind;

    /// <summary>Not saved with the world (e.g. last-run status).</summary>
    public bool IsRuntimeOnly { get; init; }

    /// <summary>Holds a secret's name (never its value); edited with a picker of secret names.</summary>
    public bool IsSecret { get; init; }

    /// <summary>Long text: edited in a multi-line box where Enter inserts a newline.</summary>
    public bool IsMultiline { get; init; }

    /// <summary>A file or folder path: the inspector adds a Browse… button (<see cref="BrowseAsync"/>).</summary>
    public PathHint PathHint { get; init; }

    public string? FileFilter { get; init; }

    /// <summary>For a value edited in a dialog: asks what else has to be known, and says what to commit; null for nothing.</summary>
    public Func<string, Task<string?>>? Settle { get; init; }

    /// <summary>For one of the world's files: how a reference is shown, and the files that can be chosen, by path.</summary>
    public WorldFileChoices? WorldFiles { get; init; }

    /// <summary>What the inspector shows for one of the world's files: its path, or that it is missing.</summary>
    public string FilePath => WorldFiles?.Describe(_value.AsStringOrNull()) ?? "";

    /// <summary>Choose…: picks one of the world's files. False when cancelled or refused.</summary>
    public async Task<bool> ChooseFileAsync(IDialogService dialogs)
    {
        if (WorldFiles is null)
            return false;
        var files = WorldFiles.List();
        if (await dialogs.PickWorldFileAsync($"Choose a file for {Label}", [.. files.Keys.Order(StringComparer.CurrentCultureIgnoreCase)], FilePath) is not { } path || !files.TryGetValue(path, out var reference))
            return false;
        return CommitValue(WorldValue.Of(reference));
    }

    /// <summary>
    /// Browse…: opens the file or folder picker near the current path and commits the choice.
    /// Returns false when cancelled or when the value was refused.
    /// </summary>
    public async Task<bool> BrowseAsync(IDialogService dialogs)
    {
        var start = StartDirectory(_text, PathHint);
        var picked = PathHint switch
        {
            PathHint.File => await dialogs.PickFilePathAsync($"Choose a file for {Label}", FileFilter, start),
            PathHint.Folder => await dialogs.PickFolderPathAsync($"Choose a folder for {Label}", start),
            _ => null,
        };
        if (picked is null)
            return false;
        Text = picked;
        return Commit();
    }

    /// <summary>The folder the current value points into, if it exists; environment variables are expanded.</summary>
    public static string? StartDirectory(string current, PathHint hint)
    {
        try
        {
            var path = Environment.ExpandEnvironmentVariables(current.Trim());
            if (path.Length == 0 || !Path.IsPathFullyQualified(path))
                return null;
            if (hint == PathHint.Folder && Directory.Exists(path))
                return path;
            var parent = Path.GetDirectoryName(path);
            return parent is not null && Directory.Exists(parent) ? parent : null;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public string? Description { get; init; }

    private string? _disabledHint;

    private string? _note;

    /// <summary>A remark shown under the editor, e.g. that a docked object gets no room; the editor stays enabled.</summary>
    public string? Note
    {
        get => _note;
        internal set => SetField(ref _note, value);
    }

    /// <summary>When set, the property has no effect right now: its editor is disabled and this says why.</summary>
    public string? DisabledHint
    {
        get => _disabledHint;
        internal set => SetField(ref _disabledHint, value);
    }

    /// <summary>What the inspector shows instead of the key, e.g. "Connection string".</summary>
    public string Label { get; init; } = key;

    /// <summary>Which inspector section the row belongs to (<see cref="InspectorSections"/>).</summary>
    public string Section { get; init; } = InspectorSections.Content;
    public bool IsEditable { get; } = ValueText.IsEditable(kind);

    private IReadOnlyList<BindingInfo> _bindings = [];

    /// <summary>The bindings of this property, or of entries of it.</summary>
    public IReadOnlyList<BindingInfo> Bindings
    {
        get => _bindings;
        internal set
        {
            if (_bindings.SequenceEqual(value))
                return;
            _bindings = value;
            // A value a binding wrote replaces whatever was being typed.
            if (IsBound)
            {
                Error = null;
                _loaded = false;
            }
            OnPropertyChanged(nameof(Bindings));
            OnPropertyChanged(nameof(IsBound));
        }
    }

    /// <summary>The whole property follows a binding, so it can't be typed over.</summary>
    public bool IsBound => _bindings.Any(b => b.Key == Key);

    private string? _bindError;

    /// <summary>Why the last Bind… was refused.</summary>
    public string? BindError
    {
        get => _bindError;
        internal set => SetField(ref _bindError, value);
    }
    public WorldValue Value => _value;

    /// <summary>The entry editor for List and Map properties; null for other kinds.</summary>
    public CollectionEditor? Collection { get; } = kind is ValueKind.List or ValueKind.Map ? new CollectionEditor(kind == ValueKind.Map) : null;

    public string Text
    {
        get => _text;
        set => SetField(ref _text, value ?? "");
    }

    public string? Error
    {
        get => _error;
        private set => SetField(ref _error, value);
    }

    /// <summary>True while the edit buffer differs from the runtime value.</summary>
    public bool IsDirty => _text != ValueText.Format(_value);

    internal void Refresh(WorldValue value)
    {
        // Keep a pending edit, or a rejected one the user is still correcting.
        var wasDirty = _loaded && IsDirty && !IsBound;
        _value = value;
        _loaded = true;
        OnPropertyChanged(nameof(Value));
        if (WorldFiles is not null)
            OnPropertyChanged(nameof(FilePath));
        if (!wasDirty)
            Text = ValueText.Format(value);
        Collection?.Refresh(value);
    }

    /// <summary>Applies a whole value (e.g. from the collection editor). On failure the error is shown.</summary>
    public bool CommitValue(WorldValue value)
    {
        if (IsBound)
            return false;
        var result = commit(value);
        Error = result.Succeeded ? null : result.Error;
        return result.Succeeded;
    }

    /// <summary>Parses and applies the edit buffer. On failure the runtime value is unchanged and the error is shown.</summary>
    public bool Commit()
    {
        if (!IsEditable || IsBound)
            return false;
        if (!IsDirty)
        {
            Error = null;
            return true;
        }

        WorldValue parsed;
        if (allowNull && Kind == ValueKind.String && _text.Length == 0)
            parsed = WorldValue.Null;
        else if (ValueText.TryParse(_text, Kind, out parsed) is { } parseError)
        {
            Error = parseError;
            return false;
        }

        var result = commit(parsed);
        Error = result.Succeeded ? null : result.Error;
        if (result.Succeeded)
            Text = ValueText.Format(_value);
        return result.Succeeded;
    }

    /// <summary>Discards the edit buffer and shows the current runtime value.</summary>
    public void Revert()
    {
        Error = null;
        Text = ValueText.Format(_value);
    }
}

/// <summary>One binding shown under a property: its key, its text and whether it works.</summary>
public sealed record BindingInfo(string Key, string Text, bool Enabled, string? Error, string? Note = null);

public sealed record LinkRow(string Label, ObjectId Target, string Display, Action Navigate);

/// <summary>An inspector action button. Runs one at a time; the result appears in the workspace output.</summary>
public sealed class ActionRow(ObjectActionDefinition action, Func<Task<bool>> run) : ObservableObject
{
    private bool _isRunning;

    public string Id => action.Id;
    public string Label => action.Label;

    public bool IsRunning
    {
        get => _isRunning;
        private set => SetField(ref _isRunning, value);
    }

    public async Task<bool> RunAsync()
    {
        if (_isRunning)
            return false;
        IsRunning = true;
        try
        {
            return await run();
        }
        finally
        {
            IsRunning = false;
        }
    }
}

/// <summary>
/// Editor for one behavior slot. <see cref="Draft"/> is the edit buffer; applying compiles it first and,
/// on failure, keeps the active behavior and shows the diagnostics in <see cref="Error"/>.
/// </summary>
public sealed class BehaviorSlotRow(InspectorViewModel owner, ObjectId target, string slot) : ObservableObject
{
    private BehaviorRecord? _active;
    private string _draft = "";
    private string? _error;
    private bool _isApplying;
    private bool _loaded;

    public string Slot { get; } = slot;

    /// <summary>The object whose behavior this is.</summary>
    public ObjectId Target => target;

    /// <summary>What in-string completion may know, with <c>Self</c> as <see cref="Target"/>.</summary>
    public ObjectWorld.Scripting.Language.WorldCompletionContext? CompletionContext() => owner.CompletionContextProvider?.Invoke(target);

    /// <summary>The bound behavior, or null if the slot is empty.</summary>
    public BehaviorRecord? Active => _active;

    public bool IsBound => _active is not null;
    public bool Enabled => _active?.Enabled ?? false;

    public string Draft
    {
        get => _draft;
        set
        {
            if (SetField(ref _draft, value ?? ""))
                OnPropertyChanged(nameof(IsDirty));
        }
    }

    public bool IsDirty => _draft != (_active?.Source ?? "");

    public string? Error
    {
        get => _error;
        private set => SetField(ref _error, value);
    }

    public bool IsApplying
    {
        get => _isApplying;
        private set => SetField(ref _isApplying, value);
    }

    public string Summary => _active is null ? "not set"
        : $"{(_active.Enabled ? "enabled" : "disabled")}: {_active.Source.Split('\n', 2)[0].Trim()}";

    internal void Refresh(BehaviorRecord? active)
    {
        var wasDirty = _loaded && IsDirty;
        _active = active;
        _loaded = true;
        if (!wasDirty)
            Draft = active?.Source ?? "";
        OnPropertyChanged(null);
    }

    /// <summary>Compiles and binds the draft. Returns false and shows diagnostics if it does not compile.</summary>
    public async Task<bool> ApplyAsync()
    {
        if (owner.BehaviorApplier is not { } apply)
        {
            Error = "Scripting is not available.";
            return false;
        }

        IsApplying = true;
        try
        {
            Error = await apply(target, Slot, _draft);
            return Error is null;
        }
        finally
        {
            IsApplying = false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        if (_active is not null && _active.Enabled != enabled)
            owner.Shell.Run(new SetBehaviorEnabledCommand(target, Slot, enabled));
    }

    public void Remove()
    {
        if (_active is not null)
            owner.Shell.Run(new UnbindBehaviorCommand(target, Slot));
        Revert();
    }

    public void Revert()
    {
        Error = null;
        Draft = _active?.Source ?? "";
    }
}


/// <summary>The inspector's sections (spec 1 §4), and which one a property goes in by default.</summary>
public static class InspectorSections
{
    public const string Content = "Content";
    public const string Data = "Data";
    public const string Behaviors = "Behaviors";
    public const string Status = "Status";
    public const string Appearance = "Appearance";
    public const string Layout = "Layout";
    public const string Advanced = "Advanced";

    /// <summary>Order of the sections, and whether each starts collapsed.</summary>
    public static IReadOnlyList<(string Name, bool Collapsed)> All { get; } =
        [(Content, false), (Data, false), (Behaviors, false), (Status, true), (Appearance, true), (Layout, true), (Advanced, true)];

    public static string For(PropertyDefinition property) =>
        property.Section is { Length: > 0 } explicitSection ? explicitSection
        : property.Name is PropertyKeys.X or PropertyKeys.Y or PropertyKeys.Width or PropertyKeys.Height ? Layout
        : !property.Persisted ? Status
        : property.Name is Extensibility.Data.DataSources.AutoRunProperty or Extensibility.Data.DataSources.RefreshSecProperty ? Data
        : Content;
}