using ObjectWorld.Extensibility.Help;

namespace ObjectWorld.Desktop.Help;

/// <summary>
/// The host's own help (spec 5 §6): every <c>Help/**/*.md</c> in this project is embedded as
/// <c>Help.&lt;file&gt;.md</c>. Each file sets its <c>id</c> (<c>start/</c>, <c>shell/</c>, <c>scripting/</c>
/// or <c>types/</c>) and <c>path</c> in front matter; file names must be unique across folders.
/// </summary>
public static class HostHelp
{
    public static IReadOnlyList<IHelpProvider> Providers { get; } = [new EmbeddedHelpProvider(typeof(HostHelp).Assembly, "Help.", "start")];
}
