using System.Collections.Immutable;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>The system clipboard as text; the window supplies Avalonia's, tests an in-memory one.</summary>
public interface IClipboardText
{
    Task<string?> GetTextAsync();
    Task SetTextAsync(string text);
}

public sealed class MemoryClipboard : IClipboardText
{
    public string? Text { get; set; }
    public Task<string?> GetTextAsync() => Task.FromResult(Text);
    public Task SetTextAsync(string text)
    {
        Text = text;
        return Task.CompletedTask;
    }
}

/// <summary>
/// Copy, cut, paste, duplicate and nudge on the selected object (spec 1 §7.3). Every change goes
/// through <see cref="ShellViewModel.Run"/>, so each operation is one undo step.
/// </summary>
public sealed class EditOperations(ShellViewModel shell, Func<IClipboardText?> clipboard)
{
    /// <summary>How far each repeated paste of the same fragment shifts, so copies don't stack exactly.</summary>
    public const double PasteOffset = 16;

    private string? _lastPasted;
    private int _pasteCount;

    private ObjectSnapshot? Selected =>
        shell.SelectedSnapshot is { } s && s.Id != shell.World.RootId && s.Id != shell.World.DesktopId ? s : null;

    public bool CanCopy => Selected is not null;

    public async Task<bool> CopyAsync()
    {
        if (Selected is not { } selected || ClipboardFragment.Capture(shell.World.CaptureSnapshot(), selected.Id) is not { } fragment
            || clipboard() is not { } board)
            return false;
        await board.SetTextAsync(fragment.Serialize(shell.World.Types));
        _lastPasted = null;
        shell.ShowStatus($"Copied {Describe(selected)}.");
        return true;
    }

    public async Task<bool> CutAsync()
    {
        if (Selected is not { } selected || !await CopyAsync())
            return false;
        // Deleting can be refused (something still references it); then the copy stands, nothing is cut.
        using (shell.History.BeginGroup($"Cut {Describe(selected)}"))
            return shell.Run(new DeleteCommand(selected.Id, Subtree: true)).Succeeded;
    }

    public async Task<bool> PasteAsync()
    {
        if (clipboard() is not { } board || await board.GetTextAsync() is not { } text)
            return false;
        var fragment = ClipboardFragment.TryParse(text, () => shell.World.Types);
        if (fragment is null)
        {
            shell.ShowStatus("The clipboard holds no ObjectWorld objects.", isError: true);
            return false;
        }
        _pasteCount = text == _lastPasted ? _pasteCount + 1 : 1;
        _lastPasted = text;
        return Paste(fragment, _pasteCount) is not null;
    }

    /// <summary>Copy and paste in one step, without touching the clipboard.</summary>
    public ObjectId? Duplicate()
    {
        if (Selected is not { } selected || ClipboardFragment.Capture(shell.World.CaptureSnapshot(), selected.Id) is not { } fragment)
            return null;
        // Into the same container as the original, one offset along.
        using (shell.History.BeginGroup($"Duplicate {Describe(selected)}"))
            return Paste(fragment, 1, selected.ParentId);
    }

    /// <summary>Moves the selected visual object by whole pixels, e.g. from the arrow keys.</summary>
    public bool Nudge(double dx, double dy)
    {
        if (Selected is not { } selected || !shell.World.Types.Get(selected.TypeKey).IsVisual || !selected.Properties.ContainsKey(PropertyKeys.X))
            return false;
        return shell.Run(new SetPropertiesCommand(selected.Id, new Dictionary<string, WorldValue>
        {
            [PropertyKeys.X] = WorldValue.Of(Math.Max(0, selected.GetProperty(PropertyKeys.X).AsDouble() + dx)),
            [PropertyKeys.Y] = WorldValue.Of(Math.Max(0, selected.GetProperty(PropertyKeys.Y).AsDouble() + dy)),
        })).Succeeded;
    }

