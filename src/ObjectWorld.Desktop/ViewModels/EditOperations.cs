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
        if (Selected is not { } selected || ClipboardFragment.Capture(shell.World.CaptureSnapshot(), selected.Id, shell.World.Types) is not { } fragment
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
        if (Selected is not { } selected || ClipboardFragment.Capture(shell.World.CaptureSnapshot(), selected.Id, shell.World.Types) is not { } fragment)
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
        var objects = SubtreeCopy.Build(world, source, fragment.Root, targetParent, new SubtreeCopyOptions
        {
            Foreign = foreign,
            Offset = PasteOffset * offsetSteps,
            ExternalReferences = fragment.ExternalReferences,
        });
        var pastedRoot = objects[0].Id;
        if (foreign && !BringAppFiles(fragment.SourceWorld, objects))
        {
            shell.ShowStatus("Cannot paste: the app has files, and the world they are in is no longer in the library.", isError: true);
            return null;
        }

        var index = world.GetSnapshot(targetParent).Children.Length;
        var result = shell.Run(new RestoreObjectsCommand(objects, index));
        if (!result.Succeeded)
            return null;
        var pasted = pastedRoot;
        shell.SelectedId = pasted;
        if (foreign && objects.Any(o => o.CodeCount > 0 || o.App?.HasBehaviors == true))
            shell.ShowStatus("Pasted from another world: its behaviors are disabled until you enable them in the inspector.");
        return pasted;
    }

    /// <summary>A copied app names its own files; their contents come from the world it was copied from.</summary>
    private bool BringAppFiles(Guid from, IReadOnlyList<ObjectSnapshot> objects)
    {
        var contents = shell.World.Contents;
        var missing = objects.Where(o => o.App is not null).SelectMany(o => o.App!.World.Files.Contents).Where(c => !contents.Exists(c.Hash)).Distinct().ToList();
        if (missing.Count == 0)
            return true;
        if (shell.ContentsOf?.Invoke(from) is not { } source)
            return false;
        try
        {
            foreach (var content in missing)
            {
                using var stream = source.Open(content);
                contents.Add(stream);
            }
            return true;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private string Describe(ObjectSnapshot obj) =>
        obj.Name ?? (shell.World.Types.TryGet(obj.TypeKey, out var type) ? type.DisplayName.ToLowerInvariant() : obj.TypeKey);
}
