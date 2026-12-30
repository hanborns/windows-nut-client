using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.Win32;
using NutClient.Core;

namespace NutClient.App;

/// <summary>Notification area icon. WinUI has no control for it, so this uses Shell_NotifyIcon directly.</summary>
public sealed class TrayIcon : IDisposable
{
    private const int CallbackMessage = 0x8001; // WM_APP + 1
    private const int WM_CONTEXTMENU = 0x7B, WM_SETTINGCHANGE = 0x1A, WM_DISPLAYCHANGE = 0x7E, WM_DPICHANGED = 0x2E0;
    private const int NIN_SELECT = 0x400, NIN_KEYSELECT = 0x401, NIN_BALLOONUSERCLICK = 0x405;
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 1, NIF_ICON = 2, NIF_TIP = 4, NIF_INFO = 0x10, NIF_SHOWTIP = 0x80;

    private readonly WndProc _wndProc; // keeps the callback alive
    private readonly nint _hwnd;
    private readonly int _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly Dictionary<string, nint> _icons = [];
    private string _iconName = "offline";
    private string _tip = "NUT Client";
    private bool _added;

    public event Action? OpenRequested;
    public event Action? SettingsRequested;
    public event Action? ExitRequested;
    public event Action? DisplayChanged;

    public DispatcherQueue Dispatcher { get; } = DispatcherQueue.GetForCurrentThread();

    public TrayIcon()
    {
        _wndProc = OnMessage;
        var cls = new WndClass
        {
            WndProc = Marshal.GetFunctionPointerForDelegate(_wndProc),
            Instance = GetModuleHandle(null),
            ClassName = "NutClient.Tray",
        };
        RegisterClass(ref cls);
        // A hidden top-level window: message-only windows do not get broadcasts such as TaskbarCreated.
        _hwnd = CreateWindowEx(0, cls.ClassName, "NUT Client", 0, 0, 0, 0, 0, 0, 0, cls.Instance, 0);
        Apply();
    }

    public void Update(AppState state)
    {
        var ups = state.PrimaryUps;
        var icon = !state.ServiceAvailable || !state.Configured || ups is null ? "offline"
            : ups.LowBattery || ups.ForcedShutdown || state.Snapshot.Plan.Initiated ? "low"
            : ups.OnBattery ? "battery"
            : ups.Connection == ConnectionState.Connected ? "online" : "offline";

        var tip = $"NUT Client – {Texts.Status(state)}";
        if (state.ServiceAvailable && ups is not null)
        {
            var reading = new UpsReading(ups.Variables);
            if (reading.Charge is { } charge) tip += $"\n{Texts.Format("TipCharge", charge / 100)}";
            if (reading.RuntimeSeconds is { } runtime) tip += $"\n{Texts.Format("TipRuntime", Texts.Duration(runtime))}";
        }
        if (_added && icon == _iconName && tip == _tip) return;
        _iconName = icon;
        _tip = tip;
        Apply();
    }

