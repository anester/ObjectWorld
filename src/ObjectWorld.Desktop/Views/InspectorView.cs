using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Schema;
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

    /// <param name="dialogs">Enables the Browse… button on file and folder path properties.</param>
    public InspectorView(InspectorViewModel inspector, IDialogService? dialogs = null)
    {
        _inspector = inspector;
        _dialogs = dialogs;
        Content = _root;
        inspector.RowsReplaced += (_, _) => Build();
        inspector.PropertyChanged += (_, _) => RefreshDynamic();
        Build();
    }

    /// <summary>Expanded state per section name, kept for the session so each object opens the same way.</summary>
    private static readonly Dictionary<string, bool> Expanded = InspectorSections.All.ToDictionary(s => s.Name, s => !s.Collapsed);

    private readonly IDialogService? _dialogs;
    private readonly TextBlock _typeName = new() { Foreground = Brushes.Gray, FontSize = 12 };
    private readonly TextBlock _airspace = new()
    {
        Foreground = new SolidColorBrush(Color.FromRgb(0xB2, 0x5E, 0x09)),
        FontSize = 12,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(4, 2, 0, 0),
        IsVisible = false,
    };

    /// <summary>The "shown behind the browser" warning; for tests.</summary>
    public TextBlock AirspaceWarning => _airspace;
    private TextBox? _nameBox;

    /// <summary>The section expanders currently shown, by name; for tests.</summary>
    public IReadOnlyDictionary<string, Expander> Sections => _sections;
    private readonly Dictionary<string, Expander> _sections = [];

    private void Build()
    {
        _root.Children.Clear();
        _sections.Clear();
        _nameBox = null;
        _root.Children.Add(Header());

        if (_inspector.IsWorld)
        {
            AddSection(InspectorSections.Content, _inspector.Properties.Select(Row));
            _root.Children.Add(Help("Nothing is selected. Add objects from the Controls, Data views, Connections and Queries menus, then select one to edit it."));
            RefreshDynamic();
            return;
        }
        if (!_inspector.HasSelection)
        {
            _root.Children.Add(new TextBlock { Text = "Nothing selected.", Foreground = Brushes.Gray });
            return;
        }

        if (_inspector.Actions.Count > 0)
        {
            var actions = new WrapPanel { Margin = new Thickness(0, 2, 0, 4) };
            foreach (var action in _inspector.Actions)
                actions.Children.Add(ActionButton(action));
            _root.Children.Add(actions);
        }

        var rows = _inspector.Properties.ToLookup(r => r.Section);
        AddSection(InspectorSections.Content, rows[InspectorSections.Content].Select(Row));
        AddSection(InspectorSections.Data, [.. _inspector.ReferenceSlots.Select(ReferencePicker), .. rows[InspectorSections.Data].Select(Row)]);
        _behaviors.Children.Clear();
        foreach (var row in _inspector.Behaviors)
            _behaviors.Children.Add(BehaviorEditor(row, _inspector.LanguageProvider?.Invoke()));
        if (_behaviors.Children.Count > 0)
            AddSection(InspectorSections.Behaviors, [_behaviors]);
        AddSection(InspectorSections.Status, rows[InspectorSections.Status].Select(Row));
        AddSection(InspectorSections.Layout, rows[InspectorSections.Layout].Select(Row));
        // Sections a type names itself (PropertyDefinition.Section), after the standard ones.
        foreach (var custom in rows.Where(g => InspectorSections.All.All(s => s.Name != g.Key)))
            AddSection(custom.Key, custom.Select(Row));
        AddSection(InspectorSections.Advanced, [_identity, Help("Links"), _links]);
        RefreshDynamic();
    }

    /// <summary>Name (editable in place) and the friendly type name; "World" when nothing is selected.</summary>
    private Control Header()
    {
        var panel = new StackPanel { Spacing = 0, Margin = new Thickness(0, 0, 0, 4) };
        if (_inspector.NameRow is { } nameRow)
        {
            var name = _nameBox = new TextBox
            {
                Text = nameRow.Text,
                FontSize = 16,
                FontWeight = FontWeight.SemiBold,
                PlaceholderText = $"Unnamed {_inspector.TypeName}",
                Padding = new Thickness(4, 2),
            };
            ToolTip.SetTip(name, "The object's name, used by scripts: World.Find(\"name\"). Enter to apply.");
            name.TextChanged += (_, _) => nameRow.Text = name.Text ?? "";
            name.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter) { nameRow.Commit(); e.Handled = true; }
                else if (e.Key == Key.Escape) { nameRow.Revert(); e.Handled = true; }
            };
            name.LostFocus += (_, _) => nameRow.Commit();
            nameRow.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(PropertyRow.Text) && name.Text != nameRow.Text)
                    name.Text = nameRow.Text;
            };
            panel.Children.Add(WithIcon(name));
        }
        else
        {
            panel.Children.Add(WithIcon(new TextBlock { Text = _inspector.IsWorld ? "World" : "", FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }));
        }
        _typeName.Margin = new Thickness(4, 2, 0, 0);
        (_typeName.Parent as Panel)?.Children.Remove(_typeName); // still in the previous header
        panel.Children.Add(_typeName);
        (_airspace.Parent as Panel)?.Children.Remove(_airspace);
        panel.Children.Add(_airspace);
        return panel;
    }

    private Control WithIcon(Control title)
    {
        var icon = Icons.Create(_inspector.Icon, 20);
        icon.Margin = new Thickness(0, 0, 8, 0);
        icon.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(icon, Dock.Left);
        return new DockPanel { Children = { icon, title } };
    }

    /// <summary>Adds a collapsible section, unless it would be empty.</summary>
    private void AddSection(string name, IEnumerable<Control> content)
    {
        var children = content.ToList();
        if (children.Count == 0)
            return;
        var body = new StackPanel { Spacing = 6, Margin = new Thickness(0, 4, 0, 4) };
        foreach (var child in children)
        {
            (child.Parent as Panel)?.Children.Remove(child); // reused controls still sit in the previous section
            body.Children.Add(child);
        }
        var expander = new Expander
        {
            Header = new TextBlock { Text = name, FontWeight = FontWeight.SemiBold },
            Content = body,
            IsExpanded = Expanded.GetValueOrDefault(name, true),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(6, 2),
        };
        expander.PropertyChanged += (_, e) =>
        {
            if (e.Property == Expander.IsExpandedProperty)
                Expanded[name] = expander.IsExpanded;
        };
        _sections[name] = expander;
        _root.Children.Add(expander);
    }

    private Control Row(PropertyRow row)
    {
        var editor = row.Key == PropertyKeys.Dock && row.Kind == ValueKind.String ? DockPicker(row)
            : row.IsSecret ? SecretEditor(row)
            : row.Collection is { } collection ? CollectionEditorView(row, collection)
            : row.IsMultiline ? MultilineEditor(row)
            : Editor(row, _dialogs);
        var hint = Help("");
        hint.FontStyle = FontStyle.Italic;
        var bindings = new StackPanel { Spacing = 2 };
        void Sync()
        {
            editor.IsEnabled = row.DisabledHint is null && !row.IsBound;
            hint.Text = row.DisabledHint ?? row.Note ?? "";
            hint.IsVisible = hint.Text.Length > 0;
        }
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(PropertyRow.DisabledHint) or nameof(PropertyRow.Note) or nameof(PropertyRow.IsBound))
                Sync();
            if (e.PropertyName is nameof(PropertyRow.Bindings) or nameof(PropertyRow.BindError))
                ShowBindings(row, bindings);
        };
        Sync();
        ShowBindings(row, bindings);
        var panel = new StackPanel { Children = { editor, hint, bindings } };
        if (row.IsRuntimeOnly || _dialogs is not { } dialogs)
            return panel;

        var bind = new Button { Content = "fx", FontSize = 10, Padding = new Thickness(4, 0), Margin = new Thickness(4, 4, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        ToolTip.SetTip(bind, "Bind…");
        AutomationProperties.SetName(bind, $"Bind {row.Label}");
        bind.Click += async (_, _) => await _inspector.BindAsync(row, dialogs);
        DockPanel.SetDock(bind, Dock.Right);
        return new DockPanel { Children = { bind, panel } };
    }

    /// <summary>Under a bound property: what it follows, any mistake, and Remove binding.</summary>
    private void ShowBindings(PropertyRow row, StackPanel panel)
    {
        panel.Children.Clear();
        foreach (var binding in row.Bindings)
        {
            var target = binding.Key == row.Key ? "Bound to" : $"{binding.Key[(row.Key.Length + 1)..]} bound to";
            panel.Children.Add(Help($"{target} {binding.Text}{(binding.Enabled ? "" : " (switched off)")}"));
            if (binding.Error is { } error)
                panel.Children.Add(new TextBlock { Text = error, Foreground = ErrorBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            else if (binding.Note is { } note)
                panel.Children.Add(Help(note));
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            if (!binding.Enabled)
            {
                var enable = new Button { Content = "Enable binding", FontSize = 11 };
                enable.Click += (_, _) => _inspector.EnableBinding(row, binding.Key);
                buttons.Children.Add(enable);
            }
            var remove = new Button { Content = "Remove binding", FontSize = 11 };
            AutomationProperties.SetName(remove, $"Remove binding {binding.Key}");
            remove.Click += (_, _) => _inspector.RemoveBinding(row, binding.Key);
            buttons.Children.Add(remove);
            panel.Children.Add(buttons);
        }
        if (row.BindError is { } refused)
            panel.Children.Add(new TextBlock { Text = refused, Foreground = ErrorBrush, FontSize = 12, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>Puts the cursor in the name box, e.g. after the explorer's Rename.</summary>
    public void FocusName()
    {
        if (_nameBox is null)
            return;
        _nameBox.Focus();
        _nameBox.SelectAll();
    }

    private void RefreshDynamic()
    {
        if (!_inspector.HasSelection && !_inspector.IsWorld)
            return;

        _typeName.Text = _inspector.IsWorld ? "World settings" : _inspector.TypeName;
        _airspace.Text = _inspector.AirspaceWarning;
        _airspace.IsVisible = _inspector.AirspaceWarning is not null;
        if (_inspector.IsWorld)
            return;
        _identity.Text = $"ID: {_inspector.Id}\nType key: {_inspector.TypeKey}\nRevision: {_inspector.Revision}";

        _links.Children.Clear();
        if (_inspector.Parent is { } parent)
            _links.Children.Add(Link(parent));
        foreach (var reference in _inspector.References)
            _links.Children.Add(Link(reference));
        if (_links.Children.Count == 0)
            _links.Children.Add(new TextBlock { Text = "none", Foreground = Brushes.Gray });
    }

    /// <summary>A property's description as small gray text under its editor.</summary>
    private static TextBlock Help(string text) =>
        new() { Text = text, FontSize = 11, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };

    /// <summary>The row's readable label; the key and runtime-only note are in its tooltip, so scripts can be written from it.</summary>
    private static TextBlock Label(PropertyRow row)
    {
        var label = new TextBlock { Text = row.Label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        if (row.IsRuntimeOnly)
        {
            label.FontStyle = FontStyle.Italic;
            label.Foreground = Brushes.Gray;
        }
        ToolTip.SetTip(label, row.IsRuntimeOnly ? $"{row.Key}\nRuntime-only: not saved with the world." : row.Key);
        return label;
    }

    /// <summary>Label, editor, then the description and any error underneath.</summary>
    private static Control Labeled(PropertyRow row, Control input, params Control[] below)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*") };
        var label = Label(row);
        label.Margin = new Thickness(0, 0, 6, 0);
        Grid.SetColumn(input, 1);
        grid.Children.Add(label);
        grid.Children.Add(input);
        var panel = new StackPanel { Children = { grid } };
        foreach (var control in below)
            panel.Children.Add(control);
        if (row.Description is { } description)
            panel.Children.Add(Help(description));
        return panel;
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

        return Labeled(row, picker, hint);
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

        var label = new TextBlock { Text = PropertyDefinition.Humanize(slot.Name), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 6, 0) };
        ToolTip.SetTip(label, slot.Name);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,Auto") };
        Grid.SetColumn(picker, 1);
        Grid.SetColumn(go, 2);
        grid.Children.Add(label);
        grid.Children.Add(picker);
        grid.Children.Add(go);
        var panel = new StackPanel { Children = { grid, error } };
        if (slot.Description is { } description)
            panel.Children.Add(Help(description));
        return panel;
    }

    /// <summary>Long text: Enter inserts a newline; Ctrl+Enter or leaving the box applies; Escape reverts.</summary>
    private static Control MultilineEditor(PropertyRow row)
    {
        var text = new Code.CodeEditor(language: null, automationName: row.Key)
        {
            Text = row.Text,
            WordWrap = true,
            ShowLineNumbers = false,
            MinHeight = 60,
            MaxHeight = 240,
        };
        ToolTip.SetTip(text, "Ctrl+Enter or click away to apply, Escape to revert.");
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };

        text.TextChanged += (_, _) => row.Text = text.Text ?? "";
        // Tunnel: the editor's text area handles Enter itself before a bubbling handler would see it.
        text.AddHandler(KeyDownEvent, (_, e) =>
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
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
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

        return WithHelp(row, new StackPanel { Spacing = 2, Children = { Label(row), text, error } });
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

        return WithHelp(row, new StackPanel { Spacing = 2, Children = { Label(row), entries, buttons, error } });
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

    private static Control WithHelp(PropertyRow row, StackPanel panel)
    {
        if (row.Description is { } description)
            panel.Children.Add(Help(description));
        return panel;
    }

    private static Control ActionButton(ActionRow action)
    {
        var button = new Button { Content = action.Label, Margin = new Thickness(0, 0, 4, 4) };
        ToolTip.SetTip(button, "Runs now, even in an untrusted world. The result appears in the workspace output.");
        button.Click += async (_, _) => await action.RunAsync();
        action.PropertyChanged += (_, _) => button.IsEnabled = !action.IsRunning;
        return button;
    }

    private static Control BehaviorEditor(BehaviorSlotRow row, ObjectWorld.Scripting.Language.ScriptLanguageService? language)
    {
        var enabled = new CheckBox { Content = "enabled", Margin = new Thickness(8, 0, 0, 0) };
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new TextBlock { Text = row.Slot, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center }, enabled },
        };

        var source = new Code.CodeEditor("C#", $"Behavior {row.Slot}")
        {
            Text = row.Draft,
            MinHeight = 80,
            MaxHeight = 240,
        };
        ToolTip.SetTip(source, "C# statements. Globals: World, Self, Event, Help, Print, CancellationToken. Ctrl+Space completes.");
        if (language is not null)
            _ = new Code.CodeCompletion(source, language, typeof(ObjectWorld.Scripting.BehaviorGlobals)) { WorldContext = row.CompletionContext };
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



    /// <summary>
    /// The dock picker (Spec 9 §5): a cross of toggle buttons (top, left, fill, right, bottom) with
    /// Center and None beside it, instead of a dropdown.
    /// </summary>
    private static Control DockPicker(PropertyRow row)
    {
        var buttons = new List<(string Value, ToggleButton Button)>();
        ToggleButton Make(string value, string glyph, int column, int gridRow)
        {
            var button = new ToggleButton { Content = glyph, Width = 30, Height = 24, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, Margin = new Thickness(1) };
            ToolTip.SetTip(button, $"Dock {value}");
            Avalonia.Automation.AutomationProperties.SetName(button, $"Dock {value}");
            button.Click += (_, _) =>
            {
                row.Text = value;
                row.Commit();
                Sync();
            };
            Grid.SetColumn(button, column);
            Grid.SetRow(button, gridRow);
            buttons.Add((value, button));
            return button;
        }
        var cross = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto") };
        cross.Children.Add(Make(DockModes.Top, "▀", 1, 0));
        cross.Children.Add(Make(DockModes.Left, "▌", 0, 1));
        cross.Children.Add(Make(DockModes.Fill, "█", 1, 1));
        cross.Children.Add(Make(DockModes.Right, "▐", 2, 1));
        cross.Children.Add(Make(DockModes.Bottom, "▄", 1, 2));
        var side = new StackPanel { Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var center = Make(DockModes.Center, "Center", 0, 0);
        var none = Make(DockModes.None, "None", 0, 0);
        center.Width = none.Width = 60;
        side.Children.Add(center);
        side.Children.Add(none);
        void Sync()
        {
            foreach (var (value, button) in buttons)
                button.IsChecked = string.Equals(row.Value.AsString(), value, StringComparison.OrdinalIgnoreCase);
        }
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Value))
                Sync();
        };
        Sync();
        var error = new TextBlock { Foreground = ErrorBrush, TextWrapping = TextWrapping.Wrap, FontSize = 12, IsVisible = false };
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Error))
                (error.Text, error.IsVisible) = (row.Error, row.Error is not null);
        };
        return Labeled(row, new StackPanel { Orientation = Orientation.Horizontal, Children = { cross, side } }, error);
    }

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

    private static Control Editor(PropertyRow row, IDialogService? dialogs = null)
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
        else if (row.WorldFiles is not null)
            input = WorldFileEditor(row, dialogs);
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
            if (row.PathHint != PathHint.None && dialogs is not null && row.IsEditable)
                input = WithBrowse(row, text, dialogs);
            if (row.Key == PropertyKeys.Mounts && dialogs is not null && row.IsEditable)
            {
                var edit = new Button { Content = "Edit…", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Stretch };
                Avalonia.Automation.AutomationProperties.SetName(edit, "Edit mounts");
                edit.Click += async (_, _) =>
                {
                    var json = await dialogs.EditMountsAsync(row.Text);
                    if (json is not null && row.Settle is { } settle)
                        json = await settle(json);
                    if (json is null)
                        return;
                    row.Text = json;
                    row.Commit();
                };
                text.IsReadOnly = true; // the dialog asks for the folders of those that become required
                DockPanel.SetDock(edit, Dock.Right);
                input = new DockPanel { Children = { edit, text } };
            }
        }

        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.Error))
            {
                error.Text = row.Error;
                error.IsVisible = row.Error is not null;
            }
        };

        return Labeled(row, input, error);
    }

    /// <summary>The path of one of the world's files, with a Choose… button.</summary>
    private static Control WorldFileEditor(PropertyRow row, IDialogService? dialogs)
    {
        var path = new TextBox { Text = row.FilePath, IsReadOnly = true, PlaceholderText = "No file" };
        Avalonia.Automation.AutomationProperties.SetName(path, row.Label);
        row.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PropertyRow.FilePath))
                path.Text = row.FilePath;
        };
        if (dialogs is null || row.IsRuntimeOnly)
            return path;
        var choose = new Button { Content = "Choose…", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(choose, $"Choose {row.Label}");
        ToolTip.SetTip(choose, "Choose one of the world's files");
        choose.Click += async (_, _) => await row.ChooseFileAsync(dialogs);
        DockPanel.SetDock(choose, Dock.Right);
        return new DockPanel { Children = { choose, path } };
    }

    /// <summary>The path box with a Browse… button that opens the file or folder picker.</summary>
    private static Control WithBrowse(PropertyRow row, TextBox text, IDialogService dialogs)
    {
        var browse = new Button { Content = "Browse…", Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Stretch };
        Avalonia.Automation.AutomationProperties.SetName(browse, $"Browse for {row.Label}");
        ToolTip.SetTip(browse, row.PathHint == PathHint.Folder ? "Choose a folder" : "Choose a file");
        browse.Click += async (_, _) => await row.BrowseAsync(dialogs);
        DockPanel.SetDock(browse, Dock.Right);
        return new DockPanel { Children = { browse, text } };
    }
}
