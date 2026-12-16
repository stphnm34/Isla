using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Isla.Services;

/// <summary>The files Windows lists as recently opened (%AppData%\Microsoft\Windows\Recent).</summary>
public static class RecentFiles
{
    private static readonly string Folder =
        Environment.GetFolderPath(Environment.SpecialFolder.Recent);

    /// <summary>The newest files that still exist (folders left out), newest first.</summary>
    public static async Task<List<FavoriteApp>> GetAsync(int count) =>
        (await GetTimedAsync(count)).Select(r => r.Item).ToList();

    /// <summary>The same, with when each was opened (its shortcut in Recent was last written).</summary>
    public static Task<List<RecentItem>> GetTimedAsync(int count)
    {
        var tcs = new TaskCompletionSource<List<RecentItem>>();
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(Read(count)); }
            catch { tcs.SetResult(new()); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA); // the shortcut reader is a COM object
        thread.Start();
        return tcs.Task;
    }

    private static List<RecentItem> Read(int count)
    {
        var result = new List<RecentItem>();
        if (!Directory.Exists(Folder)) return result;
        var type = Type.GetTypeFromProgID("WScript.Shell");
        if (type == null) return result;
        dynamic shell = Activator.CreateInstance(type)!;

        var links = new DirectoryInfo(Folder).GetFiles("*.lnk")
            .OrderByDescending(f => f.LastWriteTimeUtc).Take(60);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var link in links)
        {
            string target;
            try { target = shell.CreateShortcut(link.FullName).TargetPath; }
            catch { continue; }
            if (string.IsNullOrEmpty(target) || !File.Exists(target) || !seen.Add(target)) continue;
            result.Add(new RecentItem(Launcher.FromPath(target), link.LastWriteTime, IsApp: false));
            if (result.Count == count) break;
        }
        return result;
    }
}
