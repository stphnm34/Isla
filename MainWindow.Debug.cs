#if DEBUG
using System;
using System.IO;
using System.Linq;
using Isla.Services;
using System.Threading.Tasks;
using System.Windows;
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

        var art = new LinearGradientBrush(Color.FromRgb(0xFF, 0x5F, 0x6D), Color.FromRgb(0x5B, 0x3C, 0xFF), 45);
        art.GradientStops.Insert(1, new GradientStop(Color.FromRgb(0xFF, 0xB3, 0x47), 0.45));

        // ---- Home ----
        var installed = await Launcher.GetInstalledAsync();
        string[] wanted = { "Spotify", "Google Chrome", "Microsoft Edge", "Visual Studio Code", "File Explorer", "Discord", "Brave" };
        var saved = _settings.Favorites;
        _settings.Favorites = wanted.Select(w => installed.FirstOrDefault(a => a.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase)))
            .Where(a => a != null).Select(a => a!).Concat(installed).Distinct().Take(5).ToList();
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

        _settings.Favorites = saved;
        Compose(path, home, music, timer);
        Application.Current.Shutdown();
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
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(11, 11, 12)), new Pen(new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)), 1),
                new Rect(0.5, 0.5, w - 1, h - 1), 30, 30);
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, w, h));
        }
        var bmp = new RenderTargetBitmap((int)(w * Scale), (int)(h * Scale), 96 * Scale, 96 * Scale, PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Cards side by side, top-aligned like the real island, on a soft blue/purple background.</summary>
    private static void Compose(string path, params BitmapSource[] cards)
    {
        const double gap = 36, pad = 56;
        double cardW = DefaultExpandedWidth, maxH = cards.Max(c => c.PixelHeight / Scale);
        double width = pad * 2 + cards.Length * cardW + (cards.Length - 1) * gap, height = pad * 2 + maxH;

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

            double left = pad;
            foreach (var card in cards)
            {
                double h = card.PixelHeight / Scale;
                for (int i = 1; i <= 6; i++) // soft shadow
                    dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(10, 0, 0, 0)), null,
                        new Rect(left - i * 2, pad - i + 8, cardW + i * 4, h + i * 3), 30 + i * 2, 30 + i * 2);
                dc.DrawImage(card, new Rect(left, pad, cardW, h));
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
