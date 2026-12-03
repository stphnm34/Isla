using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Isla.Services;
using Windows.Media;

namespace Isla;

/// <summary>Music: home tile, the Music page, the pill's art/bars and the album-colour glow.</summary>
public partial class MainWindow
{
    private const string PlayGlyph = "", PauseGlyph = "";

    private readonly DispatcherTimer _progressTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    /// <summary>How long a paused player stays on the island before it's hidden.</summary>
    private readonly DispatcherTimer _musicIdleTimer = new();
    private readonly Storyboard _bars = new();
    private bool _seeking, _barsRunning, _musicInUse;

    private void InitMusic()
    {
        _progressTimer.Tick += (_, _) => UpdateProgress();
        _musicIdleTimer.Interval = TimeSpan.FromMinutes(Math.Max(1, _settings.MusicIdleMinutes));
        _musicIdleTimer.Tick += (_, _) =>
        {
            _musicIdleTimer.Stop();
            _musicInUse = false;
            UpdateMedia();
        };
    }

    private void UpdateMedia()
    {
        var m = _media;

        // Music counts as "in use" while playing, or paused for less than the idle time.
        if (!m.HasSession) { _musicInUse = false; _musicIdleTimer.Stop(); }
        else if (m.IsPlaying) { _musicInUse = true; _musicIdleTimer.Stop(); }
        else if (_musicInUse && !_musicIdleTimer.IsEnabled) _musicIdleTimer.Start();

        Brush artBrush = m.Art != null
            ? new ImageBrush(m.Art) { Stretch = Stretch.UniformToFill }
            : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        string title = string.IsNullOrEmpty(m.Title) ? "Unknown title" : m.Title;

        // ---- Home tile (always there) ----
        if (_musicInUse)
        {
            MusicTileTitle.Text = title;
            MusicTileSub.Text = string.IsNullOrEmpty(m.Artist) ? m.SourceApp : $"{m.Artist} · {m.SourceApp}";
        }
        else
        {
            MusicTileTitle.Text = "Not playing";
            MusicTileSub.Text = m.HasSession ? $"{m.SourceApp} · press play to resume" : "Start music in any player";
        }
        bool showArt = _musicInUse && m.Art != null;
        MusicTileArt.Background = showArt ? artBrush : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        MusicTileIcon.Visibility = Vis(!showArt);
        MusicTileControls.Visibility = Vis(m.HasSession);
        MusicTilePlay.Content = m.IsPlaying ? PauseGlyph : PlayGlyph;
        MusicTilePlay.ToolTip = m.IsPlaying ? "Pause" : "Play";
        MusicTilePrev.IsEnabled = m.CanPrevious;
        MusicTileNext.IsEnabled = m.CanNext;

        // ---- Music page ----
        MusicIdleText.Visibility = Vis(!m.HasSession);
        if (m.HasSession)
        {
            SourceText.Text = m.SourceApp;
            TitleText.Text = title;
            ArtistText.Text = m.Artist;
            Art.Background = artBrush;
            MiniArt.Background = artBrush;

            PlayButton.Content = m.IsPlaying ? PauseGlyph : PlayGlyph;
            PrevButton.IsEnabled = m.CanPrevious;
            NextButton.IsEnabled = m.CanNext;

            ShuffleButton.Visibility = Vis(m.Shuffle.HasValue);
            ShuffleButton.Opacity = m.Shuffle == true ? 1 : 0.45;
            RepeatButton.Visibility = Vis(m.Repeat.HasValue);
            RepeatButton.Content = m.Repeat == MediaPlaybackAutoRepeatMode.Track ? "" : "";
            RepeatButton.Opacity = m.Repeat is MediaPlaybackAutoRepeatMode.None or null ? 0.45 : 1;

            ProgressRow.Visibility = Vis(m.Duration > TimeSpan.Zero);
            Track.Cursor = m.CanSeek ? Cursors.Hand : Cursors.Arrow;

            foreach (Rectangle bar in Bars.Children)
                bar.Fill = new SolidColorBrush(m.ArtColor);
        }
        else
        {
            SourceText.Text = "";
            TitleText.Text = "Not playing";
            ArtistText.Text = "";
            Art.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
            ProgressRow.Visibility = Visibility.Collapsed;
            ShuffleButton.Visibility = RepeatButton.Visibility = Visibility.Collapsed;
        }
        PrevButton.Visibility = PlayButton.Visibility = NextButton.Visibility = Vis(m.HasSession);
        Art.Cursor = m.HasSession ? Cursors.Hand : null;
        Art.ToolTip = m.HasSession ? $"Open {m.SourceApp}" : null;
        if (_expanded && _page == Page.Music)
        {
            NavActions.Children.Clear();
            if (m.HasSession) AddNavAction($"Open {m.SourceApp}", (_, _) => OpenMusicSource()).ToolTip = "Go to the app or browser tab that's playing";
        }

        // ---- Pill ----
        bool playing = _musicInUse && m.IsPlaying;
        MiniArt.Visibility = Vis(playing);
        Bars.Visibility = Vis(playing);
        SetBarsRunning(playing);
        UpdateGlow();

        UpdateProgress();
        UpdateProgressTimer();
        Resize();
    }

