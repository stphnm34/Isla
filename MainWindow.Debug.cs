#if DEBUG
using System;
using System.IO;
using System.Linq;
using Isla.Services;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Isla;

/// <summary>Debug builds only: `Isla.exe --snapshot DIR` renders the pill and every page to PNGs, then quits.</summary>
public partial class MainWindow
{
    internal async Task SnapshotAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(2500); // let services report in

        Save(Compact, Path.Combine(dir, "0-pill.png"), 300, 36);

        // The closed pill at a few lengths and heights (in memory only, never saved).
        int savedWidth = _settings.PillWidth, savedHeight = _settings.PillHeight;
        foreach (var (w, h) in new[] { (120, 30), (200, 36), (400, 36), (300, 56) })
        {
            _settings.PillWidth = w;
            _settings.PillHeight = h;
            Resize(instant: true);
            Island.UpdateLayout();
            Save(Island, Path.Combine(dir, $"0-pill-{w}x{h}.png"), Island.ActualWidth, Island.ActualHeight);
        }
        _settings.PillWidth = savedWidth;
        _settings.PillHeight = savedHeight;
        Resize(instant: true);

        // Hidden pill: only the dots at the top edge (plain, unread = accent).
        HandleZone.Visibility = Visibility.Visible;
        SetTucked(true, animate: false);
        HandleZone.UpdateLayout();
        _handleBrush.Color = HandleWhite;
        Save(HandleZone, Path.Combine(dir, "0-pill-hidden.png"), HandleZone.ActualWidth, HandleZone.ActualHeight);
        _handleBrush.Color = HandleAccent;
        Save(HandleZone, Path.Combine(dir, "0-pill-hidden-unread.png"), HandleZone.ActualWidth, HandleZone.ActualHeight);

        // Pull down to open: the arrow, part-way down, let go, then pulled all the way (no real mouse involved).
        bool savedPull = _settings.PullToOpen, savedHide = _settings.HidePillWhenIdle, savedClose = _settings.CloseOnClickOutside;
        _settings.PullToOpen = true;
        ((UIElement)Content).IsHitTestVisible = false; // the real mouse passing by would change things
        _settings.CloseOnClickOutside = false; // clicks elsewhere during the run would close it
        foreach (bool hidden in new[] { true, false })
        {
            string name = hidden ? "hidden" : "shown";
            _settings.HidePillWhenIdle = hidden;
            SetTucked(hidden, animate: false);
            await Task.Delay(400);
            SaveWindow(Path.Combine(dir, $"0-pull-{name}-rest.png"), 110);
            _pullSource = HandleZone; // as if the mouse were down on the strip
            foreach (int y in new[] { 0, 20, 40, 60 })
            {
                PullTo(y);
                await Task.Delay(60);
                SaveWindow(Path.Combine(dir, $"0-pull-{name}-{y}.png"), 110);
            }
            CancelPull();
            await Task.Delay(90);
            SaveWindow(Path.Combine(dir, $"0-pull-{name}-springing.png"), 110);
            await Task.Delay(900);
            SaveWindow(Path.Combine(dir, $"0-pull-{name}-let-go.png"), 110);
            _pullSource = HandleZone;
            PullTo(60);
            OpenFromPull();
            _collapseTimer.Stop();
            foreach (int frame in new[] { 1, 2, 3, 4 }) // the card dropping open
            {
                await Task.Delay(70);
                SaveWindow(Path.Combine(dir, $"0-pull-{name}-opening-{frame}.png"), 500);
            }
            await Task.Delay(900);
            SaveWindow(Path.Combine(dir, $"0-pull-{name}-open.png"), 500);
            _settings.CloseOnClickOutside = true;
            OnClickAnywhere(new Point(-30000, -30000)); // a click outside
            _settings.CloseOnClickOutside = false;
            await Task.Delay(700); // less than the usual 1.5 s wait
            SaveWindow(Path.Combine(dir, $"0-pull-{name}-clicked-outside.png"), 110);
        }
        ((UIElement)Content).IsHitTestVisible = true;
        _settings.PullToOpen = savedPull;
        _settings.HidePillWhenIdle = savedHide;
        _settings.CloseOnClickOutside = savedClose;

        SetTucked(false, animate: false);
        UpdateHandle();

