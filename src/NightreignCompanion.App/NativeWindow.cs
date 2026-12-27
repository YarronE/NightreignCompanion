using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace NightreignCompanion.App;

internal static partial class NativeWindow
{
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    internal struct ScreenPoint { internal int X; internal int Y; }
    [LibraryImport("user32.dll")] internal static partial nint WindowFromPoint(ScreenPoint point);
    [LibraryImport("user32.dll")] internal static partial nint GetAncestor(nint window, uint flags);
    internal const int ExStyleIndex = -20;
    internal const int Transparent = 0x00000020;
    internal const int Layered = 0x00080000;
    internal const int NoActivate = 0x08000000;
    internal const int ToolWindow = 0x00000080;
    internal const int RequiredOverlayStyles = Transparent | Layered | NoActivate | ToolWindow;
    internal const int HotkeyMessage = 0x0312;
    internal const uint Modifiers = 0x0001 | 0x0002 | 0x4000;

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongW")]
    internal static partial int GetWindowLong(nint window, int index);
    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static partial int SetWindowLong(nint window, int index, int style);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowDisplayAffinity(nint window, uint affinity);
    [LibraryImport("user32.dll")]
    internal static partial uint GetDpiForWindow(nint window);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UnregisterHotKey(nint window, int id);

    internal static void ApplyOverlayStyles(Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        var existing = GetWindowLong(handle, ExStyleIndex);
        _ = SetWindowLong(handle, ExStyleIndex, existing | RequiredOverlayStyles);
        if ((GetWindowLong(handle, ExStyleIndex) & RequiredOverlayStyles) != RequiredOverlayStyles)
            throw new InvalidOperationException("The operating system did not apply the required overlay window styles.");
    }
}
