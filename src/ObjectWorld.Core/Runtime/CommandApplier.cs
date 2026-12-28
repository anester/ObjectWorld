using System.Collections.Immutable;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <param name="PersistentRevision">The last revision that changed saved state; runtime-only property changes leave it alone.</param>
internal sealed record WorldState(ImmutableDictionary<ObjectId, ObjectSnapshot> Objects, long Revision, long PersistentRevision)
{
    public Files.FileTree Files { get; init; } = Core.Files.FileTree.Empty;
}

internal readonly record struct ApplyResult(CommandResult Result, WorldState State, ImmutableArray<WorldChange> Changes);

/// <summary>
/// Validates and applies one command to an immutable world state. Pure: it never publishes
/// events or runs user code, so a rejected command cannot leave partial changes behind.
/// </summary>
internal sealed partial class CommandApplier(TypeRegistry registry, ObjectId rootId, ObjectId desktopId, Func<ObjectId, Handles.ActualBounds?>? actualBounds = null,
    Func<Files.WorldFileLimits>? fileLimits = null, Func<Files.IContentStore>? contents = null, Func<DateTimeOffset>? now = null)
{
    public const int MaxNameLength = 200;
    public const int MaxReferenceNameLength = 100;
    public const int MaxBehaviorSourceLength = 1_000_000;

    public ApplyResult Apply(WorldState state, WorldCommand command)
    {
        var tx = new Transaction(state);
        string? error;
        try
        {
            error = command switch
            {
                CreateObjectCommand c => Create(tx, c),
                SetPropertyCommand c => SetProperties(tx, c.Target, new Dictionary<string, WorldValue> { [c.Key] = c.Value }),
                SetPropertiesCommand c => SetProperties(tx, c.Target, c.Values),
                RenameCommand c => Rename(tx, c),
                ReparentCommand c => Reparent(tx, c),
                DeleteCommand c => Delete(tx, c),
                SetReferenceCommand c => SetReference(tx, c),
                BindBehaviorCommand c => BindBehavior(tx, c),
                UnbindBehaviorCommand c => UnbindBehavior(tx, c),
                SetBehaviorEnabledCommand c => SetBehaviorEnabled(tx, c),
                SetAppDocumentCommand c => SetAppDocument(tx, c),
                RestoreObjectsCommand c => Restore(tx, c),
                SetCodeFilesCommand c => SetCodeFiles(tx, c),
                SetBindingCommand c => SetBinding(tx, c),
                SetBoundValuesCommand c => SetProperties(tx, c.Target, c.Values, derived: true),
                Files.FileCommand c => ChangeFiles(tx, c),
                null => "Command is null.",
                _ => $"Unsupported command '{command.GetType().Name}'.",
            };
            error ??= SyncLinkedFiles(tx, state, persistent: command is not SetBoundValuesCommand);
        }
        catch (WorldValueException ex)
        {
            error = ex.Message;
        }

        return error is null
            ? new ApplyResult(CommandResult.Success(tx.ResultId) with { FileId = tx.FileId }, tx.Commit(), tx.Changes)
            : new ApplyResult(CommandResult.Failure(error), state, []);
    }

    /// <summary>Files (Spec 41 §2) belong to the world as a whole, so their changes are the root's.</summary>
    private string? ChangeFiles(Transaction tx, Files.FileCommand command)
    {
        if (Files.FileCommandApplier.Apply(tx.Files, command, fileLimits?.Invoke() ?? Files.WorldFileLimits.Default, out var files, out var changes, out var subject) is { } error)
            return error;
        tx.FileId = subject;
        if (!ReferenceEquals(files, tx.Files))
            tx.SetFiles(files, rootId, changes);
        return null;
    }

    private string? Create(Transaction tx, CreateObjectCommand c)
    {
        if (!registry.TryGet(c.TypeKey, out var type))
            return $"Unknown object type '{c.TypeKey}'.";
        if (!type.IsUserCreatable)
            return $"Objects of type '{type.Key}' cannot be created.";

        if (type.OnePerWorld && tx.Objects.Values.Any(o => o.TypeKey == type.Key))
            return $"There can be only one {type.DisplayName} here.";

        var id = c.Id ?? ObjectId.New();
        if (id.IsEmpty)
            return "Object ID cannot be empty.";
        if (tx.Contains(id))
            return $"An object with ID {id} already exists.";

        var parentId = c.ParentId ?? (type.IsVisual ? desktopId : rootId);
        if (!tx.TryGet(parentId, out var parent))
            return $"Parent {parentId} does not exist.";
        var parentType = registry.Get(parent.TypeKey);
        if (!parentType.Accepts(type))
            return $"A {parentType.Key} cannot contain a {type.Key}.";

        if (ValidateName(c.Name, out var name) is { } nameError)
            return nameError;

        var properties = type.Properties.ToImmutableSortedDictionary(p => p.Key, p => p.Value.DefaultValue, StringComparer.Ordinal);
        foreach (var (key, value) in c.InitialProperties ?? new Dictionary<string, WorldValue>())
        {
            if (ValidateProperty(type, key, value, out var coerced) is { } propertyError)
                return propertyError;
            properties = properties.SetItem(key, coerced);
        }

        tx.Add(new ObjectSnapshot(
            id, type.Key, name, parentId, [], properties,
            ImmutableSortedDictionary.Create<string, ObjectId>(StringComparer.Ordinal),
            ImmutableSortedDictionary.Create<string, BehaviorRecord>(StringComparer.Ordinal),
            Revision: 1)
        {
            TypeVersion = type.SchemaVersion,
            App = type.Key == TypeKeys.App
                ? AppDocument.CreateEmpty(registry, properties[PropertyKeys.WindowWidth].AsDouble(), properties[PropertyKeys.WindowHeight].AsDouble(),
                    properties[PropertyKeys.Title].AsString())
                : null,
        });
        tx.Emit(WorldChangeKind.Created, id);
        tx.Update(parentId, p => p with { Children = p.Children.Add(id) }, WorldChangeKind.ChildrenChanged);
        tx.ResultId = id;
        return null;
    }

    private string? Restore(Transaction tx, RestoreObjectsCommand c)
    {
        if (c.Objects is not { Count: > 0 } objects)
            return "There is nothing to restore.";
        var root = objects[0];
        if (root.ParentId is not { } parentId || !tx.TryGet(parentId, out var parent))
            return $"Parent {root.ParentId} does not exist.";

        var ids = new HashSet<ObjectId>();
        foreach (var obj in objects)
        {
            if (obj.Id.IsEmpty || !ids.Add(obj.Id))
                return $"Object {obj.Id} appears more than once or is empty.";
            if (tx.Contains(obj.Id))
                return $"An object with ID {obj.Id} already exists.";
            if (!registry.TryGet(obj.TypeKey, out _))
                return $"Unknown object type '{obj.TypeKey}'.";
        }
        foreach (var obj in objects)
        {
            if (obj != root && (obj.ParentId is not { } p || !ids.Contains(p)))
                return $"Object {obj.Id} is not inside the restored subtree.";
            if (obj.Children.Any(child => !ids.Contains(child)))
                return $"Object {obj.Id} has children outside the restored subtree.";
            foreach (var (name, target) in obj.References)
            {
                if (!ids.Contains(target) && !tx.Contains(target))
                    return $"Cannot restore: '{name}' of {Describe(obj)} points to {target}, which no longer exists.";
            }
        }
        var parentType = registry.Get(parent.TypeKey);
        if (!parentType.Accepts(registry.Get(root.TypeKey)))
            return $"A {parentType.Key} cannot contain a {root.TypeKey}.";

        if (objects.Select(o => registry.Get(o.TypeKey)).FirstOrDefault(t => t.OnePerWorld && tx.Objects.Values.Any(o => o.TypeKey == t.Key)) is { } second)
            return $"There can be only one {second.DisplayName} here.";

        foreach (var obj in objects)
        {
            tx.Add(obj with { Revision = obj.Revision + 1 });
            tx.Emit(WorldChangeKind.Created, obj.Id);
        }
        var index = Math.Clamp(c.Index, 0, parent.Children.Length);
        tx.Update(parentId, p => p with { Children = p.Children.Insert(index, root.Id) }, WorldChangeKind.ChildrenChanged);
        tx.ResultId = root.Id;
        return null;
    }

    private string? SetProperties(Transaction tx, ObjectId target, IReadOnlyDictionary<string, WorldValue> values, bool derived = false)
    {
        if (!tx.TryGet(target, out var obj))
            return NotFound(target);
        var type = registry.Get(obj.TypeKey);

        var properties = obj.Properties;
        var changed = new List<string>();
        foreach (var (key, value) in values)
        {
            if (ValidateProperty(type, key, value, out var coerced) is { } error)
                return error;
            if (!properties[key].Equals(coerced))
            {
                properties = properties.SetItem(key, coerced);
                changed.Add(key);
            }
        }

        if (type.NormalizeProperties is { } normalize && changed.Count > 0 &&
            !(type.NormalizeUnlessReference is { } slot && obj.References.ContainsKey(slot)))
        {
            var candidate = new Dictionary<string, WorldValue>(properties);
            if (normalize(candidate, new HashSet<string>(values.Keys)) is { } error)
                return $"'{type.DisplayName}': {error}";
            foreach (var (key, value) in candidate)
            {
                if (!type.Properties.ContainsKey(key) || ValidateProperty(type, key, value, out var coerced) is not null)
                    return $"'{type.DisplayName}': an internal rule produced an invalid '{key}'.";
                if (!properties[key].Equals(coerced))
                {
                    properties = properties.SetItem(key, coerced);
                    if (!changed.Contains(key))
                        changed.Add(key);
                }
            }
        }

        // Undocking (Spec 9 §4) keeps the object where it was shown, in the same command.
        if (changed.Contains(PropertyKeys.Dock) && properties[PropertyKeys.Dock].AsString() == DockModes.None &&
            obj.Properties[PropertyKeys.Dock].AsString() != DockModes.None &&
            !values.Keys.Any(k => k is PropertyKeys.X or PropertyKeys.Y or PropertyKeys.Width or PropertyKeys.Height) &&
            actualBounds?.Invoke(target) is { } shown)
        {
            foreach (var (key, value) in new[] { (PropertyKeys.X, shown.X), (PropertyKeys.Y, shown.Y), (PropertyKeys.Width, shown.Width), (PropertyKeys.Height, shown.Height) })
            {
                if (type.Properties.ContainsKey(key) && ValidateProperty(type, key, WorldValue.Of(Math.Round(value)), out var coerced) is null && !properties[key].Equals(coerced))
                {
                    properties = properties.SetItem(key, coerced);
                    changed.Add(key);
                }
            }
        }

        // Documents (Spec 34 §1): all of a world's documents together stay under a cap; nothing is cut when it is passed.
        if (obj.TypeKey == TypeKeys.Document && changed.Contains("content") && properties["content"].AsString().Length > obj.Properties["content"].AsString().Length)
        {
            var total = properties["content"].AsString().Length;
            foreach (var other in tx.Objects.Values.Where(o => o.TypeKey == TypeKeys.Document && o.Id != target))
                total += other.Properties["content"].AsString().Length;
            if (total > Documents.DocumentLimits.MaxWorldChars)
                return Documents.DocumentLimits.WorldTooLarge();
        }

        // Runtime-only properties (Persisted = false) change the world but not what would be saved.
        if (changed.Count > 0)
            tx.Update(target, o => o with { Properties = properties }, WorldChangeKind.PropertiesChanged, changed,
                persistent: !derived && changed.Any(k => type.Properties[k].Persisted));
        return null;
    }

    private string? Rename(Transaction tx, RenameCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (ValidateName(c.NewName, out var name) is { } error)
            return error;
        if (name != obj.Name)
        {
            RenameInBindings(tx, c.Target, obj.Name, name);
            tx.Update(c.Target, o => o with { Name = name }, WorldChangeKind.Renamed, ["name"]);
        }
        return null;
    }

    private string? Reparent(Transaction tx, ReparentCommand c)
    {
        if (c.Target == rootId || c.Target == desktopId)
            return "The world root and desktop cannot be moved.";
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (!tx.TryGet(c.NewParentId, out var newParent))
            return $"Parent {c.NewParentId} does not exist.";

        var parentType = registry.Get(newParent.TypeKey);
        var type = registry.Get(obj.TypeKey);
        if (!parentType.Accepts(type))
            return $"A {parentType.Key} cannot contain a {type.Key}.";

        // Walk up from the new parent: reaching the target means the move would create a cycle.
        for (ObjectId? cursor = c.NewParentId; cursor is { } current; cursor = tx.Get(current).ParentId)
        {
            if (current == c.Target)
                return "An object cannot be moved into itself or one of its descendants.";
        }

        var oldParentId = obj.ParentId!.Value;
        var siblings = newParent.Children.Remove(c.Target);
        var index = c.Index ?? siblings.Length;
        if (index < 0 || index > siblings.Length)
            return $"Index {index} is out of range (0-{siblings.Length}).";

        if (oldParentId == c.NewParentId)
        {
            if (newParent.Children.IndexOf(c.Target) == index)
                return null;
            tx.Update(oldParentId, p => p with { Children = siblings.Insert(index, c.Target) }, WorldChangeKind.ChildrenChanged);
            return null;
        }

        tx.Update(c.Target, o => o with { ParentId = c.NewParentId }, WorldChangeKind.Reparented, ["parent"]);
        tx.Update(oldParentId, p => p with { Children = p.Children.Remove(c.Target) }, WorldChangeKind.ChildrenChanged);
        tx.Update(c.NewParentId, p => p with { Children = siblings.Insert(index, c.Target) }, WorldChangeKind.ChildrenChanged);
        return null;
    }

    private string? Delete(Transaction tx, DeleteCommand c)
    {
        if (c.Target == rootId || c.Target == desktopId)
            return "The world root and desktop cannot be deleted.";
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (!obj.Children.IsEmpty && !c.Subtree)
            return $"Object {c.Target} has {obj.Children.Length} children; move or delete them first, or delete the subtree.";

        // Deepest first, so delete events never mention a parent before its children.
        var doomed = new List<ObjectId>();
        CollectPostOrder(tx, c.Target, doomed);
        var doomedSet = doomed.ToHashSet();

        foreach (var other in tx.Objects.Values)
        {
            if (doomedSet.Contains(other.Id))
                continue;
            foreach (var (refName, refTarget) in other.References)
            {
                if (doomedSet.Contains(refTarget))
                    return $"Cannot delete: {Describe(other)} references it through '{refName}'. Clear that reference first.";
            }
            foreach (var (key, value) in other.Properties)
            {
                if (ReferencesAny(value, doomedSet))
                    return $"Cannot delete: property '{key}' of {Describe(other)} references it. Clear that value first.";
            }
        }

        foreach (var id in doomed)
        {
            tx.Emit(WorldChangeKind.Deleted, id);
            tx.Remove(id);
        }
        tx.Update(obj.ParentId!.Value, p => p with { Children = p.Children.Remove(c.Target) }, WorldChangeKind.ChildrenChanged);
        return null;
    }

    private string? SetReference(Transaction tx, SetReferenceCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (!IsValidReferenceName(c.Name))
            return $"Reference name '{c.Name}' is invalid; use 1-{MaxReferenceNameLength} letters, digits or underscores.";

        if (c.Value is not { } value)
        {
            if (obj.References.ContainsKey(c.Name))
                tx.Update(c.Target, o => o with { References = o.References.Remove(c.Name) }, WorldChangeKind.ReferencesChanged, [c.Name]);
            return null;
        }

        if (!tx.Contains(value))
            return $"Reference target {value} does not exist.";
        if (!obj.References.TryGetValue(c.Name, out var existing) || existing != value)
            tx.Update(c.Target, o => o with { References = o.References.SetItem(c.Name, value) }, WorldChangeKind.ReferencesChanged, [c.Name]);
        return null;
    }

    private string? BindBehavior(Transaction tx, BindBehaviorCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (ValidateSlot(obj, c.Slot) is { } error)
            return error;
        if (c.Source is null)
            return "Behavior source cannot be null.";
        if (c.Source.Length > MaxBehaviorSourceLength)
            return $"Behavior source exceeds {MaxBehaviorSourceLength} characters.";

        var record = new BehaviorRecord(c.Source, c.Enabled);
        if (!obj.Behaviors.TryGetValue(c.Slot, out var existing) || existing != record)
            tx.Update(c.Target, o => o with { Behaviors = o.Behaviors.SetItem(c.Slot, record) }, WorldChangeKind.BehaviorsChanged, [c.Slot]);
        return null;
    }

    private string? UnbindBehavior(Transaction tx, UnbindBehaviorCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (ValidateSlot(obj, c.Slot) is { } error)
            return error;
        if (obj.Behaviors.ContainsKey(c.Slot))
            tx.Update(c.Target, o => o with { Behaviors = o.Behaviors.Remove(c.Slot) }, WorldChangeKind.BehaviorsChanged, [c.Slot]);
        return null;
    }

    private string? SetBehaviorEnabled(Transaction tx, SetBehaviorEnabledCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (!obj.Behaviors.TryGetValue(c.Slot, out var existing))
            return $"{Describe(obj)} has no behavior bound to '{c.Slot}'.";
        if (existing.Enabled != c.Enabled)
            tx.Update(c.Target, o => o with { Behaviors = o.Behaviors.SetItem(c.Slot, existing with { Enabled = c.Enabled }) }, WorldChangeKind.BehaviorsChanged, [c.Slot]);
        return null;
    }

    private string? SetAppDocument(Transaction tx, SetAppDocumentCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        if (obj.TypeKey != TypeKeys.App)
            return $"{Describe(obj)} is not an app.";
        if (c.Document is null)
            return "The app document is missing.";
        if (c.Document.Validate(registry) is { Count: > 0 } errors)
            return $"The app document is not valid: {string.Join(" ", errors.Take(3))}";
        tx.Update(c.Target, o => o with { App = c.Document }, WorldChangeKind.AppDocumentChanged);
        return null;
    }

    private string? SetCodeFiles(Transaction tx, SetCodeFilesCommand c)
    {
        if (c.Files is null)
            return "The code files are missing.";
        if (CodeFile.Validate(c.Files) is { } error)
            return error;
        if (!tx.Get(rootId).Code.SequenceEqual(c.Files))
            tx.Update(rootId, o => o with { Code = [.. c.Files] }, WorldChangeKind.CodeChanged);
        return null;
    }

    private string? SetBinding(Transaction tx, SetBindingCommand c)
    {
        if (!tx.TryGet(c.Target, out var obj))
            return NotFound(c.Target);
        var type = registry.Get(obj.TypeKey);
        if (c.Text is null)
        {
            if (obj.Bindings.ContainsKey(c.Key))
                tx.Update(c.Target, o => o with { Bindings = o.Bindings.Remove(c.Key) }, WorldChangeKind.BindingsChanged, [c.Key]);
            return null;
        }

        var dot = c.Key.IndexOf('.');
        var property = dot < 0 ? c.Key : c.Key[..dot];
        if (!type.Properties.TryGetValue(property, out var definition))
            return $"Type '{type.Key}' has no property '{property}'.";
        if (!definition.Persisted)
            return $"'{property}' is a status of the object and can't be bound.";
        if (dot >= 0 && (definition.Kind != ValueKind.Map || dot == c.Key.Length - 1 || c.Key.Length - dot - 1 > ValueLimits.MaxMapKeyLength))
            return $"'{c.Key}' isn't a property or an entry of a map property.";
        if (obj.Bindings.Keys.FirstOrDefault(k => k != c.Key && (k == property || (dot < 0 && k.StartsWith(property + ".", StringComparison.Ordinal)))) is { } other)
            return $"'{other}' is already bound; remove that binding first.";
        if (BindingTemplate.Parse(c.Text, out var error) is not { } template)
            return error;
        if (FindCycle(tx, obj, c.Key, template) is { } cycle)
            return cycle;

        var record = new BindingRecord(c.Text, c.Enabled);
        if (!obj.Bindings.TryGetValue(c.Key, out var existing) || existing != record)
            tx.Update(c.Target, o => o with { Bindings = o.Bindings.SetItem(c.Key, record) }, WorldChangeKind.BindingsChanged, [c.Key]);
        return null;
    }

    /// <summary>Follows what the new binding reads through other bindings, looking for its own target.</summary>
    private string? FindCycle(Transaction tx, ObjectSnapshot target, string key, BindingTemplate template)
    {
        var byName = tx.Objects.Values.Where(o => o.Name is not null).ToLookup(o => o.Name!, StringComparer.Ordinal);
        var targetPath = key.Split('.');
        var visited = new HashSet<(ObjectId, string)>();
        var pending = new Stack<BindingReference>(template.References);
        while (pending.TryPop(out var reference))
        {
            foreach (var source in byName[reference.Name])
            {
                // A data source's columns come from whatever its own bound settings make it fetch.
                var whole = reference.Path.Count == 0 ||
                    (registry.Get(source.TypeKey) is { } type && type.Capabilities.Contains(BuiltInTypes.DataSourceCapability) &&
                     !type.Properties.ContainsKey(reference.Path[0]));
                bool Reads(string bound) => whole || bound.Split('.').Zip(reference.Path).All(p => p.First == p.Second);

                if (source.Id == target.Id && (whole || targetPath.Zip(reference.Path).All(p => p.First == p.Second)))
                    return $"That would make a cycle: '{key}' would depend on itself through {reference.Name}.";
                foreach (var (bound, record) in source.Bindings)
                {
                    if (source.Id == target.Id && bound == key)
                        continue;
                    if (Reads(bound) && visited.Add((source.Id, bound)) && BindingTemplate.Parse(record.Text, out _) is { } next)
                    {
                        foreach (var r in next.References)
                            pending.Push(r);
                    }
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Bindings name objects, so renaming one rewrites them. Only when the old name meant exactly this
    /// object, and the new one can be written in a binding.
    /// </summary>
    private static void RenameInBindings(Transaction tx, ObjectId target, string? oldName, string? newName)
    {
        if (!BindingTemplate.CanName(oldName) || !BindingTemplate.CanName(newName) ||
            tx.Objects.Values.Any(o => o.Id != target && o.Name == oldName))
            return;
        foreach (var obj in tx.Objects.Values.Where(o => !o.Bindings.IsEmpty).ToList())
        {
            var bindings = obj.Bindings;
            var changed = new List<string>();
            foreach (var (key, record) in obj.Bindings)
            {
                if (BindingTemplate.Parse(record.Text, out _) is not { } template)
                    continue;
                var text = template.Rename(oldName!, newName!);
                if (text == record.Text)
                    continue;
                bindings = bindings.SetItem(key, record with { Text = text });
                changed.Add(key);
            }
            if (changed.Count > 0)
                tx.Update(obj.Id, o => o with { Bindings = bindings }, WorldChangeKind.BindingsChanged, changed);
        }
    }

    private string? ValidateSlot(ObjectSnapshot obj, string slot) =>
        registry.Get(obj.TypeKey).HasSlot(slot) ? null : $"Type '{obj.TypeKey}' has no behavior slot '{slot}'.";

    private static string? ValidateProperty(ObjectTypeDefinition type, string key, WorldValue? value, out WorldValue coerced)
    {
        coerced = WorldValue.Null;
        if (!type.Properties.TryGetValue(key, out var definition))
            return $"Type '{type.Key}' has no property '{key}'.";
        if (value is null)
            return $"Value for '{key}' cannot be a CLR null; use WorldValue.Null.";
        if (definition.Validate(value, out coerced) is { } error)
            return $"Invalid value for '{key}': {error}";
        // Here and not where a world is read: a world that has one all the same must still open.
        return definition.Persisted && Mounts.MountReference.IsIn(value)
            ? $"'{key}' is saved with the world, and a file of a mounted folder isn't part of it. Keep the reference in App.Store or State, or copy the file into the world." : null;
    }

    private static string? ValidateName(string? raw, out string? name)
    {
        name = string.IsNullOrWhiteSpace(raw) ? null : raw.Trim();
        return name is { Length: > MaxNameLength } ? $"Names must be at most {MaxNameLength} characters." : null;
    }

    private static bool IsValidReferenceName(string? name) =>
        !string.IsNullOrEmpty(name) && name.Length <= MaxReferenceNameLength &&
        name.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '_');

    private static void CollectPostOrder(Transaction tx, ObjectId id, List<ObjectId> into)
    {
        foreach (var child in tx.Get(id).Children)
            CollectPostOrder(tx, child, into);
        into.Add(id);
    }

    private static bool ReferencesAny(WorldValue value, HashSet<ObjectId> targets) => value switch
    {
        ReferenceValue r => targets.Contains(r.Target),
        ListValue l => l.Items.Any(i => ReferencesAny(i, targets)),
        MapValue m => m.Entries.Values.Any(v => ReferencesAny(v, targets)),
        _ => false,
    };

    private static string NotFound(ObjectId id) => $"Object {id} does not exist.";

    private static string Describe(ObjectSnapshot obj) =>
        obj.Name is null ? $"{obj.TypeKey} {obj.Id}" : $"{obj.TypeKey} '{obj.Name}' ({obj.Id})";

    /// <summary>Accumulates changes against a builder; bumps each touched object's revision once.</summary>
    private sealed class Transaction(WorldState state)
    {
        private readonly ImmutableDictionary<ObjectId, ObjectSnapshot>.Builder _objects = state.Objects.ToBuilder();
        private readonly HashSet<ObjectId> _touched = [];
        private readonly ImmutableArray<WorldChange>.Builder _changes = ImmutableArray.CreateBuilder<WorldChange>();
        private readonly long _revision = state.Revision + 1;
        private bool _persistent;

        public ObjectId? ResultId { get; set; }

        /// <summary>The file or folder the command was about.</summary>
        public Files.FileId? FileId { get; set; }

        public Files.FileTree Files { get; private set; } = state.Files;

        public IReadOnlyCollection<ObjectId> Touched => _touched;

        /// <summary>Changes an object without saying so, for what belongs to a change that was reported already.</summary>
        public void Amend(ObjectSnapshot obj) => _objects[obj.Id] = obj;

        public void SetFiles(Files.FileTree files, ObjectId rootId, IReadOnlyList<Files.FileChange> changes, bool persistent = true)
        {
            _persistent |= persistent;
            Files = files;
            _changes.Add(new WorldChange(WorldChangeKind.FilesChanged, rootId, [], _objects[rootId].Revision, _revision) { Files = [.. changes] });
        }

        public IReadOnlyDictionary<ObjectId, ObjectSnapshot> Objects => _objects;

        public ImmutableArray<WorldChange> Changes => _changes.ToImmutable();

        public bool Contains(ObjectId id) => _objects.ContainsKey(id);

        public bool TryGet(ObjectId id, out ObjectSnapshot obj) => _objects.TryGetValue(id, out obj!);

        public ObjectSnapshot Get(ObjectId id) => _objects[id];

        public void Add(ObjectSnapshot obj)
        {
            _persistent = true;
            _objects.Add(obj.Id, obj);
            _touched.Add(obj.Id);
        }

        public void Remove(ObjectId id)
        {
            _persistent = true;
            _objects.Remove(id);
        }

        public void Update(ObjectId id, Func<ObjectSnapshot, ObjectSnapshot> change, WorldChangeKind kind, IEnumerable<string>? keys = null, bool persistent = true)
        {
            _persistent |= persistent;
            var current = _objects[id];
            var updated = change(current);
            if (_touched.Add(id))
                updated = updated with { Revision = current.Revision + 1 };
            _objects[id] = updated;
            Emit(kind, id, keys);
        }

        public void Emit(WorldChangeKind kind, ObjectId id, IEnumerable<string>? keys = null)
        {
            var revision = _objects.TryGetValue(id, out var obj) ? obj.Revision : 0;
            _changes.Add(new WorldChange(kind, id, [.. keys ?? []], revision, _revision));
        }

        /// <summary>A command that changed nothing keeps the original state and world revision.</summary>
        public WorldState Commit() =>
            _changes.Count == 0 ? state
            : new WorldState(_objects.ToImmutable(), _revision, _persistent ? _revision : state.PersistentRevision) { Files = Files };
    }
}
