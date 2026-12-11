using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>One extension awaiting the user's decision at startup.</summary>
public sealed class PendingExtensionRow(DiscoveredExtension extension) : ObservableObject
{
    private bool _approve;

    public DiscoveredExtension Extension { get; } = extension;
    public ExtensionManifest Manifest => Extension.Manifest!;

    /// <summary>Whether to approve and load it. Off by default: loading runs unrestricted code.</summary>
    public bool Approve
    {
        get => _approve;
        set => SetField(ref _approve, value);
    }

    public string Title => $"{Manifest.Name} {Manifest.Version}" + (Manifest.Publisher is { } p ? $" — {p}" : "");

    public string Details =>
        $"ID: {Manifest.Id}\nFolder: {Extension.Folder}\n" +
        (Manifest.Description is { } d ? $"{d}\n" : "") +
        (Manifest.Kind == ExtensionKind.Library ? "A code library: its public types are available to every script and shared code file.\n" : "") +
        (Manifest.Types.Count > 0 ? $"Adds types: {string.Join(", ", Manifest.Types)}\n" : "") +
        (Manifest.Uses.Count > 0 ? $"Says it uses: {string.Join(", ", Manifest.Uses)} (declared by the extension, not enforced)" : "");
}

/// <summary>The startup prompt for extensions that are new or whose files changed since approval.</summary>
public sealed class ExtensionApprovalViewModel(IReadOnlyList<DiscoveredExtension> pending, IReadOnlyCollection<ExtensionApproval> previous)
{
    public IReadOnlyList<PendingExtensionRow> Items { get; } = [.. pending.Select(p => new PendingExtensionRow(p))];

    public string Warning =>
        "Extensions are .NET code that runs inside ObjectWorld with your full user permissions, from the moment it starts. " +
        "Only load extensions you built yourself or got from someone you trust.";

    public bool IsUpdate(PendingExtensionRow row) => previous.Any(a => a.Id == row.Manifest.Id);

    /// <summary>Records approval for the checked items. Unchecked ones are asked about again next launch.</summary>
    public IReadOnlyList<string> Apply(ExtensionApprovalStore store)
    {
        var approved = Items.Where(i => i.Approve).ToList();
        foreach (var item in approved)
            store.Approve(item.Manifest.Id, item.Manifest.Version, item.Extension.Hash!);
        return [.. approved.Select(i => i.Manifest.Id)];
    }
}

public sealed class ExtensionRow(ExtensionInfo info, ExtensionApprovalStore store) : ObservableObject
{
    private bool _disabledNextStart = store.IsDisabled(info.Id);

    public ExtensionInfo Info { get; } = info;
    public string Title => Info.Manifest is { } m ? $"{m.Name} {m.Version}" : Info.Id;

    public string StateText => Info.State switch
    {
        ExtensionState.Loaded => "Loaded",
        ExtensionState.AwaitingApproval => "Not loaded: awaiting approval (you'll be asked at next start)",
        ExtensionState.Disabled => "Disabled",
        ExtensionState.IncompatibleSdk => "Not loaded: incompatible SDK version",
        ExtensionState.InvalidManifest => "Not loaded: invalid manifest",
        ExtensionState.Duplicate => "Not loaded: duplicate extension id",
        ExtensionState.LoadFailed => "Failed to load",
        ExtensionState.RegistrationFailed => "Failed to register",
        _ => Info.State.ToString(),
    };

    public bool IsProblem => Info.State is not (ExtensionState.Loaded or ExtensionState.Disabled or ExtensionState.AwaitingApproval);

    public string Details =>
        $"ID: {Info.Id}\nFolder: {Info.Folder}" +
        (Info.RegisteredTypes is { Count: > 0 } types ? $"\nTypes: {string.Join(", ", types)}" : "") +
        (Info.Error is { } e ? $"\n{e}" : "");

    /// <summary>Only extensions with a valid manifest can be disabled or enabled.</summary>
    public bool CanToggle => Info.Manifest is not null;

    /// <summary>Disabled state for the next start; changes apply after a restart.</summary>
    public bool DisabledNextStart
    {
        get => _disabledNextStart;
        set
        {
            if (!SetField(ref _disabledNextStart, value))
                return;
            store.SetDisabled(Info.Id, value);
            OnPropertyChanged(nameof(PendingRestart));
        }
    }

    public bool PendingRestart => _disabledNextStart != (Info.State == ExtensionState.Disabled);
}

/// <summary>Help → Extensions: what was found at startup and what happened to each.</summary>
public sealed class ExtensionsViewModel(IReadOnlyList<ExtensionInfo> extensions, ExtensionApprovalStore store, ExtensionHostOptions options)
{
    public IReadOnlyList<ExtensionRow> Rows { get; } = [.. extensions.Select(e => new ExtensionRow(e, store))];

    public string Summary => options.NoExtensions
        ? "Extensions are turned off for this session (--no-extensions)."
        : $"{Rows.Count(r => r.Info.State == ExtensionState.Loaded)} loaded, {Rows.Count(r => r.IsProblem)} with problems. " +
          $"Search folders: {string.Join("; ", options.Roots)}";

    public string? StoreProblem => store.LoadError;

    public static ExtensionsViewModel Empty(ExtensionHostOptions? options = null) =>
        new([], new ExtensionApprovalStore(Path.Combine(Path.GetTempPath(), $"objectworld-noext-{Guid.NewGuid():N}.json")), options ?? new ExtensionHostOptions());
}
