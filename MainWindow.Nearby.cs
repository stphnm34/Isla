using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Isla.Services;
using Windows.Devices.Enumeration;
using Windows.Devices.WiFi;

namespace Isla;

/// <summary>
/// The Wi-Fi and Bluetooth pages: an on/off switch and what's in range, strongest signal first.
/// Click a network to connect (asks for the password when needed), a new Bluetooth device to pair.
/// </summary>
public partial class MainWindow
{
    private readonly WiFiService _wifi = new();
    private readonly BluetoothScanner _bt = new();
    private readonly DispatcherTimer _wifiScanTimer = new() { Interval = TimeSpan.FromSeconds(10) };
    private readonly DispatcherTimer _btRedraw = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private List<WiFiNetworkItem> _networks = new();
    private bool _wifiScanning, _wifiScannedOnce;
    private string? _connectingTo;   // network or device being connected/paired
    private string? _passwordFor;    // network whose password box is open
    private string? _nearbyMessage;  // problem to show under the list

    private bool OnNearbyPage => _expanded && _page is Page.WiFi or Page.Bluetooth;

    private void InitNearby()
    {
        _wifiScanTimer.Tick += (_, _) => { if (_passwordFor == null) _ = ScanWiFiAsync(); };
        // Devices trickle in quickly: redraw at most a few times a second.
        _bt.Changed += () => Dispatcher.InvokeAsync(() => { if (!_btRedraw.IsEnabled) _btRedraw.Start(); });
        _btRedraw.Tick += (_, _) => { _btRedraw.Stop(); if (_expanded && _page == Page.Bluetooth) BuildNearby(); };
        _radios.Changed += () => { if (OnNearbyPage) StartNearby(); };
    }

