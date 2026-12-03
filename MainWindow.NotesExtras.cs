using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Isla.Services;

namespace Isla;

/// <summary>
/// Notes, continued: search, undo delete and Recently deleted, the header's ⋯ menu (import, backup,
/// export), checklists, strikethrough/bullets, and reminders from a note.
/// </summary>
public partial class MainWindow
{
    // ===== Search ==========================================================

    private void NotesSearch_MouseDown(object sender, MouseButtonEventArgs e) => BeginTyping();

    private void NotesSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyNotesSearch();

    private void NotesSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (NotesSearch.Text.Length > 0) NotesSearch.Text = ""; // first Esc clears, the next one leaves
        else EndTyping(collapse: false);
    }

    /// <summary>Shows only the notes containing the search text (all of them when it's empty).</summary>
    private void ApplyNotesSearch()
    {
        string q = NotesSearch.Text.Trim();
        NotesSearchHint.Visibility = Vis(q.Length == 0);
        int shown = 0, total = 0;
        foreach (var card in NotesList.Children.OfType<Border>())
        {
            if ((card.Tag as RichTextBox)?.Tag is not Note n) continue;
            total++;
            bool match = q.Length == 0 || n.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            card.Visibility = Vis(match);
            if (match) shown++;
        }
        NotesSearchCount.Text = q.Length == 0 ? "" : shown == 0 ? "No matches" : $"{shown} of {total}";
        LayoutNoteCards();
        if (_expanded) Resize();
    }

    // ===== Undo delete =====================================================

    private Note? _undoNote;
    private readonly DispatcherTimer _undoTimer = new() { Interval = TimeSpan.FromSeconds(6) };

    private void DeleteNote(Note n)
    {
        _notes.Delete(n); // → Recently deleted; raises Changed → BuildNotes
        _undoNote = n;
        string first = n.Text.Split('\n')[0].Trim();
        NotesUndoText.Text = first.Length == 0 ? "Note deleted" : $"Deleted “{Shorten(first, 28)}”";
        NotesUndoBar.Visibility = Visibility.Visible;
        _undoTimer.Stop();
        _undoTimer.Tick -= HideUndo;
        _undoTimer.Tick += HideUndo;
        _undoTimer.Start();
        Resize();
    }

    private void HideUndo(object? sender = null, EventArgs? e = null)
    {
        _undoTimer.Stop();
        _undoNote = null;
        if (NotesUndoBar.Visibility != Visibility.Visible) return;
        NotesUndoBar.Visibility = Visibility.Collapsed;
        if (_expanded) Resize();
    }

    private void NotesUndo_Click(object sender, RoutedEventArgs e)
    {
        if (_undoNote is { } n) _notes.Restore(n);
        HideUndo();
    }

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)].TrimEnd() + "…";

    // ===== Recently deleted ================================================

    private bool _showingDeleted;

    private void ShowDeletedNotes(bool show)
    {
        _showingDeleted = show;
        if (show) { NotesSearch.Text = ""; HideUndo(); }
        BuildNotes();
    }

    /// <summary>The Recently deleted view: each note's start, when it was deleted, Restore and Delete forever.</summary>
    private void BuildDeleted()
    {
        DeletedList.Children.Clear();
        DeletedHint.Text = _notes.Deleted.Count == 0
            ? "Nothing here. Deleted notes are kept for 30 days."
            : "Deleted notes are kept here for 30 days.";
        foreach (var note in _notes.Deleted.ToList())
        {
            var n = note;
            var grid = new Grid { Margin = new Thickness(12, 8, 6, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var swatch = new Border
            {
                Width = 6, CornerRadius = new CornerRadius(3), Margin = new Thickness(0, 2, 4, 2),
                Background = (Brush)new BrushConverter().ConvertFromString(NotesService.Colors[n.Color % NotesService.Colors.Length])!,
            };
            grid.Children.Add(swatch);

            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 8, 0) };
            string body = n.Text.Trim();
            text.Children.Add(new TextBlock
            {
                Text = body.Length == 0 ? "(empty note)" : body.Replace('\n', ' '),
                FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
            });
            int daysLeft = Math.Max(0, (int)Math.Ceiling((NotesService.KeepDeleted - (DateTime.Now - (n.DeletedAt ?? DateTime.Now))).TotalDays));
            text.Children.Add(new TextBlock
            {
                Text = $"Deleted {DeletedWhen(n.DeletedAt ?? DateTime.Now)} · {daysLeft} day{(daysLeft == 1 ? "" : "s")} left",
                FontSize = 11, Foreground = (Brush)FindResource("Dim"),
            });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var restore = new Button { Style = (Style)FindResource("Chip"), Content = "Restore", Margin = new Thickness(0, 0, 4, 0) };
            restore.Click += (_, _) => _notes.Restore(n);
            var forever = new Button
            {
                Style = (Style)FindResource("IconButton"), Content = "", FontSize = 13, Width = 30, Height = 30,
                ToolTip = "Delete forever",
            };
            forever.Click += (_, _) => _notes.DeleteForever(n);
            buttons.Children.Add(restore);
            buttons.Children.Add(forever);
            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);

            DeletedList.Children.Add(new Border
            {
                Background = TileBrush, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 0, 6), Child = grid,
            });
        }
    }

    private static string DeletedWhen(DateTime at)
    {
        var days = (DateTime.Today - at.Date).Days;
        return days switch
        {
            0 => $"today {at:t}",
            1 => "yesterday",
            _ => $"{days} days ago",
        };
    }

    // ===== Header: + New and the ⋯ menu ======================================

    /// <summary>The Notes page's header buttons. Notes: + New and ⋯ (import, backup, export, deleted,
    /// reset size). Recently deleted: Empty and Back.</summary>
    private void AddNotesActions()
    {
        NavActions.Children.Clear();
        if (_showingDeleted)
        {
            if (_notes.Deleted.Count > 0)
                AddNavAction("Empty", (_, _) => _notes.EmptyDeleted()).ToolTip = "Delete all of these forever";
            AddNavAction("Back", (_, _) => ShowDeletedNotes(false));
            return;
        }

        AddNavAction("+ New", (_, _) => AddNote());
        var more = AddNavAction("⋯", (_, _) => { });
        more.ToolTip = "Import, back up, export, recently deleted";
        _importButton = more;
        var menu = new ContextMenu();
        menu.Opened += (_, _) =>
        {
            menu.Items.Clear();
            menu.Items.Add(MenuItem("Import from Sticky Notes", ImportStickyNotes, true));
            menu.Items.Add(MenuItem("Restore from backup…", RestoreNotesBackup, true));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Back up notes…", BackUpNotes, _notes.Notes.Count > 0));
            menu.Items.Add(MenuItem("Export as text…", ExportNotesText, _notes.Notes.Count > 0));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem($"Recently deleted ({_notes.Deleted.Count})", () => ShowDeletedNotes(true), true));
            if (NotesResized)
                menu.Items.Add(MenuItem("Reset size", ResetNotesSize, true));
        };
        menu.Items.Add(new MenuItem()); // (filled in when opened)
        more.ContextMenu = menu;
        more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
        menu.Opened += (_, _) => _collapseTimer.Stop();
    }

    // ===== Backup, restore, export ==========================================

    /// <summary>Runs a file dialog with the island held open.</summary>
    private bool? RunDialog(Microsoft.Win32.FileDialog dialog)
    {
        _dialogOpen = true;
        _collapseTimer.Stop();
        try { return dialog.ShowDialog(this); }
        finally
        {
            _dialogOpen = false;
            if (!_pinned && !Island.IsMouseOver && !_settings.CloseOnClickOutside) _collapseTimer.Start();
        }
    }

    private void BackUpNotes()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Back up notes", FileName = $"Isla notes {DateTime.Now:yyyy-MM-dd}", DefaultExt = ".json",
            Filter = "Isla notes backup (*.json)|*.json",
        };
        if (RunDialog(dialog) != true) return;
        try
        {
            System.IO.File.WriteAllText(dialog.FileName, _notes.ExportJson());
            NotesStatus($"Backed up {_notes.Notes.Count}");
        }
        catch { NotesStatus("Couldn't save"); }
    }

    private void ExportNotesText()
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export notes as text", FileName = $"Isla notes {DateTime.Now:yyyy-MM-dd}", DefaultExt = ".txt",
            Filter = "Text file (*.txt)|*.txt",
        };
        if (RunDialog(dialog) != true) return;
        try
        {
            System.IO.File.WriteAllText(dialog.FileName, _notes.ExportText(), System.Text.Encoding.UTF8);
            NotesStatus("Exported");
        }
        catch { NotesStatus("Couldn't save"); }
    }

    private void RestoreNotesBackup()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Restore notes from a backup", Filter = "Isla notes backup (*.json)|*.json" };
        if (RunDialog(dialog) != true) return;
        try
        {
            var notes = NotesService.ReadBackup(System.IO.File.ReadAllText(dialog.FileName));
            int added = _notes.Import(notes); // skips notes that are already here
            NotesStatus(added > 0 ? $"Restored {added}" : "Already here");
        }
        catch { NotesStatus("Not a notes backup"); }
    }

    /// <summary>Shows a short message on the header's ⋯ button for a few seconds.</summary>
    private void NotesStatus(string text)
    {
        if (_importButton is not { } button) return;
        button.Content = text;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        t.Tick += (_, _) => { t.Stop(); button.Content = "⋯"; };
        t.Start();
    }

    // ===== Strikethrough and bullets ========================================

    private static void ToggleStrikethrough(RichTextBox box)
    {
        bool on = box.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection c
                  && c.Any(d => d.Location == TextDecorationLocation.Strikethrough);
        box.Selection.ApplyPropertyValue(Inline.TextDecorationsProperty,
            on ? new TextDecorationCollection() : TextDecorations.Strikethrough);
    }

    private static void ToggleBullets(RichTextBox box) => EditingCommands.ToggleBullets.Execute(null, box);

    // ===== Checklists =======================================================
    // A checklist line starts with "☐ " (to do) or "☑ " (done). Clicking the box ticks it: the line is
    // crossed out and moves below the lines still to do. Enter on a checklist line starts a new one.

    private const string BoxOpen = "☐ ", BoxDone = "☑ ";
    private static readonly Color DoneInk = Color.FromRgb(0x6E, 0x6E, 0x6E);

    private static string ParaText(Paragraph p) => new TextRange(p.ContentStart, p.ContentEnd).Text;
    private static bool IsTask(Paragraph? p) => p != null && (ParaText(p).StartsWith("☐") || ParaText(p).StartsWith("☑"));
    private static bool IsDone(Paragraph? p) => p != null && ParaText(p).StartsWith("☑");

    /// <summary>The position after the first n characters of a paragraph.</summary>
    private static TextPointer AfterChars(Paragraph p, int n)
    {
        var start = p.ContentStart;
        for (var t = start.GetInsertionPosition(LogicalDirection.Forward); t != null && t.CompareTo(p.ContentEnd) <= 0;
             t = t.GetNextInsertionPosition(LogicalDirection.Forward))
            if (new TextRange(start, t).Text.Length >= n) return t;
        return p.ContentEnd;
    }

    private static IEnumerable<Paragraph> AllParagraphs(BlockCollection blocks)
    {
        foreach (var b in blocks)
        {
            if (b is Paragraph p) yield return p;
            else if (b is List l)
                foreach (var item in l.ListItems)
                    foreach (var q in AllParagraphs(item.Blocks)) yield return q;
            else if (b is Section s)
                foreach (var q in AllParagraphs(s.Blocks)) yield return q;
        }
    }

    /// <summary>Makes the selected lines checklist items, or plain lines again if they all already are.</summary>
    private static void ToggleChecklist(RichTextBox box)
    {
        var sel = box.Selection;
        var lines = AllParagraphs(box.Document.Blocks)
            .Where(p => p.ContentEnd.CompareTo(sel.Start) >= 0 && p.ContentStart.CompareTo(sel.End) <= 0).ToList();
        if (lines.Count == 0) return;
        bool remove = lines.All(IsTask);
        box.BeginChange();
        foreach (var p in lines)
        {
            if (remove)
            {
                SetDoneLook(p, false);
                new TextRange(p.ContentStart, AfterChars(p, ParaText(p).Length > 1 && ParaText(p)[1] == ' ' ? 2 : 1)).Text = "";
            }
            else if (!IsTask(p))
                p.ContentStart.GetInsertionPosition(LogicalDirection.Forward).InsertTextInRun(BoxOpen);
        }
        box.EndChange();
        if (!remove && lines.Count == 1 && ParaText(lines[0]).Length == BoxOpen.Length)
            box.CaretPosition = lines[0].ContentEnd; // an empty new item: type straight after the box
    }

    /// <summary>A click near a checklist box ticks or unticks it. True if it did.</summary>
    private static bool TryTickAt(RichTextBox box, Point at)
    {
        var pos = box.GetPositionFromPoint(at, snapToText: false);
        if (pos?.Paragraph is not { } p || !IsTask(p)) return false;
        if (new TextRange(p.ContentStart, pos).Text.Length > 1) return false; // not on the box
        SetTicked(box, p, !IsDone(p));
        return true;
    }

    private static void SetTicked(RichTextBox box, Paragraph p, bool done)
    {
        box.BeginChange();
        var boxChar = new TextRange(p.ContentStart, AfterChars(p, 1));
        boxChar.Text = done ? "☑" : "☐";
        boxChar.ApplyPropertyValue(TextElement.ForegroundProperty, done ? new SolidColorBrush(Color.FromRgb(0x1E, 0x8A, 0x3A)) : NoteInk);
        SetDoneLook(p, done);

        // Done items sink below the ones still to do; undone ones rise back above the done ones.
        if (done)
        {
            Block? after = null;
            for (var next = p.NextBlock as Paragraph; next != null && IsTask(next) && !IsDone(next); next = next.NextBlock as Paragraph)
                after = next;
            if (after != null) MoveLine(p, after, below: true);
        }
        else
        {
            Block? before = null;
            for (var prev = p.PreviousBlock as Paragraph; prev != null && IsDone(prev); prev = prev.PreviousBlock as Paragraph)
                before = prev;
            if (before != null) MoveLine(p, before, below: false);
        }
        box.EndChange();
    }

    /// <summary>Moves a line next to another. (Moving the Paragraph itself hangs WPF, so a copy goes in
    /// the new place and the original is removed.)</summary>
    private static void MoveLine(Paragraph p, Block next, bool below)
    {
        var copy = (Paragraph)System.Windows.Markup.XamlReader.Parse(System.Windows.Markup.XamlWriter.Save(p));
        var blocks = p.SiblingBlocks!;
        if (below) blocks.InsertAfter(next, copy); else blocks.InsertBefore(next, copy);
        blocks.Remove(p);
    }

    /// <summary>Crossed out and grey (done), or back to normal, for the text after the box.</summary>
    private static void SetDoneLook(Paragraph p, bool done)
    {
        var text = new TextRange(AfterChars(p, IsTask(p) ? 2 : 0), p.ContentEnd);
        text.ApplyPropertyValue(Inline.TextDecorationsProperty, done ? TextDecorations.Strikethrough : new TextDecorationCollection());
        text.ApplyPropertyValue(TextElement.ForegroundProperty, done ? new SolidColorBrush(DoneInk) : NoteInk);
    }

    /// <summary>Enter on a checklist line: a new item (or, on an empty item, end the checklist). True if handled.</summary>
    private static bool ChecklistEnter(RichTextBox box)
    {
        if (!box.Selection.IsEmpty || box.CaretPosition.Paragraph is not { } p || !IsTask(p)) return false;
        if (ParaText(p).Trim().Length <= 1) // just the box: end the list
        {
            new TextRange(p.ContentStart, p.ContentEnd).Text = "";
            return true;
        }
        box.BeginChange();
        var next = box.CaretPosition.InsertParagraphBreak().Paragraph;
        if (next != null)
        {
            // The new line starts as a fresh item, even when split from a done one.
            var all = new TextRange(next.ContentStart, next.ContentEnd);
            all.ApplyPropertyValue(Inline.TextDecorationsProperty, new TextDecorationCollection());
            all.ApplyPropertyValue(TextElement.ForegroundProperty, NoteInk);
            next.ContentStart.GetInsertionPosition(LogicalDirection.Forward).InsertTextInRun(BoxOpen);
            box.CaretPosition = AfterChars(next, BoxOpen.Length);
        }
        box.EndChange();
        return true;
    }

    // ===== Remind me about a note ===========================================

    private MenuItem RemindSubmenu(Note n, Button anchor)
    {
        var menu = new MenuItem { Header = "Remind me" };
        var now = DateTime.Now;
        var evening = now.Date.AddHours(18);
        int toMonday = ((int)DayOfWeek.Monday - (int)now.DayOfWeek + 7) % 7;
        var nextMonday = now.Date.AddDays(toMonday == 0 ? 7 : toMonday).AddHours(9);
        var options = new List<(string, DateTime)>
        {
            ("In 1 hour", now.AddHours(1)),
            now < evening.AddMinutes(-30) ? ("This evening (6 PM)", evening) : ("Tomorrow evening (6 PM)", evening.AddDays(1)),
            ("Tomorrow morning (9 AM)", now.Date.AddDays(1).AddHours(9)),
            ("Next Monday (9 AM)", nextMonday),
        };
        foreach (var (label, due) in options)
        {
            var at = due;
            var item = new MenuItem { Header = label };
            item.Click += (_, _) =>
            {
                string first = n.Text.Split('\n').Select(l => l.Trim().TrimStart('☐', '☑').Trim()).FirstOrDefault(l => l.Length > 0) ?? "";
                _reminders.Add("📝 " + (first.Length == 0 ? "Check your note" : Shorten(first, 60)), at);
                Flash(anchor, "", $"Reminder set: {ReminderService.When(at)}"); // check mark
            };
            menu.Items.Add(item);
        }
        return menu;
    }
}
