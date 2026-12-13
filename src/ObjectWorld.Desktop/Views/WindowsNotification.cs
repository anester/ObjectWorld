using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Threading;
using ObjectWorld.Core;

namespace ObjectWorld.Desktop.Views;

/// <summary>
/// A Windows notification through a tray icon's balloon (Spec 17 §6), which needs no app
/// registration or registry entry. It makes no sound, and the icon goes again shortly after.
/// UI thread only; does nothing on other systems or without a real window.
/// </summary>
internal sealed class WindowsNotification(Window owner) : IDisposable
{
    private const uint Add = 0, Modify = 1, Delete = 2;
    private const uint IconFlag = 0x2, TipFlag = 0x4, InfoFlag = 0x10;
    private const uint InfoIcon = 0x1, WarningIcon = 0x2, ErrorIcon = 0x3, NoSound = 0x10;
    private const uint IconId = 1;
    private static readonly TimeSpan ShownFor = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(3);

    private nint _window;
    private bool _added;
    private DateTime _last;
    private DispatcherTimer? _remove;

    public void Show(PopupMessage message)
    {
        if (!OperatingSystem.IsWindows() || owner.TryGetPlatformHandle() is not { HandleDescriptor: "HWND" } handle)
            return;
        // A script in a loop must not flood the screen; the alerts list still has everything.
        if (DateTime.UtcNow - _last < Between)
            return;
        _last = DateTime.UtcNow;
        _window = handle.Handle;

        var data = Data();
        data.Flags = IconFlag | TipFlag | InfoFlag;
        data.Icon = LoadIcon(0, 32512); // IDI_APPLICATION
        data.Tip = "ObjectWorld";
        data.InfoTitle = Limit(message.Title.Length > 0 ? message.Title : "ObjectWorld", 63);
        data.Info = Limit(message.Detail.Length > 0 ? message.Detail : message.Title.Length > 0 ? message.Title : " ", 255);
        data.InfoFlags = NoSound | message.Severity switch
        {
            AlertSeverity.Critical => ErrorIcon,
            AlertSeverity.Warning => WarningIcon,
            _ => InfoIcon,
        };
        _added = Shell_NotifyIcon(_added ? Modify : Add, ref data) || _added;

        _remove?.Stop();
        _remove = new DispatcherTimer(ShownFor, DispatcherPriority.Background, (_, _) => Remove());
        _remove.Start();
    }

    private void Remove()
    {
        _remove?.Stop();
        _remove = null;
        if (!_added || !OperatingSystem.IsWindows())
            return;
        var data = Data();
        Shell_NotifyIcon(Delete, ref data);
        _added = false;
    }

    public void Dispose() => Remove();

    private NotifyIconData Data() => new()
    {
        Size = (uint)Marshal.SizeOf<NotifyIconData>(),
        Window = _window,
        Id = IconId,
        Tip = "",
        Info = "",
        InfoTitle = "",
    };

    private static string Limit(string text, int length) => text.Length <= length ? text : text[..(length - 1)] + "…";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Item;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("user32.dll", EntryPoint = "LoadIconW")]
    private static extern nint LoadIcon(nint instance, nint name);
}
