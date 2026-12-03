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
    /// <summary>Pinned notes stay at the top, above the others.</summary>
    public bool Pinned { get; set; }
    /// <summary>When it was deleted (only set while it is in Recently deleted).</summary>
    public DateTime? DeletedAt { get; set; }
}

/// <summary>Sticky notes, saved in %AppData%\Isla\notes.json (a moment after typing stops).</summary>
public sealed class NotesService
{
    public static readonly string[] Colors = { "#FFE680", "#B5F2A6", "#FFB8D2", "#A9D8FF", "#E2C6FF" };

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Isla", "notes.json");

    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private static readonly string DeletedPath = Path.Combine(Path.GetDirectoryName(FilePath)!, "notes-deleted.json");

    /// <summary>How long deleted notes are kept in Recently deleted.</summary>
    public static readonly TimeSpan KeepDeleted = TimeSpan.FromDays(30);

    public List<Note> Notes { get; private set; } = new();
    /// <summary>Recently deleted notes, newest first; purged after <see cref="KeepDeleted"/>.</summary>
    public List<Note> Deleted { get; private set; } = new();

    public event Action? Changed;

    public NotesService()
    {
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); Save(); };
        Notes = Load(FilePath);
        Deleted = Load(DeletedPath);
        int before = Deleted.Count;
        Deleted.RemoveAll(n => n.DeletedAt is not { } at || DateTime.Now - at > KeepDeleted);
        // Older versions didn't keep pinned notes first: put them there.
        Notes = Notes.Where(n => n.Pinned).Concat(Notes.Where(n => !n.Pinned)).ToList();
        if (Deleted.Count != before) Touch(structural: false);
    }

    private static List<Note> Load(string path)
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<List<Note>>(File.ReadAllText(path)) ?? new();
        }
        catch
        {
            // Unreadable: keep a copy so the next save can't destroy the user's notes.
            try { File.Copy(path, path + ".bad", overwrite: true); } catch { }
        }
        return new();
    }

    /// <summary>Where unpinned notes start (pinned ones are all before this).</summary>
    private int PinnedCount => Notes.Count(n => n.Pinned);

    public Note Add()
    {
        var note = new Note { Color = Notes.Count % Colors.Length };
        Notes.Insert(PinnedCount, note); // first after the pinned notes
        Touch();
        return note;
    }

    /// <summary>Adds the imported notes not already here (by Sticky Notes id or note id), below the pinned
    /// ones. Returns how many were added.</summary>
    public int Import(IEnumerable<Note> imported)
    {
        var knownSticky = Notes.Select(n => n.StickyId).Where(id => id != null).ToHashSet();
        var knownIds = Notes.Select(n => n.Id).ToHashSet();
        var fresh = imported.Where(n => (n.StickyId == null || !knownSticky.Contains(n.StickyId)) && !knownIds.Contains(n.Id))
            .Select(n => { n.Pinned = false; n.DeletedAt = null; return n; }).ToList();
        if (fresh.Count == 0) return 0;
        Notes.InsertRange(PinnedCount, fresh);
        Touch();
        return fresh.Count;
    }

    /// <summary>Moves the note to Recently deleted (it can be restored for 30 days).</summary>
    public void Delete(Note note)
    {
        int index = Notes.IndexOf(note);
        if (index < 0) return;
        Notes.RemoveAt(index);
        note.DeletedAt = DateTime.Now;
        _lastDeleted = (note, index);
        Deleted.Insert(0, note);
        Touch();
    }

    private (Note Note, int Index)? _lastDeleted;

    /// <summary>Brings a deleted note back (to where it was, if it's the one just deleted; else on top).</summary>
    public void Restore(Note note)
    {
        if (!Deleted.Remove(note)) return;
        note.DeletedAt = null;
        int index = _lastDeleted is { } last && last.Note == note ? last.Index : (note.Pinned ? 0 : PinnedCount);
        // Keep the pinned-first order.
        index = note.Pinned ? Math.Min(index, PinnedCount) : Math.Clamp(index, PinnedCount, Notes.Count);
        Notes.Insert(index, note);
        _lastDeleted = null;
        Touch();
    }

    public void DeleteForever(Note note)
    {
        Deleted.Remove(note);
        Touch();
    }

    public void EmptyDeleted()
    {
        Deleted.Clear();
        Touch();
    }

    /// <summary>Pins a note to the top (after other pinned notes), or unpins it to just below them.</summary>
    public void SetPinned(Note note, bool pinned)
    {
        if (note.Pinned == pinned || !Notes.Remove(note)) return;
        note.Pinned = pinned;
        Notes.Insert(PinnedCount, note); // (it's out of the list here, so this is just after the other pinned notes)
        Touch();
    }

    /// <summary>All notes (not the deleted ones) as JSON, for a backup file.</summary>
    public string ExportJson() => JsonSerializer.Serialize(Notes, new JsonSerializerOptions { WriteIndented = true });

    /// <summary>All notes as plain text, separated by lines.</summary>
    public string ExportText() => string.Join("\n\n────────────\n\n",
        Notes.Select(n => (n.Pinned ? "📌 " : "") + n.Text.Trim()));

    /// <summary>Notes from a backup file (throws if it isn't one).</summary>
    public static List<Note> ReadBackup(string json) =>
        JsonSerializer.Deserialize<List<Note>>(json) ?? throw new InvalidDataException("Not a notes backup");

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
        // A pinned note moves among the pinned ones, any other note below them.
        int pinned = PinnedCount;
        index = note.Pinned ? Math.Clamp(index, 0, pinned - 1) : Math.Clamp(index, pinned, Notes.Count - 1);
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
            Write(FilePath, Notes);
            Write(DeletedPath, Deleted);
        }
        catch { }
    }

    private static void Write(string path, List<Note> notes)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(notes, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, overwrite: true);
    }
}
