using ObjectWorld.Core.Mounts;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// The folders the world shown, or the app shown, asks for (Spec 42 §4): only its own, never those of the world an app is in. The user
/// says which folder each is, and that is kept for this computer only.
/// </summary>
public sealed class DeclaredMountsViewModel : MountBrowser
{
    private readonly ShellViewModel _shell;
    private WorldRuntime? _watched;
    private IReadOnlyList<MountDeclaration> _declared = [];
    private IReadOnlyList<PersonalMount> _mounts = [];

    public DeclaredMountsViewModel(ShellViewModel shell, FilesViewModel world, IDialogService dialogs) : base(world, dialogs)
    {
        _shell = shell;
        _shell.WorldReplaced += OnReplaced;
        _shell.MountChoices.Changed += Reread;
        Reread();
    }

    public override IReadOnlyList<PersonalMount> Mounts => _mounts;
    protected override IEnumerable<string> Own() => _shell.OwnFolders();
    protected override string TypesOf(PersonalMount mount) => Declaration(mount.Name)?.FileTypes ?? "";

    protected override IMountSource? SourceOf(PersonalMount mount) => _shell.TestMounts is { } kind
        ? TestMounts.Create(kind, base.SourceOf(mount), TypesOf(mount)) : base.SourceOf(mount);

    public MountDeclaration? Declaration(string name) => _declared.FirstOrDefault(m => m.Name == name);

    private void OnReplaced(object? sender, EventArgs e) => Reread();

    private void OnChanged(object? sender, WorldChange change)
    {
        if (change.Kind == WorldChangeKind.PropertiesChanged && (change.ChangedKeys.Contains(PropertyKeys.Mounts)))
            Reread();
    }

    private void Reread()
    {
        var (world, app) = _shell.MountOwner;
        if (_watched != world)
        {
            _watched?.Changed -= OnChanged;
            _watched = world;
            _watched?.Changed += OnChanged;
        }
        var before = Current is { } old ? (old, TypesOf(old)) : default;
        _declared = world is null ? [] : MountDeclarations.Parse(world.TryGetSnapshot(app ?? world.RootId)?.GetProperty(PropertyKeys.Mounts).AsStringOrNull(), out _);
        _mounts = [.. _declared.Select(m => new PersonalMount(m.Name, _shell.MountChoices.Find(world!.WorldId, app?.Value, m.Name) ?? ""))];
        var now = _mounts.FirstOrDefault(m => m.Name == before.old?.Name);
        if (before.old is not null && (now != before.old || now is not null && TypesOf(now) != before.Item2))
        {
            Choose(null);
            Choose(now);
        }
        ReportMounts();
    }

    /// <summary>Says who is asking and what choosing means, then asks for the folder. False when none was chosen.</summary>
    public async Task<bool> ChooseFolderAsync(string name)
    {
        var (world, app) = _shell.MountOwner;
        if (world is null || Declaration(name) is not { } mount)
            return false;
        var who = world.TryGetSnapshot(app ?? world.RootId)?.GetProperty(PropertyKeys.Title).AsString();
        var kind = app is null ? "world" : "app";
        if (!await Dialogs.ConfirmAsync($"Folder for {name}",
            $"The {kind} '{who}' asks for a folder named '{name}'{(mount.Purpose.Length > 0 ? $": {mount.Purpose}" : ".")}\n\n" +
            $"Code in that {kind} will be able to read {(mount.FileTypes.Trim().Length > 0 ? $"the {mount.FileTypes} files" : "all files")} in the folder you choose. It can't change them.", "Choose folder…"))
            return false;
        // An app isn't given the world's folder, but it is a good place to start.
        var start = _shell.MountChoices.Find(world.WorldId, app?.Value, name) ?? _shell.MountChoices.Find(world.WorldId, null, name);
        if (await PickFolderAsync($"Folder for {name}", start) is not { } folder || world.IsClosed)
            return false;
        _shell.MountChoices.Set(world.WorldId, app?.Value, name, folder);
        return true;
    }

    public void ClearFolder(string name)
    {
        if (_shell.MountOwner is ({ } world, var app))
            _shell.MountChoices.Set(world.WorldId, app?.Value, name, null);
    }

    public override void Dispose()
    {
        _shell.WorldReplaced -= OnReplaced;
        _shell.MountChoices.Changed -= Reread;
        _watched?.Changed -= OnChanged;
        base.Dispose();
    }
}
