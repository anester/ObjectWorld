using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using ObjectWorld.Core.Forms;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Edits the fields of a Form (Spec 40.20): add, remove and reorder fields; set name, label, type, required, default and choices.
/// The other settings of a field (pattern, limits and so on) are kept as they were. OK closes with the new JSON, Cancel with null.
/// </summary>
public sealed class FormFieldsDialog : Window
{
    private readonly List<FormField> _fields;
    private readonly StackPanel _rows = new() { Spacing = 4 };
    private readonly TextBlock _problem = new() { Foreground = Avalonia.Media.Brushes.Firebrick, IsVisible = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

    public FormFieldsDialog(string json)
    {
        Title = "Fields";
        Width = 760;
        Height = 460;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _fields = FormFields.Parse(json, out _);
        var add = new Button { Content = "Add field" };
        AutomationProperties.SetName(add, "Add field");
        add.Click += (_, _) => AddField();
        var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true };
        var cancel = new Button { Content = "Cancel", MinWidth = 80, IsCancel = true };
        ok.Click += (_, _) => { if (Accept() is { } result) Close(result); };
        cancel.Click += (_, _) => Close(null);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { add, ok, cancel } };
        var layout = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(buttons, Dock.Bottom);
        DockPanel.SetDock(_problem, Dock.Bottom);
        layout.Children.Add(buttons);
        layout.Children.Add(_problem);
        layout.Children.Add(new ScrollViewer { Content = _rows });
        Content = layout;
        Rebuild();
    }

    /// <summary>The fields as they are now.</summary>
    public IReadOnlyList<FormField> Fields => _fields;

    /// <summary>Adds a text field named field1, field2 and so on.</summary>
    public void AddField()
    {
        var name = Enumerable.Range(1, 1000).Select(n => $"field{n}").First(n => _fields.All(f => f.Name != n));
        _fields.Add(new FormField { Name = name });
        Rebuild();
    }

    public void RemoveField(int index)
    {
        if (index >= 0 && index < _fields.Count)
            _fields.RemoveAt(index);
        Rebuild();
    }

    public void MoveField(int index, int by)
    {
        var to = index + by;
        if (index < 0 || index >= _fields.Count || to < 0 || to >= _fields.Count)
            return;
        (_fields[index], _fields[to]) = (_fields[to], _fields[index]);
        Rebuild();
    }

    /// <summary>Changes one field with a function that returns the edited copy.</summary>
    public void Edit(int index, Func<FormField, FormField> change)
    {
        if (index >= 0 && index < _fields.Count)
            _fields[index] = change(_fields[index]);
    }

    /// <summary>The JSON to store, or null with the reason shown when the fields aren't valid (a name twice, a choice with no values…).</summary>
    public string? Accept()
    {
        var problem = FormFields.Problem(_fields);
        _problem.Text = problem;
        _problem.IsVisible = problem is not null;
        return problem is null ? FormFields.Write(_fields) : null;
    }

    public string? Problem => _problem.IsVisible ? _problem.Text : null;

    private void Rebuild()
    {
        _rows.Children.Clear();
        for (var i = 0; i < _fields.Count; i++)
        {
            var index = i;
            var field = _fields[i];
            TextBox Text(string name, string value, double width, Func<FormField, string, FormField> set)
            {
                var box = new TextBox { Text = value, Width = width, PlaceholderText = name };
                AutomationProperties.SetName(box, $"{name} {index + 1}");
                box.TextChanged += (_, _) => Edit(index, f => set(f, box.Text ?? ""));
                return box;
            }
            var type = new ComboBox { ItemsSource = FormFieldTypes.All, SelectedItem = field.Type, Width = 90 };
            AutomationProperties.SetName(type, $"Type {index + 1}");
            type.SelectionChanged += (_, _) => { if (type.SelectedItem is string t) Edit(index, f => f with { Type = t }); };
            var required = new CheckBox { Content = "Required", IsChecked = field.Required };
            AutomationProperties.SetName(required, $"Required {index + 1}");
            required.IsCheckedChanged += (_, _) => Edit(index, f => f with { Required = required.IsChecked == true });
            var up = new Button { Content = "↑", IsEnabled = i > 0 };
            up.Click += (_, _) => MoveField(index, -1);
            var down = new Button { Content = "↓", IsEnabled = i < _fields.Count - 1 };
            down.Click += (_, _) => MoveField(index, 1);
            var remove = new Button { Content = "×" };
            AutomationProperties.SetName(remove, $"Remove field {index + 1}");
            remove.Click += (_, _) => RemoveField(index);
            _rows.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 4,
                Children =
                {
                    Text("Name", field.Name, 110, (f, v) => f with { Name = v.Trim() }),
                    Text("Label", field.Label, 120, (f, v) => f with { Label = v }),
                    type, required,
                    Text("Default", field.Default, 80, (f, v) => f with { Default = v }),
                    Text("Choices (a|b|c)", field.Choices, 130, (f, v) => f with { Choices = v }),
                    up, down, remove,
                },
            });
        }
    }
}
