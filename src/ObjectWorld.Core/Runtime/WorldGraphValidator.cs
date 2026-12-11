using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Core.Runtime;

/// <summary>
/// Checks every invariant the runtime relies on, for a graph that did not come from commands
/// (i.e. one loaded from disk). A graph that passes can be restored without further checks.
/// </summary>
public static class WorldGraphValidator
{
    private const int MaxErrors = 50;

    public static IReadOnlyList<string> Validate(WorldSnapshot snapshot, TypeRegistry registry)
    {
        var errors = new List<string>();
        void Error(string message)
        {
            if (errors.Count < MaxErrors)
                errors.Add(message);
        }

        var objects = snapshot.Objects;
        if (!objects.TryGetValue(snapshot.RootId, out var root) || root.TypeKey != TypeKeys.World || root.ParentId is not null)
            Error($"Root {snapshot.RootId} is missing, is not a world, or has a parent.");
        if (!objects.TryGetValue(snapshot.DesktopId, out var desktop) || desktop.TypeKey != TypeKeys.Desktop || desktop.ParentId != snapshot.RootId)
            Error($"Desktop {snapshot.DesktopId} is missing, is not a desktop, or is not a child of the root.");
        if (errors.Count > 0)
            return errors;

        foreach (var (id, obj) in objects)
        {
            var label = $"Object {id} ({obj.TypeKey})";
            if (id.IsEmpty || obj.Id != id)
                Error($"{label} has an inconsistent or empty ID.");
            if (!registry.TryGet(obj.TypeKey, out var type))
            {
                Error($"{label} has unregistered type '{obj.TypeKey}'.");
                continue;
            }
            if (obj.Name is { Length: > CommandApplier.MaxNameLength })
                Error($"{label} has a name longer than {CommandApplier.MaxNameLength} characters.");
            if (obj.Revision < 1)
                Error($"{label} has invalid revision {obj.Revision}.");

            // Containment: parent link, child lists and type rules.
            if (obj.ParentId is { } parentId)
            {
                if (!objects.TryGetValue(parentId, out var parent))
                    Error($"{label} has missing parent {parentId}.");
                else
                {
                    if (parent.Children.Count(c => c == id) != 1)
                        Error($"{label} is not listed exactly once among its parent's children.");
                    if (registry.TryGet(parent.TypeKey, out var parentType) &&
                        !type.IsPlaceholder && !parentType.IsPlaceholder &&
                        id != snapshot.DesktopId && !parentType.Accepts(type))
                        Error($"{label} cannot be contained by a {parent.TypeKey}.");
                }
            }
            else if (id != snapshot.RootId)
                Error($"{label} has no parent; only the world root may.");

            if (obj.Children.Distinct().Count() != obj.Children.Length)
                Error($"{label} lists a child more than once.");
            foreach (var child in obj.Children)
            {
                if (!objects.TryGetValue(child, out var c) || c.ParentId != id)
                    Error($"{label} lists child {child}, which is missing or names a different parent.");
            }

            // Values and references.
            foreach (var (refName, target) in obj.References)
            {
                if (!objects.ContainsKey(target))
                    Error($"{label} reference '{refName}' targets missing object {target}.");
            }
            foreach (var (key, value) in obj.Properties)
            {
                if (FindMissingReference(value, objects) is { } missing)
                    Error($"{label} property '{key}' references missing object {missing}.");
                if (type.Properties.TryGetValue(key, out var definition) && definition.Validate(value, out _) is { } invalid)
                    Error($"{label} property '{key}' is invalid: {invalid}");
            }
            // Shared code (Spec 13) lives on the world root.
            if (!obj.Code.IsEmpty)
            {
                if (id != snapshot.RootId)
                    Error($"{label} has code files but is not the world root.");
                if (CodeFile.Validate(obj.Code) is { } codeProblem)
                    Error(codeProblem);
            }

            // Apps (Spec 12): each holds a valid app document of its own; nothing else holds one.
            if (obj.App is { } app)
            {
                if (obj.TypeKey != TypeKeys.App)
                    Error($"{label} has an app document but is not an app.");
                foreach (var problem in app.Validate(registry).Take(5))
                    Error($"{label} app document: {problem}");
            }
            else if (obj.TypeKey == TypeKeys.App)
                Error($"{label} has no app document.");

            if (!type.IsPlaceholder)
            {
                foreach (var key in type.Properties.Keys.Where(k => !obj.Properties.ContainsKey(k)))
                    Error($"{label} is missing property '{key}'.");
                foreach (var slot in obj.Behaviors.Keys.Where(s => !type.HasSlot(s)))
                    Error($"{label} has a behavior for undeclared slot '{slot}'.");
            }
        }

        // Every object must hang off the root, which also rules out containment cycles.
        var reachable = new HashSet<ObjectId>();
        var stack = new Stack<ObjectId>([snapshot.RootId]);
        while (stack.TryPop(out var current))
        {
            if (!reachable.Add(current) || !objects.TryGetValue(current, out var obj))
                continue;
            foreach (var child in obj.Children)
                stack.Push(child);
        }
        if (reachable.Count != objects.Count)
            Error($"{objects.Count - reachable.Count} objects are not reachable from the root (orphaned or in a containment cycle).");

        return errors;
    }

    private static ObjectId? FindMissingReference(WorldValue value, IReadOnlyDictionary<ObjectId, ObjectSnapshot> objects) => value switch
    {
        ReferenceValue r => objects.ContainsKey(r.Target) ? null : r.Target,
        ListValue l => l.Items.Select(i => FindMissingReference(i, objects)).FirstOrDefault(m => m is not null),
        MapValue m => m.Entries.Values.Select(v => FindMissingReference(v, objects)).FirstOrDefault(x => x is not null),
        _ => null,
    };
}

/// <summary>A graph failed validation and was not restored.</summary>
public sealed class InvalidWorldException(IReadOnlyList<string> errors)
    : WorldException($"The world is invalid:\n- {string.Join("\n- ", errors)}")
{
    public IReadOnlyList<string> Errors { get; } = errors;
}
