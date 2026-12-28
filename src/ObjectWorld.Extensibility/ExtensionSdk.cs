namespace ObjectWorld.Extensibility;

public static class ExtensionSdk
{
    /// <summary>
    /// The SDK version this host implements. An extension built for SDK <c>M.m</c> loads when the
    /// major versions match and this host's minor version is at least <c>m</c>.
    /// 1.1 added reference slots, type capabilities, multi-line properties and auto-refresh.
    /// 1.2 added host UI: panels and Tools-menu commands (ObjectWorld.Extensibility.Avalonia).
    /// 1.3 added <c>IExtensionServices.IsTrusted</c> and <c>TrustChanged</c>, and <c>PropertyDefinition.PathHint</c>.
    /// 1.4 added help: <c>HelpTopic</c>, <c>IHelpProvider</c>, <c>AddHelp</c> and <c>AddHelpResources</c>.
    /// 1.5 added <c>IRenderContext.BrowserDataFolder</c>, <c>IsTrusted</c> and <c>IsSafeMode</c> (ObjectWorld.Extensibility.Avalonia).
    /// 1.6 added <c>ObjectView.CoversNativeSurfaces</c> and <c>Activate</c> (ObjectWorld.Extensibility.Avalonia).
    /// 1.7 added code library extensions: a manifest with <c>"kind": "library"</c> and <c>"imports"</c> (Spec 13 §9).
    /// 1.8 added live data sources: <c>LiveDataSourceRuntime</c> and <c>DataSources.LiveProperties</c> (Spec 17 §2), and <c>LogBuffer</c> with
    /// <c>ILogSource</c> (in Core) for log viewers to follow.
    /// 1.10 added file types: <c>AddFileType</c>, the manifest's <c>fileTypes</c>, and <c>AddFileViewer</c>, <c>AddFileEditor</c> and
    /// <c>AddFileThumbnail</c> with <c>IFileContext</c> (ObjectWorld.Extensibility.Avalonia).
    /// 1.11 added objects that are links to files (<c>ObjectTypeDefinition.LinkedFile</c>, in Core) and <c>IFileContext.CreateBeside</c>.
    /// 1.12 added to <c>SqlDialect</c> (ObjectWorld.Extensibility.Sql): text rules for the read-only check, the catalog queries, and what built queries need.
    /// 1.13 added <c>IFileContext.World</c> (ObjectWorld.Extensibility.Avalonia), and data maps (ObjectWorld.Extensibility.Sql).
    /// 1.14 added <c>IToolContext.BeginUserEdit</c> and <c>MenuCommandDefinition.IsWorldCommand</c> (ObjectWorld.Extensibility.Avalonia).
    /// 1.15 added files that a script hands to a control: <c>IFileItem</c> and <c>WorldRuntime.FindFile</c> (in Core).
    /// 1.16 added one window for several files: <c>AddFileSetView</c> and <c>IFileSetView</c> (ObjectWorld.Extensibility.Avalonia).
    /// </summary>
    public static readonly Version Version = new(1, 16);

    /// <summary>The first SDK version that has code library extensions.</summary>
    public static readonly Version LibrarySince = new(1, 7);

    public static bool IsCompatible(Version required) =>
        required.Major == Version.Major && required.Minor <= Version.Minor;
}
