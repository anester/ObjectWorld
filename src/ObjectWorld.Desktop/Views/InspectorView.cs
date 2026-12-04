using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Values;
using ObjectWorld.Desktop.ViewModels;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Renders <see cref="InspectorViewModel"/>. Editors commit on Enter or focus loss and revert on Escape;
/// rejected values show an inline error while the runtime keeps its old value.
/// </summary>
public sealed class InspectorView : ScrollViewer
{
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));

    private readonly InspectorViewModel _inspector;
    private readonly StackPanel _root = new() { Spacing = 4 };
    private readonly TextBlock _identity = new() { TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _links = new() { Spacing = 2 };
    private readonly StackPanel _behaviors = new() { Spacing = 2 };

    // Themes are looked up by exact type: without this the subclass gets no template and never scrolls.
    protected override Type StyleKeyOverride => typeof(ScrollViewer);

    public InspectorView(InspectorViewModel inspector)
    {
        _inspector = inspector;
        Content = _root;
        inspector.RowsReplaced += (_, _) => Build();
        inspector.PropertyChanged += (_, _) => RefreshDynamic();
        Build();
    }

    private void Build()
    {
        _root.Children.Clear();
        if (!_inspector.HasSelection)
        {
            _root.Children.Add(new TextBlock { Text = "Nothing selected.", Foreground = Brushes.Gray });
            return;
        }

        _root.Children.Add(_identity);
        _root.Children.Add(Editor(_inspector.NameRow!));
        if (_inspector.Actions.Count > 0)
        {
            _root.Children.Add(Heading("Actions"));
            var actions = new WrapPanel();
            foreach (var action in _inspector.Actions)
                actions.Children.Add(ActionButton(action));
            _root.Children.Add(actions);
        }
        _root.Children.Add(Heading("Properties"));
        foreach (var row in _inspector.Properties)
            _root.Children.Add(row.IsSecret ? SecretEditor(row)
                : row.Collection is { } collection ? CollectionEditorView(row, collection)
                : row.IsMultiline ? MultilineEditor(row)
                : Editor(row));
        if (_inspector.ReferenceSlots.Count > 0)
        {
            _root.Children.Add(Heading("References"));
            foreach (var slot in _inspector.ReferenceSlots)
                _root.Children.Add(ReferencePicker(slot));
        }
        _root.Children.Add(Heading("Links"));
        _root.Children.Add(_links);
        _root.Children.Add(Heading("Behaviors"));
        _behaviors.Children.Clear();
        foreach (var row in _inspector.Behaviors)
            _behaviors.Children.Add(BehaviorEditor(row));
        if (_behaviors.Children.Count == 0)
            _behaviors.Children.Add(new TextBlock { Text = "This type has no behavior slots.", Foreground = Brushes.Gray });
        _root.Children.Add(_behaviors);
        RefreshDynamic();
    }

    private void RefreshDynamic()
    {
        if (!_inspector.HasSelection)
            return;

        _identity.Text = $"Type: {_inspector.TypeKey}\nID: {_inspector.Id}\nRevision: {_inspector.Revision}";

        _links.Children.Clear();
        if (_inspector.Parent is { } parent)
            _links.Children.Add(Link(parent));
        foreach (var reference in _inspector.References)
            _links.Children.Add(Link(reference));
        if (_links.Children.Count == 0)
            _links.Children.Add(new TextBlock { Text = "none", Foreground = Brushes.Gray });
    }

    /// <summary>A secret property: pick a secret by name. Values are managed under Tools → Secrets and never shown.</summary>
    private Control SecretEditor(PropertyRow row)
    {
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, PlaceholderText = "Choose a secret" };
        var hint = new TextBlock { FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        var syncing = false;

        void Sync()
        {
            syncing = true;
            try
            {
                var names = _inspector.SecretNames.ToList();
                if (row.Text.Length > 0 && !names.Contains(row.Text))
                    names.Insert(0, row.Text); // keep showing a name that isn't set on this computer
                picker.ItemsSource = names;
                picker.SelectedItem = row.Text.Length > 0 ? row.Text : null;
                hint.Text = row.Text.Length == 0 ? "Not set. Add secrets under Tools → Secrets."
                    : _inspector.SecretNames.Contains(row.Text) ? "Value stored encrypted on this computer."
                    : $"'{row.Text}' is not set on this computer. Add it under Tools → Secrets.";
            }
            finally
            {
                syncing = false;
            }
        }

        picker.SelectionChanged += (_, _) =>
        {
            if (syncing || picker.SelectedItem is not string name)
                return;
            row.Text = name;
            row.Commit();
        };
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Text))
                Sync();
        };
        _inspector.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(InspectorViewModel.SecretNames))
                Sync();
        };
        Sync();

        var label = new TextBlock { Text = row.Key, VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(label, row.Description is { } d ? $"{d}\nStores a secret name, never the value." : "Stores a secret name, never the value.");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        Grid.SetColumn(picker, 1);
        grid.Children.Add(label);
        grid.Children.Add(picker);
        return new StackPanel { Children = { grid, hint } };
    }

    /// <summary>A declared reference: pick a suitable object or "(none)"; → selects the target.</summary>
    private static Control ReferencePicker(ReferenceSlotRow slot)
    {
        var picker = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var go = new Button { Content = "→", Padding = new Thickness(6, 1), Margin = new Thickness(4, 0, 0, 0) };
        ToolTip.SetTip(go, "Select the target");
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        var syncing = false;

        void Sync()
        {
            syncing = true;
            try
            {
                var candidates = slot.Candidates().ToList();
                var current = slot.Target is { } t
                    ? candidates.FirstOrDefault(c => c.Id == t) ?? new ReferenceCandidate(t, slot.Display)
                    : candidates[0];
                if (!candidates.Contains(current))
                    candidates.Insert(1, current); // e.g. set by a script to an object the slot doesn't list
                picker.ItemsSource = candidates;
                picker.SelectedItem = current;
                go.IsEnabled = slot.Target is not null;
                error.Text = slot.Error;
                error.IsVisible = slot.Error is not null;
            }
            finally
            {
                syncing = false;
            }
        }

        picker.DropDownOpened += (_, _) => Sync(); // pick up objects created since
        picker.SelectionChanged += (_, _) =>
        {
            if (!syncing && picker.SelectedItem is ReferenceCandidate choice)
                slot.Set(choice.Id);
        };
        go.Click += (_, _) => slot.Navigate();
        slot.PropertyChanged += (_, _) => Sync();
        Sync();

        var label = new TextBlock { Text = slot.Name, VerticalAlignment = VerticalAlignment.Center };
        if (slot.Description is { } description)
            ToolTip.SetTip(label, description);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*,Auto") };
        Grid.SetColumn(picker, 1);
        Grid.SetColumn(go, 2);
        grid.Children.Add(label);
        grid.Children.Add(picker);
        grid.Children.Add(go);
        return new StackPanel { Children = { grid, error } };
    }

    /// <summary>Long text: Enter inserts a newline; Ctrl+Enter or leaving the box applies; Escape reverts.</summary>
    private static Control MultilineEditor(PropertyRow row)
    {
        var text = new TextBox
        {
            Text = row.Text,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 12,
            MinHeight = 60,
            MaxHeight = 240,
        };
        ToolTip.SetTip(text, "Ctrl+Enter or click away to apply, Escape to revert.");
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };

        text.TextChanged += (_, _) => row.Text = text.Text ?? "";
        text.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                row.Commit();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                row.Revert();
                e.Handled = true;
            }
        };
        text.LostFocus += (_, _) => row.Commit();
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Text) && text.Text != row.Text)
                text.Text = row.Text;
            else if (e.PropertyName == nameof(PropertyRow.Error))
            {
                error.Text = row.Error;
                error.IsVisible = row.Error is not null;
            }
        };

        return new StackPanel { Spacing = 2, Children = { PropertyLabel(row), text, error } };
    }

    /// <summary>A List or Map property: one line per entry (name, kind, value), applied together.</summary>
    private static Control CollectionEditorView(PropertyRow row, CollectionEditor editor)
    {
        var entries = new StackPanel { Spacing = 2 };
        var add = new Button { Content = editor.IsMap ? "Add entry" : "Add item" };
        var apply = new Button { Content = "Apply" };
        var revert = new Button { Content = "Revert" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { add, apply, revert } };
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        string? buildError = null;

        void ShowError()
        {
            error.Text = buildError ?? row.Error;
            error.IsVisible = error.Text is not null;
        }

        void SyncButtons()
        {
            apply.IsEnabled = editor.IsDirty;
            revert.IsEnabled = editor.IsDirty;
        }

        void Rebuild()
        {
            entries.Children.Clear();
            foreach (var entry in editor.Entries)
                entries.Children.Add(EntryLine(editor, entry));
            if (editor.Entries.Count == 0)
                entries.Children.Add(new TextBlock { Text = "empty", Foreground = Brushes.Gray, FontSize = 12 });
            SyncButtons();
        }

        editor.Entries.CollectionChanged += (_, _) => Rebuild();
        editor.PropertyChanged += (_, _) => SyncButtons();
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Error))
                ShowError();
        };
        add.Click += (_, _) => editor.Add();
        revert.Click += (_, _) =>
        {
            buildError = null;
            editor.Revert();
            ShowError();
        };
        apply.Click += (_, _) =>
        {
            buildError = editor.TryBuild(out var value);
            if (buildError is null && row.CommitValue(value))
                editor.Revert(); // reload from the applied value (e.g. map entries come back sorted)
            ShowError();
        };
        Rebuild();

        return new StackPanel { Spacing = 2, Children = { PropertyLabel(row), entries, buttons, error } };
    }

    private static Control EntryLine(CollectionEditor editor, CollectionEntry entry)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(editor.IsMap ? "*,Auto,2*,Auto" : "0,Auto,2*,Auto") };
        if (editor.IsMap)
        {
            var key = new TextBox { Text = entry.Key, PlaceholderText = "name", Margin = new Thickness(0, 0, 2, 0) };
            key.TextChanged += (_, _) => entry.Key = key.Text;
            grid.Children.Add(key);
        }

        Control value;
        if (entry.IsEditable)
        {
            var kind = new ComboBox { ItemsSource = CollectionEntry.EditableKinds, SelectedItem = entry.Kind, Margin = new Thickness(0, 0, 2, 0) };
            var text = new TextBox { Text = entry.Text, IsEnabled = entry.Kind != CollectionEntryKind.Null };
            kind.SelectionChanged += (_, _) =>
            {
                if (kind.SelectedItem is CollectionEntryKind k)
                    entry.Kind = k;
                text.IsEnabled = entry.Kind != CollectionEntryKind.Null;
            };
            text.TextChanged += (_, _) => entry.Text = text.Text ?? "";
            Grid.SetColumn(kind, 1);
            grid.Children.Add(kind);
            value = text;
        }
        else
        {
            value = new TextBlock { Text = entry.Text, Foreground = Brushes.Gray, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            ToolTip.SetTip(value, "Nested values are kept as they are; change them from a script.");
        }
        Grid.SetColumn(value, 2);
        grid.Children.Add(value);

        var remove = new Button { Content = "×", Padding = new Thickness(6, 1), Margin = new Thickness(2, 0, 0, 0) };
        ToolTip.SetTip(remove, "Remove");
        remove.Click += (_, _) => editor.Remove(entry);
        Grid.SetColumn(remove, 3);
        grid.Children.Add(remove);
        return grid;
    }

    private static TextBlock PropertyLabel(PropertyRow row)
    {
        var label = new TextBlock { Text = row.Key };
        if (row.Description is { } description)
            ToolTip.SetTip(label, description);
        return label;
    }

    private static Control ActionButton(ActionRow action)
    {
        var button = new Button { Content = action.Label, Margin = new Thickness(0, 0, 4, 4) };
        ToolTip.SetTip(button, "Runs now, even in an untrusted world. The result appears in the workspace output.");
        button.Click += async (_, _) => await action.RunAsync();
        action.PropertyChanged += (_, _) => button.IsEnabled = !action.IsRunning;
        return button;
    }

    private static Control BehaviorEditor(BehaviorSlotRow row)
    {
        var enabled = new CheckBox { Content = "enabled", Margin = new Thickness(8, 0, 0, 0) };
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = row.Slot, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, enabled },
        };

        var source = new TextBox
        {
            Text = row.Draft,
            AcceptsReturn = true,
            AcceptsTab = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 12,
            MinHeight = 80,
            MaxHeight = 240,
            PlaceholderText = "C# statements. Globals: World, Self, Event, Print, CancellationToken",
        };
        var apply = new Button { Content = "Apply" };
        var revert = new Button { Content = "Revert" };
        var remove = new Button { Content = "Remove" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { apply, revert, remove } };
        var error = new TextBlock
        {
            Foreground = ErrorBrush,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            FontSize = 11,
            IsVisible = false,
        };

        var updating = false;
        void Sync()
        {
            updating = true;
            try
            {
                if (source.Text != row.Draft)
                    source.Text = row.Draft;
                enabled.IsVisible = row.IsBound;
                enabled.IsChecked = row.Enabled;
                apply.IsEnabled = !row.IsApplying && (row.IsDirty || !row.IsBound) && row.Draft.Length > 0;
                revert.IsEnabled = row.IsDirty;
                remove.IsEnabled = row.IsBound;
                error.Text = row.Error;
                error.IsVisible = row.Error is not null;
            }
            finally
            {
                updating = false;
            }
        }

        source.TextChanged += (_, _) =>
        {
            if (!updating)
                row.Draft = source.Text ?? "";
        };
        enabled.IsCheckedChanged += (_, _) =>
        {
            if (!updating)
                row.SetEnabled(enabled.IsChecked == true);
        };
        apply.Click += async (_, _) => await row.ApplyAsync();
        revert.Click += (_, _) => row.Revert();
        remove.Click += (_, _) => row.Remove();
        row.PropertyChanged += (_, _) => Sync();
        Sync();

        return new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 8), Children = { header, source, buttons, error } };
    }

    private static TextBlock Heading(string text) =>
        new() { Text = text, FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 2) };

    private static Control Link(LinkRow link)
    {
        var button = new Button
        {
            Content = $"{link.Label} → {link.Display}",
            Padding = new Thickness(4, 1),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        button.Click += (_, _) => link.Navigate();
        return button;
    }

    private static Control Editor(PropertyRow row)
    {
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        Control input;

        if (row.Kind == ValueKind.Bool)
        {
            var check = new CheckBox { IsChecked = row.Value is BoolValue { Value: true } };
            check.IsCheckedChanged += (_, _) =>
            {
                row.Text = check.IsChecked == true ? "true" : "false";
                row.Commit();
            };
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Value))
                    check.IsChecked = row.Value is BoolValue { Value: true };
            };
            input = check;
        }
        else
        {
            var text = new TextBox { Text = row.Text, IsReadOnly = !row.IsEditable };
            text.TextChanged += (_, _) => row.Text = text.Text ?? "";
            text.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    row.Commit();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    row.Revert();
                    e.Handled = true;
                }
            };
            text.LostFocus += (_, _) => row.Commit();
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Text) && text.Text != row.Text)
                    text.Text = row.Text;
            };
            input = text;
        }

        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Error))
            {
                error.Text = row.Error;
                error.IsVisible = row.Error is not null;
            }
        };

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90,*") };
        var label = new TextBlock { Text = row.Key, VerticalAlignment = VerticalAlignment.Center };
        if (row.IsRuntimeOnly)
        {
            label.FontStyle = FontStyle.Italic;
            label.Foreground = Brushes.Gray;
        }
        var tip = row.IsRuntimeOnly ? "Runtime-only: not saved with the world." : null;
        if (row.Description is { } description)
            tip = tip is null ? description : $"{description}\n{tip}";
        if (tip is not null)
            ToolTip.SetTip(label, tip);
        Grid.SetColumn(input, 1);
        grid.Children.Add(label);
        grid.Children.Add(input);
        return new StackPanel { Children = { grid, error } };
    }
}
