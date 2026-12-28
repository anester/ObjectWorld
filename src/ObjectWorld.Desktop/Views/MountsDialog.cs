using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Mounts;

namespace ObjectWorld.Desktop.Views;

/// <summary>Edits which folders a world or an app asks for (Spec 42 §4). Which folder that is on this computer isn't part of it.</summary>
public sealed class MountsDialog : Window
{
    private readonly List<MountDeclaration> _mounts;
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly TextBlock _problem = new() { Foreground = Brushes.Firebrick, IsVisible = false, TextWrapping = TextWrapping.Wrap };

    public MountsDialog(string json)
    {
        (Title, Width, Height, WindowStartupLocation) = ("Mounts", 760, 400, WindowStartupLocation.CenterOwner);
        _mounts = [.. MountDeclarations.Parse(json, out _)];
        var add = new Button { Content = "Add mount" };
        add.Click += (_, _) => Add();
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        ok.Click += (_, _) =>
        {
            if (Accept() is { } result)
                Close(result);
        };
        cancel.Click += (_, _) => Close(null);
        var top = new TextBlock
        {
            Text = "Folders of the computer that are asked for by name, read-only. Each user says where they are, under Mounts in the Files pane.",
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8),
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { add, ok, cancel } };
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_problem, Dock.Bottom);
        Content = new DockPanel { Margin = new Thickness(12), Children = { top, buttons, _problem, new ScrollViewer { Content = _rows } } };
        Rebuild();
    }

    public void Add()
    {
        _mounts.Add(new MountDeclaration { Name = Enumerable.Range(1, 1000).Select(n => $"Folder{n}").First(n => _mounts.All(m => !string.Equals(m.Name, n, StringComparison.OrdinalIgnoreCase))) });
        Rebuild();
    }

    public void Edit(int index, Func<MountDeclaration, MountDeclaration> change) => _mounts[index] = change(_mounts[index]);

    /// <summary>What to store, or null with the reason shown.</summary>
    public string? Accept()
    {
        _problem.Text = MountDeclarations.Problem(_mounts);
        _problem.IsVisible = _problem.Text is not null;
        return _problem.IsVisible ? null : MountDeclarations.Write(_mounts);
    }

    private void Rebuild()
    {
        _rows.Children.Clear();
        for (var i = 0; i < _mounts.Count; i++)
        {
            var (index, mount) = (i, _mounts[i]);
            TextBox Text(string name, string value, double width, Func<MountDeclaration, string, MountDeclaration> set)
            {
                var box = new TextBox { Text = value, Width = width, PlaceholderText = name };
                AutomationProperties.SetName(box, $"{name} {index + 1}");
                box.TextChanged += (_, _) => Edit(index, m => set(m, (box.Text ?? "").Trim()));
                return box;
            }
            var required = new CheckBox { Content = "Required", IsChecked = mount.Required };
            AutomationProperties.SetName(required, $"Required {index + 1}");
            required.IsCheckedChanged += (_, _) => Edit(index, m => m with { Required = required.IsChecked == true });
            var remove = new Button { Content = "×" };
            AutomationProperties.SetName(remove, $"Remove mount {index + 1}");
            remove.Click += (_, _) =>
            {
                _mounts.RemoveAt(index);
                Rebuild();
            };
            _rows.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 4,
                Children =
                {
                    Text("Name", mount.Name, 120, (m, v) => m with { Name = v }),
                    Text("Purpose", mount.Purpose, 280, (m, v) => m with { Purpose = v }),
                    Text("File types (mp3; ogg)", mount.FileTypes, 150, (m, v) => m with { FileTypes = v }),
                    required, remove,
                },
            });
        }
    }
}
