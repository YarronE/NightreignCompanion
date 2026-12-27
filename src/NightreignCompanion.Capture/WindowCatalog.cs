using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;

namespace NightreignCompanion.Capture;

public readonly record struct PhysicalRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
}

public sealed record CaptureWindow(nint Hwnd, string Title, int ProcessId, PhysicalRect ClientBounds);
public sealed record WindowGeometry(PhysicalRect ClientBounds, PhysicalRect FrameBounds, PhysicalRect WindowBounds);

/// <summary>Only ordinary top-level window metadata is read. No process is opened.</summary>
public static class WindowCatalog
{
    public static ImmutableArray<CaptureWindow> Enumerate()
    {
        var windows = new List<CaptureWindow>();
        NativeWindows.EnumWindows((hwnd, _) =>
        {
            if (TryGetWindow(hwnd, out var window)) windows.Add(window!);
            return true;
        }, 0);
        return [.. windows.OrderBy(window => window.Title, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static bool TryGetWindow(nint hwnd, [NotNullWhen(true)] out CaptureWindow? window)
    {
        window = null;
        if (hwnd == 0 || !NativeWindows.IsWindow(hwnd) || !NativeWindows.IsWindowVisible(hwnd) || NativeWindows.IsIconic(hwnd) || NativeWindows.GetAncestor(hwnd, 2) != hwnd) return false;
        if ((NativeWindows.GetWindowLong(hwnd, -20) & 0x80) != 0) return false;
        var cloaked = 0;
        _ = NativeWindows.DwmGetWindowAttributeInt(hwnd, 14, out cloaked, sizeof(int));
        if (cloaked != 0) return false;
        var title = new StringBuilder(Math.Clamp(NativeWindows.GetWindowTextLength(hwnd) + 1, 2, 4096));
        _ = NativeWindows.GetWindowText(hwnd, title, title.Capacity);
        if (string.IsNullOrWhiteSpace(title.ToString()) || !TryGetGeometry(hwnd, out var geometry)) return false;
        _ = NativeWindows.GetWindowThreadProcessId(hwnd, out var processId);
        window = new CaptureWindow(hwnd, title.ToString(), checked((int)processId), geometry!.ClientBounds);
        return true;
    }

    public static bool TryGetGeometry(nint hwnd, [NotNullWhen(true)] out WindowGeometry? geometry)
    {
        geometry = null;
        if (!NativeWindows.IsWindow(hwnd) || NativeWindows.IsIconic(hwnd) || !NativeWindows.IsWindowVisible(hwnd)) return false;
        var previous = NativeWindows.SetThreadDpiAwarenessContext(new nint(-4));
        try
        {
            if (!NativeWindows.GetClientRect(hwnd, out var client) || !NativeWindows.GetWindowRect(hwnd, out var window)) return false;
            var origin = new NativePoint();
            if (!NativeWindows.ClientToScreen(hwnd, ref origin)) return false;
            var clientBounds = new PhysicalRect(origin.X, origin.Y, client.Right - client.Left, client.Bottom - client.Top);
            if (clientBounds.Width <= 0 || clientBounds.Height <= 0) return false;
            var windowBounds = window.ToPhysical();
            var frameBounds = NativeWindows.DwmGetWindowAttributeRect(hwnd, 9, out var frame, Marshal.SizeOf<NativeRect>()) >= 0 ? frame.ToPhysical() : windowBounds;
            geometry = new WindowGeometry(clientBounds, frameBounds, windowBounds);
            return true;
        }
        finally
        {
            if (previous != 0) _ = NativeWindows.SetThreadDpiAwarenessContext(previous);
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct NativePoint { internal int X; internal int Y; }
[StructLayout(LayoutKind.Sequential)]
internal struct NativeRect
{
    internal int Left; internal int Top; internal int Right; internal int Bottom;
    internal readonly PhysicalRect ToPhysical() => new(Left, Top, Right - Left, Bottom - Top);
}

internal static class NativeWindows
{
    internal delegate bool WindowCallback(nint hwnd, nint parameter);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool EnumWindows(WindowCallback callback, nint parameter);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindow(nint hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsWindowVisible(nint hwnd);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] internal static extern nint GetAncestor(nint hwnd, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] internal static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] internal static extern int GetWindowTextLength(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextW", CharSet = CharSet.Unicode)] internal static extern int GetWindowText(nint hwnd, StringBuilder title, int maxCount);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetClientRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ClientToScreen(nint hwnd, ref NativePoint point);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(nint hwnd, out uint processId);
    [DllImport("user32.dll")] internal static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] internal static extern int DwmGetWindowAttributeRect(nint hwnd, uint attribute, out NativeRect value, int size);
    [DllImport("dwmapi.dll", EntryPoint = "DwmGetWindowAttribute")] internal static extern int DwmGetWindowAttributeInt(nint hwnd, uint attribute, out int value, int size);
}
