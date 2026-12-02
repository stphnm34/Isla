using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Isla.Services;

namespace Isla;

/// <summary>Home tiles (which show, toggles) and the Volume &amp; brightness page.</summary>
public partial class MainWindow
{
    /// <summary>Tile keys (saved in settings) and their names in Settings.</summary>
    private static readonly (string Key, string Label)[] TileList =
    {
        ("Volume", "Volume & brightness"), ("Timer", "Timer"), ("Notifications", "Notifications"),
        ("Notes", "Notes"), ("Reminders", "Reminders"), ("Apps", "Apps"), ("WiFi", "Wi-Fi"), ("Bluetooth", "Bluetooth"), ("DarkMode", "Dark mode"), ("Mute", "Mute"),
    };

    private readonly DispatcherTimer _appsTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, (AppVolume App, Slider Slider, TextBlock Text)> _appRows = new();
    private readonly Dictionary<BrightnessDisplay, (Slider Slider, TextBlock Text)> _brightnessRows = new();
    private bool _settingSliders;

    private void InitVolume() => _appsTimer.Tick += (_, _) => RefreshApps();

    // ===== Tiles ==========================================================

    /// <summary>Can this PC do it at all? (Desktop PCs may lack Wi-Fi, Bluetooth, brightness...)</summary>
    private bool TileAvailable(string key) => key switch
    {
        "Volume" => _audio.Available || _brightness.Displays.Count > 0,
        "Notifications" => _notifications.Available,
        "WiFi" => _radios.WiFi != null,
        "Bluetooth" => _radios.Bluetooth != null,
        "Mute" => _audio.Available,
        _ => true,
    };

    private bool TileShown(string key) => TileAvailable(key) && !_settings.HiddenTiles.Contains(key);

