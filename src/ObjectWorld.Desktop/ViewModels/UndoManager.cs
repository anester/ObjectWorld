using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Diagnostics;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One undoable user edit: commands that reverse it and commands that apply it again.</summary>
/// <param name="Expected">Values the edit left behind; undo notes when something else has changed them since.</param>
/// <param name="MergeKey">Consecutive steps with the same key (a drag) merge into one.</param>
public sealed record UndoStep(
    string Description,
    IReadOnlyList<WorldCommand> Undo,
    IReadOnlyList<WorldCommand> Redo,
    IReadOnlyList<(ObjectId Id, string Key, WorldValue Value)> Expected,
    string? MergeKey,
    DateTimeOffset At);

/// <summary>The undo and redo stacks of one document, set aside while another is being edited.</summary>
public sealed record UndoHistory(IReadOnlyList<UndoStep> Undo, IReadOnlyList<UndoStep> Redo);

/// <summary>
/// Undo and redo of the user's own edits (spec 1 §7). Only commands passed to <see cref="Execute"/>
/// are recorded: the shell sends user edits here, so clock ticks, scripts, query results, interact-
/// mode input and extension panels never end up on the stack. Runtime-only property changes are
/// skipped too. Each step's inverse is built from the snapshot before the command ran.
/// </summary>
public sealed class UndoManager : ObservableObject
{
    public const int Capacity = 200;

    /// <summary>Repeated edits of the same properties of one object this close together are one step: a drag.</summary>
    public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(1);

    private readonly Func<WorldRuntime> _world;
    private readonly TimeProvider _time;
    private readonly List<UndoStep> _undo = [];
    private readonly List<UndoStep> _redo = [];
    private List<UndoStep>? _group;
    private string? _groupDescription;
    private int _groupDepth;
    private bool _applying;

    public UndoManager(Func<WorldRuntime> world, TimeProvider? time = null)
    {
        _world = world;
        _time = time ?? TimeProvider.System;
    }

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    public string? UndoDescription => _undo.Count > 0 ? _undo[^1].Description : null;
    public string? RedoDescription => _redo.Count > 0 ? _redo[^1].Description : null;
    public int Count => _undo.Count;

    /// <summary>Runs a user command through <paramref name="run"/> and records how to reverse it.</summary>
    public CommandResult Execute(WorldCommand command, Func<WorldCommand, CommandResult> run)
    {
        if (_applying)
            return run(command);
        var world = _world();
        var before = world.CaptureSnapshot();
        var result = run(command);
        if (!result.Succeeded || world.IsClosed)
            return result;
        var after = world.CaptureSnapshot();
        if (after.Revision == before.Revision)
            return result;
        if (BuildStep(command, result, before, after, world.Types) is { } step)
            Add(command is CreateObjectCommand or RestoreObjectsCommand ? WithNewFiles(step, result.ObjectId!.Value, before, after) : step);
        return result;
    }

    /// <summary>Everything recorded until the returned scope ends becomes one step, e.g. a paste.</summary>
    public IDisposable BeginGroup(string description)
    {
        if (_groupDepth++ == 0)
        {
            _group = [];
            _groupDescription = description;
        }
        return new Scope(this);
    }

