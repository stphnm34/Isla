using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows.Threading;

namespace Isla.Services;

public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    /// <summary>Index into NotesService.Colors.</summary>
    public int Color { get; set; }
    public DateTime Updated { get; set; } = DateTime.Now;
}

/// <summary>Sticky notes, saved in %AppData%\Isla\notes.json (a moment after typing stops).</summary>
public sealed class NotesService
{
    public static readonly string[] Colors = { "#FFE680", "#B5F2A6", "#FFB8D2", "#A9D8FF", "#E2C6FF" };

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "notes.json");

    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    public List<Note> Notes { get; private set; } = new();

    public event Action? Changed;

    public NotesService()
    {
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        try
        {
            if (File.Exists(FilePath))
                Notes = JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch
        {
            // Unreadable: keep a copy so the next save can't destroy the user's notes.
            try { File.Copy(FilePath, FilePath + ".bad", overwrite: true); } catch { }
        }
    }

    public Note Add()
    {
        var note = new Note { Color = Notes.Count % Colors.Length };
        Notes.Insert(0, note);
        Touch();
        return note;
    }

    public void Delete(Note note)
    {
        Notes.Remove(note);
        Touch();
    }

    public void Edit(Note note, string text)
    {
        if (note.Text == text) return;
        note.Text = text;
        note.Updated = DateTime.Now;
        Touch(structural: false);
    }

    public void CycleColor(Note note)
    {
        note.Color = (note.Color + 1) % Colors.Length;
        Touch();
    }

    /// <summary>Text for the home tile: the newest note's first line.</summary>
    public string Preview =>
        Notes.Select(n => n.Text.Split('\n')[0].Trim()).FirstOrDefault(t => t.Length > 0) ?? "";

    /// <summary>Saves soon. Structural changes (add, delete, colour) also redraw the list.</summary>
    private void Touch(bool structural = true)
    {
        _saveTimer.Stop();
        _saveTimer.Start();
        if (structural) Changed?.Invoke();
    }

    public void Flush()
    {
        if (!_saveTimer.IsEnabled) return;
        _saveTimer.Stop();
        Save();
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var tmp = FilePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Notes, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch { }
    }
}