    private void UpdateTiles()
    {
        VolumeTile.Visibility = Vis(TileShown("Volume"));
        TimerTile.Visibility = Vis(TileShown("Timer"));
        NotifTile.Visibility = Vis(TileShown("Notifications"));
        NotesTile.Visibility = Vis(TileShown("Notes"));
        AppsTile.Visibility = Vis(TileShown("Apps"));
        RemindersTile.Visibility = Vis(TileShown("Reminders"));
        WiFiTile.Visibility = Vis(TileShown("WiFi"));
        BluetoothTile.Visibility = Vis(TileShown("Bluetooth"));
        DarkTile.Visibility = Vis(TileShown("DarkMode"));
        MuteTile.Visibility = Vis(TileShown("Mute"));
        MediumTiles.Visibility = Vis(MediumTiles.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible));
        ToggleTiles.Visibility = Vis(ToggleTiles.Children.OfType<UIElement>().Any(c => c.Visibility == Visibility.Visible));
        UpdateToggles();
        UpdateVolumeTile();
        if (_expanded && _page == Page.Settings) BuildSettings();
        if (_expanded) Resize();
    }

    private void UpdateToggles()
    {
        SetToggle(WiFiTile, RadioService.IsOn(_radios.WiFi));
        SetToggle(BluetoothTile, RadioService.IsOn(_radios.Bluetooth));
        SetToggle(DarkTile, DarkMode.IsOn);
        SetToggle(MuteTile, _audio.Muted);
    }

    private static void SetToggle(Button tile, bool on) => tile.Background = on ? AccentBrush : TileBrush;

    private async void WiFiTile_Click(object sender, RoutedEventArgs e) => await _radios.ToggleAsync(_radios.WiFi);
    private async void BluetoothTile_Click(object sender, RoutedEventArgs e) => await _radios.ToggleAsync(_radios.Bluetooth);

    private void DarkTile_Click(object sender, RoutedEventArgs e)
    {
        DarkMode.Set(!DarkMode.IsOn);
        UpdateToggles();
    }

    private void MuteTile_Click(object sender, RoutedEventArgs e) => _audio.Muted = !_audio.Muted;

    private void VolumeTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Volume);

    // ===== Volume =========================================================

    private static string VolumeGlyph(double v, bool muted) =>
        muted ? "" : v <= 0.001 ? "" : v < 0.34 ? "" : v < 0.67 ? "" : "";

    private void UpdateVolumeTile()
    {
        if (_audio.Available)
        {
            float v = _audio.Volume;
            VolumeTileIcon.Text = VolumeGlyph(v, _audio.Muted);
            VolumeTileText.Text = _audio.Muted ? "Muted" : $"{Math.Round(v * 100)}%";
        }
        else if (_brightness.Displays.FirstOrDefault() is { } d)
        {
            VolumeTileIcon.Text = "";
            VolumeTileText.Text = $"{d.Value}%";
        }
    }

    /// <summary>Master volume or mute changed, from anywhere.</summary>
    private void OnAudioChanged()
    {
        UpdateVolumeTile();
        UpdateToggles();
        if (_expanded)
        {
            if (_page == Page.Volume) UpdateMaster();
        }
        else if (_loaded && TileShown("Volume"))
        {
            ShowLevel(VolumeGlyph(_audio.Volume, _audio.Muted), _audio.Muted ? 0 : _audio.Volume);
        }
    }

    private void RefreshVolumePage()
    {
        bool audio = _audio.Available;
        MasterCard.Visibility = AppsSection.Visibility = AppsCard.Visibility = Vis(audio);
        bool bright = _brightness.Displays.Count > 0;
        BrightnessSection.Visibility = BrightnessCard.Visibility = Vis(bright);
        if (audio) { UpdateMaster(); RefreshApps(); }
        BuildOutputs();
        if (bright) BuildBrightness();
    }

    // ===== Output device (speakers / monitor / headphones) ================

    private void OnAudioDevicesChanged()
    {
        if (_expanded && _page == Page.Volume) { BuildOutputs(); UpdateMaster(); }
        UpdateVolumeTile();
    }

    /// <summary>One row per active output; only shown when there's a choice to make (2+ outputs).</summary>
    private void BuildOutputs()
    {
        var outputs = _audio.GetOutputs();
        string? current = _audio.DefaultOutputId;
        OutputSection.Visibility = OutputCard.Visibility = Vis(outputs.Count > 1);
        OutputList.Children.Clear();

        foreach (var o in outputs)
        {
            bool active = o.Id == current;
            var grid = new Grid { Margin = new Thickness(10, 0, 10, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            grid.Children.Add(new TextBlock
            {
                Text = OutputGlyph(o), FontFamily = (FontFamily)FindResource("Icons"), FontSize = 16,
                VerticalAlignment = VerticalAlignment.Center, Foreground = active ? AccentBrush : Brushes.White,
            });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
            text.Children.Add(new TextBlock { Text = OutputName(o), FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            if (o.Detail.Length > 0)
                text.Children.Add(new TextBlock { Text = o.Detail, FontSize = 11, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);
            if (active)
            {
                var check = new TextBlock
                {
                    Text = "", FontFamily = (FontFamily)FindResource("Icons"), FontSize = 14,
                    Foreground = AccentBrush, VerticalAlignment = VerticalAlignment.Center,
                };
                Grid.SetColumn(check, 2);
                grid.Children.Add(check);
            }

            var row = new Button
            {
                Style = (Style)FindResource("Tile"),
                Height = 46,
                Margin = new Thickness(0, 1, 0, 1),
                Background = active ? new SolidColorBrush(Color.FromArgb(0x30, 0x2F, 0x7B, 0xF6)) : Brushes.Transparent,
                Content = grid,
                ToolTip = active ? "Playing through this" : "Play sound through " + OutputName(o),
            };
            string id = o.Id;
            row.Click += (_, _) =>
            {
                if (id == _audio.DefaultOutputId) return;
                // Windows confirms through DevicesChanged, which redraws the list with the new tick.
                if (!_audio.SetDefaultOutput(id)) BuildOutputs();
            };
            OutputList.Children.Add(row);
        }
    }

    private static readonly bool IsLaptop = Windows.System.Power.PowerManager.BatteryStatus
        != Windows.System.Power.BatteryStatus.NotPresent;

    /// <summary>
    /// Windows calls a laptop's built-in speakers just "Speakers"; on a laptop, the ones on the onboard sound chip
    /// are shown as "Laptop speakers" instead (USB/Bluetooth speakers keep their name).
    /// </summary>
    private static string OutputName(AudioOutput o)
    {
        if (!IsLaptop || !o.Name.Equals("Speakers", StringComparison.OrdinalIgnoreCase)) return o.Name;
        string chip = o.Detail.ToLowerInvariant();
        bool onboard = chip.Contains("realtek") || chip.Contains("intel") || chip.Contains("smart sound")
            || chip.Contains("conexant") || chip.Contains("cirrus") || chip.Contains("synaptics")
            || chip.Contains("high definition audio device") || chip.Length == 0;
        return onboard ? "Laptop speakers" : o.Name;
    }

    /// <summary>Headphones, monitor/TV, or speakers, guessed from the name Windows gives the output.</summary>
    private static string OutputGlyph(AudioOutput o)
    {
        string all = (o.Name + " " + o.Detail).ToLowerInvariant();
        if (all.Contains("headphone") || all.Contains("headset") || all.Contains("hands-free") || all.Contains("earbud")
            || all.Contains("buds") || all.Contains("airpods")) return "";
        if (o.Name.Equals("Speakers", StringComparison.OrdinalIgnoreCase) || all.Contains("speaker")) return "";
        if (all.Contains("high definition audio") || all.Contains("hdmi") || all.Contains("display")) return "";
        return "";
    }

    private void UpdateMaster()
    {
        _settingSliders = true;
        float v = _audio.Volume;
        MasterSlider.Value = v * 100;
        MasterText.Text = $"{Math.Round(v * 100)}%";
        MasterMute.Content = VolumeGlyph(v, _audio.Muted);
        MasterMute.Opacity = _audio.Muted ? 0.6 : 1;
        _settingSliders = false;
    }

    private void MasterSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_settingSliders || !_loaded) return;
        _audio.Volume = (float)(e.NewValue / 100);
        if (_audio.Muted && e.NewValue > 0) _audio.Muted = false;
        MasterText.Text = $"{Math.Round(e.NewValue)}%";
    }

    private void UpdateAppsTimer()
    {
        if (_expanded && _page == Page.Volume && _audio.Available) _appsTimer.Start();
        else _appsTimer.Stop();
    }

    /// <summary>Per-app sliders; rebuilt only when apps come or go, otherwise just updated.</summary>
    private void RefreshApps()
    {
        var apps = _audio.GetApps();
        bool sameApps = apps.Count == _appRows.Count && apps.All(a => _appRows.ContainsKey(a.Name));

        if (!sameApps)
        {
            AppsList.Children.Clear();
            _appRows.Clear();
            if (apps.Count == 0)
            {
                AppsList.Children.Add(new TextBlock
                {
                    Text = "No apps are playing sound",
                    FontSize = 12,
                    Foreground = (System.Windows.Media.Brush)FindResource("Dim"),
                    Margin = new Thickness(2, 2, 0, 2),
                });
            }
            foreach (var app in apps)
            {
                var (row, slider, text) = SliderRow(app.Name);
                string name = app.Name;
                slider.ValueChanged += (_, e) =>
                {
                    if (_settingSliders || !_appRows.TryGetValue(name, out var r)) return;
                    r.App.Volume = (float)(e.NewValue / 100);
                    if (r.App.Muted && e.NewValue > 0) r.App.Muted = false;
                    r.Text.Text = $"{Math.Round(e.NewValue)}%";
                };
                _appRows[name] = (app, slider, text);
                AppsList.Children.Add(row);
            }
        }

        _settingSliders = true;
        foreach (var app in apps)
        {
            var (_, slider, text) = _appRows[app.Name];
            _appRows[app.Name] = (app, slider, text); // keep the freshest handle
            if (slider.IsMouseCaptureWithin) continue; // the user is dragging it
            double v = app.Muted ? 0 : app.Volume * 100;
            slider.Value = v;
            text.Text = app.Muted ? "Muted" : $"{Math.Round(v)}%";
        }
        _settingSliders = false;
    }

    // ===== Brightness =====================================================

    private void BuildBrightness()
    {
        BrightnessList.Children.Clear();
        _brightnessRows.Clear();
        _settingSliders = true;
        foreach (var display in _brightness.Displays)
        {
            var (row, slider, text) = SliderRow(display.Name, "");
            slider.Value = display.Value;
            text.Text = $"{display.Value}%";
            var d = display;
            slider.ValueChanged += (_, e) =>
            {
                if (_settingSliders) return;
                d.Set((int)Math.Round(e.NewValue));
                text.Text = $"{Math.Round(e.NewValue)}%";
                UpdateVolumeTile();
            };
            _brightnessRows[display] = (slider, text);
            BrightnessList.Children.Add(row);
        }
        _settingSliders = false;
        if (_expanded && _page == Page.Volume) RefreshVolumePage_Visibility();
    }

    private void RefreshVolumePage_Visibility()
    {
        bool bright = _brightness.Displays.Count > 0;
        BrightnessSection.Visibility = BrightnessCard.Visibility = Vis(bright);
    }

    /// <summary>Brightness keys on the laptop (or Windows) changed the panel's brightness.</summary>
    private void OnBrightnessChanged(BrightnessDisplay display)
    {
        if (_brightnessRows.TryGetValue(display, out var row))
        {
            _settingSliders = true;
            row.Slider.Value = display.Value;
            row.Text.Text = $"{display.Value}%";
            _settingSliders = false;
        }
        UpdateVolumeTile();
        if (!_expanded && _loaded && TileShown("Volume")) ShowLevel("", display.Value / 100.0);
    }

    // ===== Shared row builder =============================================

    private (Grid Row, Slider Slider, TextBlock Text) SliderRow(string name, string? glyph = null)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(118) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });

        var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (glyph != null)
            label.Children.Add(new TextBlock
            {
                Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons"), FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0),
            });
        label.Children.Add(new TextBlock
        {
            Text = name, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 104,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var slider = new Slider { Style = (Style)FindResource("IslaSlider") };
        Grid.SetColumn(slider, 1);
        var text = new TextBlock
        {
            FontSize = 12, FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        Grid.SetColumn(text, 2);

        row.Children.Add(label);
        row.Children.Add(slider);
        row.Children.Add(text);
        return (row, slider, text);
    }
}
