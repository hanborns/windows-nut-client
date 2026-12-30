using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Xaml;

namespace NutClient.App;

internal static class WindowTools
{
    public static nint Handle(this Window window) => Win32Interop.GetWindowFromWindowId(window.AppWindow.Id);

    /// <summary>Physical pixels per device independent pixel on the window's monitor.</summary>
    public static double Scale(this Window window) => GetDpiForWindow(window.Handle()) / 96.0;

    /// <summary>Keeps the window out of the taskbar and Alt+Tab and never gives it the focus.</summary>
    public static void MakeNonActivating(this Window window)
    {
        const int GWL_EXSTYLE = -20;
        const int WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x40000;
        var style = GetWindowLong(window.Handle(), GWL_EXSTYLE);
        SetWindowLong(window.Handle(), GWL_EXSTYLE, (style | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE) & ~WS_EX_APPWINDOW);
    }

    public static void BringToTop(this Window window) =>
        SetWindowPos(window.Handle(), -1 /* HWND_TOPMOST */, 0, 0, 0, 0, 0x1 | 0x2 | 0x10 /* NOSIZE | NOMOVE | NOACTIVATE */);

    /// <summary>AppWindow.ResizeClient reserves room for a title bar even when the window has none.</summary>
    public static bool FitClient(this Window window, int width, int height)
    {
        GetClientRect(window.Handle(), out var client);
        if (client.Right == width && client.Bottom == height) return false;
        var outer = window.AppWindow.Size;
        window.AppWindow.Resize(new(outer.Width - client.Right + width, outer.Height - client.Bottom + height));
        return true;
    }

    public static void ToForeground(this Window window) => SetForegroundWindow(window.Handle());

    public static (int X, int Y) CursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll")] private static extern bool GetClientRect(nint hwnd, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] private static extern int GetWindowLong(nint hwnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")] private static extern int SetWindowLong(nint hwnd, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, int flags);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
}