    public bool Undo()
    {
        if (_undo.Count == 0)
            return false;
        var step = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        var world = _world();
        step = KeepAppDocuments(step, world);
        foreach (var (id, key, value) in step.Expected)
        {
            if (world.TryGetSnapshot(id) is { } current && current.Properties.TryGetValue(key, out var now) && !now.Equals(value))
                world.Diagnostics.Log(DiagnosticSeverity.Info, "undo",
                    $"Undo of '{step.Description}' replaced a later change to '{key}' of {current.Name ?? current.TypeKey}.", world.WorldId, id);
        }
        if (Apply(step.Undo, step.Description, "Undo"))
            _redo.Add(step);
        Changed();
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
            return false;
        var step = _redo[^1];
        _redo.RemoveAt(_redo.Count - 1);
        if (Apply(step.Redo, step.Description, "Redo"))
            _undo.Add(step);
        Changed();
        return true;
    }

    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
        Changed();
    }

    /// <summary>Switches to another document's history (null: an empty one) and returns the current one.</summary>
    public UndoHistory Swap(UndoHistory? next)
    {
        var current = new UndoHistory([.. _undo], [.. _redo]);
        _undo.Clear();
        _redo.Clear();
        if (next is not null)
        {
            _undo.AddRange(next.Undo);
            _redo.AddRange(next.Redo);
        }
        Changed();
        return current;
    }

    /// <summary>
    /// App documents change outside this history (the app editor has its own), so a step about to
    /// delete an App remembers its current document for redo.
    /// </summary>
    private static UndoStep KeepAppDocuments(UndoStep step, WorldRuntime world) => step with
    {
        Redo = [.. step.Redo.Select(c => c is RestoreObjectsCommand restore
            ? restore with
            {
                Objects = [.. restore.Objects.Select(o => o.App is not null && world.TryGetSnapshot(o.Id) is { App: { } now } ? o with { App = now } : o)],
            }
            : c)],
    };

    /// <summary>Runs a step's commands; on failure stops, logs, and drops the step (the world moved on too far).</summary>
    private bool Apply(IReadOnlyList<WorldCommand> commands, string description, string verb)
    {
        var world = _world();
        _applying = true;
        try
        {
            foreach (var command in commands)
            {
                var result = world.Execute(command);
                if (!result.Succeeded)
                {
                    world.Diagnostics.Log(DiagnosticSeverity.Warning, "undo", $"{verb} of '{description}' failed: {result.Error}", world.WorldId);
                    return false;
                }
            }
            return true;
        }
        finally
        {
            _applying = false;
        }
    }

    private void Add(UndoStep step)
    {
        if (_group is not null)
        {
            _group.Add(step);
            return;
        }
        _redo.Clear();
        if (step.MergeKey is { } key && _undo.Count > 0 && _undo[^1] is { } last && last.MergeKey == key && step.At - last.At <= MergeWindow)
        {
            // Keep the original "before" values, take the latest "after" values.
            _undo[^1] = step with { Undo = last.Undo, Description = last.Description };
        }
        else
        {
            _undo.Add(step);
            if (_undo.Count > Capacity)
                _undo.RemoveAt(0);
        }
        Changed();
    }

    private void EndGroup()
    {
        if (--_groupDepth > 0)
            return;
        var steps = _group!;
        _group = null;
        if (steps.Count == 0)
            return;
        Add(new UndoStep(
            _groupDescription ?? steps[0].Description,
            [.. Enumerable.Reverse(steps).SelectMany(s => s.Undo)],
            [.. steps.SelectMany(s => s.Redo)],
            [.. steps.SelectMany(s => s.Expected)],
            MergeKey: null,
            _time.GetUtcNow()));
    }

    private void Changed()
    {
        OnPropertyChanged(nameof(CanUndo));
        OnPropertyChanged(nameof(CanRedo));
        OnPropertyChanged(nameof(UndoDescription));
        OnPropertyChanged(nameof(RedoDescription));
        OnPropertyChanged(nameof(Count));
    }

    // ---- Building inverses ----

    private UndoStep? BuildStep(WorldCommand command, CommandResult result, WorldSnapshot before, WorldSnapshot after, TypeRegistry types)
    {
        var now = _time.GetUtcNow();
        string Name(ObjectSnapshot o) => o.Name ?? (types.TryGet(o.TypeKey, out var t) ? t.DisplayName.ToLowerInvariant() : o.TypeKey);
        UndoStep Step(string description, IReadOnlyList<WorldCommand> undo, IReadOnlyList<WorldCommand> redo,
            IReadOnlyList<(ObjectId, string, WorldValue)>? expected = null, string? mergeKey = null) =>
            new(description, undo, redo, expected ?? [], mergeKey, now);

        switch (command)
        {
            case CreateObjectCommand when result.ObjectId is { } id && after.Objects.TryGetValue(id, out var created):
                return Step($"Create {Name(created)}", [new DeleteCommand(id, Subtree: true)],
                    [new RestoreObjectsCommand(Subtree(after, id), after.Objects[created.ParentId!.Value].Children.IndexOf(id))]);

            case RestoreObjectsCommand c when result.ObjectId is { } restored && after.Objects.TryGetValue(restored, out var pasted):
                return Step($"Paste {Name(pasted)}", [new DeleteCommand(restored, Subtree: true)], [c]);

            case DeleteCommand c when before.Objects.TryGetValue(c.Target, out var deleted):
                return Step($"Delete {Name(deleted)}",
                    [new RestoreObjectsCommand(Subtree(before, c.Target), before.Objects[deleted.ParentId!.Value].Children.IndexOf(c.Target))],
                    [new DeleteCommand(c.Target, Subtree: true)]);

            case SetPropertyCommand c:
                return PropertyStep(c.Target, [c.Key]);

            case SetPropertiesCommand c:
                return PropertyStep(c.Target, c.Values.Keys);

            case RenameCommand c when before.Objects.TryGetValue(c.Target, out var was) && after.Objects.TryGetValue(c.Target, out var now2):
                return Step($"Rename {Name(was)}", [new RenameCommand(c.Target, was.Name)], [new RenameCommand(c.Target, now2.Name)]);

            case ReparentCommand c when before.Objects.TryGetValue(c.Target, out var moved) && after.Objects.TryGetValue(c.Target, out var placed):
                return Step(moved.ParentId == placed.ParentId ? $"Reorder {Name(moved)}" : $"Move {Name(moved)}",
                    [new ReparentCommand(c.Target, moved.ParentId!.Value, before.Objects[moved.ParentId.Value].Children.IndexOf(c.Target))],
                    [new ReparentCommand(c.Target, placed.ParentId!.Value, after.Objects[placed.ParentId.Value].Children.IndexOf(c.Target))]);

            case SetReferenceCommand c when before.Objects.TryGetValue(c.Target, out var holder):
                ObjectId? old = holder.References.TryGetValue(c.Name, out var o) ? o : null;
                ObjectId? next = after.Objects[c.Target].References.TryGetValue(c.Name, out var n) ? n : null;
                return Step($"Set {PropertyDefinition.Humanize(c.Name).ToLowerInvariant()} of {Name(holder)}",
                    [new SetReferenceCommand(c.Target, c.Name, old)], [new SetReferenceCommand(c.Target, c.Name, next)]);

            case SetBindingCommand c when before.Objects.TryGetValue(c.Target, out var bound):
                var previous = bound.Bindings.GetValueOrDefault(c.Key);
                var property = c.Key.Split('.')[0];
                List<WorldCommand> restore = [new SetBindingCommand(c.Target, c.Key, previous?.Text, previous?.Enabled ?? true)];
                // Removing a new binding also puts back the value the property had before it took over.
                if (previous is null && bound.Properties.TryGetValue(property, out var value))
                    restore.Add(new SetPropertiesCommand(c.Target, new Dictionary<string, WorldValue> { [property] = value }));
                return Step($"{(c.Text is null ? "Remove the binding of" : "Bind")} {PropertyDefinition.Humanize(c.Key).ToLowerInvariant()} of {Name(bound)}",
                    restore, [c]);

            case SetAppDocumentCommand c when before.Objects.TryGetValue(c.Target, out var appBefore) && appBefore.App is { } docBefore
                && after.Objects.TryGetValue(c.Target, out var appAfter) && appAfter.App is { } docAfter:
                return Step($"Replace the contents of {Name(appBefore)}",
                    [new SetAppDocumentCommand(c.Target, docBefore)], [new SetAppDocumentCommand(c.Target, docAfter)]);

            case SetCodeFilesCommand:
                return Step("Edit shared code",
                    [new SetCodeFilesCommand(before.Root.Code)],
                    [new SetCodeFilesCommand(after.Root.Code)]);

            case FileCommand:
                return FileStep(command, before, after, now);

            case BindBehaviorCommand or UnbindBehaviorCommand or SetBehaviorEnabledCommand:
                var (target, slot) = command switch
                {
                    BindBehaviorCommand b => (b.Target, b.Slot),
                    UnbindBehaviorCommand u => (u.Target, u.Slot),
                    SetBehaviorEnabledCommand e => (e.Target, e.Slot),
                    _ => throw new InvalidOperationException(),
                };
                if (!before.Objects.TryGetValue(target, out var owner))
                    return null;
                return Step($"Edit {slot} behavior of {Name(owner)}",
                    [Behavior(target, slot, owner.Behaviors.GetValueOrDefault(slot))],
                    [Behavior(target, slot, after.Objects[target].Behaviors.GetValueOrDefault(slot))]);

            default:
                return null;
        }

        UndoStep? PropertyStep(ObjectId target, IEnumerable<string> keys)
        {
            if (!before.Objects.TryGetValue(target, out var was) || !after.Objects.TryGetValue(target, out var now2) || !types.TryGet(was.TypeKey, out var type))
                return null;
            // Undocking also writes the shown geometry (Spec 9 §4), so undo puts that back too.
            if (keys.Contains(PropertyKeys.Dock))
                keys = keys.Concat([PropertyKeys.X, PropertyKeys.Y, PropertyKeys.Width, PropertyKeys.Height]).Distinct();
            // Only saved properties the command actually changed; runtime-only status never goes on the stack.
            var changed = keys.Where(k => type.Properties.TryGetValue(k, out var p) && p.Persisted && !was.Properties[k].Equals(now2.Properties[k]))
                .Order(StringComparer.Ordinal).ToList();
            if (changed.Count == 0)
                return null;
            var description = changed.SequenceEqual([PropertyKeys.X, PropertyKeys.Y]) ? $"Move {Name(was)}"
                : changed.SequenceEqual([PropertyKeys.Height, PropertyKeys.Width]) ? $"Resize {Name(was)}"
                : changed.Count == 1 ? $"Change {type.Properties[changed[0]].Label.ToLowerInvariant()} of {Name(was)}"
                : $"Change {Name(was)}";
            return Step(description,
                [new SetPropertiesCommand(target, changed.ToDictionary(k => k, k => was.Properties[k]))],
                [new SetPropertiesCommand(target, changed.ToDictionary(k => k, k => now2.Properties[k]))],
                [.. changed.Select(k => (target, k, now2.Properties[k]))],
                mergeKey: $"{target}:{string.Join(',', changed)}");
        }
    }

    /// <summary>
    /// New objects that are links to files got new files (Spec 41 §10): undo takes those away too, and redo puts the same ones back. The
    /// folder they are in stays, as something else may be in it by then.
    /// </summary>
    private UndoStep WithNewFiles(UndoStep step, ObjectId root, WorldSnapshot before, WorldSnapshot after)
    {
        var made = FileTree.Compare(before.Files, after.Files).Where(c => c.Before is null && !c.After!.IsFolder).Select(c => c.After!).ToList();
        if (made.Count == 0)
            return step;
        var now = _time.GetUtcNow();
        return step with
        {
            Undo = [.. step.Undo, new SetFileEntriesCommand([], [.. made.Select(e => e.Id)], now)],
            Redo =
            [
                new SetFileEntriesCommand(made, [], now),
                new RestoreObjectsCommand(Subtree(after, root), after.Objects[after.Objects[root].ParentId!.Value].Children.IndexOf(root)),
            ],
        };
    }

    /// <summary>
    /// Any change to files is undone by putting the entries back as they were (Spec 41 §2). The step names the old
    /// contents, so clean-up keeps them for as long as it can be undone.
    /// </summary>
    private static UndoStep? FileStep(WorldCommand command, WorldSnapshot before, WorldSnapshot after, DateTimeOffset now)
    {
        var changes = FileTree.Compare(before.Files, after.Files);
        if (changes.Count == 0)
            return null;
        SetFileEntriesCommand To(IEnumerable<(FileEntry? From, FileEntry? To)> list)
        {
            var all = list.ToList();
            return new SetFileEntriesCommand([.. all.Where(c => c.To is not null).Select(c => c.To!)],
                [.. all.Where(c => c.To is null).Select(c => c.From!.Id)], now);
        }
        string Name(FileId id) => (before.Files.Find(id) ?? after.Files.Find(id))?.Name ?? "file";
        var description = command switch
        {
            CreateFolderCommand c => $"Create folder {c.Name}",
            CreateFileCommand c => $"Create {c.Name}",
            WriteFileCommand c => $"Edit {Name(c.Id)}",
            RenameFileCommand c => $"Rename {Name(c.Id)}",
            MoveFileCommand c => $"Move {Name(c.Id)}",
            CopyFileCommand c => $"Copy {Name(c.Id)}",
            DeleteFileCommand c => $"Delete {Name(c.Id)}",
            RestoreFileCommand c => $"Restore {Name(c.Id)}",
            PurgeFilesCommand { Ids: [var only] } => $"Delete {Name(only)} for good",
            PurgeFilesCommand => "Empty the recycle bin",
            SetFileReadOnlyCommand c => $"Change {Name(c.Id)}",
            _ => "Change files",
        };
        return new UndoStep(description, [To(changes.Select(c => (c.After, c.Before)))], [To(changes)], [],
            command is WriteFileCommand w ? $"file:{w.Id}" : null, now);
    }

    /// <summary>The contents that undoing or redoing would need again, so clean-up leaves them alone (Spec 41 §3).</summary>
    public IEnumerable<ContentRef> NamedContents() => NamedContents(new UndoHistory(_undo, _redo));

    public static IEnumerable<ContentRef> NamedContents(UndoHistory history) =>
        history.Undo.Concat(history.Redo).SelectMany(s => s.Undo.Concat(s.Redo)).SelectMany(Contents);

    private static IEnumerable<ContentRef> Contents(WorldCommand command) => command switch
    {
        SetFileEntriesCommand c => c.Put.Where(e => e.Content is not null).Select(e => e.Content!.Value),
        SetAppDocumentCommand c => c.Document.World.Files.Contents,
        RestoreObjectsCommand c => c.Objects.SelectMany(o => o.App?.World.Files.Contents ?? []),
        _ => [],
    };

    private static WorldCommand Behavior(ObjectId target, string slot, BehaviorRecord? record) =>
        record is null ? new UnbindBehaviorCommand(target, slot) : new BindBehaviorCommand(target, slot, record.Source, record.Enabled);

    /// <summary>An object and its descendants in pre-order, as <see cref="RestoreObjectsCommand"/> expects.</summary>
    private static List<ObjectSnapshot> Subtree(WorldSnapshot snapshot, ObjectId root)
    {
        var list = new List<ObjectSnapshot>();
        void Walk(ObjectId id)
        {
            list.Add(snapshot.Objects[id]);
            foreach (var child in snapshot.Objects[id].Children)
                Walk(child);
        }
        Walk(root);
        return list;
    }

    private sealed class Scope(UndoManager owner) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            owner.EndGroup();
        }
    }
}
