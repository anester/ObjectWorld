using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using ObjectWorld.Core.Schema;

namespace ObjectWorld.Desktop.Rendering;

/// <summary>
/// UI Automation for a Window object (Spec 10 §5). Avalonia has no Window or Transform providers, so
/// the state is a ValuePattern instead: it reads "normal", "minimized" or "maximized" (or "closed"),
/// and setting one of those (or "closed") changes it as the title-bar buttons do. Its name is the title.
/// </summary>
public sealed class WindowViewAutomationPeer(WindowView owner) : ControlAutomationPeer(owner), IValueProvider
{
    private new WindowView Owner => (WindowView)base.Owner;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Window;

    protected override string GetClassNameCore() => nameof(WindowView);

    protected override string? GetNameCore() => Owner.DisplayedTitle;

    public bool IsReadOnly => false;

    public string? Value => Owner.CurrentState;

    public void SetValue(string? value)
    {
        switch (value?.Trim().ToLowerInvariant())
        {
            case "closed":
                _ = Owner.CloseAsync();
                break;
            case WindowStates.Normal or WindowStates.Minimized or WindowStates.Maximized:
                Owner.SetState(value.Trim().ToLowerInvariant());
                break;
            default:
                throw new ArgumentException("Use normal, minimized, maximized or closed.", nameof(value));
        }
    }
}

/// <summary>A minimized window's desktop icon: a button, named after the window, whose Invoke restores it.</summary>
public sealed class DesktopIconTile(WindowView window) : StackPanel
{
    public WindowView Window { get; } = window;

    protected override AutomationPeer OnCreateAutomationPeer() => new DesktopIconAutomationPeer(this);
}

public sealed class DesktopIconAutomationPeer(DesktopIconTile owner) : ControlAutomationPeer(owner), IInvokeProvider
{
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;

    protected override string? GetNameCore() => ((DesktopIconTile)Owner).Window.DisplayedTitle;

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    public void Invoke() => ((DesktopIconTile)Owner).Window.RestoreFromIcon();
}

/// <summary>
/// Window keyboard commands in interact mode (Spec 10 §5): Ctrl+F4 closes the active window,
/// Alt+Space opens its window menu and Ctrl+Tab brings the next window of the same container to front.
/// </summary>
public static class WindowKeys
{
    public static bool Handle(Avalonia.Visual root, Avalonia.Input.Key key, Avalonia.Input.KeyModifiers modifiers)
    {
        var windows = Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(root).OfType<WindowView>()
            .Where(w => w.IsInteractive && w.CurrentState != "closed")
            .ToList();
        if (windows.Count == 0)
            return false;
        var active = windows.FirstOrDefault(w => w.IsActive && w.CurrentState != WindowStates.Minimized);
        if (key == Avalonia.Input.Key.F4 && modifiers == Avalonia.Input.KeyModifiers.Control && active is not null)
        {
            _ = active.CloseAsync();
            return true;
        }
        if (key == Avalonia.Input.Key.Space && modifiers == Avalonia.Input.KeyModifiers.Alt && active is not null)
        {
            active.WindowMenu().Open(active);
            return true;
        }
        if (key == Avalonia.Input.Key.Tab && modifiers.HasFlag(Avalonia.Input.KeyModifiers.Control))
        {
            var group = active is null ? windows
                : windows.Where(w => w.Parent == active.Parent).ToList();
            if (group.Count == 0)
                return false;
            var back = modifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift);
            var index = active is null ? 0 : group.IndexOf(active) + (back ? -1 : 1);
            var next = group[((index % group.Count) + group.Count) % group.Count];
            if (next.CurrentState == WindowStates.Minimized)
                next.RestoreFromIcon();
            else
                next.BringToFront();
            return true;
        }
        return false;
    }
}