    private void WiFiTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.WiFi);
    private void BluetoothTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Bluetooth);

    /// <summary>Stops scanning when its page isn't showing (called whenever the page or open state changes).</summary>
    private void StopNearbyIfHidden()
    {
        if (!_expanded || _page != Page.WiFi) _wifiScanTimer.Stop();
        if (!_expanded || _page != Page.Bluetooth) _bt.Stop();
        if (!OnNearbyPage) { _passwordFor = null; _connectingTo = null; _nearbyMessage = null; }
    }

    /// <summary>Starts scanning for the page shown (if its radio is on) and draws it.</summary>
    private void StartNearby()
    {
        if (_page == Page.WiFi)
        {
            if (RadioService.IsOn(_radios.WiFi))
            {
                if (!_wifiScanTimer.IsEnabled) { _wifiScanTimer.Start(); _ = ScanWiFiAsync(); }
            }
            else { _wifiScanTimer.Stop(); _networks.Clear(); }
        }
        else if (_page == Page.Bluetooth)
        {
            if (RadioService.IsOn(_radios.Bluetooth)) _bt.Start();
            else _bt.Stop();
        }
        BuildNearby();
    }

    private async System.Threading.Tasks.Task ScanWiFiAsync()
    {
        if (_wifiScanning || !RadioService.IsOn(_radios.WiFi)) return;
        _wifiScanning = true;
        if (_page == Page.WiFi) NearbyStatus.Text = "Searching…";
        try
        {
            if (!await _wifi.InitAsync())
                _nearbyMessage = "Isla isn't allowed to use Wi-Fi.";
            else
            {
                _networks = await _wifi.ScanAsync();
                _nearbyMessage = _networks.Count == 0 && !await WiFiService.LocationAllowedAsync()
                    ? "Windows only shows nearby networks to apps with location access. Turn on location for Isla in Settings."
                    : _nearbyMessage;
            }
        }
        catch { _nearbyMessage = "Couldn't search for networks."; }
        finally
        {
            _wifiScanning = false;
            _wifiScannedOnce = true;
        }
        if (_expanded && _page == Page.WiFi && _passwordFor == null) BuildNearby();
    }

    private void NearbySwitch_Click(object sender, RoutedEventArgs e)
    {
        var radio = _page == Page.WiFi ? _radios.WiFi : _radios.Bluetooth;
        _ = _radios.ToggleAsync(radio); // Changed → StartNearby
    }

    // ===== Drawing ==========================================================

    private void BuildNearby()
    {
        bool wifi = _page == Page.WiFi;
        var radio = wifi ? _radios.WiFi : _radios.Bluetooth;
        bool on = RadioService.IsOn(radio);

        NavActions.Children.Clear();
        AddNavAction("Settings", (_, _) => Shell.Open(wifi ? "ms-settings:network-wifi" : "ms-settings:bluetooth"))
            .ToolTip = wifi ? "Windows Wi-Fi settings" : "Windows Bluetooth settings";

        NearbySwitch.Content = wifi ? "Wi-Fi" : "Bluetooth";
        NearbySwitch.IsChecked = on;
        NearbySwitch.IsEnabled = radio != null;
        NearbyList.Children.Clear();
        NearbyHeader.Visibility = Vis(on);

        if (!on)
        {
            NearbyStatus.Text = "";
            NearbyEmpty.Text = wifi ? "Wi-Fi is off. Turn it on to see networks nearby."
                                    : "Bluetooth is off. Turn it on to see devices nearby.";
            NearbyEmpty.Visibility = Visibility.Visible;
            Resize();
            return;
        }

        if (wifi) BuildWiFiRows();
        else BuildBluetoothRows();
        Resize();
    }

    private void BuildWiFiRows()
    {
        NearbyStatus.Text = _wifiScanning ? "Searching…" : "";
        foreach (var n in _networks)
        {
            var net = n;
            string sub = _connectingTo == n.Ssid ? "Connecting…"
                : n.Connected ? "Connected"
                : n.Saved ? "Saved"
                : n.Secured ? "Secured" : "Open";

            var row = NearbyRow(SignalBars(n.Bars), n.Ssid, sub, n.Connected,
                n.Secured ? "" : null); // lock
            row.ToolTip = n.Connected ? "Connected" : $"Connect to {n.Ssid}";
            row.Click += (_, _) => OnNetworkClick(net);
            if (n.Connected)
            {
                var menu = new ContextMenu();
                var disconnect = new MenuItem { Header = "Disconnect" };
                disconnect.Click += (_, _) => { _wifi.Disconnect(); _ = ScanWiFiAsync(); };
                menu.Items.Add(disconnect);
                row.ContextMenu = menu;
            }
            NearbyList.Children.Add(row);
            if (_passwordFor == n.Ssid) NearbyList.Children.Add(PasswordRow(net));
        }

        NearbyEmpty.Text = _nearbyMessage ?? (_wifiScannedOnce ? "No networks found." : "Searching for networks…");
        NearbyEmpty.Visibility = Vis(_networks.Count == 0 || _nearbyMessage != null);
    }

    private void OnNetworkClick(WiFiNetworkItem n)
    {
        if (n.Connected || _connectingTo != null) return;
        _nearbyMessage = null;
        if (n.Secured && !n.Saved)
        {
            _passwordFor = _passwordFor == n.Ssid ? null : n.Ssid; // click again to close
            BuildNearby();
            return;
        }
        _ = ConnectWiFiAsync(n, null);
    }

    private async System.Threading.Tasks.Task ConnectWiFiAsync(WiFiNetworkItem n, string? password)
    {
        _connectingTo = n.Ssid;
        _passwordFor = null;
        EndTyping(collapse: false);
        BuildNearby();

        WiFiConnectionStatus status;
        try { status = await _wifi.ConnectAsync(n.Network, password); }
        catch { status = WiFiConnectionStatus.UnspecifiedFailure; }
        _connectingTo = null;

        if (status == WiFiConnectionStatus.InvalidCredential)
        {
            _passwordFor = n.Ssid;
            _nearbyMessage = password == null ? null : "Wrong password, try again.";
        }
        else if (status != WiFiConnectionStatus.Success)
            _nearbyMessage = status == WiFiConnectionStatus.Timeout
                ? $"{n.Ssid} didn't answer. Move closer and try again."
                : $"Couldn't connect to {n.Ssid}.";
        else _nearbyMessage = null;

        if (!_expanded || _page != Page.WiFi) return;
        BuildNearby();
        if (status == WiFiConnectionStatus.Success) await ScanWiFiAsync();
    }

    /// <summary>Password box under a network's row.</summary>
    private FrameworkElement PasswordRow(WiFiNetworkItem n)
    {
        var box = new PasswordBox
        {
            Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)),
            Foreground = Brushes.White, CaretBrush = Brushes.White, BorderThickness = new Thickness(0),
            Padding = new Thickness(10, 7, 10, 7), FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center,
        };
        var connect = new Button { Style = (Style)FindResource("Chip"), Content = "Connect", Margin = new Thickness(8, 0, 0, 0) };

        void Go() { if (box.Password.Length > 0) _ = ConnectWiFiAsync(n, box.Password); }
        connect.Click += (_, _) => Go();
        box.PreviewMouseLeftButtonDown += (_, _) => BeginTyping();
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) Go();
            else if (e.Key == Key.Escape) { _passwordFor = null; EndTyping(collapse: false); BuildNearby(); }
        };

        var grid = new Grid { Margin = new Thickness(46, -2, 4, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new Border { CornerRadius = new CornerRadius(10), ClipToBounds = true, Child = box });
        Grid.SetColumn(connect, 1);
        grid.Children.Add(connect);

        // Straight into the box, ready to type.
        Dispatcher.InvokeAsync(() => { BeginTyping(); box.Focus(); }, DispatcherPriority.Loaded);
        return grid;
    }

    private void BuildBluetoothRows()
    {
        var devices = _bt.Snapshot();
        NearbyStatus.Text = _bt.Running ? "Searching…" : "";
        foreach (var d in devices)
        {
            var dev = d;
            string sub = _connectingTo == d.Id ? "Pairing…"
                : d.Connected ? "Connected"
                : d.Paired ? "Paired · connect in Settings"
                : "Click to pair";
            FrameworkElement icon = d.Rssi is { } rssi ? SignalBars(BarsFromRssi(rssi)) : Glyph("");
            var row = NearbyRow(icon, d.Name, sub, d.Connected, null);
            row.ToolTip = d.Paired ? "Open Bluetooth settings to connect" : $"Pair with {d.Name}";
            row.Click += (_, _) => OnDeviceClick(dev);
            NearbyList.Children.Add(row);
        }

        NearbyEmpty.Text = _nearbyMessage ?? "Searching for devices… Make sure the device is in pairing mode.";
        NearbyEmpty.Visibility = Vis(devices.Count == 0 || _nearbyMessage != null);
    }

    private async void OnDeviceClick(BluetoothDeviceItem d)
    {
        if (_connectingTo != null) return;
        if (d.Paired)
        {
            // Windows has no public way for an app to connect a paired device; its Settings page does.
            Shell.Open("ms-settings:bluetooth");
            return;
        }

        _connectingTo = d.Id;
        _nearbyMessage = null;
        BuildNearby();
        var status = await BluetoothScanner.PairAsync(d);
        _connectingTo = null;
        _nearbyMessage = status is DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired
            ? null
            : $"Couldn't pair with {d.Name}. Put it in pairing mode, or pair it in Settings.";
        if (_expanded && _page == Page.Bluetooth) BuildNearby();
    }

    // ===== Pieces ===========================================================

    private Button NearbyRow(FrameworkElement icon, string name, string sub, bool active, string? trailingGlyph)
    {
        var grid = new Grid { Margin = new Thickness(12, 9, 12, 9) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        icon.VerticalAlignment = VerticalAlignment.Center;
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        grid.Children.Add(icon);

        var text = new StackPanel { Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Text = name, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = sub, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = active ? Brushes.White : (Brush)FindResource("Dim"),
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        if (trailingGlyph != null)
        {
            var g = Glyph(trailingGlyph, 12);
            g.Opacity = 0.6;
            Grid.SetColumn(g, 2);
            grid.Children.Add(g);
        }

        return new Button
        {
            Style = (Style)FindResource("Tile"),
            Margin = new Thickness(0, 0, 0, 6),
            Background = active ? AccentBrush : TileBrush,
            Content = grid,
        };
    }

    private TextBlock Glyph(string glyph, double size = 15) => new()
    {
        Text = glyph, Style = (Style)FindResource("TileIcon"), FontSize = size,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Four rising bars, the first <paramref name="bars"/> lit.</summary>
    private static FrameworkElement SignalBars(int bars)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Height = 15 };
        for (int i = 0; i < 4; i++)
        {
            panel.Children.Add(new Rectangle
            {
                Width = 3.5, Height = 5 + i * 3.3, RadiusX = 1, RadiusY = 1,
                Margin = new Thickness(0, 0, 2, 0), VerticalAlignment = VerticalAlignment.Bottom,
                Fill = i < bars ? Brushes.White : new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)),
            });
        }
        return panel;
    }

    private static int BarsFromRssi(int rssi) => rssi >= -60 ? 4 : rssi >= -70 ? 3 : rssi >= -80 ? 2 : 1;
}