    /// <summary>Fallback for systems on which app notifications are not available.</summary>
    public void ShowBalloon(string title, string text, bool warning)
    {
        var data = Data(NIF_INFO);
        data.InfoTitle = title;
        data.Info = text.Length > 0 ? text : title;
        data.InfoFlags = warning ? 2 : 1;
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    private void Apply()
    {
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        data.Icon = LoadThemedIcon();
        data.Tip = _tip;
        if (_added && Shell_NotifyIcon(NIM_MODIFY, ref data)) return;
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
        data.Version = 4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    private NotifyIconData Data(int flags) => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(),
        Hwnd = _hwnd,
        Id = 1,
        Flags = flags,
        CallbackMessage = CallbackMessage,
        Tip = "",
        Info = "",
        InfoTitle = "",
    };

    private nint LoadThemedIcon()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        var light = key?.GetValue("SystemUsesLightTheme") is 1;
        var size = GetSystemMetricsForDpi(49 /* SM_CXSMICON */, GetDpiForSystem());
        var name = $"{_iconName}-{(light ? "light" : "dark")}";
        if (!_icons.TryGetValue($"{name}@{size}", out var icon))
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", name + ".ico");
            icon = _icons[$"{name}@{size}"] = LoadImage(0, path, 1 /* IMAGE_ICON */, size, size, 0x10 /* LR_LOADFROMFILE */);
        }
        return icon;
    }

    private nint OnMessage(nint hwnd, int message, nint wParam, nint lParam)
    {
        if (message == _taskbarCreated)
        {
            _added = false;
            Apply();
        }
        switch (message)
        {
            case CallbackMessage:
                switch ((int)lParam & 0xFFFF)
                {
                    case NIN_SELECT or NIN_KEYSELECT or NIN_BALLOONUSERCLICK: OpenRequested?.Invoke(); break;
                    case WM_CONTEXTMENU: ShowMenu((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF)); break;
                }
                return 0;
            case WM_SETTINGCHANGE or WM_DISPLAYCHANGE or WM_DPICHANGED:
                // Light/dark taskbar, work area or scaling may have changed.
                Dispatcher.TryEnqueue(() =>
                {
                    Apply();
                    DisplayChanged?.Invoke();
                });
                break;
        }
        return DefWindowProc(hwnd, message, wParam, lParam);
    }

    private void ShowMenu(int x, int y)
    {
        var menu = CreatePopupMenu();
        AppendMenu(menu, 0, 1, Texts.Get("MenuOpen"));
        SetMenuDefaultItem(menu, 1, 0);
        AppendMenu(menu, 0, 2, Texts.Get("MenuSettings"));
        AppendMenu(menu, 0x800 /* MF_SEPARATOR */, 0, null);
        AppendMenu(menu, 0, 3, Texts.Get("MenuExit"));
        // Without the foreground the menu would not close when the user clicks elsewhere.
        SetForegroundWindow(_hwnd);
        var command = TrackPopupMenuEx(menu, 0x100 | 0x2 /* TPM_RETURNCMD | TPM_RIGHTBUTTON */, x, y, _hwnd, 0);
        DestroyMenu(menu);
        // Leave the window procedure before opening or closing XAML windows.
        Dispatcher.TryEnqueue(() => (command switch
        {
            1 => OpenRequested,
            2 => SettingsRequested,
            3 => ExitRequested,
            _ => null,
        })?.Invoke());
    }

    public void Dispose()
    {
        var data = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
        DestroyWindow(_hwnd);
        foreach (var icon in _icons.Values) DestroyIcon(icon);
        _icons.Clear();
    }

    private delegate nint WndProc(nint hwnd, int message, nint wParam, nint lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClass
    {
        public uint Style;
        public nint WndProc;
        public int ClassExtra, WindowExtra;
        public nint Instance, Icon, Cursor, Background;
        public string? MenuName;
        public string ClassName;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public nint Hwnd;
        public int Id, Flags, CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public int State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public int Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public int InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "Shell_NotifyIconW")]
    private static extern bool Shell_NotifyIcon(int message, ref NotifyIconData data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassW")]
    private static extern ushort RegisterClass(ref WndClass cls);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")]
    private static extern nint CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, nint parent, nint menu, nint instance, nint param);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern nint DefWindowProc(nint hwnd, int message, nint wParam, nint lParam);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterWindowMessageW")]
    private static extern int RegisterWindowMessage(string name);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetModuleHandleW")]
    private static extern nint GetModuleHandle(string? name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "LoadImageW")]
    private static extern nint LoadImage(nint instance, string name, int type, int cx, int cy, int flags);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
    [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint CreatePopupMenu();
    [DllImport("user32.dll")] private static extern bool DestroyMenu(nint menu);
    [DllImport("user32.dll")] private static extern bool SetMenuDefaultItem(nint menu, int item, int byPosition);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "AppendMenuW")]
    private static extern bool AppendMenu(nint menu, int flags, nint id, string? text);
    [DllImport("user32.dll")]
    private static extern int TrackPopupMenuEx(nint menu, int flags, int x, int y, nint hwnd, nint parameters);
}
