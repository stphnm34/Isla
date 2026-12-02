using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Isla.Services;

/// <summary>A pinned app, file or folder. Target is "shell:AppsFolder\&lt;id&gt;" for installed apps, else a path.</summary>
public sealed class FavoriteApp
{
    public string Name { get; set; } = "";
    public string Target { get; set; } = "";
}

/// <summary>Installed apps (as in Start), their icons, and launching them.</summary>
public static class Launcher
{
    private static readonly ConcurrentDictionary<string, BitmapSource?> Icons = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Everything in Start's "All apps" list, sorted by name.</summary>
    public static Task<List<FavoriteApp>> GetInstalledAsync() => RunSta(() =>
    {
        var list = new List<FavoriteApp>();
        var type = Type.GetTypeFromProgID("Shell.Application");
        if (type == null) return list;
        dynamic shell = Activator.CreateInstance(type)!;
        dynamic folder = shell.NameSpace("shell:AppsFolder");
        foreach (dynamic item in folder.Items())
        {
            string name = item.Name;
            string id = item.Path;
            if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(id)) continue;
            // Skip uninstallers, help files and web links that Start also lists.
            if (name.Contains("uninstall", StringComparison.OrdinalIgnoreCase)) continue;
            if (id.StartsWith("http", StringComparison.OrdinalIgnoreCase)) continue;
            list.Add(new FavoriteApp { Name = name, Target = @"shell:AppsFolder\" + id });
        }
        return list.GroupBy(a => a.Target).Select(g => g.First())
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    });

    /// <summary>A pin for a dropped file, folder or shortcut.</summary>
    public static FavoriteApp FromPath(string path)
    {
        string name = Directory.Exists(path)
            ? new DirectoryInfo(path).Name
            : Path.GetFileNameWithoutExtension(path);
        return new FavoriteApp { Name = string.IsNullOrEmpty(name) ? path : name, Target = path };
    }

    public static void Launch(FavoriteApp app)
    {
        try
        {
            if (app.Target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
                System.Diagnostics.Process.Start("explorer.exe", app.Target);
            else
                Shell.Open(app.Target);
        }
        catch { }
    }

    /// <summary>True if the icon was already looked up (icon may still be null: the item has none).</summary>
    public static bool TryGetCachedIcon(string target, out BitmapSource? icon) => Icons.TryGetValue(target, out icon);

    /// <summary>Loads icons on a background thread; onLoaded runs on the UI thread for each one.</summary>
    public static Task LoadIconsAsync(IEnumerable<string> targets, Action<string, BitmapSource?> onLoaded, System.Windows.Threading.Dispatcher dispatcher)
    {
        var todo = targets.Where(t => !Icons.ContainsKey(t)).Distinct().ToList();
        if (todo.Count == 0) return Task.CompletedTask;
        return RunSta(() =>
        {
            foreach (var target in todo)
            {
                var icon = Icons.GetOrAdd(target, LoadIcon);
                dispatcher.InvokeAsync(() => onLoaded(target, icon));
            }
            return true;
        });
    }

    // ---- Shell icons --------------------------------------------------------

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr bindContext,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr h, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr h);

    private const int SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    private static BitmapSource? LoadIcon(string target)
    {
        IntPtr hbm = IntPtr.Zero;
        try
        {
            SHCreateItemFromParsingName(target, IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out var factory);
            if (factory.GetImage(new SIZE { cx = 64, cy = 64 }, SIIGBF_ICONONLY | SIIGBF_BIGGERSIZEOK, out hbm) != 0) return null;

            BitmapSource result;
            // Copy the 32-bit pixels ourselves: the usual HBITMAP conversion loses the transparency.
            if (GetObject(hbm, Marshal.SizeOf<BITMAP>(), out var bm) != 0 && bm.bmBits != IntPtr.Zero && bm.bmBitsPixel == 32)
            {
                int h = Math.Abs(bm.bmHeight);
                result = BitmapSource.Create(bm.bmWidth, h, 96, 96, PixelFormats.Pbgra32, null,
                    bm.bmBits, bm.bmWidthBytes * h, bm.bmWidthBytes);
                if (bm.bmHeight > 0) // stored bottom-up
                    result = new TransformedBitmap(result, new ScaleTransform(1, -1));
            }
            else
            {
                result = Imaging.CreateBitmapSourceFromHBitmap(hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            }
            result.Freeze();
            return result;
        }
        catch { return null; }
        finally { if (hbm != IntPtr.Zero) DeleteObject(hbm); }
    }

    private static Task<T> RunSta<T>(Func<T> work)
    {
        var tcs = new TaskCompletionSource<T>();
        var thread = new Thread(() =>
        {
            try { tcs.SetResult(work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }
}
