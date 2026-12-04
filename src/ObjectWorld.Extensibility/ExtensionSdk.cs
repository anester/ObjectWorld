namespace ObjectWorld.Extensibility;

public static class ExtensionSdk
{
    /// <summary>
    /// The SDK version this host implements. An extension built for SDK <c>M.m</c> loads when the
    /// major versions match and this host's minor version is at least <c>m</c>.
    /// 1.1 added reference slots, type capabilities, multi-line properties and auto-refresh.
    /// 1.2 added host UI: panels and Tools-menu commands (ObjectWorld.Extensibility.Avalonia).
    /// </summary>
    public static readonly Version Version = new(1, 2);

    public static bool IsCompatible(Version required) =>
        required.Major == Version.Major && required.Minor <= Version.Minor;
}