    /// <summary>Brings the player (Spotify, or the browser tab playing YouTube…) to the front.</summary>
    private async void OpenMusicSource()
    {
        if (!_media.HasSession) return;
        bool ok = await SourceWindow.ShowAsync(_media.SourceAppId, _media.SourceApp, _media.Title);
        if (ok && !_pinned) SetExpanded(false);
    }

    private void Art_MouseUp(object sender, MouseButtonEventArgs e) => OpenMusicSource();

    /// <summary>Orange pulse while the timer rings, otherwise the album colour while music is in use.</summary>
    private void UpdateGlow()
    {
        bool ringing = _timer.State == CountdownState.Ringing || _reminders.Due.Count > 0;
        var c = ringing ? Color.FromRgb(0xFF, 0x9F, 0x0A) : _media.ArtColor;
        Glow.Background = new RadialGradientBrush
        {
            Center = new Point(0.12, 0.75),
            GradientOrigin = new Point(0.12, 0.75),
            RadiusX = 0.9,
            RadiusY = 0.9,
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x70, c.R, c.G, c.B), 0),
                new GradientStop(Color.FromArgb(0x00, c.R, c.G, c.B), 1),
            },
        };

        if (ringing)
        {
            var pulse = new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(700))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase(),
            };
            Glow.BeginAnimation(OpacityProperty, pulse);
        }
        else Fade(Glow, _musicInUse && _media.Art != null ? 1 : 0, 400, 0);
    }

    private void MusicTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Music);

    // ---- Progress & seeking ----

    private void UpdateProgressTimer()
    {
        bool needed = _expanded && _page == Page.Music && _media.HasSession && _media.IsPlaying && _media.Duration > TimeSpan.Zero;
        if (needed) _progressTimer.Start(); else _progressTimer.Stop();
    }

    private void UpdateProgress()
    {
        if (_seeking || !_media.HasSession) return;
        var duration = _media.Duration;
        if (duration <= TimeSpan.Zero) return;
        var position = _media.Position;
        SetProgressVisual(position / duration, position, duration);
    }

    private void SetProgressVisual(double fraction, TimeSpan position, TimeSpan duration)
    {
        fraction = Math.Clamp(fraction, 0, 1);
        TrackFill.Width = fraction * Track.ActualWidth;
        PositionText.Text = FormatTime(position);
        DurationText.Text = FormatTime(duration);
    }

    private static string FormatTime(TimeSpan t) =>
        t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

    private void Track_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateProgress();

    private void Track_MouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_media.CanSeek || _media.Duration <= TimeSpan.Zero) return;
        _seeking = true;
        Track.CaptureMouse();
        ShowSeek(e);
    }

    private void Track_MouseMove(object sender, MouseEventArgs e)
    {
        if (_seeking) ShowSeek(e);
    }

    private async void Track_MouseUp(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (!_seeking) return;
        double fraction = ShowSeek(e);
        Track.ReleaseMouseCapture();
        _seeking = false;
        await _media.SeekAsync(_media.Duration * fraction);
        if (!Island.IsMouseOver && !_pinned) _collapseTimer.Start();
    }

    private double ShowSeek(MouseEventArgs e)
    {
        double fraction = Math.Clamp(e.GetPosition(Track).X / Math.Max(1, Track.ActualWidth), 0, 1);
        SetProgressVisual(fraction, _media.Duration * fraction, _media.Duration);
        return fraction;
    }

    // Handled = true so the click doesn't also reach the tile around the button.
    private async void Play_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _media.TogglePlayPauseAsync(); }
    private async void Next_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _media.NextAsync(); }
    private async void Prev_Click(object sender, RoutedEventArgs e) { e.Handled = true; await _media.PreviousAsync(); }
    private async void Shuffle_Click(object sender, RoutedEventArgs e) => await _media.ToggleShuffleAsync();
    private async void Repeat_Click(object sender, RoutedEventArgs e) => await _media.CycleRepeatAsync();

    // ---- Visualizer bars (decorative; animate only while music plays) ----

    private void BuildBars()
    {
        var rnd = new Random(7);
        Timeline.SetDesiredFrameRate(_bars, 30);
        for (int i = 0; i < 4; i++)
        {
            var scale = new ScaleTransform(1, 0.35);
            var bar = new Rectangle
            {
                Width = 3, Height = 14, RadiusX = 1.5, RadiusY = 1.5,
                Fill = Brushes.White,
                Margin = new Thickness(1.5, 0, 1.5, 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = scale,
                VerticalAlignment = VerticalAlignment.Center,
            };
            Bars.Children.Add(bar);

            var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
            double t = 0;
            for (int k = 0; k < 4; k++)
            {
                t += 0.16 + rnd.NextDouble() * 0.22;
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.25 + rnd.NextDouble() * 0.75,
                    KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)), new SineEase()));
            }
            Storyboard.SetTarget(anim, bar);
            Storyboard.SetTargetProperty(anim, new PropertyPath("RenderTransform.ScaleY"));
            _bars.Children.Add(anim);
        }
    }

    private void SetBarsRunning(bool run)
    {
        if (run == _barsRunning) return;
        _barsRunning = run;
        if (run) _bars.Begin(this, true);
        else _bars.Stop(this);
    }
}
