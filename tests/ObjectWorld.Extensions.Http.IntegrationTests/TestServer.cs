using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ObjectWorld.Extensions.Http.IntegrationTests;

/// <summary>A small REST API on a random loopback port, started once per test class.</summary>
public sealed class TestServer : IAsyncLifetime
{
    private WebApplication? _app;

    public string BaseUrl { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var app = builder.Build();

        object[] orders =
        [
            new { id = 1, customer = "Ada", total = 30.5, tags = new[] { "vip" } },
            new { id = 2, customer = "Bob", total = (double?)null, tags = Array.Empty<string>() },
            new { id = 3, customer = "Cleo", total = 99.0, tags = new[] { "new", "eu" } },
        ];

        app.MapGet("/api/orders", () => Results.Json(orders));
        app.MapGet("/api/orders/{id:int}", (int id) => Results.Json(orders[id - 1]));
        app.MapGet("/api/wrapped", () => Results.Json(new { data = new { items = orders }, count = orders.Length }));
        app.MapGet("/api/search", (string? q, string? status) => Results.Json(new { q, status }));
        app.MapGet("/api/echo-auth", (HttpRequest r) => Results.Json(new { auth = r.Headers.Authorization.ToString(), key = r.Headers["X-Api-Key"].ToString(), extra = r.Headers["X-Client"].ToString() }));
        app.MapPost("/api/orders", async (HttpRequest r) =>
        {
            using var reader = new StreamReader(r.Body);
            var body = await reader.ReadToEndAsync();
            return Results.Json(new { received = body, contentType = r.ContentType }, statusCode: 201);
        });
        app.MapGet("/api/missing", () => Results.Text("no such thing here", statusCode: 404));
        app.MapGet("/api/slow", async (CancellationToken ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
            return Results.Ok();
        });
        app.MapGet("/api/text", () => Results.Text("plain hello"));
        app.MapGet("/api/redirect", () => Results.Redirect("http://example.invalid/steal"));
        app.MapGet("/api/numbers", () => Results.Json(new[] { 1, 2, 3 }));

        await app.StartAsync();
        BaseUrl = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First() + "/api/";
        _app = app;
    }

    public async ValueTask DisposeAsync()
    {
        if (_app is not null)
            await _app.DisposeAsync();
    }
}
