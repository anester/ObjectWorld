using ObjectWorld.Core.Mounts;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>What a world or an app is asked to have its folders for.</summary>
public enum MountNeed
{
    OpenWorld,
    StartApp,

    /// <summary>An author makes a mount required in a world that is open.</summary>
    Declare,
}

/// <summary>One required mount, with the folder it has on this computer.</summary>
/// <param name="Problem">Why it isn't ready; empty when it is.</param>
public sealed record RequiredMountRow(MountDeclaration Mount, string? Folder, string Problem, bool IsChecking)
{
    public bool IsReady => !IsChecking && Folder is not null && Problem.Length == 0;
}

/// <summary>
/// The folders that must be there before a world opens or an app starts (Spec 42 §5). Any folder that may be mounted will do, also an
/// empty one. They are looked at in the background, since a network drive can take long to answer.
/// </summary>
public sealed class RequiredMountsViewModel
{
    private readonly Guid _world;
    private readonly Guid? _app;
    private readonly MountChoices _choices;
    private readonly Func<IEnumerable<string>> _own;
    private int _round;

    public RequiredMountsViewModel(MountNeed need, string who, Guid world, Guid? app, IEnumerable<MountDeclaration> mounts, MountChoices choices, Func<IEnumerable<string>> own)
    {
        (Need, Who, _world, _app, _choices, _own) = (need, who, world, app, choices, own);
        Rows = [.. mounts.Select(m => new RequiredMountRow(m, null, "", IsChecking: true))];
    }

    public MountNeed Need { get; }

    /// <summary>The title of the world or app that asks.</summary>
    public string Who { get; }

    public string Kind => _app is null ? "world" : "app";

    public string AcceptLabel => Need switch { MountNeed.OpenWorld => "Open", MountNeed.StartApp => "Start", _ => "Make required" };

    /// <summary>Who is asking, and what choosing a folder allows.</summary>
    public string Explanation =>
        (Need switch
        {
            MountNeed.OpenWorld => $"The world '{Who}' opens only when each of these has a folder on this computer.",
            MountNeed.StartApp => $"The app '{Who}' starts only when each of these has a folder on this computer.",
            _ => $"The {Kind} '{Who}' will need a folder for each of these on every computer. Choose this computer's.",
        }) + $" Any folder will do, even an empty one.\n\nCode in that {Kind} will be able to read the files in the folders you choose. It can't change them.";

    public IReadOnlyList<RequiredMountRow> Rows { get; private set; }

    public bool CanAccept => Rows.All(r => r.IsReady);

    /// <summary>The last look at the folders.</summary>
    public Task Checking { get; private set; } = Task.CompletedTask;

    public event Action? Changed;

    /// <summary>Looks whether the folders are there. Also what Try again does.</summary>
    public Task CheckAsync() => Checking = CheckNowAsync();

    private async Task CheckNowAsync()
    {
        var round = ++_round;
        Rows = [.. Rows.Select(r => new RequiredMountRow(r.Mount, _choices.Find(_world, _app, r.Mount.Name), "", IsChecking: true))];
        Changed?.Invoke();
        // Each by itself: one that doesn't answer doesn't keep the others from being shown.
        await Task.WhenAll(Rows.ToList().Select(async row =>
        {
            var problem = await Task.Run(() => ProblemWith(row.Folder, _own()));
            if (round != _round)
                return;
            Rows = [.. Rows.Select(r => r.Mount.Name == row.Mount.Name ? r with { Problem = problem ?? "", IsChecking = false } : r)];
            Changed?.Invoke();
        }));
    }

    /// <summary>Why a folder can't be used now, or null. It looks at the disk.</summary>
    internal static string? ProblemWith(string? folder, IEnumerable<string> own) =>
        folder is null ? "No folder is chosen yet." : MountRules.Refuse(folder, own);

    /// <summary>Asks for the folder of one. False when none was chosen, or it can't be used, which was said.</summary>
    public async Task<bool> ChooseAsync(string name, IDialogService dialogs)
    {
        // An app isn't given the world's folder, but it is a good place to start.
        var start = _choices.Find(_world, _app, name) ?? _choices.Find(_world, null, name);
        if (await MountBrowser.PickFolderAsync(dialogs, $"Folder for {name}", start, _own) is not { } folder)
            return false;
        try
        {
            _choices.Set(_world, _app, name, folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await dialogs.ShowErrorAsync($"Folder for {name}", $"The choice could not be saved: {ex.Message}");
            return false;
        }
        await CheckAsync();
        return true;
    }
}
