using ObjectWorld.Extensibility;
using ObjectWorld.Extensibility.Avalonia;
using ObjectWorld.Extensibility.Sql;
using ObjectWorld.Extensibility.Help;

[assembly: ObjectWorldExtension(typeof(ObjectWorld.Extensions.SqlTools.SqlToolsExtension))]

namespace ObjectWorld.Extensions.SqlTools;

/// <summary>Host UI for the SQL connectors: the schema panel, a menu command, data maps and the Record explorer.</summary>
public sealed class SqlToolsExtension : IObjectWorldExtension
{
    public const string SchemaPanelId = "schema";
    public const string NewPageCommandId = "new-data-page";
    public const string TestConnectionsCommandId = "test-connections";

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(RecordExplorerObject.Definition)
            .WithHandle((world, id) => new RecordExplorerObject(world, id))
            .WithRuntime(context => new RecordExplorerRuntime(context));
        builder.AddRenderer(RecordExplorerObject.Type, (context, id) => new RecordExplorerView(context, id));
        builder.AddType(RecordRowsObject.Definition)
            .WithHandle((world, id) => new RecordRowsObject(world, id))
            .WithRuntime(context => new RecordRowsRuntime(context))
            .WithAction<RecordRowsObject>("run", "Read again", async (rows, ct) => { await rows.RefreshAsync(ct); return $"{rows.RowCount} rows."; });
        builder.AddType(RecordTableObject.Definition)
            .WithHandle((world, id) => new RecordTableObject(world, id))
            .WithRuntime(context => new RecordTableRuntime(context));
        builder.AddRenderer(RecordTableObject.Type, (context, id) => new RecordTableView(context, id));
        builder.AddType(ConnectionBarObject.Definition).WithHandle((world, id) => new ConnectionBarObject(world, id));
        builder.AddRenderer(ConnectionBarObject.Type, (context, id) => new ConnectionBarView(context, id));
        builder.AddScriptImport("ObjectWorld.Extensions.SqlTools");
        builder
            .AddHelpResources(typeof(SqlToolsExtension).Assembly)
            .AddFileType(new FileTypeDefinition(DataMap.TypeId, "Data map", [DataMap.Extension]) { Icon = "Database", Template = () => new DataMap().Write() })
            .AddFileViewer(DataMap.TypeId, file => new DataMapEditorView(file))
            .AddFileEditor(DataMap.TypeId, file => new DataMapEditorView(file))
            .AddPanel(new PanelDefinition(SchemaPanelId, "SQL schema", context => new SchemaBrowserView(new SchemaBrowserModel(context)))
            {
                Description = "Tables and columns of a SQL connection; double-click a table to create a query for it.",
            })
            .AddMenuCommand(new MenuCommandDefinition(TestConnectionsCommandId, "Test all SQL connections", ConnectionTester.TestAllAsync)
            {
                Description = "Connects to every SQL Server and PostgreSQL connection in this world and reports which work.",
            })
            .AddMenuCommand(new MenuCommandDefinition(NewPageCommandId, "New data page…", (context, _) =>
            {
                DataPageView.Open(context, null);
                return Task.CompletedTask;
            })
            {
                IsWorldCommand = true,
                Description = "Makes a page to look into a SQL database with: from an ID, or a table with filters.",
            });
    }
}

public static class ConnectionTester
{
    /// <summary>Tests every SQL connection concurrently; failures are shown one by one, then a summary.</summary>
    public static async Task TestAllAsync(IToolContext context, CancellationToken cancellationToken)
    {
        var world = context.World;
        var connections = SchemaBrowserModel.FindConnections(world);
        if (connections.Count == 0)
        {
            context.ShowStatus("This world has no SQL connections.");
            return;
        }

        // Runtimes are fetched here, on the UI thread; the network work runs on the pool.
        var tests = connections.Select(c => (c.Name, Task: Start(c))).ToList();
        Task<string> Start(ConnectionChoice connection)
        {
            try
            {
                var runtime = world.GetRuntime<SqlConnectionRuntime>(connection.Id);
                return Task.Run(() => runtime.TestAsync(cancellationToken), cancellationToken);
            }
            catch (Exception ex)
            {
                return Task.FromException<string>(ex);
            }
        }
        var failures = 0;
        foreach (var (name, task) in tests)
        {
            try
            {
                await task;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                failures++;
                context.ShowStatus($"{name}: {ex.Message}", isError: true);
            }
        }
        var passed = tests.Count - failures;
        context.ShowStatus(failures == 0
            ? $"All {tests.Count} SQL connection{(tests.Count == 1 ? "" : "s")} connected."
            : $"{passed} of {tests.Count} SQL connections connected; {failures} failed (see Diagnostics).", isError: failures > 0);
    }
}
