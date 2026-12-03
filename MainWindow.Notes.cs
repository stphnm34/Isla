using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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
        _showingDeleted = false;
        NotesSearch.Text = "";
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
                .Select(b => b.Tag as RichTextBox).FirstOrDefault(t => t?.Tag == note);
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
        int visible = cards.Count(c => c.Visibility == Visibility.Visible); // (search hides some)
        int rows = Math.Max(1, (visible + cols - 1) / cols);
        double? cardHeight = _settings.NotesHeight is { } pageHeight
            && Math.Floor(pageHeight / rows) - 8 is var fill && fill >= MinNoteHeight ? fill : null;

        foreach (var card in cards)
        {
            var box = card.Tag as RichTextBox;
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

        Reflow(ApplyNotesSize); // notes glide into new columns/rows as the page widens
        Resize(instant: true);
    }

    private void NotesGrip_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        _settings.Save();
        EndResizeDrag();
    }

    // ===== Reordering by dragging ==========================================
    // The list itself captures the mouse (a card can't: it's moved around in the list while dragging,
    // which would drop its capture). Cards slide into place as the dragged one passes over them.

    private Border? _dragCard;
    private Note? _dragNote;
    private Point _dragStart;
    private bool _dragMoved, _dragHooked;

    private void StartNoteDrag(Border card, Note n, MouseButtonEventArgs e)
    {
        if (!_dragHooked)
        {
            _dragHooked = true;
            NotesList.MouseMove += (_, me) => DragNoteTo(me.GetPosition(NotesList));
            NotesList.MouseLeftButtonUp += (_, _) => NotesList.ReleaseMouseCapture();
            NotesList.LostMouseCapture += (_, _) => EndNoteDrag();
        }
        _dragCard = card;
        _dragNote = n;
        _dragStart = e.GetPosition(NotesList);
        _dragGrab = _dragStart - VisualPosition(card); // where on the card it was picked up
        _dragMoved = false;
        _resizingNotes = true; // don't close the island mid-drag
        _collapseTimer.Stop();
        NotesList.CaptureMouse();
    }

    private void DragNoteTo(Point pos)
    {
        if (_dragCard == null || _dragNote == null || !NotesList.IsMouseCaptured) return;
        if (!_dragMoved)
        {
            if ((pos - _dragStart).Length < 5) return; // a click, not a drag (yet)
            _dragMoved = true;
            Lift(_dragCard, true);
        }

        // Over another note's spot (where it sits in the layout, not where it's sliding): take that spot.
        foreach (var other in NotesList.Children.OfType<Border>())
        {
            if (other == _dragCard || other.Visibility != Visibility.Visible) continue;
            // Pinned notes reorder among themselves, the others below them.
            if (((other.Tag as RichTextBox)?.Tag as Note)?.Pinned != _dragNote.Pinned) continue;
            if (!new Rect((Point)VisualTreeHelper.GetOffset(other), other.RenderSize).Contains(pos)) continue;

            int to = NotesList.Children.IndexOf(other);
            var card = _dragCard;
            Reflow(() =>
            {
                NotesList.Children.Remove(card);
                NotesList.Children.Insert(to, card);
                _notes.Move(_dragNote, to, redraw: false);
            }, except: card);
            break;
        }

        // The dragged note sticks to the cursor, wherever its spot in the list now is.
        var move = CardTransforms(_dragCard).Move;
        var slot = VisualTreeHelper.GetOffset(_dragCard);
        move.BeginAnimation(TranslateTransform.XProperty, null);
        move.BeginAnimation(TranslateTransform.YProperty, null);
        move.X = pos.X - _dragGrab.X - slot.X;
        move.Y = pos.Y - _dragGrab.Y - slot.Y;
    }

    private Vector _dragGrab;

    /// <summary>
    /// Makes a layout change (reorder, resize) and lets the notes glide from where they were drawn to their
    /// new spots, like a sortable grid on a website. <paramref name="except"/> stays put (it follows the mouse).
    /// </summary>
    private void Reflow(Action change, Border? except = null)
    {
        var cards = NotesList.Children.OfType<Border>().ToList();
        var before = cards.ToDictionary(c => c, VisualPosition);
        change();
        NotesList.UpdateLayout();
        foreach (var c in NotesList.Children.OfType<Border>())
            if (c != except && before.TryGetValue(c, out var was)) SlideFrom(c, was);
    }

    private static (ScaleTransform Scale, TranslateTransform Move) CardTransforms(Border card)
    {
        var g = (TransformGroup)card.RenderTransform;
        return ((ScaleTransform)g.Children[0], (TranslateTransform)g.Children[1]);
    }

    /// <summary>Where a card is drawn now: its layout spot plus any slide still in progress.</summary>
    private static Point VisualPosition(Border card)
    {
        var offset = VisualTreeHelper.GetOffset(card);
        var move = CardTransforms(card).Move;
        return new Point(offset.X + move.X, offset.Y + move.Y);
    }

    /// <summary>The card has a new layout spot: start it where it was drawn and glide it there.</summary>
    private static void SlideFrom(Border card, Point was)
    {
        var now = VisualTreeHelper.GetOffset(card);
        var move = CardTransforms(card).Move;
        double dx = was.X - now.X, dy = was.Y - now.Y;
        if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var time = TimeSpan.FromMilliseconds(260);
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0, time) { EasingFunction = ease });
        move.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0, time) { EasingFunction = ease });
    }

    /// <summary>Picks the card up (a little bigger, shadow, on top) or sets it back down.</summary>
    private static void Lift(Border card, bool up)
    {
        var scale = CardTransforms(card).Scale;
        var anim = new DoubleAnimation(up ? 1.05 : 1, TimeSpan.FromMilliseconds(up ? 150 : 220))
        {
            EasingFunction = up ? new CubicEase { EasingMode = EasingMode.EaseOut }
                                : new BackEase { Amplitude = 0.4, EasingMode = EasingMode.EaseOut },
        };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);

        Panel.SetZIndex(card, up ? 10 : 0);
        var shadow = card.Effect as System.Windows.Media.Effects.DropShadowEffect
                     ?? new System.Windows.Media.Effects.DropShadowEffect { Color = Colors.Black, ShadowDepth = 6, BlurRadius = 18, Opacity = 0 };
        card.Effect = shadow;
        shadow.BeginAnimation(System.Windows.Media.Effects.DropShadowEffect.OpacityProperty,
            new DoubleAnimation(up ? 0.45 : 0, TimeSpan.FromMilliseconds(up ? 150 : 220)));
    }

    private void EndNoteDrag()
    {
        if (_dragCard == null) return;
        if (_dragMoved)
        {
            Lift(_dragCard, false);
            SlideFrom(_dragCard, VisualPosition(_dragCard)); // glide from the cursor into its spot
        }
        bool moved = _dragMoved;
        _dragCard = null;
        _dragNote = null;
        EndResizeDrag();
        if (moved) UpdateNotesTile(); // the first note is the tile's preview
    }

    // ===== Keeping a selection while the island is closed =================
    // The cards are rebuilt every time the page opens, so a selection is remembered as character
    // positions in the note's text (these don't shift when formatting splits the text into pieces).

    private Note? _selectedNote;
    private int _selectionStart, _selectionEnd;

    private void RememberSelection(RichTextBox box, Note n)
    {
        if (n.LockStart != null) return; // a locked note keeps its own selection
        var sel = box.Selection;
        if (!sel.IsEmpty)
        {
            _selectedNote = n;
            _selectionStart = CharOffset(box, sel.Start);
            _selectionEnd = CharOffset(box, sel.End);
        }
        else if (_selectedNote == n && box.IsKeyboardFocusWithin)
            _selectedNote = null; // the user clicked away inside this note: the selection is really gone
    }

    /// <summary>Selects characters start..end; false if the text is now too short for them.</summary>
    private static bool SelectChars(RichTextBox box, int start, int end)
    {
        var from = PositionAtChar(box, start);
        var to = PositionAtChar(box, end);
        if (from == null || to == null) return false;
        box.Selection.Select(from, to);
        return true;
    }

    private static int CharOffset(RichTextBox box, TextPointer pos) =>
        new TextRange(box.Document.ContentStart, pos).Text.Length;

    private static TextPointer? PositionAtChar(RichTextBox box, int offset)
    {
        var start = box.Document.ContentStart;
        for (var p = start.GetInsertionPosition(LogicalDirection.Forward); p != null;
             p = p.GetNextInsertionPosition(LogicalDirection.Forward))
            if (new TextRange(start, p).Text.Length >= offset) return p;
        return null;
    }

    // ===== Locking a selection =============================================
    // Lock a note with text selected: clicks no longer move the selection, they copy it. The note
    // can't be edited while locked. The lock is saved with the note.

    private void ToggleLock(RichTextBox box, Note n, Button lockButton)
    {
        if (n.LockStart != null)
        {
            _notes.SetLock(n, null, null);
            ApplyLock(box, n, lockButton);
            return;
        }
        if (box.Selection.IsEmpty)
        {
            Flash(lockButton, "", "Select some text first, then lock it"); // warning glyph
            return;
        }
        _notes.SetLock(n, CharOffset(box, box.Selection.Start), CharOffset(box, box.Selection.End));
        ApplyLock(box, n, lockButton);
    }

    /// <summary>Shows a note locked (read-only, its saved selection) or unlocked.</summary>
    private void ApplyLock(RichTextBox box, Note n, Button lockButton)
    {
        bool locked = n.LockStart != null;
        if (locked && !SelectChars(box, n.LockStart!.Value, n.LockEnd!.Value))
        {
            _notes.SetLock(n, null, null); // the text no longer has those characters
            locked = false;
        }
        box.IsReadOnly = locked;
        box.Cursor = locked ? Cursors.Hand : null;
        lockButton.Content = locked ? "" : ""; // lock / unlock
        lockButton.Foreground = new SolidColorBrush(locked ? Color.FromRgb(0x1F, 0x5F, 0xD6) : Color.FromArgb(0x99, 0, 0, 0));
        lockButton.ToolTip = locked ? "Locked: click the note to copy the selected text · click here to unlock"
                                    : "Lock the selected text so clicks copy it instead of clearing it";
    }

    /// <summary>A click on a locked note: keep the selection and put it on the clipboard.</summary>
    private void CopyLocked(RichTextBox box, Note n, Button lockButton)
    {
        BeginTyping();
        box.Focus(); // so Ctrl+C works too
        SelectChars(box, n.LockStart!.Value, n.LockEnd!.Value);
        try { box.Copy(); } catch { return; } // clipboard busy
        Flash(lockButton, "", "Copied"); // check mark
    }

    /// <summary>Shows a glyph on a button for a moment, then puts its own back.</summary>
    private static void Flash(Button button, string glyph, string tip)
    {
        var (content, tooltip) = (button.Content, button.ToolTip);
        button.Content = glyph;
        button.ToolTip = tip;
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
        t.Tick += (_, _) => { t.Stop(); button.Content = content; button.ToolTip = tooltip; };
        t.Start();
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
                foreach (var n in found.Where(n => HasStickyCodes(n.Text))) ApplyStickyCodes(n, edit: false);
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
        reset.Tick += (_, _) => { reset.Stop(); button.Content = "⋯"; };
        reset.Start();
    }

    private void BuildNotes()
    {
        AddNotesActions();

        // Recently deleted replaces the notes (and their search) while it's open.
        NavTitle.Text = _showingDeleted ? "Recently deleted" : "Notes";
        DeletedView.Visibility = Vis(_showingDeleted);
        NotesSearchBar.Visibility = Vis(!_showingDeleted && _notes.Notes.Count > 1);
        NotesScroll.Visibility = Vis(!_showingDeleted);
        NotesGrip.Visibility = Vis(!_showingDeleted);
        NotesList.Children.Clear();
        if (_showingDeleted)
        {
            NotesEmpty.Visibility = Visibility.Collapsed;
            BuildDeleted();
            if (_expanded) Resize();
            return;
        }
        NotesEmpty.Visibility = Vis(_notes.Notes.Count == 0);

        foreach (var note in _notes.Notes)
        {
            var n = note;
            // Rich text, so Ctrl+B / Ctrl+I / Ctrl+U format the selected text (built into RichTextBox).
            var box = new RichTextBox
            {
                Tag = n,
                AcceptsReturn = true,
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
            // No gaps between paragraphs, like a plain text box.
            var tight = new Style(typeof(Paragraph));
            tight.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
            box.Resources.Add(typeof(Paragraph), tight);
            LoadNoteDocument(box, n);

            // Selected text stays highlighted (same blue) when the note isn't focused or the island closes,
            // so it can still be copied later (right-click › Copy, or click in and Ctrl+C).
            box.IsInactiveSelectionHighlightEnabled = true;
            box.Resources[SystemColors.InactiveSelectionHighlightBrushKey] = box.SelectionBrush;
            if (_selectedNote == n && n.LockStart == null && !SelectChars(box, _selectionStart, _selectionEnd))
                _selectedNote = null; // text changed since
            box.SelectionChanged += (_, _) => RememberSelection(box, n);

            var lockButton = SmallButton("", "");
            lockButton.Click += (_, _) => ToggleLock(box, n, lockButton);
            ApplyLock(box, n, lockButton);

            box.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (n.LockStart == null)
                {
                    if (TryTickAt(box, e.GetPosition(box))) { e.Handled = true; return; } // a checklist box
                    BeginTyping();
                    return;
                }
                e.Handled = true; // locked: the click mustn't move the selection
                CopyLocked(box, n, lockButton);
            };
            box.TextChanged += (_, _) =>
            {
                var (text, rich) = SaveNoteDocument(box);
                _notes.Edit(n, text, rich);
                UpdateNotesTile();
            };
            box.KeyDown += (_, e) => { if (e.Key == Key.Escape) EndTyping(collapse: false); };
            box.PreviewKeyDown += (_, e) =>
            {
                // Locked: only copying is allowed, so arrows/Shift can't change the selection.
                if (n.LockStart != null)
                {
                    bool copy = Keyboard.Modifiers == ModifierKeys.Control && e.Key is Key.C or Key.Insert;
                    if (!copy && e.Key != Key.Escape) e.Handled = true;
                    return;
                }
                // Ctrl+T strikethrough, Ctrl+L checklist, Enter continues a checklist.
                // (Ctrl+Shift+L bullets is built into the text box.)
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.T) { e.Handled = true; ToggleStrikethrough(box); return; }
                if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.L) { e.Handled = true; ToggleChecklist(box); return; }
                if (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Enter && ChecklistEnter(box)) { e.Handled = true; return; }
                // Ctrl+H: highlight the selection yellow, or take the highlight off if it's already yellow.
                if (e.Key != Key.H || Keyboard.Modifiers != ModifierKeys.Control || box.Selection.IsEmpty) return;
                e.Handled = true;
                bool on = box.Selection.GetPropertyValue(TextElement.BackgroundProperty) is SolidColorBrush cur
                          && cur.Color == HighlightColours[0].Color;
                Highlight(box, on ? null : HighlightColours[0].Color);
            };

            var delete = SmallButton("\uE74D", "Delete note"); // trash can
            delete.Click += (_, _) => DeleteNote(n);

            // Pin: keeps the note at the top. Stays visible on a pinned note.
            var pinButton = SmallButton(n.Pinned ? "\uE77A" : "\uE718", n.Pinned ? "Unpin" : "Pin to the top"); // unpin / pin
            if (n.Pinned) pinButton.Foreground = new SolidColorBrush(Color.FromRgb(0x1F, 0x5F, 0xD6));
            pinButton.Click += (_, _) => _notes.SetPinned(n, !n.Pinned);

            // "⋯": formatting, checklist, reminder, colours, order.
            var more = SmallButton("\uE712", "Format, checklist, remind me, colour"); // three dots
            var menu = new ContextMenu();
            menu.Items.Add(HighlightSubmenu(box));
            menu.Items.Add(TextColourSubmenu(box));
            menu.Items.Add(MenuItem("Strikethrough  (Ctrl+T)", () => { ToggleStrikethrough(box); box.Focus(); }, true));
            menu.Items.Add(MenuItem("Bulleted list  (Ctrl+Shift+L)", () => { ToggleBullets(box); box.Focus(); }, true));
            menu.Items.Add(MenuItem("Checklist  (Ctrl+L)", () => { BeginTyping(); box.Focus(); ToggleChecklist(box); }, true));
            menu.Items.Add(new Separator());
            menu.Items.Add(RemindSubmenu(n, more));
            menu.Items.Add(MenuItem("Copy as plain text", () =>
            {
                try { Clipboard.SetText(n.Text); Flash(more, "\uE73E", "Copied"); } catch { }
            }, true));
            menu.Items.Add(new Separator());
            var noteColour = new MenuItem { Header = "Change note colour" };
            noteColour.Click += (_, _) => _notes.CycleColor(n);
            menu.Items.Add(noteColour);
            menu.Items.Add(new Separator());
            var toFirst = new MenuItem { Header = "Move to first" };
            toFirst.Click += (_, _) => _notes.Move(n, 0, redraw: true); // (kept within its group by Move)
            var toLast = new MenuItem { Header = "Move to last" };
            toLast.Click += (_, _) => _notes.Move(n, _notes.Notes.Count - 1, redraw: true);
            menu.Items.Add(toFirst);
            menu.Items.Add(toLast);
            menu.Opened += (_, _) =>
            {
                // Within its group: pinned notes among the pinned, the others below them.
                var group = _notes.Notes.Where(o => o.Pinned == n.Pinned).ToList();
                toFirst.IsEnabled = group.IndexOf(n) > 0;
                toLast.IsEnabled = group.IndexOf(n) < group.Count - 1;
            };
            more.ContextMenu = menu;
            more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };

            var tools = new StackPanel
            {
                Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, -4, -6, 0),
            };
            tools.Children.Add(pinButton);
            tools.Children.Add(lockButton);
            tools.Children.Add(more);
            tools.Children.Add(delete);

            // Tools on top, text filling the rest (so a card dragged taller gives the text the room).
            var content = new Grid();
            content.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            content.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(box, 1);
            content.Children.Add(tools);
            content.Children.Add(box);

            // Drag handle (top-left): drag the note to another note's place to reorder.
            var handle = new Border
            {
                Background = Brushes.Transparent, Width = 26, Height = 22, Cursor = Cursors.SizeAll,
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(-6, -3, 0, 0), ToolTip = "Drag to reorder",
                Child = new TextBlock
                {
                    Text = "", // gripper
                    Style = (Style)FindResource("TileIcon"), FontSize = 12,
                    Foreground = new SolidColorBrush(Color.FromArgb(0x80, 0, 0, 0)),
                },
            };
            content.Children.Add(handle);

            var card = new Border
            {
                Margin = new Thickness(4),
                Padding = new Thickness(12, 8, 12, 10),
                CornerRadius = new CornerRadius(14),
                Background = (Brush)new BrushConverter().ConvertFromString(NotesService.Colors[n.Color % NotesService.Colors.Length])!,
                Child = content,
                Tag = box,
                // Scale (lift while dragged) + translate (slide to a new place): see the drag code.
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } },
            };
            if (n.Height is { } h)
            {
                card.Height = h;
                box.MaxHeight = double.PositiveInfinity;
            }

            // The buttons stay out of the way: invisible until the note is hovered or being typed in.
            // A locked note keeps its padlock showing, so it's clear why clicks copy instead of editing.
            void UpdateTools(bool animate)
            {
                bool show = card.IsMouseOver || box.IsKeyboardFocusWithin || menu.IsOpen;
                foreach (UIElement b in tools.Children.Cast<UIElement>().Append(handle))
                {
                    double to = show || (b == lockButton && n.LockStart != null) || (b == pinButton && n.Pinned) ? 1 : 0;
                    if (animate) Fade(b, to, 160, 0);
                    else { b.BeginAnimation(OpacityProperty, null); b.Opacity = to; }
                }
            }
            card.MouseEnter += (_, _) => UpdateTools(true);
            card.MouseLeave += (_, _) => UpdateTools(true);
            box.IsKeyboardFocusWithinChanged += (_, _) => UpdateTools(true);
            menu.Closed += (_, _) => UpdateTools(true);
            lockButton.Click += (_, _) => UpdateTools(false);
            handle.MouseLeftButtonDown += (_, e) => { e.Handled = true; StartNoteDrag(card, n, e); };
            UpdateTools(false);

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
        ApplyNotesSearch(); // hides non-matching notes and lays the cards out
    }

    private const double MinNoteWidth = 120, MinNoteHeight = 100, MaxNoteHeight = 900;

    /// <summary>Dragging a card's corner grip resizes that card; double-click puts it back to automatic.</summary>
    private static readonly Color NoteInkColor = Color.FromRgb(0x1E, 0x1E, 0x1E);

    /// <summary>Text colours, chosen to read well on every note colour.</summary>
    private static readonly (string Name, Color Color)[] TextColours =
    {
        ("Default", NoteInkColor),
        ("Red", Color.FromRgb(0xD7, 0x26, 0x1E)),
        ("Orange", Color.FromRgb(0xD9, 0x6A, 0x00)),
        ("Green", Color.FromRgb(0x1E, 0x8A, 0x3A)),
        ("Blue", Color.FromRgb(0x1F, 0x5F, 0xD6)),
        ("Purple", Color.FromRgb(0x8A, 0x2B, 0xC9)),
    };

    /// <summary>Highlighter colours: strong enough to show on every note colour.</summary>
    private static readonly (string Name, Color Color)[] HighlightColours =
    {
        ("Yellow", Color.FromRgb(0xFF, 0xF0, 0x1F)),
        ("Green", Color.FromRgb(0x6E, 0xE7, 0x6E)),
        ("Pink", Color.FromRgb(0xFF, 0x86, 0xC8)),
        ("Blue", Color.FromRgb(0x76, 0xC5, 0xFF)),
        ("Orange", Color.FromRgb(0xFF, 0xB0, 0x4A)),
    };

    /// <summary>Marks the selected text with a background colour that stays (null = remove the highlight).</summary>
    private static void Highlight(RichTextBox box, Color? color)
    {
        if (box.Selection.IsEmpty) return;
        Brush? brush = null;
        if (color is { } c) { brush = new SolidColorBrush(c); brush.Freeze(); }
        box.Selection.ApplyPropertyValue(TextElement.BackgroundProperty, brush);
    }

    private static MenuItem HighlightSubmenu(RichTextBox box)
    {
        var menu = new MenuItem { Header = "Highlight  (Ctrl+H)" };
        foreach (var (name, color) in HighlightColours)
        {
            var item = new MenuItem
            {
                Header = name,
                Icon = new System.Windows.Shapes.Rectangle { Width = 14, Height = 10, RadiusX = 2, RadiusY = 2, Fill = new SolidColorBrush(color) },
            };
            item.Click += (_, _) => { Highlight(box, color); box.Focus(); };
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var none = new MenuItem { Header = "Remove highlight" };
        none.Click += (_, _) => { Highlight(box, null); box.Focus(); };
        menu.Items.Add(none);
        return menu;
    }

    /// <summary>Menu of colours that recolours the box's selected text.</summary>
    private static MenuItem TextColourSubmenu(RichTextBox box)
    {
        var menu = new MenuItem { Header = "Text colour" };
        foreach (var (name, color) in TextColours)
        {
            var brush = new SolidColorBrush(color);
            brush.Freeze();
            var item = new MenuItem
            {
                Header = name,
                Icon = new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = brush },
            };
            // The selection stays put while the menu has focus, so it can be coloured from here.
            item.Click += (_, _) =>
            {
                if (box.Selection.IsEmpty) return;
                box.Selection.ApplyPropertyValue(TextElement.ForegroundProperty, brush);
                box.Focus();
            };
            menu.Items.Add(item);
        }
        return menu;
    }

    /// <summary>Fills the box: the saved formatted text, or the plain text for notes without formatting.</summary>
    private static void LoadNoteDocument(RichTextBox box, Note n)
    {
        var doc = new FlowDocument { PagePadding = new Thickness(0) };
        box.Document = doc;
        var all = new TextRange(doc.ContentStart, doc.ContentEnd);
        if (!string.IsNullOrEmpty(n.Rich))
        {
            try
            {
                using var ms = new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(n.Rich));
                all.Load(ms, DataFormats.Xaml);
                return;
            }
            catch { /* damaged: fall back to the plain text */ }
        }
        all.Text = n.Text;
    }

    /// <summary>The box's plain text (for previews and search) and its formatted text (null when nothing is formatted).</summary>
    private static (string Text, string? Rich) SaveNoteDocument(RichTextBox box)
    {
        var all = new TextRange(box.Document.ContentStart, box.Document.ContentEnd);
        string text = all.Text.Replace("\r\n", "\n").TrimEnd('\n');

        // Only keep the formatted copy when something is actually bold/italic/underlined.
        bool formatted = false;
        for (var p = box.Document.ContentStart; p != null && !formatted; p = p.GetNextContextPosition(LogicalDirection.Forward))
            if (p.Parent is Inline inline && (inline.FontWeight != FontWeights.Normal
                || inline.FontStyle != FontStyles.Normal || inline.TextDecorations?.Count > 0
                || inline.Foreground is SolidColorBrush b && b.Color != NoteInkColor
                || inline.Background is SolidColorBrush h && h.Color.A > 0))
                formatted = true;
        if (box.Document.Blocks.OfType<List>().Any()) formatted = true; // bullets
        if (!formatted) return (text, null);

        using var ms = new System.IO.MemoryStream();
        all.Save(ms, DataFormats.Xaml);
        return (text, System.Text.Encoding.UTF8.GetString(ms.ToArray()));
    }

    private void HookNoteGrip(Thumb grip, Border card, RichTextBox box, Note n)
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
            Reflow(() => { card.Width = n.Width.Value; card.Height = n.Height.Value; }, except: card);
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
            Reflow(LayoutNoteCards); // back to following the page; the others glide into place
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

    /// <summary>(Reset size lives in the header's ⋯ menu, which is built when opened: nothing to refresh.)</summary>
    private void RefreshNotesActions() { }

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
