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

    public static readonly string[] Kinds = ["column", "bar", "line", "time", "area", "stackedColumn", "stackedBar", "stackedArea", "pie", "donut", "scatter", "bubble", "histogram", "gauge", "stat"];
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
                Description = "column (vertical bars), bar (horizontal bars, good for long labels), line (change over an ordered x), area (a line filled below), stackedColumn / stackedBar / stackedArea (each series is a layer adding up to a total), pie or donut (shares of a whole; uses the first y column, up to 11 slices and the rest as Other) time (lines over a time axis), scatter (x column and first y column as points), bubble (scatter with the size column as point area), histogram (counts of the first y column's values in equal-width bins), gauge (the last row's first y column on a dial from min to max) or stat (that value as one big number with its change from the row before).",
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
            new PropertyDefinition("seriesColumn", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "Time charts: each value of this column is a line of its own, e.g. a pod name.",
            },
            new PropertyDefinition("window", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(100))
            {
                Description = "Time charts: empty shows all data; 15m, 6h or 7d the last so long before the newest point; from..to a fixed span.",
            },
            new PropertyDefinition("showValues", ValueKind.Bool, WorldValue.Of(false))
            {
                Description = "Column and bar charts: write each bar's value at its end.",
            },
            new PropertyDefinition("sizeColumn", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(200))
            {
                Description = "Bubble charts: the numeric column whose value sets each point's size. Empty uses the next numeric column.",
            },
            new PropertyDefinition("bins", ValueKind.Int, WorldValue.Of(10L), validator: PropertyDefinition.Range(1, 100))
            {
                Description = "Histograms: how many equal-width bins, 1 to 100.",
            },
            new PropertyDefinition("min", ValueKind.Double, WorldValue.Of(0.0))
            {
                Description = "Gauges: the value at the left end of the dial.",
            },
            new PropertyDefinition("max", ValueKind.Double, WorldValue.Of(100.0))
            {
                Description = "Gauges: the value at the right end of the dial. Must be above min.",
            },
            new PropertyDefinition("bands", ValueKind.String, WorldValue.Of(""), validator: PropertyDefinition.MaxLength(100))
            {
                Description = "Gauges: one or two thresholds, e.g. '70,90'. Below the first is green, up to the second amber, above red. Empty keeps it green.",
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
        var type = builder.AddType(Definition).WithHandle((world, id) => new ChartObject(world, id));
        // Object menu (Spec 40.16): switch the kind without opening the inspector.
        foreach (var kind in new[] { "column", "bar", "line", "pie", "scatter", "stat" })
            type.WithCommand<ChartObject>("kind-" + kind, "Show as " + kind, chart => { chart.Kind = kind; return Task.CompletedTask; },
                when: chart => !string.Equals(chart.Kind, kind, StringComparison.OrdinalIgnoreCase));
        builder.AddRenderer(TypeKey, (context, id) => new ChartView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.Charts");
        builder.AddHelpResources(typeof(ChartsExtension).Assembly);
    }

    public static ChartKind ParseKind(string text) => text.ToLowerInvariant() switch
    {
        "bar" => ChartKind.Bar,
        "line" => ChartKind.Line,
        "time" => ChartKind.Time,
        "area" => ChartKind.Area,
        "stackedcolumn" => ChartKind.StackedColumn,
        "stackedbar" => ChartKind.StackedBar,
        "stackedarea" => ChartKind.StackedArea,
        "pie" => ChartKind.Pie,
        "donut" => ChartKind.Donut,
        "scatter" => ChartKind.Scatter,
        "bubble" => ChartKind.Bubble,
        "histogram" => ChartKind.Histogram,
        "gauge" => ChartKind.Gauge,
        "stat" => ChartKind.Stat,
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

    /// <summary>For time charts, the column whose values are the lines.</summary>
    public string SeriesColumn
    {
        get => GetString("seriesColumn");
        set => Set("seriesColumn", WorldValue.Of(value));
    }

    /// <summary>For time charts: empty, a duration such as <c>15m</c>, or <c>from..to</c>.</summary>
    public string Window
    {
        get => GetString("window");
        set => Set("window", WorldValue.Of(value));
    }

    /// <summary>"column", "bar", "line" or "time".</summary>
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

    /// <summary>Column and bar charts: write each bar's value at its end.</summary>
    public bool ShowValues
    {
        get => GetBool("showValues");
        set => Set("showValues", WorldValue.Of(value));
    }

    /// <summary>Bubble charts: the column that sets each point's size.</summary>
    public string SizeColumn
    {
        get => GetString("sizeColumn");
        set => Set("sizeColumn", WorldValue.Of(value));
    }

    /// <summary>Histograms: how many bins.</summary>
    public int Bins
    {
        get => (int)GetInt("bins");
        set => Set("bins", WorldValue.Of((long)value));
    }

    /// <summary>Gauges: the value at the left end of the dial.</summary>
    public double Min
    {
        get => GetDouble("min");
        set => Set("min", WorldValue.Of(value));
    }

    /// <summary>Gauges: the value at the right end of the dial.</summary>
    public double Max
    {
        get => GetDouble("max");
        set => Set("max", WorldValue.Of(value));
    }

    /// <summary>Gauges: one or two thresholds such as <c>70,90</c>.</summary>
    public string Bands
    {
        get => GetString("bands");
        set => Set("bands", WorldValue.Of(value));
    }

    /// <summary>The data source plotted, or null.</summary>
    public ObjectId? Source => TryGetReference("source");
}
