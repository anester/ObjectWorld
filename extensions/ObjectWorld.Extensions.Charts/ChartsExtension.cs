using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;
using ObjectWorld.Core.Schema;
using ObjectWorld.Core.Values;
using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Data;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.Charts.ChartsExtension))]

namespace ObjectWorld.Extensions.Charts;

public sealed class ChartsExtension : IObjectWorldExtension
{
    public const string TypeKey = "charts.chart";
    public const string PointSelected = "PointSelected";

    public static readonly string[] Kinds = ["column", "bar", "line"];
    public static readonly string[] Aggregates = ["none", "count", "sum", "average"];

    private static Func<WorldValue, string?> OneOf(string[] allowed) =>
        value => allowed.Contains(value.AsString(), StringComparer.OrdinalIgnoreCase) ? null : $"Use one of: {string.Join(", ", allowed)}.";

    public static ObjectTypeDefinition Definition { get; } = new(TypeKey, "Chart", isVisual: true, isUserCreatable: true, ContainmentKind.None,
        [
            .. BuiltInTypes.GeometryProperties(480, 300),
            new PropertyDefinition("title", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "Shown above the chart. Empty names what is plotted, e.g. 'total by status'.",
            },
            new PropertyDefinition("kind", ValueKind.String, WorldValue.Of("column"), validator: OneOf(Kinds))
            {
                Description = "column (vertical bars), bar (horizontal bars, good for long labels) or line (change over an ordered x).",
            },
            new PropertyDefinition("xColumn", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "Column for the categories along the axis. Empty uses the first column that isn't plotted.",
            },
            new PropertyDefinition("yColumns", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(2000))
            {
                Description = "Comma-separated numeric columns to plot, at most 8, all on one axis. Empty uses the first numeric column.",
            },
            new PropertyDefinition("aggregate", ValueKind.String, WorldValue.Of("none"), validator: OneOf(Aggregates))
            {
                Description = "none plots each row; count, sum or average groups rows by the x column first.",
            },
        ],
        [PointSelected])
    {
        Category = "Data",
        Icon = "DataBarVertical",
        ReferenceSlots = [DataSources.SourceSlot],
    };

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(Definition).WithHandle((world, id) => new ChartObject(world, id));
        builder.AddRenderer(TypeKey, (context, id) => new ChartView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.Charts");
        builder.AddHelpResources(typeof(ChartsExtension).Assembly);
    }

    public static ChartKind ParseKind(string text) => text.ToLowerInvariant() switch
    {
        "bar" => ChartKind.Bar,
        "line" => ChartKind.Line,
        _ => ChartKind.Column,
    };

    public static ChartAggregate ParseAggregate(string text) => text.ToLowerInvariant() switch
    {
        "count" => ChartAggregate.Count,
        "sum" => ChartAggregate.Sum,
        "average" => ChartAggregate.Average,
        _ => ChartAggregate.None,
    };
}

/// <summary>Script handle. Bind a source with <c>chart.SetReference("source", query)</c>.</summary>
public sealed class ChartObject(WorldRuntime world, ObjectId id) : VisualObject(world, id)
{
    /// <summary>Shown above the chart; empty describes what is plotted.</summary>
    public string Title
    {
        get => GetString("title");
        set => Set("title", WorldValue.Of(value));
    }

    /// <summary>"column", "bar" or "line".</summary>
    public string Kind
    {
        get => GetString("kind");
        set => Set("kind", WorldValue.Of(value));
    }

    /// <summary>Column for the categories; empty uses the first column that isn't plotted.</summary>
    public string XColumn
    {
        get => GetString("xColumn");
        set => Set("xColumn", WorldValue.Of(value));
    }

    /// <summary>Comma-separated numeric columns to plot, at most 8.</summary>
    public string YColumns
    {
        get => GetString("yColumns");
        set => Set("yColumns", WorldValue.Of(value));
    }

    /// <summary>"none", "count", "sum" or "average".</summary>
    public string Aggregate
    {
        get => GetString("aggregate");
        set => Set("aggregate", WorldValue.Of(value));
    }

    /// <summary>The data source plotted, or null.</summary>
    public ObjectId? Source => TryGetReference("source");
}
