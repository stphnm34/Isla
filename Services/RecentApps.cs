using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Isla.Services;

/// <summary>An app or file the user opened, and when.</summary>
public sealed record RecentItem(FavoriteApp Item, DateTime Opened, bool IsApp);

/// <summary>The apps the user started lately, from Windows' own launch history (UserAssist: the list
/// Start uses for "most used"). Only apps in Start's app list are kept, so installers and one-off
/// programs drop out, and each comes back as a launchable Start entry.</summary>
public static class RecentApps
{
    // The "programs" part of UserAssist: value names are ROT13-encoded app ids; bytes 60-67 hold when it was last started.
    private const string KeyPath =
        @"Software\Microsoft\Windows\CurrentVersion\Explorer\UserAssist\{CEBFF5CD-ACE2-4F4F-9178-9926F41749EA}\Count";
    private const string AppsFolder = @"shell:AppsFolder\";

    /// <summary>Newest first. installed = Start's apps (Launcher.GetInstalledAsync).</summary>
    public static Task<List<RecentItem>> GetAsync(IReadOnlyList<FavoriteApp> installed, int count) =>
        Task.Run(() =>
        {
            try { return Read(installed, count); }
            catch { return new List<RecentItem>(); }
        });

    private static List<RecentItem> Read(IReadOnlyList<FavoriteApp> installed, int count)
    {
        var byId = new Dictionary<string, FavoriteApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in installed)
            if (app.Target.StartsWith(AppsFolder, StringComparison.OrdinalIgnoreCase))
                byId.TryAdd(app.Target.Substring(AppsFolder.Length), app);

        var result = new List<RecentItem>();
        using var key = Registry.CurrentUser.OpenSubKey(KeyPath);
        if (key == null) return result;
        foreach (var name in key.GetValueNames())
        {
            if (key.GetValue(name) is not byte[] data || data.Length < 68) continue;
            long fileTime = BitConverter.ToInt64(data, 60);
            if (fileTime <= 0) continue;
            if (!byId.TryGetValue(Rot13(name), out var app)) continue;
            if (app.Target.Contains("Isla.DynamicIsland", StringComparison.OrdinalIgnoreCase)) continue; // that's us
            DateTime opened;
            try { opened = DateTime.FromFileTime(fileTime); } catch { continue; }
            result.Add(new RecentItem(app, opened, IsApp: true));
        }
        return result
            .GroupBy(r => r.Item.Target, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(r => r.Opened).First())
            .OrderByDescending(r => r.Opened)
            .Take(count)
            .ToList();
    }

    private static string Rot13(string s) => new(s.Select(c =>
        c is >= 'a' and <= 'z' ? (char)('a' + (c - 'a' + 13) % 26) :
        c is >= 'A' and <= 'Z' ? (char)('A' + (c - 'A' + 13) % 26) : c).ToArray());
}
