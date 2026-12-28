using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// The user's own folders of this computer, for browsing (Spec 42 §3). It belongs to the app: no world, script, event or control is told
/// of it. The only way from here into a world is <see cref="MountBrowser.CopyIntoWorldAsync"/>.
/// </summary>
public sealed class PersonalMountsViewModel(UserSettingsStore settings, FilesViewModel world, IDialogService dialogs, Func<IEnumerable<string>> own) : MountBrowser(world, dialogs)
{
    private const int MaxNameLength = 60;

    public override IReadOnlyList<PersonalMount> Mounts => settings.Mounts;
    protected override IEnumerable<string> Own() => own();

    // ---- The folders ----

    public async Task AddAsync()
    {
        if (await PickFolderAsync("Add a folder of this computer", null) is not { } folder)
            return;
        var suggested = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder)) is { Length: > 0 } last ? last : "Drive";
        if (await AskNameAsync("Add folder", suggested, null) is not { } name)
            return;
        var made = new PersonalMount(name, folder);
        Save([.. Mounts, made]);
        Choose(made);
    }

    public async Task RenameAsync()
    {
        if (Current is not { } old || await AskNameAsync("Rename", old.Name, old) is not { } name || !Mounts.Contains(old))
            return;
        var renamed = old with { Name = name };
        if (Current == old)
            Current = renamed;
        Save([.. Mounts.Select(m => m == old ? renamed : m)]);
        ReportChanged();
    }

    public async Task RemoveAsync()
    {
        if (Current is not { } old || !await Dialogs.ConfirmAsync("Remove", $"Take '{old.Name}' off this list? The folder and its files stay as they are.", "Remove"))
            return;
        Save([.. Mounts.Where(m => m != old)]);
        if (Current == old)
            Choose(null);
    }

    private async Task<string?> AskNameAsync(string title, string initial, PersonalMount? itself)
    {
        if ((await Dialogs.PromptTextAsync(title, "Name", initial))?.Trim() is not { } name)
            return null;
        var wrong = name.Length is 0 or > MaxNameLength || name.Any(char.IsControl) ? $"A name has 1 to {MaxNameLength} characters."
            : Mounts.Any(m => m != itself && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) ? $"There is already a folder named '{name}'." : null;
        if (wrong is null)
            return name;
        await Dialogs.ShowErrorAsync(title, wrong);
        return null;
    }

    private void Save(IReadOnlyList<PersonalMount> mounts)
    {
        settings.SetMounts(mounts);
        ReportMounts();
    }
}
