using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>
/// The world's shared code files (Spec 13 §7): which one is being edited, its unapplied text, and
/// Add, Rename, Delete and Apply. Every change is a command through the shell, so it can be undone.
/// </summary>
public sealed class SharedCodeViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    // Unapplied edits, kept while another file (or another world, such as an app being edited) is shown.
    private readonly Dictionary<(Guid World, string Name), string> _drafts = [];
    private string? _currentName;

    public SharedCodeViewModel(ShellViewModel shell)
    {
        _shell = shell;
        shell.WorldChanged += (_, change) =>
        {
            if (change.Kind == WorldChangeKind.CodeChanged)
                Refresh();
        };
        shell.WorldReplaced += (_, _) =>
        {
            _currentName = null;
            Refresh();
        };
    }

    /// <summary>The session's compiled shared code, for reporting errors; set by the scripting layer.</summary>
    public Func<SharedCode?> Compiled { get; set; } = () => null;

    /// <summary>Raised when the files, the current one or the status change.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised when a file is opened, so the editor can be shown.</summary>
    public event EventHandler? ShowRequested;

    public IReadOnlyList<CodeFile> Files => _shell.World.TryGetSnapshot(_shell.World.RootId)?.Code ?? [];

    /// <summary>The file in the editor, or null.</summary>
    public string? CurrentName => _currentName;

    private CodeFile? Current => Files.FirstOrDefault(f => f.Name == _currentName);

    /// <summary>
    /// An app normally uses the world's code, and a file of its own would hide all of it, so files can
    /// only be added inside an app that already carries its own.
    /// </summary>
    public bool CanAdd => !_shell.IsEditingApp || Files.Count > 0;

    /// <summary>The current file's text, including edits that haven't been applied.</summary>
    public string Text
    {
        get => Current is { } file ? _drafts.GetValueOrDefault(Key(file.Name), file.Source) : "";
        set
        {
            if (Current is not { } file || value == Text)
                return;
            var wasModified = IsModified;
            if (value == file.Source)
                _drafts.Remove(Key(file.Name));
            else
                _drafts[Key(file.Name)] = value;
            if (IsModified != wasModified)
                Refresh();
        }
    }

    public bool IsModified => _currentName is { } name && _drafts.ContainsKey(Key(name));

    /// <summary>What the last Apply found: errors, the behaviors it broke, or that all is well.</summary>
    public string Status { get; private set; } = "";

    private (Guid, string) Key(string name) => (_shell.World.WorldId, name);

    public void Open(string name)
    {
        if (!Files.Any(f => f.Name == name))
            return;
        if (_currentName != name)
        {
            _currentName = name;
            Status = "";
            Refresh();
        }
        ShowRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Adds a file holding an empty class, and opens it.</summary>
    public bool Add()
    {
        if (!CanAdd)
            return false;
        var files = Files;
        var number = 1;
        var name = "Code";
        while (files.Any(f => f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            name = "Code" + ++number;
        if (!Set([.. files, new CodeFile(name, $"public static class {name}\n{{\n}}\n")]))
            return false;
        Open(name);
        return true;
    }

    public bool Rename(string name, string newName)
    {
        newName = newName.Trim();
        if (newName == name)
            return true;
        var draft = _drafts.GetValueOrDefault(Key(name));
        var wasCurrent = _currentName == name;
        if (!Set([.. Files.Select(f => f.Name == name ? f with { Name = newName } : f)]))
            return false;
        if (_drafts.Remove(Key(name)) && draft is not null)
            _drafts[Key(newName)] = draft;
        if (wasCurrent)
            _currentName = newName;
        Refresh();
        return true;
    }

    public bool Delete(string name)
    {
        if (!Set([.. Files.Where(f => f.Name != name)]))
            return false;
        _drafts.Remove(Key(name));
        Refresh();
        return true;
    }

    /// <summary>Saves the current file's text. Errors don't stop it; <see cref="Status"/> reports them.</summary>
    public bool Apply()
    {
        if (Current is not { } file)
            return false;
        var text = Text;
        if (!Set([.. Files.Select(f => f.Name == file.Name ? f with { Source = text } : f)]))
            return false;
        _drafts.Remove(Key(file.Name));
        Status = Describe();
        Refresh();
        return true;
    }

    private string Describe()
    {
        if (Compiled() is not { } code)
            return "Applied.";
        if (!code.Trusted)
            return "Applied. Shared code isn't loaded until the world is trusted.";
        if (!code.LastBuild.Succeeded)
            return $"Applied, but there are errors{(code.Library is null ? "" : "; the last good version is still in use")}:\n{code.LastBuild.FormatErrors()}";
        return code.Broken.IsEmpty
            ? "Applied."
            : "Applied. This change broke:\n" + string.Join("\n", code.Broken.Select(b => b.Where));
    }

    private bool Set(IReadOnlyList<CodeFile> files)
    {
        var result = _shell.Run(new SetCodeFilesCommand(files));
        if (!result.Succeeded)
        {
            Status = result.Error ?? "The change was refused.";
            Changed?.Invoke(this, EventArgs.Empty);
        }
        return result.Succeeded;
    }

    private void Refresh()
    {
        if (_currentName is not null && Current is null)
            _currentName = null;
        OnPropertyChanged(nameof(CurrentName));
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
