using System;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Windows.Threading;

namespace Isla.Services;

public enum CountdownState { Idle, Running, Paused, Ringing }

/// <summary>One countdown timer and one stopwatch. Ticks only while one of them is running.</summary>
public sealed class TimerService
{
    private static readonly TimeSpan RingLimit = TimeSpan.FromMinutes(1);

    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly DispatcherTimer _ringStop = new() { Interval = RingLimit };
    private readonly Stopwatch _stopwatch = new();
    private DateTime _endsAt;
    private TimeSpan _pausedLeft;
    private SoundPlayer? _player;

    /// <summary>Something visible changed (time moved on, started, stopped...). UI thread.</summary>
    public event Action? Changed;
    /// <summary>The countdown reached zero and the alarm started.</summary>
    public event Action? Finished;

    public CountdownState State { get; private set; }
    /// <summary>The length the countdown was started with.</summary>
    public TimeSpan Length { get; private set; }

    public TimeSpan Left => State switch
    {
        CountdownState.Running => Max(_endsAt - DateTime.Now, TimeSpan.Zero),
        CountdownState.Paused => _pausedLeft,
        _ => TimeSpan.Zero,
    };

    public TimeSpan StopwatchTime => _stopwatch.Elapsed;
    public bool StopwatchRunning => _stopwatch.IsRunning;

    public TimerService()
    {
        _tick.Tick += (_, _) => OnTick();
        _ringStop.Tick += (_, _) => StopRinging();
    }

    // ---- Countdown ----------------------------------------------------------

    public void Start(TimeSpan length)
    {
        StopRinging();
        if (length <= TimeSpan.Zero) return;
        Length = length;
        _endsAt = DateTime.Now + length;
        State = CountdownState.Running;
        Update();
    }

    public void Pause()
    {
        if (State != CountdownState.Running) return;
        _pausedLeft = Left;
        State = CountdownState.Paused;
        Update();
    }

    public void Resume()
    {
        if (State != CountdownState.Paused) return;
        _endsAt = DateTime.Now + _pausedLeft;
        State = CountdownState.Running;
        Update();
    }

    public void Cancel()
    {
        StopRinging();
        State = CountdownState.Idle;
        Update();
    }

    public void StopRinging()
    {
        _ringStop.Stop();
        try { _player?.Stop(); } catch { }
        _player = null;
        if (State == CountdownState.Ringing) State = CountdownState.Idle;
        Update();
    }

    // ---- Stopwatch ----------------------------------------------------------

    public void ToggleStopwatch()
    {
        if (_stopwatch.IsRunning) _stopwatch.Stop(); else _stopwatch.Start();
        Update();
    }

    public void ResetStopwatch()
    {
        _stopwatch.Reset();
        Update();
    }

    // ---- Internals ----------------------------------------------------------

    private void OnTick()
    {
        if (State == CountdownState.Running && DateTime.Now >= _endsAt) Ring();
        Changed?.Invoke();
    }

    private void Ring()
    {
        State = CountdownState.Ringing;
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", "Alarm01.wav");
            _player = new SoundPlayer(path);
            _player.PlayLooping();
        }
        catch
        {
            SystemSounds.Exclamation.Play();
        }
        _ringStop.Start(); // never ring for more than a minute
        Update();
        Finished?.Invoke();
    }

    private void Update()
    {
        bool needed = State == CountdownState.Running || _stopwatch.IsRunning;
        if (needed) _tick.Start(); else _tick.Stop();
        Changed?.Invoke();
    }

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;

    /// <summary>4:05, 12:00, 1:02:03.</summary>
    public static string Format(TimeSpan t, bool tenths = false)
    {
        // Round up so a countdown shows 0:01 until it really ends.
        if (!tenths) t = TimeSpan.FromSeconds(Math.Ceiling(t.TotalSeconds - 0.001));
        string s = t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");
        return tenths ? s + "." + (t.Milliseconds / 100) : s;
    }
}
