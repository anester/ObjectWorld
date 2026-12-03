using System.Collections.ObjectModel;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Desktop.ViewModels;

/// <summary>Tools → Secrets: names are listed, values are write-only.</summary>
public sealed class SecretsViewModel : ObservableObject
{
    private readonly ISecretStore _store;
    private string _name = "";
    private string _value = "";
    private string? _message;
    private bool _isError;

    public SecretsViewModel(ISecretStore store)
    {
        _store = store;
        Refresh();
    }

    public ObservableCollection<string> Names { get; } = [];

    public string Name
    {
        get => _name;
        set => SetField(ref _name, value ?? "");
    }

    /// <summary>The value being entered. Cleared after saving; existing values are never shown.</summary>
    public string Value
    {
        get => _value;
        set => SetField(ref _value, value ?? "");
    }

    public string? Message
    {
        get => _message;
        private set => SetField(ref _message, value);
    }

    public bool IsError
    {
        get => _isError;
        private set => SetField(ref _isError, value);
    }

    public string Guidance =>
        "Secrets are stored encrypted for your Windows account on this computer, never in world files. " +
        "Worlds refer to them by name. Prefer database logins that can only read.";

    public bool Save()
    {
        var name = _name.Trim();
        if (!SecretNames.IsValid(name))
            return Fail($"Use 1–{SecretNames.MaxLength} letters, digits, '.', '_' or '-', starting with a letter or digit.");
        if (_value.Length == 0)
            return Fail("Enter a value.");

        var existed = _store.TryGet(name, out _);
        _store.Set(name, _value);
        Value = "";
        Refresh();
        Message = existed ? $"Updated '{name}'." : $"Added '{name}'.";
        IsError = false;
        return true;
    }

    public bool Delete(string name)
    {
        var removed = _store.Remove(name);
        Refresh();
        Message = removed ? $"Deleted '{name}'." : null;
        IsError = false;
        return removed;
    }

    private bool Fail(string message)
    {
        Message = message;
        IsError = true;
        return false;
    }

    private void Refresh()
    {
        Names.Clear();
        foreach (var name in _store.Names)
            Names.Add(name);
    }
}
