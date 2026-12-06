using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.DataGrid.DataGridExtension))]

namespace ObjectWorld.Extensions.DataGrid;

public sealed class DataGridExtension : IObjectWorldExtension
{
    public const string TypeKey = "grid.datagrid";
    public const string RowSelected = "RowSelected";

    public static ObjectTypeDefinition Definition { get; } = new(TypeKey, "Data grid", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(480, 280),
            new PropertyDefinition("columns", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(4000))
            {
                Description = "Comma-separated column names to show, in order. Empty shows every column.",
            },
            new PropertyDefinition("sortColumn", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "Column to sort by; empty keeps the source's order. Click a header in interact mode to change it.",
            },
            new PropertyDefinition("sortDescending", ValueKind.Bool, WorldValue.Of(false)) { Description = "Sort from highest to lowest instead of lowest to highest." },
            new PropertyDefinition("columnWidth", ValueKind.Double, WorldValue.Of(120.0), validator: PropertyDefinition.Range(30, 1000)) { Description = "Starting width of each column in pixels; drag a header's edge to change it." },
        ],
        [RowSelected])
    {
        Category = "Data",
        Icon = "Table",
        ReferenceSlots = [DataSources.SourceSlot],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Definition).WithHandle((world, id) => new DataGridObject(world, id));
        builder.AddRenderer(TypeKey, (context, id) => new DataGridView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.DataGrid");
        builder.AddHelpResources(typeof(DataGridExtension).Assembly);
    }
}

/// <summary>Script handle. Bind a source with <c>grid.SetReference("source", query)</c>.</summary>
public sealed class DataGridObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>Comma-separated column names to show, in order; empty shows every column.</summary>
    public string Columns
    {
        get => GetString("columns");
        set => Set("columns", WorldValue.Of(value));
    }

    /// <summary>Column to sort by; empty keeps the source's order.</summary>
    public string SortColumn
    {
        get => GetString("sortColumn");
        set => Set("sortColumn", WorldValue.Of(value));
    }

    /// <summary>Sort from highest to lowest.</summary>
    public bool SortDescending
    {
        get => GetBool("sortDescending");
        set => Set("sortDescending", WorldValue.Of(value));
    }

    /// <summary>Starting width of each column in pixels.</summary>
    public double ColumnWidth
    {
        get => GetDouble("columnWidth");
        set => Set("columnWidth", WorldValue.Of(value));
    }

    /// <summary>The data source shown, or null.</summary>
    public ObjectId? Source => TryGetReference("source");
}
