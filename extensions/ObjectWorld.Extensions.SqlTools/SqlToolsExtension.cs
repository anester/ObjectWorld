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
    public const string TestConnectionsCommandId = "test-connections";

    public void Register(IExtensionBuilder builder)
    {
        builder.AddType(RecordExplorerObject.Definition)
            .WithHandle((world, id) => new RecordExplorerObject(world, id))
            .WithRuntime(context => new RecordExplorerRuntime(context));
        builder.AddRenderer(RecordExplorerObject.Type, (context, id) => new RecordExplorerView(context, id));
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
