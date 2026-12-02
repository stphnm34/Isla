using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Isla.Services;

namespace Isla;

/// <summary>Timer &amp; stopwatch page, its tile, the countdown in the pill and the alarm banner.</summary>
public partial class MainWindow
{
    private static readonly TimeSpan MinCustom = TimeSpan.FromMinutes(1), MaxCustom = TimeSpan.FromHours(3);
    private TimeSpan _customLength = TimeSpan.FromMinutes(5);
    private CountdownState _shownState = CountdownState.Idle;
    private int _compactTimerChars;

    private void UpdateTimer()
    {
        var state = _timer.State;
        var left = _timer.Left;

        // ---- Page ----
        CountdownText.Text = state switch
        {
            CountdownState.Running or CountdownState.Paused => TimerService.Format(left),
            CountdownState.Ringing => "0:00",
            _ => TimerService.Format(_customLength),
        };
        CountdownText.Foreground = state == CountdownState.Ringing ? OrangeBrush : System.Windows.Media.Brushes.White;
        CountdownHint.Text = state switch
        {
            CountdownState.Running => "Ends at " + (DateTime.Now + left).ToString("t"),
            CountdownState.Paused => "Paused",
            CountdownState.Ringing => "Time's up!",
            _ => "Scroll on the time to change it, or pick a preset",
        };
        CountdownMain.Content = state switch
        {
            CountdownState.Running => "Pause",
            CountdownState.Paused => "Resume",
            CountdownState.Ringing => "Stop",
            _ => "Start",
        };
        CountdownMain.Background = state switch
        {
            CountdownState.Ringing => OrangeBrush,
            CountdownState.Idle => AccentBrush,
            _ => TileBrush,
        };
        CountdownCancel.Visibility = Vis(state is CountdownState.Running or CountdownState.Paused);
        Presets.Visibility = Vis(state == CountdownState.Idle);

        StopwatchText.Text = TimerService.Format(_timer.StopwatchTime, tenths: true);
        StopwatchToggle.Content = _timer.StopwatchRunning ? PauseGlyph : PlayGlyph;
        StopwatchReset.IsEnabled = !_timer.StopwatchRunning && _timer.StopwatchTime > TimeSpan.Zero;

        // ---- Tile ----
        bool countdown = state is CountdownState.Running or CountdownState.Paused;
        TimerTileText.Text =
            state == CountdownState.Ringing ? "Done!" :
            countdown ? TimerService.Format(left) + (state == CountdownState.Paused ? " ❚❚" : "") :
            _timer.StopwatchRunning ? TimerService.Format(_timer.StopwatchTime) :
            "Off";
        TimerTileIconBg.Background = state != CountdownState.Idle || _timer.StopwatchRunning
            ? OrangeBrush : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x22, 255, 255, 255));

        // ---- Pill: the countdown sits on the right while running ----
        CompactTimer.Visibility = Vis(countdown);
        CompactTimerText.Text = countdown ? TimerService.Format(left) : "";
        int chars = countdown ? CompactTimerText.Text.Length : 0;
        if (chars != _compactTimerChars)
        {
            _compactTimerChars = chars;
            Resize();
        }

        // ---- Ringing stopped (Stop button, a click, or the 1-minute limit) ----
        if (_shownState == CountdownState.Ringing && state != CountdownState.Ringing)
        {
            if (_bannerPage == Page.Timer) HideBanner();
            UpdateGlow();
        }
        _shownState = state;
    }

    private void OnTimerFinished()
    {
        UpdateGlow();
        if (_expanded) ShowPage(Page.Timer);
        else ShowMessage(null, "", OrangeBrush, "Timer", "Time's up!",
            $"{TimerService.Format(_timer.Length)} timer finished · hover to stop", Page.Timer, duration: null);
    }

    private void TimerTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Timer);

    private void Countdown_Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_timer.State != CountdownState.Idle) return;
        var step = TimeSpan.FromMinutes(1);
        _customLength += e.Delta > 0 ? step : -step;
        if (_customLength < MinCustom) _customLength = MinCustom;
        if (_customLength > MaxCustom) _customLength = MaxCustom;
        UpdateTimer();
    }

    private void Preset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string tag } && int.TryParse(tag, out int minutes))
        {
            _customLength = TimeSpan.FromMinutes(minutes);
            _timer.Start(_customLength);
        }
    }

    private void CountdownMain_Click(object sender, RoutedEventArgs e)
    {
        switch (_timer.State)
        {
            case CountdownState.Idle: _timer.Start(_customLength); break;
            case CountdownState.Running: _timer.Pause(); break;
            case CountdownState.Paused: _timer.Resume(); break;
            case CountdownState.Ringing: _timer.StopRinging(); break;
        }
    }

    private void CountdownCancel_Click(object sender, RoutedEventArgs e) => _timer.Cancel();
    private void StopwatchToggle_Click(object sender, RoutedEventArgs e) => _timer.ToggleStopwatch();
    private void StopwatchReset_Click(object sender, RoutedEventArgs e) => _timer.ResetStopwatch();
}
