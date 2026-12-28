using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using ObjectWorld.Core.Documents;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>Spec 34: the document editor.</summary>
public sealed class DocumentEditorTests : IDisposable
{
    private readonly ShellViewModel _shell;
    private readonly WorldViewHost _host;
    private readonly Window _window;
    private readonly DocumentEditorObject _editor;
    private readonly DocumentObject _doc;
    private readonly DocumentEditorView _view;

    public DocumentEditorTests()
    {
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
            [BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source]));
        _shell = new ShellViewModel(() => environment.CreateWorld());
        _host = new WorldViewHost(_shell, environment.CreateRenderers());
        _window = new Window { Content = _host.DesktopCanvas, Width = 800, Height = 600 };
        _window.Show();
        _doc = _shell.World.Create<DocumentObject>("Notes");
        _editor = _shell.World.Create<DocumentEditorObject>("Editor");
        _editor.SetReference("document", _doc);
        _view = Assert.IsType<DocumentEditorView>(_host.Views[_editor.Id]);
        _shell.Mode = CanvasMode.Interact;
        Settle();
    }

    public void Dispose()
    {
        _window.Close();
        _host.Dispose();
        _shell.World.Close();
    }

    private void Settle()
    {
        for (var i = 0; i < 3; i++)
        {
            _shell.Dispatcher().RunPending();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private void Kind(string kind, string content = "", string columns = "")
    {
        _doc.Kind = kind;
        _doc.Columns = columns;
        _doc.Content = content;
        Settle();
    }

    [AvaloniaFact]
    public void TypingIsStored_WhenCommitted()
    {
        Kind("text", "one");
        Assert.Equal("one", _view.Editor.Text);
        _view.Editor.Text = "two";
        _view.Commit();
        Settle();
        Assert.Equal("two", _doc.Content);
    }

    [AvaloniaFact]
    public void AChangeFromOutside_ShowsInTheEditor()
    {
        Kind("text", "one");
        _doc.Content = "three";
        Settle();
        Assert.Equal("three", _view.Editor.Text);
    }

    [AvaloniaFact]
    public void ATooLargeDocument_IsRefusedWithAMessage_AndNotStored()
    {
        Kind("text", "small");
        _view.Editor.Text = string.Concat(Enumerable.Repeat(new string('x', 99) + "\n", DocumentLimits.MaxDocumentChars / 100 + 1));
        _view.Commit();
        Settle();
        Assert.Equal("small", _doc.Content);
        Assert.Contains("A document can be at", _view.Message);
    }

    [AvaloniaFact]
    public void Markdown_ShowsAPreview_AndHtmlPreviewDropsScriptsAndImages()
    {
        Kind("markdown", "# Title\n\nHello **world**");
        Assert.True(_view.ShowsPreview);
        Assert.Equal("# Title\n\nHello **world**", _view.Preview.Markdown);

        Kind("html", "<h1>Hi</h1><script>alert(1)</script><p>Text <a href=\"javascript:x()\">bad</a> <a href=\"https://example.invalid/a\">ok</a></p><img src=\"http://127.0.0.1:9/x.png\" alt=\"pic\">");
        var md = _view.Preview.Markdown;
        Assert.DoesNotContain("alert", md);
        Assert.DoesNotContain("javascript", md);
        Assert.DoesNotContain("127.0.0.1", md);
        Assert.Contains("[ok](https://example.invalid/a)", md);
        Assert.Contains("[image: pic]", md);
        Assert.StartsWith("# Hi", md);
    }

    [AvaloniaFact]
    public void Xml_ShowsTheProblem_AndFormats()
    {
        Kind("xml", "<a><b></a>");
        Assert.Contains("Line 1", _view.Message);
        Assert.True(_view.CanFormat);

        Kind("xml", "<a><b>1</b></a>");
        Assert.Equal("", _view.Message);
        _view.Editor.Text = "<a><b>1</b><c/></a>";
        Assert.Equal("", _view.Message);
        Assert.Contains("\n  <b>1</b>", DocumentText.FormatXml(_view.Editor.Text).Replace("\r", ""));
    }

    [AvaloniaFact]
    public void ASecretLookingText_GetsAWarning()
    {
        Kind("text", "");
        _view.Editor.Text = "password = hunter2hunter2";
        Assert.Contains("Secrets", _view.Warning);
        _view.Editor.Text = "just notes";
        Assert.Equal("", _view.Warning);
    }

    [AvaloniaFact]
    public void ATable_CopiesAndPastesRanges_AsTabSeparatedText_AllOrNothing()
    {
        Kind("table", "a,1\nb,2\nc,3\n", "name:text\nqty:number");
        Assert.Equal("a\t1\nb\t2", _view.Grid.CopyRange(0, 0, 1, 1).Replace("\r", "").TrimEnd('\n'));

        // A range pasted lower down adds the rows it needs.
        Assert.True(_view.Grid.PasteAt(2, 0, "x\t10\ny\t20\n"));
        Settle();
        Assert.Equal(4, _view.Table.Rows.Count);
        Assert.Equal("a,1\nb,2\nx,10\ny,20\n", _doc.Content.Replace("\r", ""));

        // One cell the column can't hold refuses everything, and the table is as it was.
        Assert.False(_view.Grid.PasteAt(0, 0, "z\t30\nw\tmany\n"));
        Assert.Contains("isn't a number", _view.Message);
        Assert.Equal("a,1\nb,2\nx,10\ny,20\n", _doc.Content.Replace("\r", ""));

        // Too wide for the columns from there.
        Assert.False(_view.Grid.PasteAt(0, 1, "1\t2\n"));
        Assert.Contains("fit", _view.Message);
    }

    [AvaloniaFact]
    public void ATable_RenamesAndReordersColumns_WithTheirCells()
    {
        Kind("table", "a,1\nb,2\n", "name:text\nqty:number");
        Assert.True(_view.Grid.RenameColumn(1, "count"));
        Assert.Equal("name:text\ncount:number", _doc.Columns.Replace("\r", ""));
        Assert.False(_view.Grid.RenameColumn(1, "name"));
        Assert.Contains("already", _view.Message);
        Assert.False(_view.Grid.RenameColumn(1, "  "));

        Assert.True(_view.Grid.MoveColumn(1, 0));
        Settle();
        Assert.Equal("count:number\nname:text", _doc.Columns.Replace("\r", ""));
        Assert.Equal("1,a\n2,b\n", _doc.Content.Replace("\r", ""));
        Assert.False(_view.Grid.MoveColumn(0, 0));
        Assert.False(_view.Grid.MoveColumn(0, 5));
    }

    [AvaloniaFact]
    public void ATable_ImportsCsv_ReplacingOrAppending_AndFreezesItsFirstColumn()
    {
        Kind("table", "", "");
        Assert.True(_view.Grid.ImportCsv("city;pop;note\nOslo;700000;cold\nRome;2800000;\n", header: true, replace: true));
        Settle();
        Assert.Equal("city:text\npop:number\nnote:text", _doc.Columns.Replace("\r", ""));
        Assert.Equal(2, _view.Table.Rows.Count);

        // Same width: rows are added under the others; a different width is refused.
        Assert.True(_view.Grid.ImportCsv("Paris,2100000,mild\n", header: false, replace: false));
        Assert.Equal(3, _view.Table.Rows.Count);
        Assert.False(_view.Grid.ImportCsv("Paris,2100000\n", header: false, replace: false));
        Assert.False(_view.Grid.ImportCsv("Lima,many,x\n", header: false, replace: false)); // not a number
        Assert.Equal(3, _view.Table.Rows.Count);
        Assert.False(_view.Grid.ImportCsv("", header: true, replace: true));

        // Without a header the columns are named for their place; clashing names are made different.
        Assert.True(_view.Grid.ImportCsv("a,a,\n1,2,3\n", header: true, replace: true));
        Assert.Equal(["a", "a2", "column3"], _view.Table.Columns.Select(c => c.Name));

        _view.Grid.FreezeFirstColumn = true;
        Settle();
        Assert.True(_view.Grid.FreezeFirstColumn);
        _view.Grid.FreezeFirstColumn = false;
    }

    [AvaloniaFact]
    public void ATable_ShowsAGrid_AndEditsCells_WithTypeChecks()
    {
        Kind("table", "a,1\nb,2\n", "name:text\nqty:number");
        Assert.True(_view.ShowsGrid);
        Assert.Equal(2, _view.Table.Rows.Count);

        Assert.True(_view.Grid.SetCell(0, 1, "5"));
        Settle();
        Assert.Equal("a,5\nb,2\n", _doc.Content.Replace("\r", ""));

        Assert.False(_view.Grid.SetCell(0, 1, "many"));
        Assert.Contains("isn't a number", _view.Message);
        Assert.Equal("a,5\nb,2\n", _doc.Content.Replace("\r", ""));

        Assert.True(_view.Grid.AddRow());
        Assert.Equal(3, _view.Table.Rows.Count);
        Assert.True(_view.Grid.RemoveRow(2));
        Assert.True(_view.Grid.AddColumn("note"));
        Assert.Equal("name:text\nqty:number\nnote:text", _doc.Columns.Replace("\r", ""));
        Assert.True(_view.Grid.RemoveColumn(2));
        Assert.Equal("name:text\nqty:number", _doc.Columns.Replace("\r", ""));
        Assert.False(_view.Grid.AddColumn("name"));
    }

    [AvaloniaFact]
    public void AReadOnlyDocument_CantBeEdited()
    {
        Kind("table", "a,1\n", "name:text\nqty:number");
        _doc.ReadOnly = true;
        Settle();
        Assert.False(_view.Grid.SetCell(0, 1, "9"));
        Assert.False(_view.Grid.AddRow());
    }

    [AvaloniaFact]
    public void CsvImport_GuessesTypes_AndRoundTrips()
    {
        var table = DocumentText.ImportCsv("name;qty;ok;day\nx;1.5;true;2026-01-02\ny;;false;2026-02-03\n", ';', hasHeader: true);
        Assert.Equal(
            [DocumentColumnType.Text, DocumentColumnType.Number, DocumentColumnType.Bool, DocumentColumnType.Date],
            table.Columns.Select(c => c.Type));
        Assert.Equal(2, table.Rows.Count);
        Assert.Null(table.Rows[1][1]);
        Assert.Equal("name,qty,ok,day\nx,1.5,true,2026-01-02\ny,,false,2026-02-03\n", DocumentText.ExportCsv(table).Replace("\r", ""));
        Assert.Null(table.Validate());
    }
}
