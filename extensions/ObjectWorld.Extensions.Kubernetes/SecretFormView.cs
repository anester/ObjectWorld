using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Kubernetes;

/// <summary>Gives the form the secret store; holds nothing typed.</summary>
public sealed class SecretFormRuntime(ObjectRuntimeContext context) : ObjectRuntime(context)
{
    public ISecretStore Store => Context.Services.Secrets;
}

/// <summary>
/// Namespace, name and keys with masked values, typed or taken from the secret store. What is typed
/// stays in these boxes: it is not part of the world and is cleared once written.
/// </summary>
public sealed class SecretFormView : ObjectView
{
    private readonly TextBox _namespace = Box("Namespace");
    private readonly TextBox _name = Box("Secret name");
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12 };
    private readonly StackPanel _content;

    private sealed record Row(Control Panel, TextBox Key, TextBox Value, ComboBox Stored);

    private readonly List<Row> _keys = [];

    public SecretFormView(IRenderContext context, ObjectId id) : base(context, id)
    {
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 4,
            Children =
            {
                Button("Load keys", LoadAsync), Button("Add key", () => { AddRow(""); return Task.CompletedTask; }),
                Button("Preview", PreviewAsync), Button("Save", SaveAsync),
            },
        };
        _content = new StackPanel { Margin = new(8), Spacing = 6, Children = { _namespace, _name, _rows, buttons, _status } };
        SetContent(new Border { Background = Brushes.White, BorderBrush = Brushes.Silver, BorderThickness = new(1), Child = new ScrollViewer { Content = _content } });
        AddRow("");
    }

    protected override Control InteractiveContent => _content;

    public string StatusText => _status.Text ?? "";

    protected override void Update(ObjectSnapshot snapshot)
    {
    }

    private static TextBox Box(string label)
    {
        var box = new TextBox { PlaceholderText = label, MinHeight = 26, FontSize = 12 };
        AutomationProperties.SetName(box, label);
        return box;
    }

    private Button Button(string label, Func<Task> run)
    {
        var button = new Button { Content = label, FontSize = 12, Padding = new(8, 2) };
        button.Click += async (_, _) =>
        {
            try
            {
                await run();
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                _status.Text = ex.Message;
            }
        };
        return button;
    }

    private void AddRow(string key)
    {
        var keyBox = Box("Key");
        keyBox.Text = key;
        keyBox.Width = 110;
        var value = Box("Value");
        value.PasswordChar = '•';
        value.Width = 130;
        IReadOnlyList<string> names = [];
        if (!Context.World.IsClosed && Context.World.RuntimeProvider is not null)
            names = Context.World.GetRuntime<SecretFormRuntime>(Id).Store.Names;
        var stored = new ComboBox { ItemsSource = new[] { "" }.Concat(names).ToList(), PlaceholderText = "from store", FontSize = 12, Width = 110 };
        AutomationProperties.SetName(stored, "Value from the secret store");
        var remove = new Button { Content = "×", Padding = new(6, 0) };
        AutomationProperties.SetName(remove, "Remove key");
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { keyBox, value, stored, remove } };
        var row = new Row(panel, keyBox, value, stored);
        remove.Click += (_, _) =>
        {
            _keys.Remove(row);
            _rows.Children.Remove(panel);
        };
        _keys.Add(row);
        _rows.Children.Add(panel);
    }

    private ClusterObject Cluster() => new(Context.World, ClusterRuntime.Of(Context.World).ClusterId);

    // A stored secret wins over a typed value; an empty box keeps what the key holds.
    private Dictionary<string, string?> Values()
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var row in _keys.Where(r => !string.IsNullOrWhiteSpace(r.Key.Text)))
        {
            var value = row.Value.Text is { Length: > 0 } typed ? typed : null;
            if (row.Stored.SelectedItem is string { Length: > 0 } secret)
            {
                value = Context.World.GetRuntime<SecretFormRuntime>(Id).Store.TryGet(secret, out var found)
                    ? found
                    : throw new InvalidOperationException($"The secret store has no '{secret}'.");
            }
            if (!values.TryAdd(row.Key.Text!.Trim(), value))
                throw new InvalidOperationException($"The key '{row.Key.Text!.Trim()}' is there twice.");
        }
        return values;
    }

    private async Task LoadAsync()
    {
        var keys = await Cluster().SecretKeysAsync(_namespace.Text ?? "", _name.Text ?? "");
        _keys.Clear();
        _rows.Children.Clear();
        foreach (var key in keys)
            AddRow(key);
        _status.Text = keys.Count == 0 ? "No such secret yet." : "Leave a value empty to keep it; remove a row to remove the key.";
    }

    private async Task PreviewAsync() =>
        _status.Text = (await Cluster().SecretChangesAsync(_namespace.Text ?? "", _name.Text ?? "", Values())).ToString();

    private async Task SaveAsync()
    {
        var saved = await Cluster().SetSecretAsync(_namespace.Text ?? "", _name.Text ?? "", Values());
        if (saved)
        {
            foreach (var row in _keys)
                row.Value.Text = "";
        }
        _status.Text = saved ? "Saved." : "Nothing was changed.";
    }
}
