using ObjectWorld.Core;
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
                Description = "The workbook as JSON (format objectworld-workbook). Empty is a new workbook with one empty sheet. At most 25 MB; edit it in a spreadsheet view, not by hand.",
            },
            new PropertyDefinition(PropertyKeys.ReadOnly, ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Stops edits by people in a view; scripts can still write.",
            },
        ])
    {
        Category = "Data",
        Icon = "Table",
        Capabilities = [WorkbookCapability],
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
        builder.AddType(Definition).WithHandle((world, id) => new SpreadsheetObject(world, id));
        builder.AddType(ViewDefinition);
        builder.AddRenderer(ViewTypeKey, (context, id) => new SpreadsheetView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.Spreadsheet");
        builder.AddHelpResources(typeof(SpreadsheetExtension).Assembly);
    }
}

/// <summary>Script handle for a Spreadsheet.</summary>
public sealed class SpreadsheetObject(WorldRuntime world, ObjectId id) : ObjectHandle(world, id)
{
    /// <summary>The workbook as saved (JSON). Read it with <see cref="WorkbookSerializer.Read"/>.</summary>
    public string Workbook => GetString("workbook");
}