        Expanded.BeginAnimation(OpacityProperty, null);
        Expanded.Opacity = 1;
        _expanded = true;
        foreach (Page page in Enum.GetValues(typeof(Page)))
        {
            ShowPage(page);
            Pages.BeginAnimation(OpacityProperty, null);
            Pages.Opacity = 1;
            await Task.Delay(400);
            Expanded.Measure(new Size(ExpandedWidth, double.PositiveInfinity));
            Expanded.Arrange(new Rect(Expanded.DesiredSize));
            Expanded.UpdateLayout();
            Save(Expanded, Path.Combine(dir, $"{(int)page + 1}-{page}.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        }
        // Apps page with some sample favourites (in memory only, never saved), then the picker.
        var installed = await Launcher.GetInstalledAsync();
        var saved = _settings.Favorites;
        _settings.Favorites = installed.Take(7).ToList();
        ShowPage(Page.Home);
        UpdateAppsTile();
        await Task.Delay(1500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Home-with-apps.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        ShowPage(Page.Apps);
        await Task.Delay(1500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Apps.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        AppsTab_Click(this, new RoutedEventArgs());
        await Task.Delay(1000);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Apps-pinned.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        ShowPicker();
        await Task.Delay(2500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Picker.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        _settings.Favorites = saved;

        // Reminders with a typed custom time (nothing is saved: Add is never pressed).
        ShowPage(Page.Reminders);
        _when = "custom";
        BuildReminders();
        ReminderText.Text = "Call mom";
        CustomTimeBox.Text = "11:45 pm";
        await Task.Delay(600);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Reminder-custom.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        CustomTimeBox.Text = "7:75";
        await Task.Delay(300);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Reminder-bad.png"), ExpandedWidth, Expanded.DesiredSize.Height);

        // The bottom of Settings (Notifications).
        ShowPage(Page.Settings);
        await Task.Delay(400);
        Expanded.UpdateLayout();
        SettingsPage.ScrollToVerticalOffset(PillWidthSlider.TranslatePoint(new Point(0, 0), (UIElement)SettingsPage.Content).Y - 60);
        await Task.Delay(300);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Settings-pill-size.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        // The preview springing to a new size (in memory only, never saved): mid-way, then settled.
        int keepW = _settings.PillWidth, keepH = _settings.PillHeight;
        _settings.PillWidth = 400; _settings.PillHeight = 52;
        AnimatePillPreview(animate: true);
        await Task.Delay(120);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Settings-pill-anim-mid.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        await Task.Delay(600);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Settings-pill-anim-end.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        _settings.PillWidth = keepW; _settings.PillHeight = keepH;
        AnimatePillPreview(animate: false);
        SettingsPage.ScrollToEnd();
        await Task.Delay(300);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Settings-bottom.png"), ExpandedWidth, Expanded.DesiredSize.Height);

        // The other theme (in memory only, never saved): the pill and a few pages.
        string savedTheme = _settings.Theme;
        _settings.Theme = CatTheme ? "default" : "cat";
        ApplyTheme();
        UpdateTiles();
        UpdateToggles();
        BuildSettings();
        Save(Compact, Path.Combine(dir, $"T-{_settings.Theme}-pill.png"), 300, 36);
        foreach (var page in new[] { Page.Home, Page.Volume, Page.Timer, Page.Settings })
        {
            ShowPage(page);
            Pages.BeginAnimation(OpacityProperty, null);
            Pages.Opacity = 1;
            await Task.Delay(400);
            Expanded.Measure(new Size(ExpandedWidth, double.PositiveInfinity));
            Expanded.Arrange(new Rect(Expanded.DesiredSize));
            Expanded.UpdateLayout();
            Save(Expanded, Path.Combine(dir, $"T-{_settings.Theme}-{page}.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        }
        _settings.Theme = savedTheme;
        ApplyTheme();

        Application.Current.Shutdown();
    }

    /// <summary>
    /// `Isla.exe --readme FILE.png`: Home, Music and Timer filled with sample content (nothing personal, nothing
    /// saved), side by side on a wallpaper-like background, rendered at 2x for the README.
    /// </summary>
    internal async Task ReadmeShotAsync(string path)
    {
        await Task.Delay(2500);
        Expanded.BeginAnimation(OpacityProperty, null);
        Expanded.Opacity = 1;
        _expanded = true;
        _timer.Changed -= UpdateTimer; // keep the sample timer text from being overwritten

        // Shown in the Cat theme (in memory only, never saved).
        string savedTheme = _settings.Theme;
        _settings.Theme = "cat";
        // The home tile shows the sample pinned items, not this PC's recently opened ones.
        string savedTileShows = _settings.AppsTileShows;
        _settings.AppsTileShows = "pinned";
        ApplyTheme();
        UpdateTiles();

        var art = new LinearGradientBrush(Color.FromRgb(0xFF, 0x5F, 0x6D), Color.FromRgb(0x5B, 0x3C, 0xFF), 45);
        art.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0xFF, 0xB3, 0x47), 0.45));

        // ---- Home ----
        var installed = await Launcher.GetInstalledAsync();
        string[] wanted = { "Spotify", "Google Chrome", "Microsoft Edge", "Visual Studio Code", "File Explorer", "Discord", "Brave" };
        var saved = _settings.Favorites;
        _settings.Favorites = wanted.Select(w => installed.FirstOrDefault(a => a.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase)))
            .Where(a => a != null).Select(a => a!).Concat(installed).Distinct().Take(3).ToList();

        // Sample files (empty, in a temp folder, so they get real file-type icons) instead of the user's own.
        string sampleDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "IslaReadmeSamples");
        System.IO.Directory.CreateDirectory(sampleDir);
        string Sample(string name)
        {
            string p = System.IO.Path.Combine(sampleDir, name);
            if (!System.IO.File.Exists(p)) System.IO.File.WriteAllBytes(p, Array.Empty<byte>());
            return p;
        }
        var important = new[] { "Q4 Budget.xlsx", "Project Proposal.docx", "Lease Agreement.pdf" }.Select(Sample).ToList();
        var recent = new[] { "Launch Slides.pptx", "Team Photo.jpg", "Meeting Notes.txt" }.Select(Sample).ToList();
        var savedFiles = _settings.ImportantFiles;
        _settings.ImportantFiles = important.Select(Launcher.FromPath).ToList();
        ShowPage(Page.Home);
        UpdateAppsTile();

        MusicTileTitle.Text = "Midnight Drive";
        MusicTileSub.Text = "Neon Coast · Spotify";
        MusicTileArt.Background = art;
        MusicTileIcon.Visibility = Visibility.Collapsed;
        MusicTileControls.Visibility = Visibility.Visible;
        MusicTilePlay.Content = PauseGlyph;
        MusicTilePrev.IsEnabled = MusicTileNext.IsEnabled = true;
        VolumeTileIcon.Text = VolumeGlyph(0.64, false);
        VolumeTileText.Text = "64%";
        TimerTileText.Text = "12:45";
        TimerTileIconBg.Background = OrangeBrush;
        NotifTile.Visibility = Visibility.Visible;
        NotifTileText.Text = "2 new";
        NotifTileIconBg.Background = RedBrush;
        NotesTileText.Text = "Buy milk, call the bank";
        RemindersTileLabel.Text = "Reminders · 6:00 PM";
        RemindersTileText.Text = "Call mom";
        BigClock.Text = "9:41";
        DateText.Text = "Wednesday, December 2";
        await Task.Delay(1500); // app icons
        var home = Card(Expanded);

        // ---- Music ----
        ShowPage(Page.Music);
        Pages.BeginAnimation(OpacityProperty, null);
        Pages.Opacity = 1;
        NavClock.Text = "9:41";
        SourceText.Text = "Spotify";
        TitleText.Text = "Midnight Drive";
        ArtistText.Text = "Neon Coast";
        Art.Background = art;
        MusicIdleText.Visibility = Visibility.Collapsed;
        foreach (var b in new UIElement[] { PrevButton, PlayButton, NextButton, ShuffleButton, RepeatButton })
            b.Visibility = Visibility.Visible;
        PrevButton.IsEnabled = NextButton.IsEnabled = true;
        PlayButton.Content = PauseGlyph;
        ShuffleButton.Opacity = 0.45;
        RepeatButton.Opacity = 1;
        ProgressRow.Visibility = Visibility.Visible;
        Expanded.UpdateLayout();
        _progressTimer.Stop();
        TrackFill.Width = Track.ActualWidth * 0.38;
        PositionText.Text = "1:24";
        DurationText.Text = "3:41";
        NavActions.Children.Clear(); // not whatever is really playing on this PC
        AddNavAction("Open Spotify", (_, _) => { });
        var music = Card(Expanded);

        // ---- Timer ----
        ShowPage(Page.Timer);
        Pages.BeginAnimation(OpacityProperty, null);
        Pages.Opacity = 1;
        NavClock.Text = "9:41";
        CountdownText.Text = "12:45";
        CountdownHint.Text = "Ends at 9:54 AM";
        CountdownMain.Content = "Pause";
        CountdownMain.Background = TileBrush;
        CountdownCancel.Visibility = Visibility.Visible;
        Presets.Visibility = Visibility.Collapsed;
        StopwatchText.Text = "3:07.4";
        StopwatchToggle.Content = PauseGlyph;
        var timer = Card(Expanded);

        // ---- Apps & files › Files ----
        _filesView = true;
        _recentView = false;
        ShowPage(Page.Apps);
        Pages.BeginAnimation(OpacityProperty, null);
        Pages.Opacity = 1;
        NavClock.Text = "9:41";
        await Task.Delay(800); // let the real recent-files lookup finish, then replace it
        RecentList.Children.Clear();
        foreach (var p in recent) RecentList.Children.Add(FileRow(Launcher.FromPath(p), important: false));
        LoadPendingIcons();
        await Task.Delay(1200); // file icons
        // A tidy folder line instead of the temp folder's real path.
        string[] folders = { @"Documents\Work", @"Documents\Work", @"Documents\Home", @"Desktop", @"Pictures", @"Documents" };
        int fi = 0;
        foreach (var row in ImportantList.Children.OfType<Button>().Concat(RecentList.Children.OfType<Button>()))
            if (row.Content is Grid g && g.Children.OfType<StackPanel>().FirstOrDefault() is { } t && t.Children[1] is TextBlock folder)
                folder.Text = folders[fi++ % folders.Length];
        NavClock.Text = "9:41"; // the real clock ticked during the waits above
        var files = Card(Expanded);
        _filesView = false;
        _recentView = true;

        // ---- The closed pill: see-through, playing music ----
        CompactClock.Text = "9:41";
        CompactDate.Text = "Wed 2";
        MiniArt.Background = art;
        MiniArt.Visibility = Bars.Visibility = Visibility.Visible;
        CompactTimer.Visibility = CompactBadge.Visibility = Visibility.Collapsed;
        _bars.Stop(Bars);
        double[] levels = { 0.55, 1.0, 0.7, 0.4 };
        int bi = 0;
        foreach (System.Windows.Shapes.Rectangle bar in Bars.Children)
        {
            bar.Fill = new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x5B));
            bar.RenderTransform = new ScaleTransform(1, levels[bi++ % levels.Length]);
        }
        var pill = Pill();

        _settings.Favorites = saved;
        _settings.ImportantFiles = savedFiles;
        _settings.Theme = savedTheme;
        _settings.AppsTileShows = savedTileShows;
        try { System.IO.Directory.Delete(sampleDir, recursive: true); } catch { }
        Compose(path, pill, home, music, files, timer);
        Application.Current.Shutdown();
    }

    /// <summary>The closed pill as it looks see-through: 40% black, shadowed text, three dots underneath. 2x.</summary>
    private BitmapSource Pill()
    {
        Compact.Width = double.NaN;
        Compact.HorizontalAlignment = HorizontalAlignment.Left;
        Compact.UpdateLayout();
        Compact.Measure(new Size(double.PositiveInfinity, PillHeight));
        // Content + its side margins, plus a gap in the middle like the real pill.
        double w = Math.Max(PillWidth, Math.Ceiling(Compact.DesiredSize.Width)) + 70, h = PillHeight;
        Compact.BeginAnimation(OpacityProperty, null); // faded out while the cards were shown
        Compact.Opacity = 1;
        Compact.Effect = new System.Windows.Media.Effects.DropShadowEffect
            { Color = Colors.Black, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.85 };
        // Pin the content to the pill's width (inside its 14px side margins): otherwise the open island's
        // layout stretches it to the card's width and the date/bars land outside the pill.
        Compact.HorizontalAlignment = HorizontalAlignment.Left;
        Compact.Width = w - 28;
        Compact.UpdateLayout();

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(0.40 * 255), IslandColor.R, IslandColor.G, IslandColor.B)), null,
                new Rect(0, 0, w, h), h / 2, h / 2);
            // Exact coordinates (with room for the shadow and the art's -6px margin): an automatic viewbox
            // would include those and push everything right, cutting off the date.
            const double bleed = 20;
            double cw = Compact.ActualWidth;
            dc.DrawRectangle(new VisualBrush(Compact)
            {
                Stretch = Stretch.None,
                ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(-bleed, 0, cw + bleed * 2, h),
                ViewportUnits = BrushMappingMode.Absolute, Viewport = new Rect(-bleed, 0, cw + bleed * 2, h), // its 14px margin is already in its offset
            }, null, new Rect(0, 0, w, h));
            var dot = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255));
            for (int i = -1; i <= 1; i++)
                dc.DrawEllipse(dot, null, new Point(w / 2 + i * 6, 30.5), 1.5, 1.5);
        }
        var bmp = new RenderTargetBitmap((int)(w * Scale), (int)(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    private const double Scale = 2;

    /// <summary>The element on the island's dark rounded card, at 2x.</summary>
    private BitmapSource Card(FrameworkElement element)
    {
        element.Measure(new Size(ExpandedWidth, double.PositiveInfinity));
        element.Arrange(new Rect(element.DesiredSize));
        element.UpdateLayout();
        double w = ExpandedWidth, h = Math.Ceiling(element.DesiredSize.Height);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(IslandColor.R, IslandColor.G, IslandColor.B)), new Pen(new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), 1),
                new Rect(0.5, 0.5, w - 1, h - 1), 30, 30);
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap((int)(w * Scale), (int)(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>
    /// The closed pill centred at the top, then the cards side by side, top-aligned like the real island,
    /// on a soft blue/purple "wallpaper" (so the see-through pill shows how it blends in).
    /// </summary>
    private static void Compose(string path, BitmapSource pill, params BitmapSource[] cards)
    {
        const double gap = 36, pad = 56, pillGap = 40;
        double cardW = DefaultExpandedWidth, maxH = cards.Max(c => c.PixelHeight / Scale);
        double pillW = pill.PixelWidth / Scale, pillH = pill.PixelHeight / Scale;
        double width = pad * 2 + cards.Length * cardW + (cards.Length - 1) * gap;
        double height = pad + pillH + pillGap + maxH + pad;
        double cardsTop = pad + pillH + pillGap;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new LinearGradientBrush(Color.FromRgb(0x10, 0x1A, 0x4A), Color.FromRgb(0x3A, 0x16, 0x5E), 30);
            dc.DrawRectangle(bg, null, new Rect(0, 0, width, height));
            foreach (var (x, y, r, c) in new[] { (0.2, 0.9, 0.55, Color.FromArgb(0x70, 0x2F, 0x7B, 0xF6)), (0.85, 0.15, 0.5, Color.FromArgb(0x60, 0xB0, 0x3A, 0xE8)) })
            {
                var glow = new RadialGradientBrush(c, Color.FromArgb(0, c.R, c.G, c.B));
                dc.DrawEllipse(glow, null, new Point(width * x, height * y), width * r, width * r);
            }

            dc.DrawImage(pill, new Rect((width - pillW) / 2, pad, pillW, pillH));

            double left = pad;
            foreach (var card in cards)
            {
                double h = card.PixelHeight / Scale;
                for (int i = 1; i <= 6; i++) // soft shadow
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)), null,
                        new Rect(left - i * 2, cardsTop - i + 8, cardW + i * 4, h + i * 3), 30 + i * 2, 30 + i * 2);
                dc.DrawImage(card, new Rect(left, cardsTop, cardW, h));
                left += cardW + gap;
            }
        }
        var bmp = new RenderTargetBitmap((int)(width * Scale), (int)(height * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    /// <summary>The top of the window exactly as it is on screen, over a wallpaper-like colour. 2x.</summary>
    private void SaveWindow(string path, double height)
    {
        var wallpaper = new DrawingVisual();
        using (var dc = wallpaper.RenderOpen())
            dc.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, Width, height));
        var bmp = new RenderTargetBitmap((int)Width * 2, (int)height * 2, 192, 192, PixelFormats.Pbgra32);
        bmp.Render(wallpaper);
        bmp.Render((Visual)Content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void Save(FrameworkElement element, string path, double width, double height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(11, 11, 12)), null, new Rect(0, 0, width, height), 26, 26);
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, width, height));
        }
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
#endif
