using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Windows.Devices.Enumeration;
using Windows.Devices.Geolocation;
using Windows.Devices.WiFi;
using Windows.Networking.Connectivity;
using Windows.Security.Credentials;

namespace Isla.Services;

public sealed class WiFiNetworkItem
{
    public string Ssid { get; init; } = "";
    /// <summary>0–4, as Windows shows them.</summary>
    public int Bars { get; init; }
    public double Rssi { get; init; }
    public bool Secured { get; init; }
    /// <summary>Windows has a profile for it (connected before), so no password is needed.</summary>
    public bool Saved { get; init; }
    public bool Connected { get; init; }
    public WiFiAvailableNetwork Network { get; init; } = null!;
}

/// <summary>Scans for Wi-Fi networks and connects to them.</summary>
public sealed class WiFiService
{
    private WiFiAdapter? _adapter;

    public async Task<bool> InitAsync()
    {
        if (_adapter != null) return true;
        if (await WiFiAdapter.RequestAccessAsync() != WiFiAccessStatus.Allowed) return false;
        var adapters = await WiFiAdapter.FindAllAdaptersAsync();
        _adapter = adapters.FirstOrDefault();
        return _adapter != null;
    }

    /// <summary>Windows 11 only gives network names to apps allowed to use location.</summary>
    public static async Task<bool> LocationAllowedAsync()
    {
        try { return await Geolocator.RequestAccessAsync() == GeolocationAccessStatus.Allowed; }
        catch { return false; }
    }

    /// <summary>Networks in range, one per name: the connected one first, then strongest signal first.</summary>
    public async Task<List<WiFiNetworkItem>> ScanAsync()
    {
        if (_adapter == null) return new();
        await _adapter.ScanAsync();

        string? connected = null;
        try
        {
            var profile = await _adapter.NetworkAdapter.GetConnectedProfileAsync();
            if (profile?.IsWlanConnectionProfile == true)
                connected = profile.WlanConnectionProfileDetails.GetConnectedSsid();
        }
        catch { }

        var saved = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var p in NetworkInformation.GetConnectionProfiles())
                if (p.IsWlanConnectionProfile) saved.Add(p.ProfileName);
        }
        catch { }

        return _adapter.NetworkReport.AvailableNetworks
            .Where(n => !string.IsNullOrWhiteSpace(n.Ssid))
            .GroupBy(n => n.Ssid)
            .Select(g => g.OrderByDescending(n => n.NetworkRssiInDecibelMilliwatts).First())
            .Select(n => new WiFiNetworkItem
            {
                Ssid = n.Ssid,
                Bars = n.SignalBars,
                Rssi = n.NetworkRssiInDecibelMilliwatts,
                Secured = n.SecuritySettings.NetworkAuthenticationType
                    is not (NetworkAuthenticationType.Open80211 or NetworkAuthenticationType.None),
                Saved = saved.Contains(n.Ssid),
                Connected = n.Ssid == connected,
                Network = n,
            })
            .OrderByDescending(i => i.Connected)
            .ThenByDescending(i => i.Rssi)
            .ToList();
    }

    /// <summary>Connects (password null = open network or one Windows already knows).</summary>
    public async Task<WiFiConnectionStatus> ConnectAsync(WiFiAvailableNetwork network, string? password)
    {
        if (_adapter == null) return WiFiConnectionStatus.UnspecifiedFailure;
        var result = password == null
            ? await _adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic)
            : await _adapter.ConnectAsync(network, WiFiReconnectionKind.Automatic, new PasswordCredential { Password = password });
        return result.ConnectionStatus;
    }

    public void Disconnect() => _adapter?.Disconnect();
}

public sealed class BluetoothDeviceItem
{
    public string Id { get; init; } = "";
    public string Name { get; set; } = "";
    /// <summary>Signal strength in dBm; null when Windows doesn't report it (often for paired devices out of range).</summary>
    public int? Rssi { get; set; }
    public bool Paired { get; set; }
    public bool Connected { get; set; }
    public DeviceInformation Info { get; init; } = null!;
}

