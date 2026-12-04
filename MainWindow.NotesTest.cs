#if DEBUG
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Isla.Services;

namespace Isla;

/// <summary>Debug builds only: `Isla.exe --notestest DIR` checks checklists and formatting on a scratch
/// note (never the real notes), writes results.txt and a picture of the note, then quits.</summary>
public partial class MainWindow
{
    internal async Task NotesTestAsync(string dir)
    {
        try { await NotesTestCoreAsync(dir); }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir, "results.txt"), "CRASH  " + ex); }
        Application.Current.Shutdown();
    }

    private async Task NotesTestCoreAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(500);
        var log = new List<string>();
        File.Delete(Path.Combine(dir, "progress.txt"));
        void Check(string name, bool ok, string detail = "")
        {
            log.Add($"{(ok ? "PASS" : "FAIL")}  {name}{(detail.Length > 0 ? "  [" + detail + "]" : "")}");
            File.AppendAllText(Path.Combine(dir, "progress.txt"), log[^1] + Environment.NewLine);
        }
        File.AppendAllText(Path.Combine(dir, "progress.txt"), "start" + Environment.NewLine);

        var n = new Note { Text = "Groceries\nmilk\nbread\neggs" };
        var box = new RichTextBox { Width = 220, FontSize = 13, Foreground = NoteInk, Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
        var tight = new Style(typeof(Paragraph));
        tight.Setters.Add(new Setter(Block.MarginProperty, new Thickness(0)));
        box.Resources.Add(typeof(Paragraph), tight);
        LoadNoteDocument(box, n);
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xE6, 0x80)), Padding = new Thickness(12), Child = box, Width = 250 };
        host.Measure(new Size(250, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();

        string Lines() => string.Join(" | ", AllParagraphs(box.Document.Blocks).Select(ParaText));

        // Make lines 2-4 a checklist.
        var paras = AllParagraphs(box.Document.Blocks).ToList();
        box.Selection.Select(paras[1].ContentStart, paras[3].ContentEnd);
        ToggleChecklist(box);
        Check("checklist added", Lines() == "Groceries | ☐ milk | ☐ bread | ☐ eggs", Lines());

        // Tick "milk": it should sink below the unticked items.
        SetTicked(box, AllParagraphs(box.Document.Blocks).First(p => ParaText(p).Contains("milk")), true);
        Check("tick moves down", Lines() == "Groceries | ☐ bread | ☐ eggs | ☑ milk", Lines());

        // Tick "bread": goes just above milk (below eggs).
        SetTicked(box, AllParagraphs(box.Document.Blocks).First(p => ParaText(p).Contains("bread")), true);
        Check("second tick", Lines() == "Groceries | ☐ eggs | ☑ bread | ☑ milk", Lines());

        // Untick "milk": rises back above the done ones.
        SetTicked(box, AllParagraphs(box.Document.Blocks).First(p => ParaText(p).Contains("milk")), false);
        Check("untick moves up", Lines() == "Groceries | ☐ eggs | ☐ milk | ☑ bread", Lines());

        // Enter at the end of "eggs" starts a new item.
        var eggs = AllParagraphs(box.Document.Blocks).First(p => ParaText(p).Contains("eggs"));
        box.CaretPosition = eggs.ContentEnd;
        ChecklistEnter(box);
        box.CaretPosition.InsertTextInRun("butter");
        Check("enter continues", Lines() == "Groceries | ☐ eggs | ☐ butter | ☐ milk | ☑ bread", Lines());

        // Saved with the crossed-out line, and loads back the same.
        var (text, rich) = SaveNoteDocument(box);
        Check("ticked saves as formatted", rich != null);
        var n2 = new Note { Text = text, Rich = rich };
        var box2 = new RichTextBox();
        LoadNoteDocument(box2, n2);
        var reloaded = string.Join(" | ", AllParagraphs(box2.Document.Blocks).Select(ParaText));
        Check("reload keeps lines", reloaded == Lines(), reloaded);
        var bread = AllParagraphs(box2.Document.Blocks).First(p => ParaText(p).Contains("bread"));
        var deco = new TextRange(AfterChars(bread, 2), bread.ContentEnd).GetPropertyValue(Inline.TextDecorationsProperty);
        Check("reload keeps strikethrough", deco is TextDecorationCollection dc && dc.Any(d => d.Location == TextDecorationLocation.Strikethrough));

        // Strikethrough on a word, then off again.
        var title = AllParagraphs(box.Document.Blocks).First();
        box.Selection.Select(title.ContentStart, title.ContentEnd);
        ToggleStrikethrough(box);
        bool struck = box.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection s1 && s1.Count > 0;
        ToggleStrikethrough(box);
        bool cleared = box.Selection.GetPropertyValue(Inline.TextDecorationsProperty) is TextDecorationCollection s2 && s2.Count == 0;
        Check("strikethrough toggles", struck && cleared);

        // Bullets save (a plain note with a list).
        var n3 = new Note { Text = "one\ntwo" };
        var box3 = new RichTextBox();
        LoadNoteDocument(box3, n3);
        box3.Selection.Select(box3.Document.ContentStart, box3.Document.ContentEnd);
        ToggleBullets(box3);
        var (_, rich3) = SaveNoteDocument(box3);
        var box4 = new RichTextBox();
        LoadNoteDocument(box4, new Note { Text = "one\ntwo", Rich = rich3 });
        Check("bullets saved and reloaded", rich3 != null && box4.Document.Blocks.OfType<List>().Any());

        // Checklist off again.
        box.Selection.Select(AllParagraphs(box.Document.Blocks).ElementAt(1).ContentStart, AllParagraphs(box.Document.Blocks).Last().ContentEnd);
        var copy = Lines();
        ToggleChecklist(box);
        Check("checklist removed", Lines() == "Groceries | eggs | butter | milk | bread", Lines());
        // ...and back, for the picture.
        box.Selection.Select(AllParagraphs(box.Document.Blocks).ElementAt(1).ContentStart, AllParagraphs(box.Document.Blocks).Last().ContentEnd);
        ToggleChecklist(box);
        SetTicked(box, AllParagraphs(box.Document.Blocks).First(p => ParaText(p).Contains("bread")), true);
        box.Selection.Select(box.Document.ContentEnd, box.Document.ContentEnd);

        host.Measure(new Size(250, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout();
        var bmp = new RenderTargetBitmap((int)(host.ActualWidth * 2), (int)(host.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var f = File.Create(Path.Combine(dir, "checklist.png"))) enc.Save(f);

        // Sticky Notes codes become formatting.
        var sticky = new Note { Text = "\\b WALL RACK A\\b0  - shelf\n\\l - one\n- two\n\\l0 end \\i x\\i0  C:\\\\Users" };
        Check("sticky codes found", HasStickyCodes(sticky.Text) && !HasStickyCodes("C:\\Users\\me\\temp"));
        ApplyStickyCodes(sticky, edit: false);
        Check("sticky text clean", sticky.Text == "WALL RACK A - shelf\n- one\n- two\nend x C:\\Users", sticky.Text.Replace("\n", " | "));
        var box5 = new RichTextBox();
        LoadNoteDocument(box5, sticky);
        var all5 = new TextRange(box5.Document.ContentStart, box5.Document.ContentEnd);
        var boldRun = AllParagraphs(box5.Document.Blocks).First().Inlines.OfType<Run>().FirstOrDefault(r => r.Text.Contains("WALL"));
        var shelfRun = AllParagraphs(box5.Document.Blocks).First().Inlines.OfType<Run>().FirstOrDefault(r => r.Text.Contains("shelf"));
        Check("sticky bold kept", sticky.Rich != null && boldRun?.FontWeight == FontWeights.Bold && shelfRun?.FontWeight != FontWeights.Bold,
            $"{boldRun?.FontWeight} / {shelfRun?.FontWeight}");

        // What the importer makes of a note from the new Sticky Notes (OneNote): codes at each style change.
        var fresh = new Note { Text = "\\b Shopping list\\b0 \n• milk\n• \\i brea\\i0 d and \\ul \"butter\"\\ulnone \n\\strike path\\strike0  C:\\\\Users\\\\x \\{y\\}" };
        ApplyStickyCodes(fresh, edit: false);
        Check("new sticky text clean", fresh.Text == "Shopping list\n• milk\n• bread and \"butter\"\npath C:\\Users\\x {y}", fresh.Text.Replace("\n", " | "));
        var box6 = new RichTextBox();
        LoadNoteDocument(box6, fresh);
        var runs6 = AllParagraphs(box6.Document.Blocks).SelectMany(p => p.Inlines.OfType<Run>()).ToList();
        Run? Find(string s) => runs6.FirstOrDefault(r => r.Text.Contains(s));
        bool Has(Run? r, TextDecorationLocation loc) => r?.TextDecorations?.Any(d => d.Location == loc) == true;
        Check("new sticky formatting kept",
            Find("Shopping")?.FontWeight == FontWeights.Bold && Find("milk")?.FontWeight != FontWeights.Bold
            && Find("brea")?.FontStyle == FontStyles.Italic && Has(Find("butter"), TextDecorationLocation.Underline)
            && Has(Find("path"), TextDecorationLocation.Strikethrough) && !Has(Find("Users"), TextDecorationLocation.Strikethrough),
            string.Join(" / ", runs6.Select(r => $"{r.Text}:{r.FontWeight},{r.FontStyle},{r.TextDecorations?.Count}")));

        File.WriteAllLines(Path.Combine(dir, "results.txt"), log);
    }
}
#endif