    /// <summary>
    /// Adds the fragment with new IDs. Visual objects go into <paramref name="parent"/>, else the selected
    /// panel, else the desktop; nonvisual ones under the world root. References inside the fragment
    /// follow the copies; references outside it are kept when the target exists here. Behaviors from
    /// another world arrive disabled, so pasted code never runs without a look.
    /// </summary>
    public ObjectId? Paste(ClipboardFragment fragment, int offsetSteps, ObjectId? parent = null)
    {
        var world = shell.World;
        var source = fragment.World;
        if (!source.Objects.TryGetValue(fragment.Root, out var top))
            return null;
        if (!world.Types.TryGet(top.TypeKey, out var topType))
        {
            shell.ShowStatus($"Cannot paste: this world has no '{top.TypeKey}' type (is its extension installed?).", isError: true);
            return null;
        }

        if (shell.IsEditingApp && source.Objects.Values.Any(o => o.TypeKey == TypeKeys.App))
        {
            shell.ShowStatus("Cannot paste: an app can't contain another app.", isError: true);
            return null;
        }

        var newIds = new Dictionary<ObjectId, ObjectId>();
        void Map(ObjectId id)
        {
            newIds[id] = ObjectId.New();
            foreach (var child in source.Objects[id].Children)
                Map(child);
        }
        Map(fragment.Root);

        ObjectId targetParent;
        if (!topType.IsVisual)
            targetParent = world.RootId;
        else if (parent is { } p && world.TryGetSnapshot(p) is { } given && world.Types.Get(given.TypeKey).Accepts(topType))
            targetParent = p;
        else if (shell.SelectedSnapshot is { } sel && sel.Id != fragment.Root && world.Types.Get(sel.TypeKey).Accepts(topType)
            && shell.IsDropContainer(sel))
            targetParent = sel.Id;
        else
            targetParent = world.DesktopId;

        var foreign = fragment.SourceWorld != world.WorldId;
        var external = fragment.ExternalReferences.Where(r => world.Contains(r.Target)).ToLookup(r => r.Source);
        var objects = new List<ObjectSnapshot>();
        foreach (var (oldId, newId) in newIds)
        {
            var obj = source.Objects[oldId];
            var references = obj.References.ToImmutableSortedDictionary(r => r.Key, r => newIds.GetValueOrDefault(r.Value, r.Value), StringComparer.Ordinal);
            foreach (var (_, name, target) in external[oldId])
                references = references.SetItem(name, target);
            var properties = obj.Properties;
            if (oldId == fragment.Root && topType.IsVisual && properties.ContainsKey(PropertyKeys.X))
            {
                properties = properties
                    .SetItem(PropertyKeys.X, WorldValue.Of(properties[PropertyKeys.X].AsDouble() + PasteOffset * offsetSteps))
                    .SetItem(PropertyKeys.Y, WorldValue.Of(properties[PropertyKeys.Y].AsDouble() + PasteOffset * offsetSteps));
                // Pasted into Tabs: onto the page being shown.
                if (properties.ContainsKey(PropertyKeys.Tab) && world.TryGetSnapshot(targetParent) is { TypeKey: TypeKeys.Tabs } tabs)
                    properties = properties.SetItem(PropertyKeys.Tab, tabs.GetProperty(PropertyKeys.SelectedIndex));
            }
            objects.Add(obj with
            {
                Id = newId,
                ParentId = oldId == fragment.Root ? targetParent : newIds[obj.ParentId!.Value],
                Children = [.. obj.Children.Select(c => newIds[c])],
                References = references,
                Properties = properties,
                Behaviors = foreign
                    ? obj.Behaviors.ToImmutableSortedDictionary(b => b.Key, b => b.Value with { Enabled = false }, StringComparer.Ordinal)
                    : obj.Behaviors,
                App = foreign ? obj.App?.WithBehaviorsDisabled() : obj.App,
                Revision = 0,
            });
        }

        var index = world.GetSnapshot(targetParent).Children.Length;
        var result = shell.Run(new RestoreObjectsCommand(objects, index));
        if (!result.Succeeded)
            return null;
        var pasted = newIds[fragment.Root];
        shell.SelectedId = pasted;
        if (foreign && objects.Any(o => !o.Behaviors.IsEmpty || o.App?.HasBehaviors == true))
            shell.ShowStatus("Pasted from another world: its behaviors are disabled until you enable them in the inspector.");
        return pasted;
    }

    private string Describe(ObjectSnapshot obj) =>
        obj.Name ?? (shell.World.Types.TryGet(obj.TypeKey, out var type) ? type.DisplayName.ToLowerInvariant() : obj.TypeKey);
}
