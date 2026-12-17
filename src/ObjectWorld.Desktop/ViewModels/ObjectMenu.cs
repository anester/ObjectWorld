using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One line of an object menu: a command, a separator, or a submenu.</summary>
public sealed record MenuEntry(string Header, Func<Task>? Run = null, bool Enabled = true, IReadOnlyList<MenuEntry>? Children = null)
{
    public static MenuEntry Separator { get; } = new("-");

    public bool IsSeparator => Header == "-";
}

/// <summary>
/// The right-click menu of an object (Spec 30): what it does, then what every object has. One list, shown by
/// the canvas, and by the Explorer. Actions do what the same input does in interact mode: they run the
/// same commands and raise the same events, and they work in design mode.
/// </summary>
public sealed class ObjectMenu(
    ShellViewModel shell,
    EditOperations? edits,
    IDialogService? dialogs,
    Func<IClipboardText?>? clipboard,
    Func<ObjectId, Task<bool>>? closeWindow = null)
{
    /// <summary>The menu for an object: Do, then Object, with separators between the parts that are there.</summary>
    public IReadOnlyList<MenuEntry> For(ObjectId id)
    {
        if (!shell.World.Contains(id))
            return [];
        var snapshot = shell.World.GetSnapshot(id);
        var entries = new List<MenuEntry>();
        var actions = Actions(snapshot);
        if (actions.Count > 0)
        {
            entries.AddRange(actions);
            entries.Add(MenuEntry.Separator);
        }
        entries.AddRange(Common(snapshot));
        return entries;
    }

    /// <summary>The object's menu with "Add here" when it can hold other objects, for a right-click at a point inside it.</summary>
    public IReadOnlyList<MenuEntry> For(ObjectId id, (double X, double Y)? at)
    {
        var entries = new List<MenuEntry>(For(id));
        if (entries.Count > 0 && shell.IsDropContainer(shell.World.GetSnapshot(id)))
        {
            entries.InsertRange(entries.Count - 2, [MenuEntry.Separator, AddHere(id, at)]); // above the separator before Copy name
        }
        return entries;
    }

    /// <summary>
    /// The menu of empty desktop (Spec 33 §2): Paste, and Add here with the creatable types by category.
    /// </summary>
    /// <param name="at">Where new objects land, on the desktop.</param>
    public IReadOnlyList<MenuEntry> ForCanvas((double X, double Y)? at) =>
    [
        new("Paste", async () => { shell.SelectedId = null; if (edits is not null) await edits.PasteAsync(); }, edits is not null),
        AddHere(null, at),
    ];

    /// <summary>"Add here": every creatable type, by category, created at a point in a container (the desktop when null).</summary>
    public MenuEntry AddHere(ObjectId? container, (double X, double Y)? at)
    {
        var groups = shell.PaletteTypes
            .Where(t => container is null || t.IsVisual) // nonvisual objects live under the world root, not in a panel
            .GroupBy(RibbonGroups.For)
            .OrderBy(g => RibbonGroups.Order(g.Key))
            .Select(g => new MenuEntry(g.Key, Children: [.. g.OrderBy(t => t.DisplayName, StringComparer.OrdinalIgnoreCase)
                .Select(t => new MenuEntry(t.DisplayName, () => Do(() => shell.CreateFromPalette(t.Key, t.IsVisual ? at : null, container))))]))
            .ToList();
        return new("Add here", Children: groups);
    }

    private List<MenuEntry> Actions(ObjectSnapshot s)
    {
        var id = s.Id;
        var list = new List<MenuEntry>();
        switch (s.TypeKey)
        {
            case TypeKeys.Button:
                list.Add(new("Click", () => Do(() => shell.RaiseObjectEvent(id, SlotNames.Click))));
                break;
            case TypeKeys.CheckBox:
                var on = s.GetProperty(PropertyKeys.Checked).AsBool();
                list.Add(new("Check", () => Set(id, PropertyKeys.Checked, WorldValue.Of(true), SlotNames.Changed), !on));
                list.Add(new("Uncheck", () => Set(id, PropertyKeys.Checked, WorldValue.Of(false), SlotNames.Changed), on));
                list.Add(new("Toggle", () => Set(id, PropertyKeys.Checked, WorldValue.Of(!on), SlotNames.Changed)));
                break;
            case TypeKeys.TextBox or TypeKeys.Note:
                var text = s.GetProperty(PropertyKeys.Text).AsString();
                list.Add(new("Set text…", () => SetTextAsync(s)));
                list.Add(new("Clear", () => Set(id, PropertyKeys.Text, WorldValue.Of(""), SlotNames.Changed), text.Length > 0));
                list.Add(new("Copy text", () => CopyAsync(text), text.Length > 0));
                break;
            case TypeKeys.Slider or TypeKeys.NumberBox:
                list.Add(new("Set value…", () => SetValueAsync(s)));
                break;
            case TypeKeys.Window:
                list.AddRange(WindowEntries(s));
                break;
        }
        return list;
    }

    /// <summary>Restore, Minimize, Maximize and Close of a window (Spec 30 §2), as its flags allow.</summary>
    public IReadOnlyList<MenuEntry> WindowEntries(ObjectSnapshot s)
    {
        var id = s.Id;
        var state = s.GetProperty(PropertyKeys.WindowState).AsString();
        bool Can(string key) => s.GetProperty(key).AsBool();
        var docked = s.GetProperty(PropertyKeys.Dock).AsString() != DockModes.None;
        var list = new List<MenuEntry>();
        if (state != WindowStates.Normal)
            list.Add(new("Restore", () => Do(() => SetWindowState(id, WindowStates.Normal))));
        if (state != WindowStates.Minimized)
            list.Add(new("Minimize", () => Do(() => SetWindowState(id, WindowStates.Minimized)), Can(PropertyKeys.CanMinimize)));
        if (state != WindowStates.Maximized)
            list.Add(new("Maximize", () => Do(() => SetWindowState(id, WindowStates.Maximized)), Can(PropertyKeys.CanMaximize) && !docked));
        list.Add(new("Close", async () => { if (closeWindow is { } close) await close(id); }, Can(PropertyKeys.CanClose) && closeWindow is not null));
        return list;
    }

    /// <summary>Sets <c>windowState</c> as one edit and raises StateChanged, as the title-bar buttons do.</summary>
    public void SetWindowState(ObjectId id, string state)
    {
        var s = shell.World.GetSnapshot(id);
        var current = s.GetProperty(PropertyKeys.WindowState).AsString();
        if (current == state)
            return;
        var values = new Dictionary<string, WorldValue> { [PropertyKeys.WindowState] = WorldValue.Of(state) };
        if (state == WindowStates.Minimized)
            values[PropertyKeys.RestoreState] = WorldValue.Of(current);
        if (shell.Run(new SetPropertiesCommand(id, values)).Succeeded)
            shell.RaiseObjectEvent(id, SlotNames.StateChanged, WorldValue.Of(state));
    }

    private List<MenuEntry> Common(ObjectSnapshot s)
    {
        var id = s.Id;
        MenuEntry Selected(string header, Action act, bool enabled = true) =>
            new(header, () => Do(() => { shell.SelectedId = id; act(); }), enabled);
        var list = new List<MenuEntry>
        {
            Selected("Select", () => { }),
            Selected("Rename", () => shell.Inspector.RequestRename()),
        };
        if (edits is not null)
            list.Add(Selected("Duplicate", () => edits.Duplicate()));
        list.Add(Selected("Delete", () => shell.DeleteSelected()));
        if (s.ParentId is not null)
        {
            list.Add(MenuEntry.Separator);
            list.Add(Selected("Bring to front", () => shell.BringToFront()));
            list.Add(Selected("Send to back", () => shell.SendToBack()));
        }
        list.Add(MenuEntry.Separator);
        list.Add(new("Copy name", () => CopyAsync(s.Name ?? ""), !string.IsNullOrEmpty(s.Name) && clipboard?.Invoke() is not null));
        return list;
    }

    private static Task Do(Action action)
    {
        action();
        return Task.CompletedTask;
    }

    private Task Set(ObjectId id, string key, WorldValue value, string slot)
    {
        if (shell.Run(new SetPropertyCommand(id, key, value)).Succeeded)
            shell.RaiseObjectEvent(id, slot, value);
        return Task.CompletedTask;
    }

    private async Task SetTextAsync(ObjectSnapshot s)
    {
        if (dialogs is null || await dialogs.PromptTextAsync("Set text", "Text", s.GetProperty(PropertyKeys.Text).AsString()) is not { } text)
            return;
        await Set(s.Id, PropertyKeys.Text, WorldValue.Of(text), SlotNames.Changed);
    }

    private async Task SetValueAsync(ObjectSnapshot s)
    {
        if (dialogs is null || await dialogs.PromptTextAsync("Set value", "Value", s.GetProperty(PropertyKeys.Value).AsDouble().ToString(System.Globalization.CultureInfo.CurrentCulture)) is not { } entered)
            return;
        if (!double.TryParse(entered, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out var value))
        {
            shell.ShowStatus($"'{entered}' is not a number.", isError: true);
            return;
        }
        await Set(s.Id, PropertyKeys.Value, WorldValue.Of(value), SlotNames.Changed);
    }

    private async Task CopyAsync(string text)
    {
        if (clipboard?.Invoke() is { } board)
            await board.SetTextAsync(text);
    }
}
