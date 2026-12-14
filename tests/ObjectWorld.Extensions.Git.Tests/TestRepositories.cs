using System.Runtime.CompilerServices;

namespace ObjectWorld.Extensions.Git.Tests;

/// <summary>
/// Repositories made under the temp folder, with remotes that are folders there too. git reads only the
/// settings written here: not yours, not the computer's.
/// </summary>
public sealed class TestRepositories : IDisposable
{
    private static readonly string Base = Path.Combine(Path.GetTempPath(), "objectworld-tests", "git");

    [ModuleInitializer]
    internal static void UseOwnSettings()
    {
        Directory.CreateDirectory(Base);
        var config = Path.Combine(Base, $"config-{Environment.ProcessId}");
        File.WriteAllText(config, "[user]\n\tname = Test\n\temail = test@example.invalid\n[init]\n\tdefaultBranch = main\n[core]\n\tautocrlf = false\n");
        Environment.SetEnvironmentVariable("GIT_CONFIG_GLOBAL", config);
        Environment.SetEnvironmentVariable("GIT_CONFIG_NOSYSTEM", "1");
        Environment.SetEnvironmentVariable("GIT_TERMINAL_PROMPT", "0");
    }

    public string Root { get; } = Directory.CreateDirectory(Path.Combine(Base, Guid.NewGuid().ToString("N"))).FullName;

    public static string Git(string folder, params string[] arguments) =>
        GitCommand.RunAsync(folder, CancellationToken.None, arguments).GetAwaiter().GetResult();

    /// <summary>A repository with one commit.</summary>
    public string Create(string name, string? under = null)
    {
        var path = Directory.CreateDirectory(Path.Combine(under ?? Root, name)).FullName;
        Git(path, "init");
        Commit(path, "readme.txt", "hello\n", "First");
        return path;
    }

    public static void Commit(string repository, string file, string text, string message)
    {
        File.WriteAllText(Path.Combine(repository, file), text);
        Git(repository, "add", "--", file);
        Git(repository, "commit", "-m", message);
    }

    /// <summary>A repository, its remote, and a second clone that can push to it.</summary>
    public (string Repository, string Other) CreateWithRemote(string under)
    {
        var seed = Create("seed", Path.Combine(Root, "remotes"));
        var remote = Path.Combine(Root, "remotes", "shop.git");
        Git(Root, "clone", "--bare", seed, remote);
        var repository = Path.Combine(under, "shop");
        var other = Path.Combine(Root, "other");
        Git(Root, "clone", remote, repository);
        Git(Root, "clone", remote, other);
        return (repository, other);
    }

    public void Dispose()
    {
        // git makes its objects read-only.
        foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(Root, recursive: true);
    }
}
