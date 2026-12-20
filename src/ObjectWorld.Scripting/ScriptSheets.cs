using ObjectWorld.Core;
using ObjectWorld.Core.Handles;
using ObjectWorld.Core.Runtime;

namespace ObjectWorld.Scripting;

/// <summary>
/// The <c>Sheets</c> global (Spec 37.2.1): the world's spreadsheets by name. <c>Sheets["Budget"].Sheet("Q1").Set("B2", 42)</c>.
/// The result is the Spreadsheet's handle (the same one <c>World.Find&lt;SpreadsheetObject&gt;("Budget")</c> gives), typed
/// <c>dynamic</c> because the spreadsheet comes from an extension. A script sees its own world's spreadsheets only; an app's scripts see the app's own.
/// </summary>
public sealed class ScriptSheets(WorldRuntime? world)
{
    /// <summary>Sheets in a place that has none.</summary>
    public static readonly ScriptSheets None = new(null);

    /// <summary>The spreadsheet with this name.</summary>
    public dynamic this[string name] => Find(name);

    /// <summary>True when there is a spreadsheet with this name.</summary>
    public bool Exists(string name) => Matches(name).Count > 0;

    /// <summary>The names of all spreadsheets, in alphabetical order.</summary>
    public IReadOnlyList<string> Names() => world is null ? [] : [.. world.CaptureSnapshot().Objects.Values.Where(IsSpreadsheet).Select(o => o.Name ?? "").Where(n => n.Length > 0).Order(StringComparer.OrdinalIgnoreCase)];

    private bool IsSpreadsheet(ObjectSnapshot o) => world!.Types.TryGet(o.TypeKey, out var type) && type.Capabilities.Contains("spreadsheet") && type.IsUserCreatable && !type.IsVisual;

    private List<ObjectSnapshot> Matches(string name) =>
        world is null ? [] : [.. world.CaptureSnapshot().Objects.Values.Where(o => o.Name == name && IsSpreadsheet(o))];

    private ObjectHandle Find(string name)
    {
        if (world is null)
            throw new InvalidOperationException("Spreadsheets aren't available here.");
        var matches = Matches(name);
        return matches.Count switch
        {
            0 => throw new WorldException($"There is no spreadsheet named '{name}'."),
            1 => world.Get(matches[0].Id),
            _ => throw new WorldException($"More than one spreadsheet is named '{name}'."),
        };
    }
}
