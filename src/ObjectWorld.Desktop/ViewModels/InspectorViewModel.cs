using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Values;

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
            if (change.ObjectId == _snapshot?.Id && change.Kind != WorldChangeKind.Deleted)
                Refresh();
        };
    }

    public bool HasSelection => _snapshot is not null;
    public ObjectSnapshot? Snapshot => _snapshot;
    public string Id => _snapshot?.Id.ToString() ?? "";
    public string TypeKey => _snapshot?.TypeKey ?? "";
    public long Revision => _snapshot?.Revision ?? 0;

    public PropertyRow? NameRow { get; private set; }
    public IReadOnlyList<PropertyRow> Properties { get; private set; } = [];
    public LinkRow? Parent { get; private set; }
    public IReadOnlyList<LinkRow> References { get; private set; } = [];
    public IReadOnlyList<BehaviorRow> Behaviors { get; private set; } = [];

    /// <summary>Raised when the row set is replaced (new selection), as opposed to refreshed.</summary>
    public event EventHandler? RowsReplaced;

    private void Load()
    {
        _snapshot = _shell.SelectedSnapshot;
        if (_snapshot is null)
        {
            NameRow = null;
            Properties = [];
        }
        else
        {
            var id = _snapshot.Id;
            NameRow = new PropertyRow("name", ValueKind.String, allowNull: true,
                commit: v => _shell.Run(new RenameCommand(id, v.AsStringOrNull())));
            var type = _shell.World.Types.Get(_snapshot.TypeKey);
            Properties = [.. type.Properties.Values.Select(p =>
                new PropertyRow(p.Name, p.Kind, p.AllowNull, v => _shell.Run(new SetPropertyCommand(id, p.Name, v))))];
        }

        Refresh();
        RowsReplaced?.Invoke(this, EventArgs.Empty);
    }

    private void Refresh()
    {
        if (_snapshot is { } previous)
            _snapshot = _shell.World.TryGetSnapshot(previous.Id);

        if (_snapshot is { } obj)
        {
            NameRow!.Refresh(WorldValue.Of(obj.Name));
            foreach (var row in Properties)
                row.Refresh(obj.GetProperty(row.Key));
            Parent = obj.ParentId is { } parentId ? Link("parent", parentId) : null;
            References = [.. obj.References.Select(r => Link(r.Key, r.Value))];
            Behaviors = [.. obj.Behaviors.Select(b => new BehaviorRow(b.Key, b.Value))];
        }
        else
        {
            Parent = null;
            References = [];
            Behaviors = [];
        }

        OnPropertyChanged(null);
    }

    private LinkRow Link(string label, ObjectId target)
    {
        var display = _shell.World.TryGetSnapshot(target) is { } t
            ? t.Name is null ? $"{t.TypeKey} {t.Id}" : $"{t.Name} ({t.TypeKey})"
            : $"<missing {target}>";
        return new LinkRow(label, target, display, () => _shell.SelectedId = target);
    }
}

/// <summary>One editable value. <see cref="Text"/> is the edit buffer; <see cref="Error"/> shows inline validation.</summary>
public sealed class PropertyRow(string key, ValueKind kind, bool allowNull, Func<WorldValue, CommandResult> commit) : ObservableObject
{
    private string _text = "";
    private string? _error;
    private WorldValue _value = WorldValue.Null;
    private bool _loaded;

    public string Key { get; } = key;
    public ValueKind Kind { get; } = kind;
    public bool IsEditable { get; } = ValueText.IsEditable(kind);
    public WorldValue Value => _value;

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
        var wasDirty = _loaded && IsDirty;
        _value = value;
        _loaded = true;
        OnPropertyChanged(nameof(Value));
        if (!wasDirty)
            Text = ValueText.Format(value);
    }

    /// <summary>Parses and applies the edit buffer. On failure the runtime value is unchanged and the error is shown.</summary>
    public bool Commit()
    {
        if (!IsEditable)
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

public sealed record LinkRow(string Label, ObjectId Target, string Display, Action Navigate);

public sealed record BehaviorRow(string Slot, BehaviorRecord Behavior)
{
    public string Summary
    {
        get
        {
            var firstLine = Behavior.Source.Split('\n', 2)[0].Trim();
            return $"{(Behavior.Enabled ? "enabled" : "disabled")}: {firstLine}";
        }
    }
}
