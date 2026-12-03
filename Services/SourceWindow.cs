using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace Isla.Services;

/// <summary>
/// Brings the player that's making the sound to the front: the app's window (Spotify, VLC…), or for a
/// browser the window and tab that's playing (found by its title). Starts the app if it isn't running.
/// </summary>
public static class SourceWindow
{
    private static readonly string[] Browsers = { "chrome", "msedge", "firefox", "opera", "brave", "vivaldi" };

    /// <summary>Returns false if nothing could be found or started.</summary>
    public static async Task<bool> ShowAsync(string appId, string friendlyName, string mediaTitle)
    {
        var names = ProcessNames(appId, friendlyName);
        var pids = new HashSet<uint>();
        foreach (var name in names)
            foreach (var p in Process.GetProcessesByName(name)) { pids.Add((uint)p.Id); p.Dispose(); }

        var windows = TopWindows(pids);
        if (windows.Count == 0) return Launch(appId, names);

        IntPtr target = windows.FirstOrDefault(w => Matches(w.Title, mediaTitle)).Handle;

        // A browser shows only the active tab's title: look through the tabs for the one playing.
        if (target == IntPtr.Zero && names.Any(n => Browsers.Contains(n)) && mediaTitle.Length > 0)
            target = await Task.Run(() => SelectTab(windows, mediaTitle));

        if (target == IntPtr.Zero) target = windows[0].Handle;
        Focus(target);
        return true;
    }

    /// <summary>Process names to look for, from the player's app id.</summary>
    private static List<string> ProcessNames(string appId, string friendlyName)
    {
        var lower = appId.ToLowerInvariant();
        var names = new List<string>();
        foreach (var b in Browsers)
            if (lower.Contains(b)) names.Add(b);
        if (lower.Contains("edge")) names.Add("msedge");
        if (lower.Contains("spotify")) names.Add("spotify");
        if (lower.Contains("zunemusic")) names.Add("Microsoft.Media.Player");
        if (lower.Contains("applemusic")) names.Add("AppleMusic");
        if (lower.Contains("vlc")) names.Add("vlc");

        if (names.Count == 0)
        {
            // Desktop apps usually report their exe name ("foobar2000.exe").
            var id = appId;
            int bang = id.IndexOf('!');
            if (bang > 0) id = id[..bang];
            id = System.IO.Path.GetFileName(id);
            if (id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) id = id[..^4];
            if (id.Length > 0) names.Add(id);
            if (friendlyName.Length > 0) names.Add(friendlyName);
        }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool Matches(string windowTitle, string mediaTitle) =>
        mediaTitle.Length > 0 && windowTitle.Contains(mediaTitle, StringComparison.OrdinalIgnoreCase);

    /// <summary>Finds the browser tab whose title contains the song and selects it. Returns its window.</summary>
    private static IntPtr SelectTab(List<(IntPtr Handle, string Title)> windows, string mediaTitle)
    {
        var isTab = new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem);
        foreach (var (handle, _) in windows)
        {
            try
            {
                var root = AutomationElement.FromHandle(handle);
                foreach (AutomationElement tab in root.FindAll(TreeScope.Descendants, isTab))
                {
                    if (!Matches(tab.Current.Name, mediaTitle)) continue;
                    if (tab.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var sel))
                        ((SelectionItemPattern)sel).Select();
                    else if (tab.TryGetCurrentPattern(InvokePattern.Pattern, out var inv))
                        ((InvokePattern)inv).Invoke();
                    return handle;
                }
            }
            catch { /* window closed or doesn't expose its tabs */ }
        }
        return IntPtr.Zero;
    }

    /// <summary>Starts the app: a Store app by its id, a desktop app by its exe name.</summary>
    private static bool Launch(string appId, List<string> names)
    {
        try
        {
            if (appId.Contains('!'))
                Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{appId}") { UseShellExecute = true });
            else
                Process.Start(new ProcessStartInfo(appId.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? appId : names[0] + ".exe") { UseShellExecute = true });
            return true;
        }
        catch { return false; }
    }

    // ---- Win32 -------------------------------------------------------------

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc proc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetWindow(IntPtr hWnd, uint cmd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);

    /// <summary>The processes' visible, titled, top-level windows, front-most first.</summary>
    private static List<(IntPtr Handle, string Title)> TopWindows(HashSet<uint> pids)
    {
        var list = new List<(IntPtr, string)>();
        if (pids.Count == 0) return list;
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h) || GetWindow(h, 4 /* GW_OWNER */) != IntPtr.Zero) return true;
            GetWindowThreadProcessId(h, out uint pid);
            if (!pids.Contains(pid)) return true;
            var sb = new StringBuilder(512);
            GetWindowText(h, sb, sb.Capacity);
            if (sb.Length > 0) list.Add((h, sb.ToString()));
            return true;
        }, IntPtr.Zero);
        return list;
    }

    private static void Focus(IntPtr hwnd)
    {
        if (IsIconic(hwnd)) ShowWindow(hwnd, 9 /* SW_RESTORE */);
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd) return;

        // Windows only lets the foreground app hand focus over; a tap of Alt counts as input and lifts that.
        keybd_event(0x12 /* VK_MENU */, 0, 0, UIntPtr.Zero);
        keybd_event(0x12, 0, 2 /* KEYEVENTF_KEYUP */, UIntPtr.Zero);
        SetForegroundWindow(hwnd);
    }
}
