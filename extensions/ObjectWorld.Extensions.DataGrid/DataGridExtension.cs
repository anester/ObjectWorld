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
    public const string RowAction = "RowAction";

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
            new PropertyDefinition("filter", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(500))
            {
                Description = "Show only rows where a cell contains this; =text for a whole cell, !text to leave out.",
            },
            new PropertyDefinition("columnFilters", ValueKind.Map, WorldValue.Map([]))
            {
                Description = "A filter per column, by column name, written like the filter box.",
            },
            new PropertyDefinition("colorRules", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(4000))
            {
                Multiline = true,
                Description = "One rule per line, e.g. status = Failed -> red. Also !=, >, >=, <, <= and ~ (contains).",
            },
            new PropertyDefinition("keyColumn", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "The column that tells rows apart, so the selected row stays selected. Empty: id, name or the first.",
            },
            new PropertyDefinition("rowActions", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(1000))
            {
                Description = "Comma-separated actions offered for a row, as buttons and on right-click. Each runs RowAction.",
            },
            new PropertyDefinition("row", ValueKind.Map, WorldValue.Null, allowNull: true, persisted: false)
            {
                Description = "The selected row, for bindings and scripts, e.g. {Grid.row.name}.",
            },
        ],
        [RowSelected, RowAction])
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

    /// <summary>Show only rows where a cell contains this; <c>=text</c> for a whole cell, <c>!text</c> to leave out.</summary>
    public string Filter
    {
        get => GetString("filter");
        set => Set("filter", WorldValue.Of(value));
    }

    /// <summary>Colour rules, one per line, e.g. <c>status = Failed -> red</c>.</summary>
    public string ColorRules
    {
        get => GetString("colorRules");
        set => Set("colorRules", WorldValue.Of(value));
    }

    /// <summary>The column that tells rows apart.</summary>
    public string KeyColumn
    {
        get => GetString("keyColumn");
        set => Set("keyColumn", WorldValue.Of(value));
    }

    /// <summary>Comma-separated row actions; each runs the RowAction behavior.</summary>
    public string RowActions
    {
        get => GetString("rowActions");
        set => Set("rowActions", WorldValue.Of(value));
    }

    /// <summary>The selected row as column name → value, or null.</summary>
    public MapValue? Row => GetProperty("row") as MapValue;

    /// <summary>Filters one column; empty removes its filter.</summary>
    public void SetColumnFilter(string column, string text)
    {
        var filters = ((MapValue)GetProperty("columnFilters")).Entries;
        Set("columnFilters", WorldValue.Map(text.Length == 0 ? filters.Remove(column) : filters.SetItem(column, WorldValue.Of(text))));
    }

    /// <summary>The data source shown, or null.</summary>
    public ObjectId? Source => TryGetReference("source");
}
