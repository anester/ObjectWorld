using Avalonia.Headless.XUnit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ObjectWorld.Core.Threading;
using ObjectWorld.Desktop.Rendering;
using ObjectWorld.Desktop.ViewModels;
using ObjectWorld.Hosting;
using ObjectWorld.Scripting;

namespace ObjectWorld.Desktop.Tests;

/// <summary>E7 "done when": a REST call's JSON array shown in the real grid, both extensions loaded from folders.</summary>
public class HttpToGridTests
{
    [AvaloniaFact]
    public async Task JsonArrayFromALocalApi_AppearsInTheGrid()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        await using var server = builder.Build();
        server.MapGet("/api/products", () => Results.Json(new object[]
        {
            new { sku = "A-1", name = "Widget", price = 9.99, stock = 12 },
            new { sku = "B-2", name = "Gadget", price = 24.5, stock = 0 },
        }));
        await server.StartAsync();
        var baseUrl = server.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/api/";

        var root = Path.Combine(Path.GetTempPath(), "objectworld-tests", "http-grid", Guid.NewGuid().ToString("N"));
        ExtensionSource Load(string project, string id)
        {
            var folder = TestApp.InstallExtension(Path.Combine("extensions", project), root, id);
            var manifest = ExtensionManifest.Load(folder);
            var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
            return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
        }
        var environment = new WorldEnvironment(new ManualDispatcher(), ExtensionCatalog.Build(
        [
            BuiltInTypesExtension.Source, BuiltInRenderersExtension.Source,
            Load("ObjectWorld.Extensions.Http", "objectworld.http"),
            Load("ObjectWorld.Extensions.DataGrid", "objectworld.datagrid"),
        ]));
        var shell = new ShellViewModel(() => environment.CreateWorld());
        using var scripting = new ScriptingViewModel(shell, environment.CreateCompiler(), catalog: environment.Catalog);
        using var host = new WorldViewHost(shell, environment.CreateRenderers());
        Assert.Equal(RibbonGroups.Connections, RibbonGroups.For(shell.World.Types.Get("http.endpoint")));
        Assert.Equal(RibbonGroups.Queries, RibbonGroups.For(shell.World.Types.Get("http.request")));
        Assert.Equal(RibbonGroups.DataViews, RibbonGroups.For(shell.World.Types.Get("grid.datagrid")));

        var api = shell.World.Create("http.endpoint", "Shop API");
        api.SetProperty("baseUrl", baseUrl);
        var request = shell.World.Create("http.request", "Products");
        request.SetProperty("path", "products");
        request.SetReference("endpoint", api);
        var grid = shell.World.Create("grid.datagrid", "Grid");
        grid.SetReference("source", request);

        scripting.WorkspaceText = """(await World.Find<HttpRequestObject>("Products").RunAsync(CancellationToken)).RowCount""";
        var run = scripting.RunAsync();
        var deadline = DateTime.UtcNow.AddSeconds(60);
        while (!run.IsCompleted && DateTime.UtcNow < deadline)
        {
            shell.Dispatcher().RunPending();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
        Assert.Equal(WorkspaceOutcome.Completed, (await run).Outcome);
        shell.Dispatcher().RunPending();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();

        var view = host.Views[grid.Id];
        var model = view.GetType().GetProperty("Model")!.GetValue(view)!;
        var columns = (IReadOnlyList<string>)model.GetType().GetProperty("ColumnNames")!.GetValue(model)!;
        var rows = ((IReadOnlyList<int>)model.GetType().GetProperty("RowOrder")!.GetValue(model)!).Count;
        string Cell(int r, int c) => (string)model.GetType().GetMethod("CellText")!.Invoke(model, [r, c])!;

        Assert.Equal(["sku", "name", "price", "stock"], columns);
        Assert.Equal(2, rows);
        Assert.Equal("Gadget", Cell(1, 1));
        Assert.StartsWith("2 rows", (string)view.GetType().GetProperty("FooterText")!.GetValue(view)!);

        shell.World.Close();
    }
}
