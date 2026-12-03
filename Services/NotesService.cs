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
    /// <summary>Plain text (previews, import). The note's formatting, if any, is in Rich.</summary>
    public string Text { get; set; } = "";
    /// <summary>The text with its bold/italic/underline, as WPF FlowDocument XAML; null = plain.</summary>
    public string? Rich { get; set; }
    /// <summary>Locked selection (character positions in Text); null = not locked.</summary>
    public int? LockStart { get; set; }
    public int? LockEnd { get; set; }
    /// <summary>Index into NotesService.Colors.</summary>
    public int Color { get; set; }
    public DateTime Updated { get; set; } = DateTime.Now;
    /// <summary>Id of the Windows Sticky Note this was imported from, so it isn't imported twice.</summary>
    public string? StickyId { get; set; }
    /// <summary>Size the card was dragged to; null = fits the column / its text.</summary>
    public double? Width { get; set; }
    public double? Height { get; set; }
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

    /// <summary>Adds the imported notes not already here (newest on top). Returns how many were added.</summary>
    public int Import(IEnumerable<Note> imported)
    {
        var known = Notes.Select(n => n.StickyId).Where(id => id != null).ToHashSet();
        var fresh = imported.Where(n => n.StickyId == null || !known.Contains(n.StickyId)).ToList();
        if (fresh.Count == 0) return 0;
        Notes.InsertRange(0, fresh);
        Touch();
        return fresh.Count;
    }

    public void Delete(Note note)
    {
        Notes.Remove(note);
        Touch();
    }

    public void Edit(Note note, string text, string? rich = null)
    {
        if (note.Text == text && note.Rich == rich) return;
        note.Text = text;
        note.Rich = rich;
        note.Updated = DateTime.Now;
        Touch(structural: false);
    }

    /// <summary>Saves a card's size (null = back to automatic). The UI has already applied it.</summary>
    public void SetSize(Note note, double? width, double? height)
    {
        note.Width = width;
        note.Height = height;
        Touch(structural: false);
    }

    /// <summary>Locks a selection on the note (null = unlock).</summary>
    public void SetLock(Note note, int? start, int? end)
    {
        note.LockStart = start;
        note.LockEnd = end;
        Touch(structural: false);
    }

    public bool AnyResized => Notes.Any(n => n.Width != null || n.Height != null);

    /// <summary>Puts every card back to its automatic size.</summary>
    public void ResetSizes()
    {
        foreach (var n in Notes) { n.Width = null; n.Height = null; }
        Touch(structural: false);
    }

    /// <summary>Moves a note to a new place in the list (0 = first). redraw: rebuild the cards
    /// (false while dragging, where the UI has already moved the card itself).</summary>
    public void Move(Note note, int index, bool redraw)
    {
        int from = Notes.IndexOf(note);
        index = Math.Clamp(index, 0, Notes.Count - 1);
        if (from < 0 || from == index) return;
        Notes.RemoveAt(from);
        Notes.Insert(index, note);
        Touch(structural: redraw);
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
