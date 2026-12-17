using Avalonia.Input;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// Dragging in the shell (Spec 28): a tool or a category from the Tools panel onto the canvas or the ribbon,
/// and a ribbon item within the ribbon. The data is a string: <c>type:&lt;type key&gt;</c>,
/// <c>category:&lt;name&gt;</c> or <c>ribbon:&lt;shown index&gt;</c>.
/// </summary>
public static class ToolDrag
{
    public static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("objectworld-tool");

    public const string TypePrefix = "type:";
    public const string CategoryPrefix = "category:";
    public const string RibbonPrefix = "ribbon:";

    /// <summary>A tool dragged inside a section's list: <c>sectionTool:&lt;section&gt;|&lt;index&gt;</c> (Spec 33 §4).</summary>
    public const string SectionToolPrefix = "sectionTool:";

    /// <summary>Starts the system drag; completes when it is dropped or cancelled.</summary>
    public static Task StartAsync(PointerPressedEventArgs trigger, string payload)
    {
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(Format, payload));
        return DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Copy | DragDropEffects.Move);
    }

    public static string? PayloadOf(DragEventArgs e) => e.DataTransfer.TryGetValue(Format);

    /// <summary>The type key carried by a drag of a tool, or null.</summary>
    public static string? TypeKeyOf(DragEventArgs e) => PayloadOf(e) is { } p && p.StartsWith(TypePrefix, StringComparison.Ordinal) ? p[TypePrefix.Length..] : null;
}
