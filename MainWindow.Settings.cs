using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Isla.Services;

namespace Isla;

/// <summary>The ⚙ Settings page.</summary>
public partial class MainWindow
{
    private async void BuildSettings()
    {
        // Chips: highlight the current choice.
        MarkChips(HoverChips, _settings.HoverDelayMs.ToString());
        MarkChips(IdleChips, _settings.MusicIdleMinutes.ToString());
        MarkChips(CloseChips, _settings.CloseOnClickOutside ? "click" : "leave");
        SeeThroughSwitch.IsChecked = _settings.SeeThroughPill;

        // Tiles this PC can show, each with a switch.
        TileSwitches.Children.Clear();
        foreach (var (key, label) in TileList.Where(t => TileAvailable(t.Key)))
        {
            var sw = new CheckBox
            {
                Style = (Style)FindResource("Switch"),
                Content = label,
                IsChecked = !_settings.HiddenTiles.Contains(key),
            };
            string k = key;
            sw.Click += (_, _) =>
            {
                _settings.HiddenTiles.Remove(k);
                if (sw.IsChecked != true) _settings.HiddenTiles.Add(k);
                _settings.Save();
                UpdateTiles();
                UpdateNotifications();
            };
            TileSwitches.Children.Add(sw);
        }

        // Notifications.
        bool available = _notifications.Available;
        NotifUnavailable.Visibility = Vis(!available);
        NotifUnavailable.Text = PackageInfo.IsPackaged
            ? "Isla isn't allowed to read notifications. Turn it on in Windows Settings › Privacy & security › Notifications, then restart Isla."
            : "Notifications work in the installed version of Isla (run build-package.ps1).";
        HideContentSwitch.IsChecked = _settings.HideNotificationContent;
        ChatOnlySwitch.IsChecked = _settings.OnlyChatApps;
        MarkChips(NotifTimeChips, _settings.NotificationSeconds.ToString());
        MutedList.Children.Clear();
        foreach (var app in _settings.MutedApps.ToList())
        {
            var chip = new Button { Style = (Style)FindResource("Chip"), Content = $"{app}  ✕", ToolTip = "Unmute" };
            chip.Click += (_, _) =>
            {
                _settings.MutedApps.Remove(app);
                _settings.Save();
                BuildSettings();
            };
            MutedList.Children.Add(chip);
        }
        MutedHeader.Text = _settings.MutedApps.Count == 0
            ? "No muted apps. Right-click a notification to mute its app."
            : "Muted apps (click to unmute)";

        StartupSwitch.IsChecked = await StartupRegistration.IsEnabledAsync();
    }

    private static void MarkChips(Panel chips, string selected)
    {
        foreach (var chip in chips.Children.OfType<Button>())
            chip.Background = (chip.Tag as string) == selected ? AccentBrush : TileBrush;
    }

    private void SeeThroughSwitch_Click(object sender, RoutedEventArgs e)
    {
        _settings.SeeThroughPill = SeeThroughSwitch.IsChecked == true;
        _settings.Save();
        Resize(); // re-checks the idle look (only shows once the island closes)
    }

    private async void StartupSwitch_Click(object sender, RoutedEventArgs e)
    {
        await StartupRegistration.SetAsync(StartupSwitch.IsChecked == true);
        StartupSwitch.IsChecked = await StartupRegistration.IsEnabledAsync();
    }

    private void HoverChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int ms))
        {
            _settings.HoverDelayMs = ms;
            _settings.Save();
            MarkChips(HoverChips, tag);
        }
    }

    private void CloseChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _settings.CloseOnClickOutside = tag == "click";
        _settings.Save();
        MarkChips(CloseChips, tag);
        UpdateClickWatcher();
    }

    private void IdleChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            _settings.MusicIdleMinutes = minutes;
            _settings.Save();
            _musicIdleTimer.Interval = TimeSpan.FromMinutes(minutes);
            MarkChips(IdleChips, tag);
        }
    }

    private void HideContentSwitch_Click(object sender, RoutedEventArgs e)
    {
        _settings.HideNotificationContent = HideContentSwitch.IsChecked == true;
        _settings.Save();
    }

    private void NotifTimeChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int seconds))
        {
            _settings.NotificationSeconds = seconds;
            _settings.Save();
            MarkChips(NotifTimeChips, tag);
        }
    }

    private async void ChatOnlySwitch_Click(object sender, RoutedEventArgs e)
    {
        _settings.OnlyChatApps = ChatOnlySwitch.IsChecked == true;
        _settings.Save();
        await _notifications.RefilterAsync();
    }

    private void WindowsBanners_Click(object sender, RoutedEventArgs e) => Shell.Open("ms-settings:notifications");
}
