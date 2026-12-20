namespace ObjectWorld.Desktop.Tests;

/// <summary>
/// A test must not use a fixed folder under the shared test folder, or reach into a parent that another test owns
/// (a cleanup there once deleted a folder another test was writing to).
/// </summary>
public sealed class SharedFolderGuardTests
{
    private static string TestsFolder()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "tests")))
            folder = folder.Parent;
        return folder is null ? throw new InvalidOperationException("The repository folder was not found.") : Path.Combine(folder.FullName, "tests");
    }

    [Fact]
    public void NoTest_UsesAFixedFolder_UnderTheSharedTestFolder()
    {
        var offenders = new List<string>();
        foreach (var file in Directory.EnumerateFiles(TestsFolder(), "*.cs", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || file.EndsWith("SharedFolderGuardTests.cs", StringComparison.Ordinal))
                continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var sharedFolder = line.Contains("Path.Combine(Path.GetTempPath(), \"objectworld-tests\"", StringComparison.Ordinal);
                // a folder name with a Guid on the same line is its own; the git helper keeps a base folder and makes a unique root inside it
                if (sharedFolder && !line.Contains("Guid.NewGuid", StringComparison.Ordinal) && !line.Contains("private static readonly string Base", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
                if (line.Contains(", \"..\"", StringComparison.Ordinal))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1} (a parent folder)");
            }
        }

        Assert.True(offenders.Count == 0, "Use a unique folder per test: " + string.Join(", ", offenders));
    }
}
