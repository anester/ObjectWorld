using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace ObjectWorld.Core.Mounts;

/// <summary>Where files and folders really are, whatever links, short names or drive letters led to them.</summary>
internal static class RealPaths
{
    /// <summary>The place of something open, or null when Windows doesn't say.</summary>
    public static string? Of(SafeFileHandle handle)
    {
        var buffer = new char[512];
        var length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        if (length >= buffer.Length)
        {
            buffer = new char[length + 1];
            length = GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
        }
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
    }

    /// <summary>The place of a folder, or null when it can't be opened.</summary>
    public static string? OfFolder(string folder)
    {
        using var handle = OpenFolder(folder);
        return handle.IsInvalid ? null : Of(handle);
    }

    /// <summary>Which folder it is on its disk: the same for every way to it.</summary>
    public static (uint Volume, ulong Index)? Identity(string folder)
    {
        using var handle = OpenFolder(folder);
        return handle.IsInvalid || !GetFileInformationByHandle(handle, out var info) ? null : (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow);
    }

    /// <summary>Whether a place is a folder, or in it.</summary>
    public static bool IsInside(string place, string folder)
    {
        folder = folder.TrimEnd('\\');
        return place.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && (place.Length == folder.Length || place[folder.Length] == '\\');
    }

    private static SafeFileHandle OpenFolder(string folder)
    {
        const uint shareAll = 7, openExisting = 3, backupSemantics = 0x02000000;
        return CreateFileW(folder, 0, shareAll, 0, openExisting, backupSemantics, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint VolumeSerialNumber, SizeHigh, SizeLow, Links, FileIndexHigh, FileIndexLow;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint disposition, uint flags, nint template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInformation information);
}
