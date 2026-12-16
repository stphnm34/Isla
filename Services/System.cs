using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;

namespace Isla.Services;

/// <summary>Win32 helpers for the island window.</summary>
internal static class Native
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;   // hidden from Alt+Tab
    private const int WS_EX_NOACTIVATE = 0x08000000;   // never steals focus

    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hWnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hWnd, int index, int value);

    public static void MakeToolWindow(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(POINT pt);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    /// <summary>Is the window at this screen point (physical pixels) one of Isla's own (island, menus, tooltips)?</summary>
    public static bool IsOwnWindowAt(Point screen)
    {
        var hwnd = WindowFromPoint(new POINT { X = (int)screen.X, Y = (int)screen.Y });
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == (uint)Environment.ProcessId;
    }

    /// <summary>Lets the island take keyboard focus (while typing a note), or stops it again.</summary>
    public static void SetActivatable(Window window, bool activatable)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        int style = GetWindowLong(hwnd, GWL_EXSTYLE);
        style = activatable ? style & ~WS_EX_NOACTIVATE : style | WS_EX_NOACTIVATE;
        SetWindowLong(hwnd, GWL_EXSTYLE, style);
    }

    // ---- Monitors ----------------------------------------------------------

    private const int MONITOR_DEFAULTTONEAREST = 2;
    private const int MONITOR_DEFAULTTOPRIMARY = 1;

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MONITORINFOEX
    {
        public int cbSize;
        public RECT rcMonitor, rcWork;
        public int dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string szDevice;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr rect, IntPtr data);

    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT pt);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(POINT pt, int flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFOEX info);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr clip, MonitorEnumProc proc, IntPtr data);

    /// <summary>A monitor's device name and bounds in physical pixels.</summary>
    public readonly record struct Monitor(string Device, Rect Bounds);

    private static Monitor? Info(IntPtr hMonitor)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (hMonitor == IntPtr.Zero || !GetMonitorInfo(hMonitor, ref info)) return null;
        var r = info.rcMonitor;
        return new Monitor(info.szDevice, new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
    }

    /// <summary>The monitor under the mouse cursor.</summary>
    public static Monitor? MonitorAtCursor() =>
        GetCursorPos(out var pt) ? Info(MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST)) : null;

    /// <summary>The monitor with this device name, or the primary one if it's gone.</summary>
    public static Monitor? FindMonitor(string? device)
    {
        Monitor? found = null;
        if (!string.IsNullOrEmpty(device))
        {
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, _, _, _) =>
            {
                var m = Info(h);
                if (m?.Device == device) { found = m; return false; }
                return true;
            }, IntPtr.Zero);
        }
        return found ?? Info(MonitorFromPoint(default, MONITOR_DEFAULTTOPRIMARY));
    }
}

/// <summary>
/// Reports mouse clicks anywhere on screen (physical pixels) while installed. Used to close the island
/// on a click outside it, since the island never takes focus and so never hears about other windows.
/// </summary>
internal sealed class ClickWatcher : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201, WM_RBUTTONDOWN = 0x0204, WM_MBUTTONDOWN = 0x0207;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT { public int X, Y, MouseData, Flags, Time; public IntPtr ExtraInfo; }

    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr module, uint thread);
    [DllImport("user32.dll")] private static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);

    private readonly HookProc _proc; // kept alive so the GC can't collect it while Windows calls it
    private readonly Action<Point> _onClick;
    private IntPtr _hook;

    public ClickWatcher(Action<Point> onClick)
    {
        _onClick = onClick;
        _proc = Callback;
    }

    public bool Active => _hook != IntPtr.Zero;

    public void Start()
    {
        if (_hook == IntPtr.Zero) _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
    }

    public void Stop()
    {
        if (_hook == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    private IntPtr Callback(int code, IntPtr wParam, IntPtr lParam)
    {
        int msg = (int)wParam;
        if (code >= 0 && (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN))
        {
            var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            // Never block here: Windows waits on this hook for every click. Handle it a moment later.
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => _onClick(new Point(info.X, info.Y)));
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    public void Dispose() => Stop();
}

/// <summary>Whether Isla runs as an installed (MSIX) package. Notifications need this.</summary>
internal static class PackageInfo
{
    public static bool IsPackaged { get; } = Check();

    private static bool Check()
    {
        try { return Windows.ApplicationModel.Package.Current?.Id != null; }
        catch { return false; }
    }
}

/// <summary>"Start with Windows": the package's startup task when installed, else the per-user Run key.</summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Isla";
    private const string TaskId = "IslaStartup";

    public static async Task<bool> IsEnabledAsync()
    {
        if (PackageInfo.IsPackaged)
        {
            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
                return task.State is Windows.ApplicationModel.StartupTaskState.Enabled
                    or Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
            }
            catch { return false; }
        }
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(Name) is string;
    }

    public static async Task SetAsync(bool enabled)
    {
        if (PackageInfo.IsPackaged)
        {
            try
            {
                var task = await Windows.ApplicationModel.StartupTask.GetAsync(TaskId);
                if (!enabled) { task.Disable(); return; }
                if (task.State == Windows.ApplicationModel.StartupTaskState.DisabledByUser)
                    Shell.Open("ms-settings:startupapps"); // Windows only lets the user re-enable it there
                else
                    await task.RequestEnableAsync();
            }
            catch { }
            return;
        }

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled && Environment.ProcessPath is { } path)
            key.SetValue(Name, $"\"{path}\"");
        else
            key.DeleteValue(Name, throwOnMissingValue: false);
    }
}

