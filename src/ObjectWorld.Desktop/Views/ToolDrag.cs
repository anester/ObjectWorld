using Avalonia.Input;

namespace ObjectWorld.Desktop.Views;

/// <summary>Dragging a tool from the Tools panel onto the canvas (Spec 28 §2): the data is the type's key.</summary>
public static class ToolDrag
{
    public static readonly DataFormat<string> Format = DataFormat.CreateStringApplicationFormat("objectworld-tool");

    /// <summary>Starts the system drag for a type; completes when it is dropped or cancelled.</summary>
    public static Task StartAsync(PointerPressedEventArgs trigger, string typeKey)
    {
        var transfer = new DataTransfer();
        transfer.Add(DataTransferItem.Create(Format, typeKey));
        return DragDrop.DoDragDropAsync(trigger, transfer, DragDropEffects.Copy);
    }

    /// <summary>The type key carried by a drag, or null when it isn't a tool.</summary>
    public static string? TypeKeyOf(DragEventArgs e) => e.DataTransfer.TryGetValue(Format);
}
