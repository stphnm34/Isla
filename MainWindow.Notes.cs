using System.Linq;
using System.Windows;
using System.Windows.Controls;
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

    private void BuildNotes()
    {
        NavActions.Children.Clear();
        AddNavAction("+ New", (_, _) => AddNote());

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

            var stack = new StackPanel();
            stack.Children.Add(tools);
            stack.Children.Add(box);

            NotesList.Children.Add(new Border
            {
                Width = 190,
                Margin = new Thickness(4),
                Padding = new Thickness(12, 8, 12, 10),
                CornerRadius = new CornerRadius(14),
                Background = (Brush)new BrushConverter().ConvertFromString(NotesService.Colors[n.Color % NotesService.Colors.Length])!,
                Child = stack,
                Tag = box,
            });
        }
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
