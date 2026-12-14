using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Isla.Services;
using Microsoft.Win32;

namespace Isla;

public enum Page { Home, Music, Volume, Timer, Notifications, Notes, Reminders, Apps, Settings, WiFi, Bluetooth }

/// <summary>
/// The island. This file: shell (open/close, banners, pages, sizing, dragging, clock, menu).
/// Each feature lives in its own MainWindow.*.cs file.
/// </summary>
public partial class MainWindow : Window
{
    private const double CompactWidth = 200;
    private const double MinPillWidth = 120, MaxPillWidth = 400, MinPillHeight = 30, MaxPillHeight = 56;
    /// <summary>The closed pill's length and height, as chosen in Settings.</summary>
    private double PillWidth => Math.Clamp(_settings.PillWidth, MinPillWidth, MaxPillWidth);
    private double PillHeight => Math.Clamp(_settings.PillHeight, MinPillHeight, MaxPillHeight);
    private const double CompactHeight = 36;
    private const double DefaultExpandedWidth = 420;
    /// <summary>The open card's width: the Notes page can be dragged wider.</summary>
    private double ExpandedWidth => _page == Page.Notes ? NotesWidth : DefaultExpandedWidth;
    private const double MaxCornerRadius = 30;
    private const double CenterSnap = 30;

    private static readonly Brush AccentBrush = Frozen(Color.FromRgb(0x2F, 0x7B, 0xF6));
    private static readonly Brush TileBrush = Frozen(Color.FromArgb(0x16, 255, 255, 255));
    private static readonly Brush OrangeBrush = Frozen(Color.FromRgb(0xFF, 0x9F, 0x0A));
    private static readonly Brush RedBrush = Frozen(Color.FromRgb(0xFF, 0x45, 0x3A));

    private readonly AppSettings _settings = AppSettings.Current;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly BrightnessService _brightness;
    private readonly RadioService _radios;
    private readonly TimerService _timer = new();
    private readonly NotificationService _notifications;
    private readonly NotesService _notes = new();
    private readonly ReminderService _reminders = new();

    private readonly DispatcherTimer _clockTimer = new();
    private readonly DispatcherTimer _collapseTimer = new() { Interval = TimeSpan.FromMilliseconds(280) };
    private readonly DispatcherTimer _hoverTimer = new();
    private readonly DispatcherTimer _bannerTimer = new();

    private bool _loaded, _expanded, _pinned, _typing;
    private Page _page = Page.Home;
    /// <summary>Size of the banner on show, or null when there is none.</summary>
    private Size? _banner;
    /// <summary>Where hovering the current banner leads (e.g. a notification opens the list).</summary>
    private Page? _bannerPage;
    /// <summary>Closes the card on a click outside it (only in "click outside" mode, only while open).</summary>
    private readonly ClickWatcher _clickWatcher;

    public MainWindow()
    {
        InitializeComponent();
        Island.Background = IslandBrush; // animated to see-through while idle
        _clickWatcher = new ClickWatcher(OnClickAnywhere);
        Closed += (_, _) => _clickWatcher.Dispose();

        _media = new MediaService(Dispatcher);
        _audio = new AudioService(Dispatcher);
        _brightness = new BrightnessService(Dispatcher);
        _radios = new RadioService(Dispatcher);
        _notifications = new NotificationService(Dispatcher);

        _media.Changed += UpdateMedia;
        _media.TimelineChanged += UpdateProgress;
        _audio.Changed += OnAudioChanged;
        _audio.DevicesChanged += OnAudioDevicesChanged;
        _brightness.Ready += () => { UpdateTiles(); BuildBrightness(); };
        _brightness.Changed += OnBrightnessChanged;
        _radios.Changed += UpdateTiles;
        _timer.Changed += UpdateTimer;
        _timer.Finished += OnTimerFinished;
        _notifications.Changed += () => { UpdateTiles(); UpdateNotifications(); };
        _notifications.Arrived += OnNotification;
        try { RepairStickyNotes(); } catch { /* never block startup over this */ }
        _notes.Changed += OnNotesChanged;
        _reminders.Changed += OnRemindersChanged;
        _reminders.Fired += OnReminderFired;
        SystemEvents.UserPreferenceChanged += (_, _) => Dispatcher.InvokeAsync(UpdateToggles);

        InitMusic();
        InitVolume();
        InitNearby();
        InitTuck();
        InitPull();

        _clockTimer.Tick += (_, _) => UpdateClock();
        _collapseTimer.Tick += (_, _) =>
        {
            _collapseTimer.Stop();
            // In "click outside" mode only a click closes it (see OnClickAnywhere).
            if (!_pinned && !_typing && !_seeking && !_resizingNotes && !_dialogOpen && !Island.IsMouseOver && !_settings.CloseOnClickOutside)
                SetExpanded(false);
        };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            if (Island.IsMouseOver) Open();
        };
        _bannerTimer.Tick += (_, _) => HideBanner();

