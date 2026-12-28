using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ObjectWorld.Core.Files;
using ObjectWorld.Extensibility.Avalonia;

namespace ObjectWorld.Extensions.Spreadsheet;

/// <summary>An <c>.owsheet</c> file in its own window or a File browser: the same pane as the Spreadsheet view's.</summary>
public sealed class SheetFileView : DockPanel, IWorkbookSource, IDisposable
{
    private readonly IFileContext _file;
    private readonly TextBlock _note = new() { Margin = new Avalonia.Thickness(8, 4), IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private string? _text;
    private string? _problem;

    public SheetFileView(IFileContext file)
    {
        _file = file;
        Pane = new WorkbookPane(this);
        SetDock(_note, Dock.Bottom);
        Children.Add(_note);
        Children.Add(Pane);
        file.Changed += OnFileChanged;
        Read();
        Pane.Reload();
    }

    public WorkbookPane Pane { get; }
    public string NoteText => _note.IsVisible ? _note.Text ?? "" : "";

    string? IWorkbookSource.Text => _text;
    string? IWorkbookSource.Problem => _problem;
    bool IWorkbookSource.IsReadOnly => _file.IsReadOnly;

    string? IWorkbookSource.Save(string text)
    {
        if (text.Length > SpreadsheetLimits.MaxWorkbookChars)
            return SpreadsheetLimits.TooLong("The workbook", text.Length, SpreadsheetLimits.MaxWorkbookChars);
        var before = _text;
        _text = text; // so the change this makes isn't loaded again
        if (_file.Save(SheetFiles.ToBytes(text), out var error)) return null;
        _text = before;
        return error ?? "The change was refused.";
    }

    void IWorkbookSource.ReportError(string message) => Note(message, Brushes.Firebrick);
    void IWorkbookSource.ShowInfo(string message) => Note(message, null);

    private void Note(string message, IBrush? brush)
    {
        _note.Text = message;
        if (brush is null) _note.ClearValue(TextBlock.ForegroundProperty);
        else _note.Foreground = brush;
        _note.IsVisible = true;
    }

    private void Read()
    {
        (_text, _problem) = (null, null);
        try
        {
            if (_file.Size > SheetFiles.MaxBytes)
            {
                _problem = $"'{_file.Name}' is too large for a spreadsheet.";
                return;
            }
            using var stream = _file.OpenRead();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            _text = SheetFiles.ReadText(_file.Name, copy.ToArray());
        }
        catch (Exception ex) when (ex is IOException or WorldFileException) { _problem = ex.Message; }
    }

    private void OnFileChanged(object? sender, EventArgs e)
    {
        Read();
        Pane.Reload();
    }

    public void Dispose() => _file.Changed -= OnFileChanged;
}

/// <summary>An <c>.xlsx</c> file: it is imported into a new spreadsheet file beside it, and never changed.</summary>
public sealed class XlsxFileView : StackPanel
{
    private readonly IFileContext _file;
    private readonly Button _import = new() { Content = "Import as a spreadsheet" };
    private readonly TextBlock _result = new() { TextWrapping = TextWrapping.Wrap };

    public XlsxFileView(IFileContext file)
    {
        _file = file;
        Margin = new Avalonia.Thickness(16);
        Spacing = 12;
        HorizontalAlignment = HorizontalAlignment.Left;
        Children.Add(new TextBlock
        {
            Text = "An Excel workbook. Import makes a spreadsheet file (.owsheet) beside it, which can be shown and edited here. This file stays as it is.",
            TextWrapping = TextWrapping.Wrap,
        });
        AutomationProperties.SetName(_import, "Import as a spreadsheet");
        _import.Click += (_, _) => Import();
        Children.Add(_import);
        Children.Add(_result);
    }

    public string ResultText => _result.Text ?? "";

    public bool Import()
    {
        try
        {
            if (_file.Size > SpreadsheetLimits.MaxImportFileBytes)
            {
                _result.Text = $"'{_file.Name}' is too large to import: the limit is {SpreadsheetLimits.MaxImportFileBytes / (1024 * 1024)} MB.";
                return false;
            }
            using var stream = _file.OpenRead();
            using var copy = new MemoryStream();
            stream.CopyTo(copy);
            var book = Xlsx.Read(copy.ToArray(), out var report);
            Formulas.WorkbookEngine.For(book).RecalculateAll();
            var name = Path.GetFileNameWithoutExtension(_file.Name) + "." + SheetFiles.Extension;
            if (_file.CreateBeside(name, SheetFiles.TypeId, SheetFiles.ToBytes(WorkbookSerializer.Write(book))) is { } refused)
            {
                _result.Text = refused;
                return false;
            }
            _result.Text = XlsxFiles.Describe(_file.Name, report, "imported");
            return true;
        }
        catch (Exception ex) when (ex is IOException or XlsxException or WorkbookException or WorkbookFormatException)
        {
            _result.Text = $"Can't import '{_file.Name}': {ex.Message}";
            return false;
        }
    }
}
