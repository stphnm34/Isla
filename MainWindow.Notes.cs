using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Isla.Services;

namespace Isla;

/// <summary>Sticky notes: tile and the notes page (coloured cards you type straight into).</summary>
public partial class MainWindow
{
    private static readonly Brush NoteInk = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E));

    private void UpdateNotesTile()
    {
        string preview = _notes.Preview;
        NotesTileText.Text = preview.Length > 0 ? preview
            : _notes.Notes.Count switch { 0 => "New note", 1 => "1 empty note", var n => $"{n} notes" };
    }

    private void OnNotesChanged()
    {
        UpdateNotesTile();
        if (_expanded && _page == Page.Notes) BuildNotes();
    }

    private void NotesTile_Click(object sender, RoutedEventArgs e)
    {
        ShowPage(Page.Notes);
        if (_notes.Notes.Count == 0) AddNote();
    }

    private void AddNote()
    {
        var note = _notes.Add(); // raises Changed → BuildNotes
        // Put the cursor in the new note once it's on screen.
        Dispatcher.InvokeAsync(() =>
        {
            var box = NotesList.Children.OfType<Border>()
                .Select(b => b.Tag as TextBox).FirstOrDefault(t => t?.Tag == note);
            if (box == null) return;
            BeginTyping();
            box.Focus();
        }, DispatcherPriority.Loaded);
    }

    // ===== Resizing (the grip in the page's bottom-right corner) ===========

    private const double NoteSlot = 198; // card width + margins at the standard size
    private const double MaxNotesWidth = 1100;
    private const double MinNotesHeight = 160;

    private double NotesWidth => _settings.NotesWidth ?? DefaultExpandedWidth;

    private bool _resizingNotes;
    private Point _gripStart;
    private Size _gripStartSize;

    /// <summary>Applies the saved size: scroll area height, card widths, and a window big enough to hold it.</summary>
    private void ApplyNotesSize()
    {
        if (_settings.NotesHeight is { } h)
        {
            NotesScroll.MaxHeight = double.PositiveInfinity;
            NotesScroll.Height = h;
        }
        else
        {
            NotesScroll.MaxHeight = 400;
            NotesScroll.Height = double.NaN;
        }

        // The window is a transparent canvas the island draws in; grow it so the card isn't clipped.
        double w = Math.Max(470, NotesWidth + 50);
        double hh = Math.Max(720, (_settings.NotesHeight ?? 400) + 170);
        bool widthChanged = Math.Abs(Width - w) > 0.5;
        Width = w;
        Height = hh;
        if (widthChanged && _loaded) PositionWindow(); // stay centred on the same spot

        LayoutNoteCards();
    }

    /// <summary>Spreads the cards across as many columns as fit, filling the width.</summary>
    private void LayoutNoteCards()
    {
        double avail = NotesListWidth;
        int cols = Math.Max(1, (int)(avail / NoteSlot));
        double cardWidth = Math.Floor(avail / cols) - 8;

        // Once the page has been stretched taller, the rows share its height, so the notes grow with it
        // (down to their normal size: with many notes the list scrolls as before).
        var cards = NotesList.Children.OfType<Border>().ToList();
        int rows = Math.Max(1, (cards.Count + cols - 1) / cols);
        double? cardHeight = _settings.NotesHeight is { } pageHeight
            && Math.Floor(pageHeight / rows) - 8 is var fill && fill >= MinNoteHeight ? fill : null;

        foreach (var card in cards)
        {
            var box = card.Tag as TextBox;
            var note = box?.Tag as Note;

            // A card dragged to its own size keeps it (but never wider than the page).
            card.Width = note?.Width is { } w ? Math.Min(w, avail - 8) : cardWidth;
            if (note?.Height != null || box == null) continue;
            card.Height = cardHeight ?? double.NaN;
            box.MaxHeight = cardHeight != null ? double.PositiveInfinity : 220;
        }
    }

    /// <summary>Width of the card list: the page minus its margins, plus the list's negative margin.</summary>
    private double NotesListWidth => NotesWidth - 24 + 8;

    private Point CursorOnScreen()
    {
        var p = PointToScreen(Mouse.GetPosition(this)); // physical pixels
        var toDip = PresentationSource.FromVisual(this)?.CompositionTarget.TransformFromDevice ?? Matrix.Identity;
        return toDip.Transform(p);
    }

    private void NotesGrip_DragStarted(object sender, DragStartedEventArgs e)
    {
        _resizingNotes = true;
        _collapseTimer.Stop();
        _gripStart = CursorOnScreen();
        _gripStartSize = new Size(NotesWidth, _settings.NotesHeight ?? NotesScroll.ActualHeight);
    }

    private void NotesGrip_DragDelta(object sender, DragDeltaEventArgs e)
    {
        var now = CursorOnScreen();
        var (left, right, _) = Edges(Native.FindMonitor(_settings.Screen));
        double maxW = Math.Max(DefaultExpandedWidth, Math.Min(MaxNotesWidth, right - left - 40));
        double maxH = Math.Max(MinNotesHeight, SystemParameters.WorkArea.Height - 170);

        // The card grows from its centre, so the right edge moves half as far as the width changes.
        _settings.NotesWidth = Math.Round(Math.Clamp(_gripStartSize.Width + 2 * (now.X - _gripStart.X), DefaultExpandedWidth, maxW));
        _settings.NotesHeight = Math.Round(Math.Clamp(_gripStartSize.Height + (now.Y - _gripStart.Y), MinNotesHeight, maxH));

        ApplyNotesSize();
        Resize(instant: true);
    }

    private void NotesGrip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _settings.Save();
        EndResizeDrag();
    }

    // ===== Import from Windows Sticky Notes ===============================

    private Button? _importButton;
    private bool _importing;

    /// <summary>Copies notes from the Windows Sticky Notes app (once, skipping ones already imported).</summary>
    private async void ImportStickyNotes()
    {
        if (_importing) return;
        _importing = true;
        if (_importButton != null) _importButton.Content = "Importing…";

        string status;
        try
        {
            if (!StickyNotesImporter.Available) status = "Sticky Notes not found";
            else
            {
                var found = await System.Threading.Tasks.Task.Run(StickyNotesImporter.Read);
                int added = _notes.Import(found); // raises Changed → BuildNotes (new button)
                status = added > 0 ? $"Imported {added}" : found.Count > 0 ? "Already imported" : "No notes found";
            }
        }
        catch
        {
            status = "Couldn't read Sticky Notes";
        }
        _importing = false;

        var button = _importButton;
        if (button == null) return;
        button.Content = status;
        var reset = new DispatcherTimer { Interval = System.TimeSpan.FromSeconds(3) };
        reset.Tick += (_, _) => { reset.Stop(); button.Content = "Import"; };
        reset.Start();
    }

    private void BuildNotes()
    {
        AddNotesActions();

        NotesList.Children.Clear();
        NotesEmpty.Visibility = Vis(_notes.Notes.Count == 0);

        foreach (var note in _notes.Notes)
        {
            var n = note;
            var box = new TextBox
            {
                Text = n.Text,
                Tag = n,
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = NoteInk,
                CaretBrush = NoteInk,
                SelectionBrush = new SolidColorBrush(Color.FromRgb(0x2F, 0x7B, 0xF6)),
                FontSize = 13,
                MinHeight = 64,
                MaxHeight = 220,
                Padding = new Thickness(0),
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            };
            box.PreviewMouseLeftButtonDown += (_, _) => BeginTyping();
            box.TextChanged += (_, _) => { _notes.Edit(n, box.Text); UpdateNotesTile(); };
            box.KeyDown += (_, e) => { if (e.Key == Key.Escape) EndTyping(collapse: false); };

            var colour = SmallButton("", "Change colour");
            colour.Click += (_, _) => _notes.CycleColor(n);
            var delete = SmallButton("", "Delete note");
            delete.Click += (_, _) => _notes.Delete(n);

            var tools = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, -4, -6, 0),
            };
            tools.Children.Add(colour);
            tools.Children.Add(delete);

            // Tools on top, text filling the rest (so a card dragged taller gives the text the room).
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(box, 1);
            content.Children.Add(tools);
            content.Children.Add(box);

            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(12, 8, 12, 10),
                CornerRadius = new CornerRadius(14),
                Background = (Brush)new BrushConverter().ConvertFromString(NotesService.Colors[n.Color % NotesService.Colors.Length])!,
                Child = content,
                Tag = box,
            };
            if (n.Height is { } h)
            {
                card.Height = h;
                box.MaxHeight = double.PositiveInfinity;
            }

            var grip = new Thumb
            {
                Style = (Style)FindResource("Grip"),
                Foreground = new SolidColorBrush(Color.FromArgb(0x59, 0, 0, 0)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -10, -8),
                ToolTip = "Drag to resize · double-click to reset",
            };
            Grid.SetRowSpan(grip, 2);
            content.Children.Add(grip);
            HookNoteGrip(grip, card, box, n);

            NotesList.Children.Add(card);
        }
        LayoutNoteCards();
    }

    private const double MinNoteWidth = 120, MinNoteHeight = 100, MaxNoteHeight = 900;

    /// <summary>Dragging a card's corner grip resizes that card; double-click puts it back to automatic.</summary>
    private void HookNoteGrip(Thumb grip, Border card, TextBox box, Note n)
    {
        Point start = default;
        Size startSize = default;

        grip.DragStarted += (_, _) =>
        {
            _resizingNotes = true;
            _collapseTimer.Stop();
            start = CursorOnScreen();
            startSize = new Size(card.ActualWidth, card.ActualHeight);
        };
        grip.DragDelta += (_, _) =>
        {
            var now = CursorOnScreen();
            double maxW = Math.Max(MinNoteWidth, NotesListWidth - 8);
            n.Width = Math.Round(Math.Clamp(startSize.Width + now.X - start.X, MinNoteWidth, maxW));
            n.Height = Math.Round(Math.Clamp(startSize.Height + now.Y - start.Y, MinNoteHeight, MaxNoteHeight));
            card.Width = n.Width.Value;
            card.Height = n.Height.Value;
            box.MaxHeight = double.PositiveInfinity;
            Resize(instant: true);
        };
        grip.DragCompleted += (_, _) =>
        {
            _notes.SetSize(n, n.Width, n.Height);
            EndResizeDrag();
        };
        grip.MouseDoubleClick += (_, e) =>
        {
            e.Handled = true;
            _notes.SetSize(n, null, null);
            LayoutNoteCards(); // back to following the page
            RefreshNotesActions();
            Resize();
        };
    }

    private bool NotesResized =>
        _settings.NotesWidth != null || _settings.NotesHeight != null || _notes.AnyResized;

    /// <summary>The page and every card back to the default size.</summary>
    private void ResetNotesSize()
    {
        _settings.NotesWidth = null;
        _settings.NotesHeight = null;
        _settings.Save();
        _notes.ResetSizes();
        ApplyNotesSize();
        BuildNotes(); // rebuilds the cards and drops the Reset button
        Resize();
    }

    /// <summary>Shows or hides the Reset button after a drag, without rebuilding the cards.</summary>
    private void RefreshNotesActions()
    {
        if (_expanded && _page == Page.Notes && NotesResized != NavActions.Children.Count > 2)
            AddNotesActions();
    }

    /// <summary>The Notes page's header buttons: + New, Import, and Reset size while anything is resized.</summary>
    private void AddNotesActions()
    {
        NavActions.Children.Clear();
        AddNavAction("+ New", (_, _) => AddNote());
        _importButton = AddNavAction("Import", (_, _) => ImportStickyNotes());
        _importButton.ToolTip = "Import notes from Windows Sticky Notes";
        if (NotesResized)
            AddNavAction("Reset size", (_, _) => ResetNotesSize()).ToolTip = "Put the page and every note back to the default size";
    }

    private void NotesGrip_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        ResetNotesSize();
    }

    private void EndResizeDrag()
    {
        RefreshNotesActions();
        _resizingNotes = false;
        if (!Island.IsMouseOver && !_pinned && !_typing) _collapseTimer.Start();
    }

    private Button SmallButton(string glyph, string tip) => new()
    {
        Style = (Style)FindResource("IconButton"),
        Content = glyph,
        FontSize = 11,
        Width = 24,
        Height = 24,
        Foreground = new SolidColorBrush(Color.FromArgb(0x99, 0, 0, 0)),
        ToolTip = tip,
    };
}