        SourceInitialized += (_, _) => Native.MakeToolWindow(this);
        Loaded += OnLoaded;
        Deactivated += (_, _) => EndTyping(collapse: true);
        Closing += (_, _) => _notes.Flush();
        SystemEvents.DisplaySettingsChanged += (_, _) => Dispatcher.InvokeAsync(PositionWindow);
    }

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        ApplyNotesSize();
        PositionWindow();
        BuildBars();
        UpdateClock();
        _audio.Start();
        _brightness.Start();
        UpdateTiles();
        UpdateMedia();
        UpdateTimer();
        UpdateNotifications();
        UpdateNotesTile();
        UpdateAppsTile();
        UpdateRemindersTile();
        ShowPage(Page.Home);
        _loaded = true;
        if (CanTuck()) SetTucked(true, animate: false); // starts hidden: just the dots
        UpdateTuck();
        _reminders.Start(); // fires anything that fell due while Isla was off

        _ = _radios.StartAsync();
        _ = _notifications.StartAsync();
        await _media.InitAsync();
    }

    // ===== Open / close ===================================================

    private void Island_MouseEnter(object sender, MouseEventArgs e)
    {
        _collapseTimer.Stop();
        _tuckTimer.Stop();
        if (_expanded) return;
        if (!HoverOpens) UpdatePullHint();
        else if (_settings.HoverDelayMs <= 0) Open();
        else
        {
            _hoverTimer.Interval = TimeSpan.FromMilliseconds(_settings.HoverDelayMs);
            _hoverTimer.Start();
        }
    }

    private void Island_MouseLeave(object sender, MouseEventArgs e)
    {
        _hoverTimer.Stop();
        if (!_pinned && !_seeking && !_typing && !_resizingNotes) _collapseTimer.Start();
        UpdateTuck();
    }

    /// <summary>Opens the card on the right page: a ringing timer or the banner's page, else Home.</summary>
    private void Open()
    {
        var page = _timer.State == CountdownState.Ringing ? Page.Timer
            : _bannerPage ?? (_reminders.Due.Count > 0 ? Page.Reminders : Page.Home);
        HideBanner();
        ShowPage(page);
        SetExpanded(true);
    }

    private void SetPinned(bool pinned)
    {
        _pinned = pinned;
        Island.BorderThickness = new Thickness(pinned ? 1 : 0);
        if (pinned) { if (!_expanded) Open(); }
        else if (!Island.IsMouseOver) _collapseTimer.Start();
        UpdateClickWatcher();
    }

    /// <summary>The click watcher runs only while the card is open, unpinned, in "click outside" mode.</summary>
    private void UpdateClickWatcher()
    {
        if (_expanded && !_pinned && _settings.CloseOnClickOutside) _clickWatcher.Start();
        else _clickWatcher.Stop();
    }

    private void OnClickAnywhere(Point screen)
    {
        if (!_expanded || _pinned || _dialogOpen || !_settings.CloseOnClickOutside) return;
        if (Native.IsOwnWindowAt(screen)) return; // the island itself, its menus or tooltips
        SetExpanded(false);
        if (CanTuck() && !MouseNearPill) // gone at once: only the arrow (or the dots) stays
        {
            _tuckTimer.Stop();
            SetTucked(true);
        }
    }

    private void SetExpanded(bool expanded)
    {
        if (_expanded != expanded)
        {
            _expanded = expanded;
            Expanded.IsHitTestVisible = expanded;
            if (!expanded) EndTyping(collapse: false);
            UpdateLayers();
            OnPageShown();
            UpdateClickWatcher();
        }
        Resize();
    }

    /// <summary>Fades between the three faces: compact pill, banner, expanded card.</summary>
    private void UpdateLayers()
    {
        bool banner = !_expanded && _banner != null;
        bool compact = !_expanded && !banner;
        bool seeThrough = compact && _pillIdle;
        Fade(Compact, compact ? 1 : 0, compact ? 220 : 110, compact ? 140 : 0);
        // On a see-through pill the clock/date/music sit on the wallpaper: a soft shadow keeps them readable.
        Compact.Effect = seeThrough ? new System.Windows.Media.Effects.DropShadowEffect
            { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.85 } : null;
        Fade(Dots, seeThrough ? 1 : 0, seeThrough ? 260 : 90, seeThrough ? 160 : 0);
        // See-through = the island's black at 40% opacity, so it blends into the wallpaper but stays faintly visible.
        var to = seeThrough ? Color.FromArgb((byte)(0.40 * 255), IslandColor.R, IslandColor.G, IslandColor.B) : IslandColor;
        IslandBrush.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(to, TimeSpan.FromMilliseconds(seeThrough ? 320 : 160)) { EasingFunction = new CubicEase() });
        Fade(Banner, banner ? 1 : 0, banner ? 220 : 110, banner ? 120 : 0);
        Fade(Expanded, _expanded ? 1 : 0, _expanded ? 260 : 110, _expanded ? 90 : 0);
    }

    // ===== See-through pill ===============================================

    private static readonly Color IslandColor = Color.FromArgb(0xFA, 0x0B, 0x0B, 0x0C);
    private readonly SolidColorBrush IslandBrush = new(IslandColor);

    /// <summary>Closed and showing the see-through look (everything still shown, background blended away).</summary>
    private bool _pillIdle;

    // ===== Banners (pop-ups while closed) =================================

    private const double LevelBannerWidth = 300;

    /// <summary>Volume/brightness level for 1.5 s.</summary>
    private void ShowLevel(string glyph, double fraction)
    {
        if (_expanded || _timer.State == CountdownState.Ringing) return;
        if (_banner != null && BannerMessage.Visibility == Visibility.Visible) return; // don't cut a message short

        BannerLevel.Visibility = Visibility.Visible;
        BannerMessage.Visibility = Visibility.Collapsed;
        BannerLevelIcon.Text = glyph;
        fraction = Math.Clamp(fraction, 0, 1);
        BannerLevelFill.Width = fraction * (LevelBannerWidth - 32 - 28 - 40);
        BannerLevelText.Text = $"{Math.Round(fraction * 100)}%";
        _bannerPage = null;
        ShowBanner(new Size(LevelBannerWidth, CompactHeight), TimeSpan.FromSeconds(1.5));
    }

    /// <summary>A message (notification, timer). duration null = until hidden in code.</summary>
    private void ShowMessage(BitmapSource? image, string glyph, Brush glyphBrush, string header, string title,
        string body, Page page, TimeSpan? duration)
    {
        if (_expanded) return;
        BannerLevel.Visibility = Visibility.Collapsed;
        BannerMessage.Visibility = Visibility.Visible;
        BannerImage.Background = image != null ? new ImageBrush(image) { Stretch = Stretch.UniformToFill } : null;
        BannerGlyph.Text = image != null ? "" : glyph;
        BannerGlyph.Foreground = glyphBrush;
        BannerHeader.Text = header;
        BannerTitle.Text = title;
        BannerBody.Text = body.Replace('\n', ' ');
        BannerBody.Visibility = string.IsNullOrEmpty(body) ? Visibility.Collapsed : Visibility.Visible;
        _bannerPage = page;
        ShowBanner(new Size(380, 68), duration);
    }

    private void ShowBanner(Size size, TimeSpan? duration)
    {
        _banner = size;
        _bannerTimer.Stop();
        if (duration is { } d)
        {
            _bannerTimer.Interval = d;
            _bannerTimer.Start();
        }
        UpdateLayers();
        Resize();
    }

    private void HideBanner()
    {
        _bannerTimer.Stop();
        if (_banner == null) return;
        _banner = null;
        _bannerPage = null;
        UpdateLayers();
        Resize();
    }

    // ===== Pages ==========================================================

    private void ShowPage(Page page)
    {
        if (_page != page) EndTyping(collapse: false); // leaving a page you were typing in
        bool changed = _page != page;
        _page = page;

        HomePage.Visibility = Vis(page == Page.Home);
        MusicPage.Visibility = Vis(page == Page.Music);
        VolumePage.Visibility = Vis(page == Page.Volume);
        TimerPage.Visibility = Vis(page == Page.Timer);
        NotifPage.Visibility = Vis(page == Page.Notifications);
        NotesPage.Visibility = Vis(page == Page.Notes);
        AppsPage.Visibility = Vis(page == Page.Apps);
        RemindersPage.Visibility = Vis(page == Page.Reminders);
        SettingsPage.Visibility = Vis(page == Page.Settings);
        NearbyPage.Visibility = Vis(page is Page.WiFi or Page.Bluetooth);
        HomeHeader.Visibility = Vis(page == Page.Home);
        NavBar.Visibility = Vis(page != Page.Home);
        NavTitle.Text = page switch
        {
            Page.Music => "Music",
            Page.Volume => _audio.Available ? "Volume" : "Brightness",
            Page.Timer => "Timer",
            Page.Notifications => "Notifications",
            Page.Notes => "Notes",
            Page.Apps => "Apps & files",
            Page.Reminders => "Reminders",
            Page.Settings => "Settings",
            Page.WiFi => "Wi-Fi",
            Page.Bluetooth => "Bluetooth",
            _ => "",
        };

        OnPageShown();
        Resize();
        if (changed && _expanded)
        {
            Pages.Opacity = 0;
            Fade(Pages, 1, 200, 40);
        }
    }

    /// <summary>Refreshes whatever the visible page shows and starts/stops its timers.</summary>
    private void OnPageShown()
    {
        NavActions.Children.Clear();
        UpdateProgressTimer();
        UpdateAppsTimer();
        StopNearbyIfHidden();
        if (!_expanded) return;

        switch (_page)
        {
            case Page.Music: UpdateMedia(); break;
            case Page.Volume: RefreshVolumePage(); break;
            case Page.Timer: UpdateTimer(); break;
            case Page.Notifications:
                BuildNotifications();
                _notifications.MarkAllRead();
                break;
            case Page.Notes: BuildNotes(); break;
            case Page.Apps: if (_filesView) ShowFiles(); else ShowFavorites(); break;
            case Page.Reminders: BuildReminders(); break;
            case Page.Settings: BuildSettings(); break;
            case Page.WiFi:
            case Page.Bluetooth: StartNearby(); break;
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Home);
    private void Settings_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Settings);

    private Button AddNavAction(string text, RoutedEventHandler onClick)
    {
        var button = new Button { Content = text, Style = (Style)FindResource("Chip"), Margin = new Thickness(0) };
        button.Click += onClick;
        NavActions.Children.Add(button);
        return button;
    }

    // ===== Size ===========================================================

    private double _targetWidth = CompactWidth, _targetHeight = CompactHeight;
    private double _closedWidth = CompactWidth;

    private void Resize(bool instant = false)
    {
        double width, height;
        bool springy = true;
        if (_expanded)
        {
            Expanded.Width = ExpandedWidth;
            Expanded.Measure(new Size(ExpandedWidth, double.PositiveInfinity));
            width = ExpandedWidth;
            height = Math.Ceiling(Expanded.DesiredSize.Height);
        }
        else if (_banner is { } b)
        {
            width = b.Width;
            height = b.Height;
        }
        else
        {
            // Wide enough for what the pill shows (album art, timer, badge...), in steps so it doesn't twitch.
            height = PillHeight;
            Compact.Height = height;
            Dots.Margin = new Thickness(0, height - 6, 0, 0); // just above the bottom edge
            Compact.Measure(new Size(double.PositiveInfinity, height));
            width = Math.Max(PillWidth, Math.Ceiling((Compact.DesiredSize.Width + 24) / 10) * 10);
            _closedWidth = width;
            springy = _pullSpring; // let go of a pull: it snaps back like elastic
        }

        // Closed (no pop-up showing): the background blends into the wallpaper.
        bool idle = !_expanded && _banner == null && _settings.SeeThroughPill;
        if (idle != _pillIdle)
        {
            _pillIdle = idle;
            UpdateLayers();
        }

        AnimateSize(WidthProperty, width, springy, instant);
        AnimateSize(HeightProperty, height, springy, instant);
        UpdateTuck();
    }

    private void Expanded_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_expanded) Resize();
    }

    private void AnimateSize(DependencyProperty dp, double to, bool springy, bool instant = false)
    {
        // Skip restarting an animation that's already heading to the same place.
        ref double target = ref (dp == WidthProperty ? ref _targetWidth : ref _targetHeight);
        if (Math.Abs(target - to) < 0.5) return;
        target = to;

        if (instant) // following the mouse: no easing, or the edge lags behind the cursor
        {
            Island.BeginAnimation(dp, null);
            Island.SetValue(dp, to);
            return;
        }

        IEasingFunction ease = springy
            ? new BackEase { Amplitude = _pullSpring ? 0.4 : 0.3, EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(_pullSpring ? 600 : springy ? 460 : 320)) { EasingFunction = ease };
        Island.BeginAnimation(dp, anim, HandoffBehavior.SnapshotAndReplace);
    }

    private void Island_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Corner radius follows the height so the pill morphs smoothly into a card.
        double r = Math.Min(MaxCornerRadius, e.NewSize.Height / 2);
        Island.CornerRadius = new CornerRadius(r);
        Island.Clip = new RectangleGeometry(new Rect(e.NewSize), r, r);
        Canvas.SetLeft(Expanded, (e.NewSize.Width - ExpandedWidth) / 2);
    }

    private static void Fade(UIElement el, double to, int ms, int delayMs)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms))
        {
            BeginTime = TimeSpan.FromMilliseconds(delayMs),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        el.BeginAnimation(OpacityProperty, anim);
    }

    // ===== Position & dragging ============================================

    /// <summary>Puts the island back where it was left: its saved screen and spot along the top edge.</summary>
    private void PositionWindow() =>
        DockTo(Native.FindMonitor(_settings.Screen), _settings.ScreenX ?? 0.5, animate: false);

    /// <summary>A monitor's left/right/top edges in WPF units (it reports physical pixels).</summary>
    private (double Left, double Right, double Top) Edges(Native.Monitor? monitor)
    {
        if (monitor is not { } m) return (0, SystemParameters.PrimaryScreenWidth, 0);
        var toDip = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice ?? Matrix.Identity;
        var topLeft = toDip.Transform(m.Bounds.TopLeft);
        var bottomRight = toDip.Transform(m.Bounds.BottomRight);
        return (topLeft.X, bottomRight.X, topLeft.Y);
    }

    /// <summary>
    /// Sticks the island to the top edge of a monitor. <paramref name="x"/> is where its centre sits
    /// across the screen, 0 = left edge, 1 = right edge, kept far enough in that the opened card fits.
    /// </summary>
    private void DockTo(Native.Monitor? monitor, double x, bool animate)
    {
        var (screenLeft, screenRight, screenTop) = Edges(monitor);
        double margin = ExpandedWidth / 2 + 8;
        double center = screenLeft + x * (screenRight - screenLeft);
        center = Math.Clamp(center, screenLeft + margin, Math.Max(screenLeft + margin, screenRight - margin));

        double left = center - Width / 2;
        double top = screenTop;

        if (!animate)
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            Left = left;
            Top = top;
            return;
        }

        SlideTo(LeftProperty, left);
        SlideTo(TopProperty, top);
    }

    private void SlideTo(DependencyProperty dp, double to)
    {
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop,
        };
        // Lock in the final value so later drags start from the right place.
        anim.Completed += (_, _) => SetValue(dp, to);
        BeginAnimation(dp, anim);
    }

    private void Island_MouseDown(object sender, MouseButtonEventArgs e)
    {
        // Buttons, sliders, text boxes and the seek bar handle their own clicks.
        if (e.Handled) return;
        e.Handled = true;

        // A ringing timer stops with any click on the island.
        if (_timer.State == CountdownState.Ringing)
        {
            _timer.StopRinging();
            return;
        }

        // Closed and "pull down to open": wait to see whether it's a pull, a sideways move or a click.
        if (!_expanded && _settings.PullToOpen) StartPull(Island, e.GetPosition(this));
        else MoveIsland(clickPins: true);
    }

    /// <summary>Drags the island with the mouse (the button is down) and docks it where it's dropped.</summary>
    private void MoveIsland(bool clickPins)
    {
        // Stop any slide still running so DragMove starts from where the island really is.
        double startLeft = Left, startTop = Top;
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        Left = startLeft;
        Top = startTop;

        try { DragMove(); } catch (InvalidOperationException) { return; }

        if (Math.Abs(Left - startLeft) < 3 && Math.Abs(Top - startTop) < 3)
        {
            // Barely moved: treat it as a click, which toggles pin.
            DockTo(Native.FindMonitor(_settings.Screen), _settings.ScreenX ?? 0.5, animate: false);
            if (clickPins) SetPinned(!_pinned);
            return;
        }

        // Dropped: keep the horizontal spot, stick to the top edge of the screen the mouse is on.
        var monitor = Native.MonitorAtCursor();
        var (screenLeft, screenRight, _) = Edges(monitor);
        double center = Left + Width / 2;
        double mid = (screenLeft + screenRight) / 2;
        if (Math.Abs(center - mid) < CenterSnap) center = mid; // easy to put back in the middle
        double x = (center - screenLeft) / Math.Max(1, screenRight - screenLeft);

        DockTo(monitor, x, animate: true);

        _settings.Screen = monitor?.Device;
        _settings.ScreenX = x;
        _settings.Save();

        if (!_pinned && !Island.IsMouseOver) _collapseTimer.Start();
    }

    private void MenuResetPosition_Click(object sender, RoutedEventArgs e)
    {
        _settings.Screen = null;
        _settings.ScreenX = null;
        _settings.Save();
        DockTo(Native.FindMonitor(null), 0.5, animate: true);
    }

    // ===== Typing (notes need keyboard focus, which the island normally never takes) =====

    private void BeginTyping()
    {
        if (_typing) return;
        _typing = true;
        _collapseTimer.Stop();
        Native.SetActivatable(this, true);
        Activate();
    }

    private void EndTyping(bool collapse)
    {
        if (!_typing) return;
        _typing = false;
        Keyboard.ClearFocus();
        Native.SetActivatable(this, false);
        _notes.Flush();
        UpdateNotesTile();
        if (collapse && !_pinned && !Island.IsMouseOver) _collapseTimer.Start();
    }

    // ===== Clock ==========================================================

    private void UpdateClock()
    {
        var now = DateTime.Now;
        bool twelveHour = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('h');
        CompactClock.Text = now.ToString(twelveHour ? "h:mm" : "HH:mm");
        BigClock.Text = NavClock.Text = CompactClock.Text;
        DateText.Text = now.ToString("dddd, MMMM d");
        CompactDate.Text = now.ToString("ddd d");

        // Wake again right after the next minute boundary: ~1 tick per minute.
        _clockTimer.Interval = TimeSpan.FromSeconds(60 - now.Second) - TimeSpan.FromMilliseconds(now.Millisecond) + TimeSpan.FromMilliseconds(50);
        _clockTimer.Start();
    }

    // ===== Right-click menu ===============================================

    private void Menu_Opened(object sender, RoutedEventArgs e) => MenuPin.IsChecked = _pinned;
    private void MenuPin_Click(object sender, RoutedEventArgs e) => SetPinned(MenuPin.IsChecked);

    private void MenuSettings_Click(object sender, RoutedEventArgs e)
    {
        // The menu took the mouse away from the island, so pin it or it would close at once.
        SetPinned(true);
        ShowPage(Page.Settings);
    }

    private void MenuQuit_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    // ===== Helpers ========================================================

    private static Visibility Vis(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    private static Brush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
