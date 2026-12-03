using System.Reflection;
using ObjectWorld.Extensibility;

namespace ObjectWorld.Hosting.Tests;

/// <summary>
/// Copies the built test extension into a fresh "drop-in" folder and loads it once per test run.
/// Load contexts are not collectible, so loading repeatedly would only pile up contexts.
/// </summary>
public static class TestExtensionFixture
{
    public const string ExtensionId = "test.extension";

    private static readonly Lazy<(Assembly Assembly, IObjectWorldExtension Extension, string Folder)> Loaded = new(Load);

    public static Assembly Assembly => Loaded.Value.Assembly;
    public static IObjectWorldExtension Extension => Loaded.Value.Extension;
    public static string Folder => Loaded.Value.Folder;
    public static ExtensionSource Source => new(ExtensionId, Extension, Assembly);

    public static string BuildOutput()
    {
        // tests/ObjectWorld.Hosting.Tests/bin/<Configuration>/net10.0/ → tests/ObjectWorld.TestExtension/bin/<Configuration>/net10.0/
        var testOutput = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var framework = testOutput.Name;
        var configuration = testOutput.Parent!.Name;
        var testsDir = testOutput.Parent.Parent!.Parent!.Parent!.FullName;
        return Path.Combine(testsDir, "ObjectWorld.TestExtension", "bin", configuration, framework);
    }

    private static (Assembly, IObjectWorldExtension, string) Load()
    {
        var source = BuildOutput();
        var folder = Path.Combine(Path.GetTempPath(), "objectworld-tests", "extensions", Guid.NewGuid().ToString("N"), ExtensionId);
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));

        var (assembly, extension) = ExtensionLoadContext.LoadExtension(ExtensionId, Path.Combine(folder, "ObjectWorld.TestExtension.dll"));
        return (assembly, extension, folder);
    }
}
