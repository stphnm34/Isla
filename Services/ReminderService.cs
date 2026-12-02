using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Media;
using System.Text.Json;
using System.Windows.Threading;

namespace Isla.Services;

public sealed class Reminder
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public DateTime Due { get; set; }
}

/// <summary>
/// Reminders saved in %AppData%\Isla\reminders.json. One timer is set for the next due reminder only.
/// Reminders that fell due while the PC was off fire at the next start.
/// </summary>
public sealed class ReminderService
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "reminders.json");

    private readonly DispatcherTimer _timer = new();

    /// <summary>Waiting reminders, soonest first.</summary>
    public List<Reminder> Upcoming { get; private set; } = new();
    /// <summary>Reminders that are due and not dismissed yet, oldest first.</summary>
    public List<Reminder> Due { get; } = new();

    public event Action? Changed;
    /// <summary>A reminder just fell due (raised once per reminder).</summary>
    public event Action<Reminder>? Fired;

    public ReminderService()
    {
        _timer.Tick += (_, _) => Check();
        try
        {
            if (File.Exists(FilePath))
                Upcoming = JsonSerializer.Deserialize<List<Reminder>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch
        {
            try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); } catch { }
        }
        Upcoming.Sort((a, b) => a.Due.CompareTo(b.Due));
    }

    /// <summary>Call once the UI is ready: fires anything already due and arms the timer.</summary>
    public void Start() => Check();

    public void Add(string text, DateTime due)
    {
        Upcoming.Add(new Reminder { Text = text.Trim(), Due = due });
        Upcoming.Sort((a, b) => a.Due.CompareTo(b.Due));
        Save();
        Check();
        Changed?.Invoke();
    }

    public void Delete(Reminder r)
    {
        Upcoming.Remove(r);
        Due.Remove(r);
        Save();
        Check();
        Changed?.Invoke();
    }

    public void Dismiss(Reminder r)
    {
        Due.Remove(r);
        Save(); // due-but-unseen reminders are kept on disk, so they show again after a restart
        Changed?.Invoke();
    }

    public void Snooze(Reminder r, TimeSpan by)
    {
        Due.Remove(r);
        Add(r.Text, DateTime.Now + by);
    }

    private void Check()
    {
        _timer.Stop();
        var now = DateTime.Now;
        var fired = Upcoming.Where(r => r.Due <= now).ToList();
        if (fired.Count > 0)
        {
            foreach (var r in fired)
            {
                Upcoming.Remove(r);
                Due.Add(r);
            }
            Save();
            try { SystemSounds.Asterisk.Play(); } catch { }
            Changed?.Invoke();
            foreach (var r in fired) Fired?.Invoke(r);
        }

        if (Upcoming.Count > 0)
        {
            // Wake at the next one (re-checking at least every minute, which also covers sleep/clock changes).
            var wait = Upcoming[0].Due - DateTime.Now;
            if (wait < TimeSpan.FromMilliseconds(200)) wait = TimeSpan.FromMilliseconds(200);
            if (wait > TimeSpan.FromMinutes(1)) wait = TimeSpan.FromMinutes(1);
            _timer.Interval = wait;
            _timer.Start();
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Upcoming.Concat(Due).ToList(), new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }

    /// <summary>"3:30 PM", "Tomorrow 9:00 AM", "Fri 6:00 PM", "Dec 24 9:00 AM".</summary>
    public static string When(DateTime due)
    {
        var today = DateTime.Today;
        string time = due.ToString("t");
        if (due.Date == today) return time;
        if (due.Date == today.AddDays(1)) return "Tomorrow " + time;
        if (due.Date < today.AddDays(7) && due.Date > today) return due.ToString("ddd ") + time;
        return due.ToString("MMM d ") + time;
    }
}