/// <summary>Windows dark mode (apps + system), switched through the same registry values Settings uses.</summary>
internal static class DarkMode
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam,
        int flags, int timeout, out IntPtr result);

    public static bool IsOn
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
    }

    public static void Set(bool dark)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(Key))
        {
            key.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            key.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
        }
        // Tell running apps and the taskbar to repaint with the new theme.
        SendMessageTimeout((IntPtr)0xFFFF, 0x001A /* WM_SETTINGCHANGE */, IntPtr.Zero, "ImmersiveColorSet",
            0x0002 /* SMTO_ABORTIFHUNG */, 200, out _);
    }
}

internal static class Shell
{
    public static void Open(string target)
    {
        try { Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); } catch { }
    }
}

/// <summary>Settings stored in %AppData%\Isla\settings.json. One shared instance.</summary>
internal sealed class AppSettings
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "settings.json");

    public static AppSettings Current { get; } = Load();

    public bool FirstRunDone { get; set; }
    /// <summary>Device name of the screen the island sits on; null = primary screen.</summary>
    public string? Screen { get; set; }
    /// <summary>Where along the top edge the island sits: 0 = left, 0.5 = middle, 1 = right.</summary>
    public double? ScreenX { get; set; }

    /// <summary>true = hovering only shows an arrow, pulling it down opens the island; false = hovering opens it.</summary>
    public bool PullToOpen { get; set; } = true;
    /// <summary>Wait this long after the mouse arrives before opening (0 = instantly), when hovering opens it.</summary>
    public int HoverDelayMs { get; set; }
    /// <summary>false = close when the mouse leaves; true = stay open until a click outside the island.</summary>
    public bool CloseOnClickOutside { get; set; }
    /// <summary>A paused player stays on the island this long.</summary>
    public int MusicIdleMinutes { get; set; } = 5;
    /// <summary>Tiles the user switched off (see Tiles in MainWindow).</summary>
    public List<string> HiddenTiles { get; set; } = new();
    /// <summary>Apps whose notifications Isla ignores (display names).</summary>
    public List<string> MutedApps { get; set; } = new();
    public bool HideNotificationContent { get; set; }
    /// <summary>How long a notification pop-up stays, in seconds; 0 = until it's hovered; -1 = no pop-up at all.</summary>
    public int NotificationSeconds { get; set; } = 5;
    /// <summary>While nothing is happening, the closed pill is see-through with three dots.</summary>
    public bool SeeThroughPill { get; set; } = true;
    /// <summary>While idle, the closed pill slides up off the screen; three dots at the top edge mark it.</summary>
    public bool HidePillWhenIdle { get; set; } = true;
    /// <summary>How long the closed pill is, in pixels (it still grows when it has more to show).</summary>
    public int PillWidth { get; set; } = 200;
    /// <summary>How tall the closed pill is, in pixels.</summary>
    public int PillHeight { get; set; } = 36;
    /// <summary>The look: "default" (black and blue) or "cat" (plum and pink, cat face, paw sliders).</summary>
    public string Theme { get; set; } = "default";
    /// <summary>What the home screen's Apps &amp; files tile shows: "recent" (apps and files opened lately) or "pinned".</summary>
    public string AppsTileShows { get; set; } = "recent";
    /// <summary>Show only chat apps' notifications (WhatsApp, Viber, Messenger).</summary>
    public bool OnlyChatApps { get; set; } = true;
    /// <summary>The user's everyday apps, files and folders on the Apps page, in order.</summary>
    public List<FavoriteApp> Favorites { get; set; } = new();
    /// <summary>Files the user pinned as important (Apps page › Files), in order.</summary>
    public List<FavoriteApp> ImportantFiles { get; set; } = new();
    /// <summary>Size the Notes page was dragged to; null = the standard size.</summary>
    public double? NotesWidth { get; set; }
    public double? NotesHeight { get; set; }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { /* corrupt file: start fresh */ }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