/// <summary>Finds Bluetooth devices nearby (classic and Low Energy) while running.</summary>
public sealed class BluetoothScanner
{
    private const string IsPaired = "System.Devices.Aep.IsPaired";
    private const string IsConnected = "System.Devices.Aep.IsConnected";
    private const string Signal = "System.Devices.Aep.SignalStrength";

    // Bluetooth classic and Bluetooth LE association endpoints.
    private const string Query =
        "System.Devices.Aep.ProtocolId:=\"{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}\" OR " +
        "System.Devices.Aep.ProtocolId:=\"{bb7bb05e-5972-42b5-94fc-76eaa7084d49}\"";

    private readonly object _lock = new();
    private readonly Dictionary<string, BluetoothDeviceItem> _items = new();
    private DeviceWatcher? _watcher;

    /// <summary>The list changed. Any thread.</summary>
    public event Action? Changed;

    public bool Running => _watcher != null;

    public void Start()
    {
        if (_watcher != null) return;
        lock (_lock) _items.Clear();
        var watcher = DeviceInformation.CreateWatcher(Query, new[] { IsPaired, IsConnected, Signal },
            DeviceInformationKind.AssociationEndpoint);

        watcher.Added += (w, info) =>
        {
            if (w != _watcher) return;
            lock (_lock) _items[info.Id] = Read(new BluetoothDeviceItem { Id = info.Id, Info = info }, info);
            Changed?.Invoke();
        };
        watcher.Updated += (w, update) =>
        {
            if (w != _watcher) return;
            lock (_lock)
            {
                if (!_items.TryGetValue(update.Id, out var item)) return;
                item.Info.Update(update);
                Read(item, item.Info);
            }
            Changed?.Invoke();
        };
        watcher.Removed += (w, update) =>
        {
            if (w != _watcher) return;
            lock (_lock) _items.Remove(update.Id);
            Changed?.Invoke();
        };

        _watcher = watcher;
        try { watcher.Start(); } catch { _watcher = null; }
    }

    public void Stop()
    {
        var w = _watcher;
        _watcher = null;
        try
        {
            if (w?.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted) w.Stop();
        }
        catch { }
    }

    /// <summary>Named devices, one per name: connected first, then strongest signal, then paired.</summary>
    public List<BluetoothDeviceItem> Snapshot()
    {
        lock (_lock)
        {
            return _items.Values
                .Where(i => !string.IsNullOrWhiteSpace(i.Name))
                .GroupBy(i => i.Name)
                // The same device often shows up twice (classic + LE): keep the most useful entry.
                .Select(g => g.OrderByDescending(i => i.Connected).ThenByDescending(i => i.Paired)
                              .ThenByDescending(i => i.Rssi ?? int.MinValue).First())
                .OrderByDescending(i => i.Connected)
                .ThenByDescending(i => i.Rssi ?? int.MinValue)
                .ThenByDescending(i => i.Paired)
                .ToList();
        }
    }

    public static async Task<DevicePairingResultStatus> PairAsync(BluetoothDeviceItem item)
    {
        try { return (await item.Info.Pairing.PairAsync()).Status; }
        catch { return DevicePairingResultStatus.Failed; }
    }

    private static BluetoothDeviceItem Read(BluetoothDeviceItem item, DeviceInformation info)
    {
        item.Name = info.Name;
        item.Paired = Get<bool>(info, IsPaired) ?? info.Pairing.IsPaired;
        item.Connected = Get<bool>(info, IsConnected) ?? false;
        // A device out of range reports 0 (or -127): that's "no signal", not the strongest one.
        var rssi = Get<int>(info, Signal);
        if (rssi != null) item.Rssi = rssi is < 0 and > -127 ? rssi : null;
        return item;
    }

    private static T? Get<T>(DeviceInformation info, string key) where T : struct =>
        info.Properties.TryGetValue(key, out var v) && v is T t ? t : null;
}
