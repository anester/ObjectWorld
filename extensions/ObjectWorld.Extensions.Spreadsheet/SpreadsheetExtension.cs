using ObjectWorld.Core;
using ObjectWorld.Core.Files;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Spreadsheet.SpreadsheetExtension))]

namespace ObjectWorld.Extensions.Spreadsheet;

public sealed class SpreadsheetExtension : IObjectWorldExtension
{
    public const string TypeKey = "spreadsheet.spreadsheet";

    public static ObjectTypeDefinition Definition { get; } = new(TypeKey, "Spreadsheet", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("workbook", ValueKind.String, WorldValue.Of(""), validator: CheckSize)
            {
                Multiline = true,
                Description = "The workbook as JSON (format objectworld-workbook), kept in the file. Empty is a new workbook with one empty sheet. At most 25 MB; edit it in a spreadsheet view, not by hand.",
            },
            new PropertyDefinition(PropertyKeys.ReadOnly, ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Stops edits by people in a view; scripts can still write. It is the file's own read-only mark.",
            },
            new PropertyDefinition(LinkedFileDefinition.FileProperty, ValueKind.String, WorldValue.Of(""))
            {
                Description = "The .owsheet file in this world (or app) that holds the workbook. Clear it to get a new file with the same workbook.",
                WorldFile = true,
                WorldFileTypes = [SheetFiles.TypeId],
            },
            new PropertyDefinition(LinkedFileDefinition.StatusProperty, ValueKind.String, WorldValue.Of(""), persisted: false)
            {
                Description = "Why the file can't be read; empty when it can. The workbook can't be changed while this says something.",
            },
        ], [SlotNames.Changed])
    {
        // Version 2: the workbook is in a file (Spec 41 §10). Loading leaves it here; the library then makes the file.
        SchemaVersion = 2,
        MigrateProperties = (_, _) => { },
        LinkedFile = SheetFiles.Link,
        DescribeChange = SheetChanges.Describe,
        Category = "Data",
        Icon = "Table",
        ExplorerTab = "documents",
        Capabilities = [WorkbookCapability, BuiltInTypes.DataSourceCapability],
    };

    public const string RangeTypeKey = "spreadsheet.range";

    public static ObjectTypeDefinition RangeDefinition { get; } = new(RangeTypeKey, "Spreadsheet range", isVisual: false, isUserCreatable: true, ContainmentKind.None,
        [
            new PropertyDefinition("range", ValueKind.String, WorldValue.Of(""), validator: v => v.AsString().Length > 200 ? "is at most 200 characters." : null)
            {
                Description = "The cells to read: Sheet1!A1:D20, or a defined name. Empty is the used range of the first sheet.",
            },
            new PropertyDefinition("header", ValueKind.Bool, WorldValue.Of(true))
            {
                Description = "The first row of the range holds the column names.",
            },
        ])
    {
        Category = "Data",
        Icon = "Table",
        ExplorerTab = "data",
        Capabilities = [BuiltInTypes.DataSourceCapability],
        ReferenceSlots = [new ReferenceSlotDefinition("workbook") { Description = "The spreadsheet to read.", TargetCapability = WorkbookCapability }],
    };

    public const string ViewTypeKey = "spreadsheet.view";
    public const string WorkbookCapability = "spreadsheet";

    public static ObjectTypeDefinition ViewDefinition { get; } = new(ViewTypeKey, "Spreadsheet view", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(640, 400),
        ])
    {
        Category = "Data",
        Icon = "Table",
        ReferenceSlots = [new ReferenceSlotDefinition("workbook") { Description = "The spreadsheet to show.", TargetCapability = WorkbookCapability }],
    };

    private static string? CheckSize(WorldValue value) =>
        value.AsString().Length > SpreadsheetLimits.MaxWorkbookChars
            ? SpreadsheetLimits.TooLong("The workbook", value.AsString().Length, SpreadsheetLimits.MaxWorkbookChars)
            : null;

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Definition).WithHandle((world, id) => new SpreadsheetObject(world, id)).WithRuntime(context => new SheetDataRuntime(context));
        builder.AddType(RangeDefinition).WithRuntime(context => new SheetDataRuntime(context));
        builder.AddType(ViewDefinition);
        builder.AddRenderer(ViewTypeKey, (context, id) => new SpreadsheetView(context, id));
        builder.AddBindingSource(SheetBindings.Prefix, SheetBindings.Read);
        builder.AddFileType(new FileTypeDefinition(SheetFiles.TypeId, "Spreadsheet", [SheetFiles.Extension]) { Icon = "Table", Template = SheetFiles.Template });
        builder.AddFileType(new FileTypeDefinition(SheetFiles.XlsxTypeId, "Excel workbook", ["xlsx"]) { Icon = "Table" });
        builder.AddFileViewer(SheetFiles.TypeId, file => new SheetFileView(file));
        builder.AddFileEditor(SheetFiles.TypeId, file => new SheetFileView(file));
        builder.AddFileViewer(SheetFiles.XlsxTypeId, file => new XlsxFileView(file));
        builder.AddScriptImport("ObjectWorld.Extensions.Spreadsheet");
        builder.AddHelpResources(typeof(SpreadsheetExtension).Assembly);
    }
}
