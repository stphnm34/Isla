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
        ShowOpenChoice();
        MarkChips(ThemeChips, _settings.Theme);
        MarkChips(AppsTileChips, AppsTileShowsRecent ? "recent" : "pinned");
        MarkChips(HoverChips, _settings.HoverDelayMs.ToString());
        MarkChips(IdleChips, _settings.MusicIdleMinutes.ToString());
        MarkChips(CloseChips, _settings.CloseOnClickOutside ? "click" : "leave");
        SeeThroughSwitch.IsChecked = _settings.SeeThroughPill;
        TuckSwitch.IsChecked = _settings.HidePillWhenIdle;
        ShowPillSize();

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

    // True until Settings first sets the sliders: while the window loads, they jump to their
    // minimum and mustn't save that.
    private bool _loadingPillSize = true;

    private const int DefaultPillWidth = 200, DefaultPillHeight = 36;

    /// <summary>Puts the pill's length and height on the sliders and the preview (no animation).</summary>
    private void ShowPillSize()
    {
        _loadingPillSize = true;
        PillWidthSlider.Value = PillWidth;
        PillHeightSlider.Value = PillHeight;
        _loadingPillSize = false;
        PillWidthText.Text = PillWidth.ToString("0");
        PillHeightText.Text = PillHeight.ToString("0");
        PreviewClock.Text = CompactClock.Text;
        PreviewDate.Text = CompactDate.Text;
        AnimatePillPreview(animate: false);
    }

    /// <summary>Pill length or height: saved as it's dragged; the preview springs to the new size,
    /// and the real pill shows it when the island closes.</summary>
    private void PillSizeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loadingPillSize) return;
        _settings.PillWidth = (int)Math.Round(PillWidthSlider.Value);
        _settings.PillHeight = (int)Math.Round(PillHeightSlider.Value);
        _settings.Save();
        PillWidthText.Text = PillWidth.ToString("0");
        PillHeightText.Text = PillHeight.ToString("0");
        AnimatePillPreview(animate: true);
        Resize();
    }

    private void PillSizeReset_Click(object sender, RoutedEventArgs e)
    {
        _settings.PillWidth = DefaultPillWidth;
        _settings.PillHeight = DefaultPillHeight;
        _settings.Save();
        ShowPillSize();
        AnimatePillPreview(animate: true); // spring back, so the reset is visible
        Resize();
    }

    /// <summary>Sizes the preview pill like the real one: the chosen size, wider if the time and date need it.</summary>
    private void AnimatePillPreview(bool animate)
    {
        double w = PillWidth, h = PillHeight;
        foreach (var (dp, to) in new[] { (WidthProperty, w), (HeightProperty, h) })
        {
            if (!animate)
            {
                PillPreview.BeginAnimation(dp, null);
                PillPreview.SetValue(dp, to);
                continue;
            }
            // Same springy ease as the island itself.
            var anim = new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(420))
            {
                EasingFunction = new System.Windows.Media.Animation.BackEase
                    { Amplitude = 0.35, EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
            };
            PillPreview.BeginAnimation(dp, anim, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        }
    }

    /// <summary>Round ends at every height, like the real pill.</summary>
    private void PillPreview_SizeChanged(object sender, SizeChangedEventArgs e) =>
        PillPreview.CornerRadius = new CornerRadius(e.NewSize.Height / 2);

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
