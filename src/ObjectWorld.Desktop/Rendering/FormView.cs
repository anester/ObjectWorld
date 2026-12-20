using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ObjectWorld.Core;
using ObjectWorld.Core.Commands;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Forms;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// A form built from a list of fields (Spec 35). Checked when a field is left and on Submit; Submit writes the
/// values to the target table document, then raises Submitted. Nothing leaves the world by itself.
/// </summary>
public sealed class FormView : ObjectView
{
    /// <summary>How long Submit stays off after raising Submitted without an answer, so a double click sends once.</summary>
    public static readonly TimeSpan Busy = TimeSpan.FromSeconds(2);

    private sealed class Row
    {
        public required FormField Field { get; init; }
        public Control? Input { get; init; }
        public required TextBlock Error { get; init; }
    }

    private readonly StackPanel _fields = new() { Spacing = 8 };
    private readonly TextBlock _info = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false, Foreground = Brushes.DimGray };
    private readonly TextBlock _message = new() { TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly Button _submit = new() { Content = "Submit" };
    private readonly Button _reset = new() { Content = "Reset" };
    private readonly Button _new = new() { Content = "New", IsVisible = false };
    private readonly DispatcherTimer _busy;
    private readonly Border _frame;
    private readonly Dictionary<string, Row> _rows = new(StringComparer.Ordinal);
    private ObjectSnapshot? _snapshot;
    private string _builtFrom = "\0";
    private List<FormField> _definition = [];
    private bool _applying;
    private Dictionary<string, string?> _baseline = [];
    private bool Dirty => !Texts(includeSecrets: true).OrderBy(p => p.Key).SequenceEqual(_baseline.OrderBy(p => p.Key));
    private void Rebase() => _baseline = Texts(includeSecrets: true);
    private string? _loadedKey;
    private WorldValue? _loadedRow;
    private string _shownMessage = "";
    private string _shownError = "";

    public FormView(IRenderContext context, ObjectId id) : base(context, id)
    {
        Context.World.Changed += OnWorldChanged;
        _busy = new DispatcherTimer { Interval = Busy };
        _busy.Tick += (_, _) => { _busy.Stop(); _submit.IsEnabled = true; };
        _submit.Click += (_, _) => Submit();
        _reset.Click += (_, _) => Reset();
        _new.Click += (_, _) => New();
        AutomationProperties.SetName(_submit, "Submit");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(_submit);
        buttons.Children.Add(_reset);
        buttons.Children.Add(_new);
        var body = new StackPanel { Spacing = 8, Margin = new Avalonia.Thickness(8) };
        body.Children.Add(_info);
        body.Children.Add(_fields);
        body.Children.Add(buttons);
        body.Children.Add(_message);
        _frame = new Border { Child = new ScrollViewer { Content = body } };
        // Escape puts every field back to its default (Spec 40.20), unless a drop-down or the like took the key to close itself.
        _frame.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Escape && Interactive && !e.Handled)
            {
                Reset();
                e.Handled = true;
            }
        };
        SetContent(_frame);
    }

    protected override Control InteractiveContent => _frame;

    private bool Interactive => Context.Mode == CanvasMode.Interact && !IsDisposed;

    public string Message => _message.IsVisible ? _message.Text ?? "" : "";
    public bool SubmitEnabled => _submit.IsEnabled;
    public bool ShowsNew => _new.IsVisible;
    public string Info => _info.IsVisible ? _info.Text ?? "" : "";
    public IReadOnlyList<string> FieldNames => [.. _definition.Select(f => f.Name)];

    /// <summary>The error shown under a field, or "".</summary>
    public string ErrorFor(string name) => _rows.TryGetValue(name, out var r) && r.Error.IsVisible ? r.Error.Text ?? "" : "";

    public bool IsRequiredMarked(string name) => _rows.TryGetValue(name, out var r) && r.Field.Required;

    public Control? InputFor(string name) => _rows.TryGetValue(name, out var r) ? r.Input : null;

    /// <summary>The text of a field now (what Submit would use), or null for none.</summary>
    public string? Value(string name) => _rows.TryGetValue(name, out var r) ? Read(r) : null;

    /// <summary>Types into a field, as the user would.</summary>
    public void SetValue(string name, string? text)
    {
        if (!_rows.TryGetValue(name, out var r))
            return;
        Write(r, text ?? "");
        PublishValues();
    }

    /// <summary>Leaves a field: checks it.</summary>
    public string? Leave(string name) => _rows.TryGetValue(name, out var r) ? Validate(r) : null;

    protected override void Update(ObjectSnapshot snapshot)
    {
        _snapshot = snapshot;
        _submit.Content = snapshot.GetProperty("submitText").AsString();
        _reset.Content = snapshot.GetProperty("resetText").AsString();
        _reset.IsVisible = snapshot.GetProperty("showReset").AsBool();
        _new.IsVisible = snapshot.References.ContainsKey("rowSource");
        AutomationProperties.SetName(this, snapshot.Name ?? "Form");
        var json = snapshot.GetProperty("fields").AsString();
        var labelsAbove = snapshot.GetProperty("labelsAbove").AsBool();
        var shape = $"{labelsAbove}|{json}";
        if (shape != _builtFrom)
        {
            _builtFrom = shape;
            Rebuild(json, labelsAbove);
        }
        ShowAnswer(snapshot.GetProperty("message").AsString(), snapshot.GetProperty("error").AsString());
        ShowTargetProblem();
        LoadSelectedRow();
    }

    private void OnWorldChanged(object? sender, WorldChange change)
    {
        if (IsDisposed || _snapshot is null)
            return;
        if (_snapshot.References.TryGetValue("rowSource", out var source) && change.ObjectId == source)
            LoadSelectedRow();
        if (_snapshot.References.TryGetValue("target", out var target) && change.ObjectId == target)
            ShowTargetProblem();
    }

    private void Rebuild(string json, bool labelsAbove)
    {
        _fields.Children.Clear();
        _rows.Clear();
        _definition = FormFields.Parse(json, out var error);
        if (error is not null)
        {
            Say(error, isError: true);
            return;
        }
        foreach (var field in _definition)
        {
            var errorText = new TextBlock { Foreground = Brushes.Firebrick, TextWrapping = TextWrapping.Wrap, IsVisible = false };
            Control? input = field.Type == FormFieldTypes.Note ? null : MakeInput(field);
            var title = new TextBlock
            {
                Text = field.Type == FormFieldTypes.Note ? field.Title : field.Title + (field.Required ? " *" : ""),
                TextWrapping = TextWrapping.Wrap,
                FontWeight = field.Type == FormFieldTypes.Note ? FontWeight.Normal : FontWeight.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
            };
            var line = labelsAbove || input is null
                ? (Panel)new StackPanel { Spacing = 2 }
                : new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            if (field.Type != FormFieldTypes.Bool || input is null)
                line.Children.Add(title);
            if (input is not null)
            {
                AutomationProperties.SetName(input, field.Title);
                line.Children.Add(input);
            }
            var group = new StackPanel { Spacing = 2 };
            group.Children.Add(line);
            if (field.Help.Length > 0 && field.Type != FormFieldTypes.Note)
                group.Children.Add(new TextBlock { Text = field.Help, Foreground = Brushes.Gray, FontSize = 11, TextWrapping = TextWrapping.Wrap });
            group.Children.Add(errorText);
            _fields.Children.Add(group);
            var row = new Row { Field = field, Input = input, Error = errorText };
            _rows[field.Name] = row;
            Write(row, field.Secret ? "" : field.Default);
        }
        Rebase();
        PublishValues();
    }

    private Control MakeInput(FormField field)
    {
        void Attach(Control c, Action<Action> onChange)
        {
            c.LostFocus += (_, _) => { if (_rows.TryGetValue(field.Name, out var r) && Validate(r) is null) RaiseValidate(field.Name); };
        }
        switch (field.Type)
        {
            case FormFieldTypes.Bool:
            {
                var box = new CheckBox { Content = field.Title + (field.Required ? " *" : "") };
                box.IsCheckedChanged += (_, _) => Edited();
                return box;
            }
            case FormFieldTypes.Choice:
            {
                var combo = new ComboBox { ItemsSource = field.Required ? field.ChoiceList : new[] { "" }.Concat(field.ChoiceList).ToList(), MinWidth = 160 };
                combo.SelectionChanged += (_, _) => Edited();
                Attach(combo, _ => { });
                return combo;
            }
            default:
            {
                var box = new TextBox
                {
                    AcceptsReturn = field.Multiline && field.Type == FormFieldTypes.Text,
                    TextWrapping = field.Multiline ? TextWrapping.Wrap : TextWrapping.NoWrap,
                    MinHeight = field.Multiline ? 70 : 0,
                    MinWidth = 160,
                    PasswordChar = field.Secret ? '•' : '\0',
                    PlaceholderText = field.Type == FormFieldTypes.Date ? "yyyy-mm-dd" : "",
                };
                box.TextChanged += (_, _) => Edited();
                Attach(box, _ => { });
                box.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || field.Multiline)
                        return;
                    e.Handled = true;
                    FocusNextOrSubmit(field.Name);
                };
                return box;
            }
        }
    }

    private void Edited()
    {
        if (_applying)
            return;
        PublishValues();
    }

    private void FocusNextOrSubmit(string name)
    {
        var inputs = _definition.Select(f => _rows[f.Name]).Where(r => r.Input is not null).ToList();
        var at = inputs.FindIndex(r => r.Field.Name == name);
        if (at >= 0 && at < inputs.Count - 1)
            inputs[at + 1].Input!.Focus();
        else
            Submit();
    }

    private static string? Read(Row row) => row.Input switch
    {
        CheckBox c => c.IsChecked == true ? "true" : "false",
        ComboBox c => c.SelectedItem as string,
        TextBox t => t.Text,
        _ => null,
    };

    private void Write(Row row, string text)
    {
        _applying = true;
        try
        {
            switch (row.Input)
            {
                case CheckBox c: c.IsChecked = text == "true"; break;
                case ComboBox c: c.SelectedItem = text.Length == 0 && row.Field.Required ? null : text; break;
                case TextBox t: t.Text = text; break;
            }
            row.Error.IsVisible = false;
        }
        finally { _applying = false; }
    }

    /// <summary>Raises Validate with the field just left (null for Submit) and every value but the secret ones.</summary>
    private void RaiseValidate(string? field)
    {
        if (_snapshot is null || !_snapshot.Behaviors.ContainsKey(SlotNames.Validate))
            return;
        var values = Texts(includeSecrets: false).ToDictionary(p => p.Key, p => p.Value is null ? WorldValue.Null : WorldValue.Of(p.Value));
        Context.RaiseObjectEvent(Id, SlotNames.Validate, WorldValue.Map(
        [
            new("field", field is null ? WorldValue.Null : WorldValue.Of(field)),
            new("values", WorldValue.Map(values)),
        ]));
    }

    private string? Validate(Row row)
    {
        var problem = row.Field.Check(Read(row));
        row.Error.Text = problem;
        row.Error.IsVisible = problem is not null;
        return problem;
    }

    /// <summary>The values by field name, as the text the fields hold; secrets are included only when asked for.</summary>
    private Dictionary<string, string?> Texts(bool includeSecrets) =>
        _definition.Where(f => f.Type != FormFieldTypes.Note && (includeSecrets || !f.Secret)).ToDictionary(f => f.Name, f => Read(_rows[f.Name]), StringComparer.Ordinal);

    private static WorldValue Typed(FormField field, string? text)
    {
        if (string.IsNullOrEmpty(text))
            return field.Type == FormFieldTypes.Bool ? WorldValue.Of(false) : WorldValue.Of("");
        return field.Type switch
        {
            FormFieldTypes.Number => WorldValue.Of(double.Parse(text, CultureInfo.InvariantCulture)),
            FormFieldTypes.Bool => WorldValue.Of(text == "true"),
            _ => WorldValue.Of(text),
        };
    }

    private WorldValue TypedMap(bool includeSecrets) => WorldValue.Map(
        _definition.Where(f => f.Type != FormFieldTypes.Note && (includeSecrets || !f.Secret)).Select(f =>
        {
            var text = Read(_rows[f.Name]);
            return new KeyValuePair<string, WorldValue>(f.Name, f.Check(text) is null ? Typed(f, text) : WorldValue.Of(text ?? ""));
        }));

    /// <summary>Keeps the object's <c>values</c> in step with what is typed, so other controls can follow it live.</summary>
    private void PublishValues()
    {
        if (_snapshot is null || !Interactive)
            return;
        Context.Run(new SetPropertyCommand(Id, "values", TypedMap(includeSecrets: false)));
    }

    private void Say(string? text, bool isError)
    {
        _message.Text = text;
        _message.IsVisible = !string.IsNullOrEmpty(text);
        _message.Foreground = isError ? Brushes.Firebrick : Brushes.SeaGreen;
    }

    private void ShowAnswer(string message, string error)
    {
        if (error != _shownError || message != _shownMessage)
        {
            _shownError = error;
            _shownMessage = message;
            if (error.Length > 0)
                Say(error, isError: true);
            else if (message.Length > 0)
                Say(message, isError: false);
            else
                Say(null, false);
            if (error.Length > 0 || message.Length > 0)
            {
                _busy.Stop();
                _submit.IsEnabled = true;
            }
        }
    }

    /// <summary>Tells at design time about fields the target table has no column for.</summary>
    private void ShowTargetProblem()
    {
        string? text = null;
        if (_snapshot is not null && _snapshot.References.TryGetValue("target", out var target) && Context.World.TryGetSnapshot(target) is { } doc
            && doc.GetProperty("kind").AsString() == DocumentKinds.Table)
        {
            var table = DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out _);
            var missing = FormFields.NotInTable(_definition, table).ToList();
            if (missing.Count > 0)
                text = $"The target table has no column for: {string.Join(", ", missing)}. Submit will refuse until they match.";
        }
        _info.Text = text;
        _info.IsVisible = text is not null;
    }

    private ObjectSnapshot? Target() =>
        _snapshot is not null && _snapshot.References.TryGetValue("target", out var t) ? Context.World.TryGetSnapshot(t) : null;

    // ---- Submit ----

    /// <summary>Checks every field, writes to the target table, then raises Submitted. Returns whether it went through.</summary>
    public bool Submit()
    {
        if (!Interactive || _snapshot is null || !_submit.IsEnabled)
            return false;
        Row? first = null;
        foreach (var row in _definition.Select(f => _rows[f.Name]))
        {
            if (Validate(row) is not null)
                first ??= row;
        }
        if (first is not null)
        {
            first.Input?.Focus();
            Say("Fix the marked fields first.", isError: true);
            return false;
        }

        // A Validate behavior answers by setting 'invalid'; what it said about the last values refuses this Submit.
        RaiseValidate(null);
        if (Context.World.TryGetSnapshot(Id)?.GetProperty("invalid").AsString() is { Length: > 0 } invalid)
        {
            Say(invalid, isError: true);
            return false;
        }

        var wrote = false;
        if (Target() is { } doc)
        {
            if (doc.GetProperty("kind").AsString() != DocumentKinds.Table)
                return Refuse("The target isn't a table document.");
            if (doc.GetProperty(PropertyKeys.ReadOnly).AsBool())
                return Refuse("The target document is read only.");
            var table = DocumentTable.Parse(doc.GetProperty("columns").AsString(), doc.GetProperty("content").AsString(), out var parseError);
            if (parseError is not null)
                return Refuse(parseError);
            var texts = Texts(includeSecrets: false);
            var key = _snapshot.GetProperty("key").AsString();
            var mode = _loadedKey is not null ? "update" : _snapshot.GetProperty("mode").AsString();
            var keyValue = _loadedKey ?? (key.Length > 0 && texts.TryGetValue(key, out var kv) ? kv : null);
            if (FormFields.Submit(table, _definition, texts, mode, key, keyValue, _snapshot.GetProperty("upsert").AsBool()) is { } problem)
                return Refuse(problem);
            var result = Context.Run(new SetPropertiesCommand(doc.Id, new Dictionary<string, WorldValue>
            {
                ["columns"] = WorldValue.Of(table.ColumnsText()),
                ["content"] = WorldValue.Of(table.ContentText()),
            }));
            if (!result.Succeeded)
                return Refuse(result.Error ?? "The table can't be written.");
            wrote = true;
        }

        // Names only, never values.
        var names = string.Join(", ", _definition.Where(f => f.Type != FormFieldTypes.Note).Select(f => f.Name));
        Context.World.Activity.Record($"Form submitted (fields: {names})", _snapshot.Name ?? "Form", succeeded: true);

        var bound = _snapshot.Behaviors.ContainsKey(SlotNames.Submitted);
        Context.Run(new SetPropertiesCommand(Id, new Dictionary<string, WorldValue> { ["message"] = WorldValue.Of(""), ["error"] = WorldValue.Of("") }));
        _shownMessage = _shownError = "";
        var data = TypedMap(includeSecrets: true);
        var keep = _snapshot.GetProperty("resetAfterSubmit").AsBool();
        Say(wrote ? "Saved" : null, isError: false);
        if (keep)
            Reset(keepMessage: true);
        else
            Rebase();
        if (bound)
        {
            if (!Context.IsTrusted || Context.IsSafeMode)
                Say((wrote ? "Saved. " : "") + "The Submitted behavior doesn't run in an untrusted world.", isError: false);
            else
            {
                _submit.IsEnabled = false;
                _busy.Stop();
                _busy.Start();
            }
        }
        Context.RaiseObjectEvent(Id, SlotNames.Submitted, data);
        return true;
    }

    private bool Refuse(string why)
    {
        Say(why, isError: true);
        return false;
    }

    /// <summary>Clears the form and the row selection, so the next Submit adds a row.</summary>
    public void New()
    {
        if (_snapshot is not null && _snapshot.References.TryGetValue("rowSource", out var source) && Context.World.TryGetSnapshot(source) is { } grid
            && grid.Properties.ContainsKey("row"))
            Context.Run(new SetPropertyCommand(source, "row", WorldValue.Null));
        _loadedRow = null;
        Reset();
    }

    /// <summary>Puts every field back to its default and forgets the loaded row.</summary>
    public void Reset(bool keepMessage = false)
    {
        foreach (var row in _definition.Select(f => _rows[f.Name]))
            Write(row, row.Field.Secret ? "" : row.Field.Default);
        _loadedKey = null;
        Rebase();
        if (!keepMessage)
            Say(null, false);
        PublishValues();
    }

    // ---- Edit the selected row ----

    private void LoadSelectedRow()
    {
        if (_snapshot is null || !_snapshot.References.TryGetValue("rowSource", out var source) || Context.World.TryGetSnapshot(source) is not { } grid)
            return;
        if (grid.GetProperty("row") is not MapValue row || row.Entries.Count == 0 || Equals(_loadedRow, row))
            return;
        if (Dirty)
        {
            Say("The form has unsaved changes. Submit or Reset it to load the selected row.", isError: true);
            return;
        }
        _loadedRow = row;
        var key = _snapshot.GetProperty("key").AsString();
        _loadedKey = key.Length > 0 && row.Entries.TryGetValue(key, out var kv) && kv is not NullValue ? WorldText(kv) : null;
        foreach (var f in _definition.Where(f => f.Type != FormFieldTypes.Note && !f.Secret))
        {
            if (row.Entries.TryGetValue(f.Name, out var v))
                Write(_rows[f.Name], v is NullValue ? "" : WorldText(v));
        }
        Say(null, false);
        Rebase();
        PublishValues();
    }

    private static string WorldText(WorldValue v) => v switch
    {
        DoubleValue d => d.Value.ToString("R", CultureInfo.InvariantCulture),
        BoolValue b => b.Value ? "true" : "false",
        _ => v.ToString() ?? "",
    };

    public override void Dispose()
    {
        _busy.Stop();
        Context.World.Changed -= OnWorldChanged;
        base.Dispose();
    }
}
