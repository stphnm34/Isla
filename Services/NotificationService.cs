using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Isla.Services;

public sealed class IslaNotification
{
    public uint Id { get; init; }
    public string App { get; init; } = "";
    public string AppId { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public BitmapSource? Icon { get; init; }
    public DateTimeOffset Time { get; init; }
    public bool Read { get; set; }
}

/// <summary>
/// Reads other apps' Windows notifications (Discord, WhatsApp...). Only works when Isla is installed as a
/// package and the user allowed notification access; otherwise Available stays false and the tile is hidden.
/// </summary>
public sealed class NotificationService
{
    private const int Keep = 50;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(2) };
    private UserNotificationListener? _listener;
    private readonly HashSet<uint> _known = new();
    private bool _syncing, _syncAgain;

    public bool Available { get; private set; }
    public List<IslaNotification> Items { get; } = new();
    public int Unread => Items.Count(n => !n.Read);

    /// <summary>A new notification from an app that isn't muted.</summary>
    public event Action<IslaNotification>? Arrived;
    /// <summary>The list changed in any way.</summary>
    public event Action? Changed;

    public NotificationService(Dispatcher dispatcher) => _dispatcher = dispatcher;

    public async Task StartAsync()
    {
        if (!PackageInfo.IsPackaged) return;
        try
        {
            _listener = UserNotificationListener.Current;
            var status = await _listener.RequestAccessAsync();
            if (status != UserNotificationListenerAccessStatus.Allowed) return;
        }
        catch { return; }

        Available = true;
        await SyncAsync(initial: true);

        // The live event is quicker, but a desktop app can subscribe to it without it ever firing,
        // so always poll every 2 s as well (a sync with nothing new is cheap).
        try { _listener.NotificationChanged += (_, _) => _dispatcher.InvokeAsync(() => _ = SyncAsync(false)); }
        catch { }
        _poll.Tick += (_, _) => _ = SyncAsync(false);
        _poll.Start();
        Changed?.Invoke();
    }

    private async Task SyncAsync(bool initial)
    {
        if (_listener == null) return;
        if (_syncing) { _syncAgain = true; return; } // run once more when this pass ends
        _syncing = true;
        try
        {
            IReadOnlyList<UserNotification> current;
            try { current = await _listener.GetNotificationsAsync(NotificationKinds.Toast); }
            catch { return; }

            // Items stay until the user dismisses them, even after the app withdraws its notification
            // (WhatsApp takes its toasts back within a second or two).
            var ids = current.Select(n => n.Id).ToHashSet();
            bool changed = false;
            _known.IntersectWith(ids);
            _known.UnionWith(Items.Select(i => i.Id).Where(ids.Contains)); // after a refilter: don't add twice

            foreach (var n in current.OrderBy(n => n.CreationTime))
            {
                if (!_known.Add(n.Id)) continue;
                var item = await ConvertAsync(n);
                if (item == null || IsMuted(item.App) || !IsAllowed(item)) continue;

                item.Read = initial; // what was already in the notification centre isn't "new"
                Items.Insert(0, item);
                changed = true;
                if (!initial) Arrived?.Invoke(item);
            }

            if (Items.Count > Keep) Items.RemoveRange(Keep, Items.Count - Keep);
            if (changed) Changed?.Invoke();
        }
        finally { _syncing = false; }
        if (_syncAgain) { _syncAgain = false; await SyncAsync(false); }
    }

    private static async Task<IslaNotification?> ConvertAsync(UserNotification n)
    {
        try
        {
            string app = "", appId = "";
            BitmapSource? icon = null;
            try
            {
                app = n.AppInfo.DisplayInfo.DisplayName;
                appId = n.AppInfo.AppUserModelId;
                icon = await LoadIconAsync(n);
            }
            catch { }

            var binding = n.Notification.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            var texts = binding?.GetTextElements().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).ToList() ?? new();

            return new IslaNotification
            {
                Id = n.Id,
                App = string.IsNullOrEmpty(app) ? "App" : app,
                AppId = appId,
                Title = texts.FirstOrDefault() ?? app,
                Body = string.Join("\n", texts.Skip(1)),
                Icon = icon,
                Time = n.CreationTime,
            };
        }
        catch { return null; }
    }

    private static async Task<BitmapSource?> LoadIconAsync(UserNotification n)
    {
        var reference = n.AppInfo.DisplayInfo.GetLogo(new Windows.Foundation.Size(48, 48));
        using var ras = await reference.OpenReadAsync();
        using var stream = ras.AsStreamForRead();
        var ms = new MemoryStream();
        await stream.CopyToAsync(ms);
        ms.Position = 0;

        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.StreamSource = ms;
        bmp.DecodePixelWidth = 48;
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private static bool IsMuted(string app) =>
        AppSettings.Current.MutedApps.Contains(app, StringComparer.OrdinalIgnoreCase);

    /// <summary>Names/app ids of the chat apps kept by "Only WhatsApp, Viber and Messenger".</summary>
    private static readonly string[] ChatApps =
    {
        "whatsapp", "viber", "messenger",
        "facebook.317180b0bb486", // Messenger's Microsoft Store package id
    };

    private static bool IsAllowed(IslaNotification n)
    {
        if (!AppSettings.Current.OnlyChatApps) return true;
        string app = n.App.ToLowerInvariant(), id = n.AppId.ToLowerInvariant();
        return ChatApps.Any(c => app.Contains(c) || id.Contains(c));
    }

    /// <summary>Reloads the list after the filter changed (brings back or drops what's in the notification centre).</summary>
    public async Task RefilterAsync()
    {
        if (!Available) return;
        Items.RemoveAll(n => !IsAllowed(n));
        _known.Clear();
        Changed?.Invoke();
        await SyncAsync(initial: true);
    }

    // ---- Actions ------------------------------------------------------------

    /// <summary>Brings the app forward (Windows doesn't let other apps open the exact chat) and marks it read.</summary>
    public void Open(IslaNotification n)
    {
        n.Read = true;
        if (!string.IsNullOrEmpty(n.AppId))
        {
            try { Process.Start("explorer.exe", $"shell:AppsFolder\\{n.AppId}"); } catch { }
        }
        Changed?.Invoke();
    }

    /// <summary>Removes it here and from the Windows notification centre.</summary>
    public void Dismiss(IslaNotification n)
    {
        try { _listener?.RemoveNotification(n.Id); } catch { }
        Items.Remove(n);
        Changed?.Invoke();
    }

    public void ClearAll()
    {
        foreach (var n in Items.ToList())
            try { _listener?.RemoveNotification(n.Id); } catch { }
        Items.Clear();
        Changed?.Invoke();
    }

    public void MarkAllRead()
    {
        if (Items.All(n => n.Read)) return;
        foreach (var n in Items) n.Read = true;
        Changed?.Invoke();
    }

    public void Mute(string app)
    {
        var s = AppSettings.Current;
        if (!s.MutedApps.Contains(app, StringComparer.OrdinalIgnoreCase)) s.MutedApps.Add(app);
        s.Save();
        Items.RemoveAll(n => string.Equals(n.App, app, StringComparison.OrdinalIgnoreCase));
        Changed?.Invoke();
    }
}
