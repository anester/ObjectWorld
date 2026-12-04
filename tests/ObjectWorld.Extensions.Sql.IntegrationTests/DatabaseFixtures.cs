using DotNet.Testcontainers.Containers;
using ObjectWorld.Hosting;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace ObjectWorld.Extensions.Sql.IntegrationTests;

/// <summary>
/// Starts one database container per test class; records why when Docker is unavailable. Set
/// <see cref="EnvironmentVariable"/> to a connection string to use an existing server instead
/// (tests create uniquely named tables, so a shared server is fine).
/// </summary>
public abstract class DatabaseFixture : IAsyncLifetime
{
    private IDatabaseContainer? _container;

    public string? ConnectionString { get; private set; }
    public string? UnavailableReason { get; private set; }

    protected abstract string EnvironmentVariable { get; }

    protected abstract IDatabaseContainer Build();

    public async ValueTask InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable(EnvironmentVariable) is { Length: > 0 } external)
        {
            ConnectionString = external;
            return;
        }

        try
        {
            _container = Build();
            await _container.StartAsync().WaitAsync(TimeSpan.FromMinutes(5));
            ConnectionString = _container.GetConnectionString();
        }
        catch (Exception ex)
        {
            UnavailableReason = $"Docker is not available ({ex.GetType().Name}: {ex.Message.Split('\n')[0]}). Start Docker Desktop, or set {EnvironmentVariable} to a connection string, to run these tests.";
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_container is not null)
            await _container.DisposeAsync();
    }

    public void SkipIfUnavailable()
    {
        if (UnavailableReason is not null)
            Assert.Skip(UnavailableReason);
    }
}

public sealed class MsSqlFixture : DatabaseFixture
{
    protected override string EnvironmentVariable => "OBJECTWORLD_TEST_MSSQL";
    protected override IDatabaseContainer Build() => new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();
}

public sealed class PostgresFixture : DatabaseFixture
{
    protected override string EnvironmentVariable => "OBJECTWORLD_TEST_POSTGRES";
    protected override IDatabaseContainer Build() => new PostgreSqlBuilder("postgres:17-alpine").Build();
}

/// <summary>Installs a connector's build output into a temp extensions folder and loads it once.</summary>
public static class Connectors
{
    private static readonly Lazy<ExtensionSource> MsSqlSource = new(() => Load("ObjectWorld.Extensions.MsSql", "objectworld.mssql"));
    private static readonly Lazy<ExtensionSource> PostgresSource = new(() => Load("ObjectWorld.Extensions.Postgres", "objectworld.postgres"));

    public static ExtensionSource MsSql => MsSqlSource.Value;
    public static ExtensionSource Postgres => PostgresSource.Value;

    private static ExtensionSource Load(string project, string id)
    {
        // tests/<this>/bin/<Configuration>/<tfm>/ → extensions/<project>/bin/<Configuration>/<tfm>/
        var output = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var repo = output.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var build = Path.Combine(repo, "extensions", project, "bin", output.Parent.Name, output.Name);
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "sql", Guid.NewGuid().ToString("N"), id);
        foreach (var file in Directory.EnumerateFiles(build, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(build, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }

        var manifest = ExtensionManifest.Load(folder);
        var (assembly, extension) = ExtensionLoadContext.LoadExtension(manifest.Id, manifest.AssemblyPath(folder));
        return new ExtensionSource(manifest.Id, extension, assembly, DeclaredTypes: manifest.Types, Version: manifest.Version);
    }
}
