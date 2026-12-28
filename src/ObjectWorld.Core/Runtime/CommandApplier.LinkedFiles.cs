using ObjectWorld.Core.Files;

namespace ObjectWorld.Core.Runtime;

/// <summary>Objects that are links to files (Spec 41 §10): within each command, what changed on one side changes on the other.</summary>
internal sealed partial class CommandApplier
{
    private readonly InMemoryContentStore _ownContents = new();

    private LinkedFiles Linked() =>
        new(registry, contents?.Invoke() ?? _ownContents, fileLimits?.Invoke() ?? WorldFileLimits.Default, now?.Invoke() ?? TimeProvider.System.GetUtcNow());

    private LinkedFileDefinition? LinkOf(ObjectSnapshot obj) => registry.TryGet(obj.TypeKey, out var type) ? type.LinkedFile : null;

    private string? SyncLinkedFiles(Transaction tx, WorldState before, bool persistent)
    {
        LinkedFiles? linked = null;
        foreach (var id in tx.Touched.ToList())
        {
            if (!tx.TryGet(id, out var obj) || LinkOf(obj) is not { } link)
                continue;
            linked ??= Linked();
            var old = before.Objects.GetValueOrDefault(id);
            var changed = link.Keys.Where(k => old is null
                ? k != link.ReadOnlyKey && obj.LoadedFile is null && !obj.Properties[k].Equals(registry.Get(obj.TypeKey).Properties[k].DefaultValue)
                : !old.Properties[k].Equals(obj.Properties[k])).ToList();
            var relinked = old is null || !old.Properties[LinkedFileDefinition.FileProperty].Equals(obj.Properties[LinkedFileDefinition.FileProperty]);
            var files = tx.Files;
            var changes = new List<FileChange>();
            if (LinkedFileDefinition.Reference(obj) is not { } reference)
            {
                if (!relinked && changed.Count == 0)
                    continue;
                if (linked.Create(ref files, ref obj, changes) is { } error)
                    return error;
                if (old is null)
                    tx.Amend(obj);
                else
                    tx.Update(id, _ => obj with { Revision = tx.Get(id).Revision }, WorldChangeKind.PropertiesChanged, [LinkedFileDefinition.FileProperty]);
            }
            else if (reference.OfWorld)
                return $"{Describe(obj)} in an app uses one of the app's own files, not one of the world's.";
            else if (relinked)
            {
                if (changed.Count > 0)
                    return $"Choose the file of {Describe(obj)} and change its contents in two steps.";
                if (!LinkedFiles.IsCurrent(files, obj))
                    Load(tx, linked, obj, report: old is not null);
            }
            else if (changed.Count > 0)
            {
                if (linked.Save(ref files, ref obj, changed, changes) is { } error)
                    return error;
                tx.Amend(obj);
            }
            if (!ReferenceEquals(files, tx.Files))
                tx.SetFiles(files, rootId, changes, persistent);
        }

        if (ReferenceEquals(tx.Files, before.Files))
            return null;
        foreach (var obj in tx.Objects.Values.Where(o => LinkOf(o) is not null && LinkedFileDefinition.IsLinked(o) && !LinkedFiles.IsCurrent(tx.Files, o)).ToList())
            Load(tx, linked ??= Linked(), obj, report: true);
        return null;
    }

    private static void Load(Transaction tx, LinkedFiles linked, ObjectSnapshot obj, bool report)
    {
        var loaded = linked.Load(tx.Files, obj);
        var keys = loaded.Properties.Where(p => !p.Value.Equals(obj.Properties[p.Key])).Select(p => p.Key).ToList();
        if (report && keys.Count > 0)
            tx.Update(obj.Id, o => loaded with { Revision = o.Revision }, WorldChangeKind.PropertiesChanged, keys, persistent: false);
        else
            tx.Amend(loaded);
    }

    /// <summary>
    /// For another content store: reads every linked object whose file isn't the one it shows, e.g. all of them in a world that was just opened,
    /// and every one that couldn't be read before.
    /// </summary>
    public WorldState LoadLinkedFiles(WorldState state)
    {
        var objects = state.Objects;
        LinkedFiles? linked = null;
        foreach (var obj in state.Objects.Values)
        {
            if (LinkOf(obj) is not null && LinkedFileDefinition.IsLinked(obj) &&
                (!LinkedFiles.IsCurrent(state.Files, obj) || obj.Properties[LinkedFileDefinition.StatusProperty].AsString().Length > 0))
                objects = objects.SetItem(obj.Id, (linked ??= Linked()).Load(state.Files, obj));
        }
        return ReferenceEquals(objects, state.Objects) ? state : state with { Objects = objects };
    }
}
