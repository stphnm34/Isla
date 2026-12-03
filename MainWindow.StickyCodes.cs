using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using Isla.Services;

namespace Isla;

/// <summary>Windows Sticky Notes keeps its formatting as codes in the text ("\b bold\b0", "\i", "\ul",
/// "\strike", "\l" for lists). These turn them into real formatting.</summary>
public partial class MainWindow
{
    /// <summary>A code: a control word with an optional number and one space after it, or an escaped character.</summary>
    private static readonly Regex StickyCode = new(@"\\(?:([a-zA-Z]+)(-?\d+)? ?|([\\{}]))");

    private static readonly HashSet<string> StickyWords = new() { "b", "i", "ul", "ulnone", "strike", "l" };

    /// <summary>True when the text holds Sticky Notes codes (only words it is known to use, so a
    /// path like C:\Users is left alone).</summary>
    private static bool HasStickyCodes(string text) =>
        StickyCode.Matches(text).Any(m => m.Groups[3].Success || StickyWords.Contains(m.Groups[1].Value));

    /// <summary>Fixes notes imported by older versions, where the codes show as text.</summary>
    private void RepairStickyNotes()
    {
        foreach (var n in _notes.Notes.Concat(_notes.Deleted).Where(n => n.StickyId != null && HasStickyCodes(n.Text)).ToList())
            ApplyStickyCodes(n, edit: true);
    }

    /// <summary>Turns the codes in a note into formatting. edit: save through the notes service.</summary>
    private void ApplyStickyCodes(Note n, bool edit)
    {
        var box = new RichTextBox { Foreground = NoteInk };
        LoadNoteDocument(box, n);
        bool bold = false, italic = false, underline = false, strike = false;

        foreach (var run in Runs(box.Document.Blocks).ToList())
        {
            var parent = run.Parent switch { Paragraph p => p.Inlines, Span s => s.Inlines, _ => null };
            if (parent == null) continue;
            string text = run.Text;
            var matches = StickyCode.Matches(text);
            if (matches.Count == 0 && !(bold || italic || underline || strike)) continue;

            var parts = new List<Run>();
            void Add(string s)
            {
                if (s.Length == 0) return;
                var r = new Run(s);
                // Keep what the run had (colours, highlight), then add the coded formatting.
                if (run.ReadLocalValue(TextElement.ForegroundProperty) != DependencyProperty.UnsetValue) r.Foreground = run.Foreground;
                if (run.ReadLocalValue(TextElement.BackgroundProperty) != DependencyProperty.UnsetValue) r.Background = run.Background;
                r.FontWeight = bold ? FontWeights.Bold : run.FontWeight;
                r.FontStyle = italic ? FontStyles.Italic : run.FontStyle;
                var deco = new TextDecorationCollection(run.TextDecorations ?? new TextDecorationCollection());
                if (underline) deco.Add(TextDecorations.Underline);
                if (strike) deco.Add(TextDecorations.Strikethrough);
                if (deco.Count > 0) r.TextDecorations = deco;
                parts.Add(r);
            }

            int at = 0;
            foreach (Match m in matches)
            {
                Add(text[at..m.Index]);
                at = m.Index + m.Length;
                if (m.Groups[3].Success) { Add(m.Groups[3].Value); continue; } // \\ \{ \}
                bool on = m.Groups[2].Value != "0";
                switch (m.Groups[1].Value)
                {
                    case "b": bold = on; break;
                    case "i": italic = on; break;
                    case "ul": underline = on; break;
                    case "ulnone": underline = false; break;
                    case "strike": strike = on; break;
                    default: break; // \l (list) and anything else: just drop the code
                }
            }
            Add(text[at..]);

            foreach (var r in parts) parent.InsertBefore(run, r);
            parent.Remove(run);
        }

        var (newText, rich) = SaveNoteDocument(box);
        if (edit) _notes.Edit(n, newText, rich);
        else { n.Text = newText; n.Rich = rich; }
    }

    /// <summary>Every Run in the blocks, in reading order.</summary>
    private static IEnumerable<Run> Runs(IEnumerable<Block> blocks)
    {
        foreach (var block in blocks)
            switch (block)
            {
                case Paragraph p: foreach (var r in Runs(p.Inlines)) yield return r; break;
                case List l: foreach (var item in l.ListItems) foreach (var r in Runs(item.Blocks)) yield return r; break;
                case Section s: foreach (var r in Runs(s.Blocks)) yield return r; break;
            }
    }

    private static IEnumerable<Run> Runs(IEnumerable<Inline> inlines)
    {
        foreach (var inline in inlines)
            if (inline is Run r) yield return r;
            else if (inline is Span s) foreach (var x in Runs(s.Inlines)) yield return x;
    }
}
