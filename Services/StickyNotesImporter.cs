using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Isla.Services;

/// <summary>
/// Reads notes from the Windows Sticky Notes app: the classic app (plum.sqlite) and the new one
/// that comes with OneNote ("Sticky Notes (new)", notes.sdk_*.db). Works on copies, so the apps and
/// their data are never touched.
/// </summary>
public static class StickyNotesImporter
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    private static readonly string ClassicFolder = Path.Combine(
        LocalAppData, "Packages", "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "LocalState");

    private static readonly string NewFolder = Path.Combine(LocalAppData, "Microsoft", "OneNote", "16.0", "Memory");

    /// <summary>Each paragraph is stored as "\id=&lt;guid&gt; text".</summary>
    private static readonly Regex ParagraphId = new(@"^\\id=[0-9a-fA-F-]+ ?", RegexOptions.Multiline);

    private static string ClassicDb => Path.Combine(ClassicFolder, "plum.sqlite");

    /// <summary>The new app's databases (one per account; "notes.layoutsdk_*" holds no notes).</summary>
    private static IEnumerable<string> NewDbs =>
        Directory.Exists(NewFolder) ? Directory.EnumerateFiles(NewFolder, "notes.sdk_*.db") : Enumerable.Empty<string>();

    public static bool Available => File.Exists(ClassicDb) || NewDbs.Any();

    /// <summary>The live (not deleted, not empty) notes of both apps, newest first.
    /// Throws only if nothing could be read.</summary>
    public static List<Note> Read()
    {
        var notes = new List<Note>();
        Exception? error = null;
        int read = 0;

        foreach (var db in NewDbs.Prepend(ClassicDb).Where(File.Exists))
        {
            try
            {
                bool classic = db == ClassicDb;
                notes.AddRange(WithCopy(db, conn => classic ? ReadClassic(conn) : ReadNew(conn)));
                read++;
            }
            catch (Exception e) { error ??= e; }
        }

        if (read == 0 && error != null) throw error;
        return notes.GroupBy(n => n.StickyId).Select(g => g.First()) // same note in two accounts' files
            .OrderByDescending(n => n.Updated).ToList();
    }

    /// <summary>Opens a copy of the database (with its journal files, which hold recent changes).</summary>
    private static List<Note> WithCopy(string db, Func<SqliteConnection, List<Note>> read)
    {
        string temp = Path.Combine(Path.GetTempPath(), "Isla-sticky-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            string name = Path.GetFileName(db);
            foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
            {
                var src = db + suffix;
                if (File.Exists(src)) CopyShared(src, Path.Combine(temp, name + suffix));
            }

            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(temp, name),
                Pooling = false, // release the file so the copy can be deleted
            }.ToString();
            using var conn = new SqliteConnection(cs);
            conn.Open();
            return read(conn);
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { }
        }
    }

    // ===== Classic Sticky Notes (plum.sqlite) ===========================

    private static List<Note> ReadClassic(SqliteConnection db)
    {
        var notes = new List<Note>();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT * FROM Note";
        using var r = cmd.ExecuteReader();
        var cols = Enumerable.Range(0, r.FieldCount)
            .ToDictionary(r.GetName, i => i, StringComparer.OrdinalIgnoreCase);

        object? Get(string col) => cols.TryGetValue(col, out int i) && !r.IsDBNull(i) ? r.GetValue(i) : null;

        while (r.Read())
        {
            if (Get("DeletedAt") is long deleted && deleted != 0) continue;

            string text = ParagraphId.Replace((Get("Text") as string ?? "").Replace("\r\n", "\n"), "").Trim();
            if (text.Length == 0) continue;

            notes.Add(new Note
            {
                StickyId = Get("Id")?.ToString(),
                Text = text,
                Color = MapTheme(Get("Theme") as string),
                Updated = FromTicks(Get("UpdatedAt")) ?? FromTicks(Get("CreatedAt")) ?? DateTime.Now,
            });
        }
        return notes;
    }

    /// <summary>Sticky Notes stores times as UTC .NET ticks.</summary>
    private static DateTime? FromTicks(object? value)
    {
        if (value is not long ticks || ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return null;
        return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
    }

    // ===== New Sticky Notes, from OneNote (notes.sdk_*.db) ==============

    /// <summary>Each row of the notes table is one note as JSON: paragraphs with their text and
    /// bold/italic/underline/strikethrough ranges, its colour and times.</summary>
    private static List<Note> ReadNew(SqliteConnection db)
    {
        var notes = new List<Note>();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT value FROM notes";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(0)) continue;
            try
            {
                using var json = ParseJson(r.GetString(0));
                var note = FromNewNote(json.RootElement);
                if (note != null) notes.Add(note);
            }
            catch { /* one unreadable note mustn't stop the rest */ }
        }
        return notes;
    }

    /// <summary>The value is JSON, but some versions store it with every quote doubled ("" for ").</summary>
    private static JsonDocument ParseJson(string value)
    {
        try { return JsonDocument.Parse(value); }
        catch (JsonException) { return JsonDocument.Parse(value.Replace("\"\"", "\"")); }
    }

    private static Note? FromNewNote(JsonElement n)
    {
        if (Bool(n, "deleted")) return null;
        // Microsoft's own "Tips" cards that come with the app.
        if (n.TryGetProperty("metadata", out var meta) && Bool(meta, "isTeachingCard")) return null;

        var lines = new List<string>();
        if (n.TryGetProperty("document", out var doc) && doc.TryGetProperty("content", out var blocks)
            && blocks.ValueKind == JsonValueKind.Array)
            foreach (var block in blocks.EnumerateArray())
                lines.Add(Paragraph(block));

        string text = string.Join("\n", lines).Trim('\n', ' ');
        if (text.Length == 0) return null; // empty, or only a picture

        return new Note
        {
            StickyId = n.TryGetProperty("id", out var id) ? id.ToString() : null,
            Text = text,
            Color = MapTheme(n.TryGetProperty("color", out var c) ? c.ToString() : null),
            Updated = FromUnixMs(n, "documentModifiedAt") ?? FromUnixMs(n, "createdAt") ?? DateTime.Now,
        };
    }

    /// <summary>One paragraph as text with Sticky Notes codes (\b, \i, \ul, \strike) for its formatting,
    /// which the notes page turns into real formatting, as it does for the classic app.</summary>
    private static string Paragraph(JsonElement block)
    {
        if (!block.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object) return "";
        string text = content.TryGetProperty("text", out var t) ? t.GetString() ?? "" : "";

        // Which styles each character has (ranges may overlap or leave gaps).
        var flags = new Style[text.Length];
        if (content.TryGetProperty("inlineStyles", out var styles) && styles.ValueKind == JsonValueKind.Array)
            foreach (var s in styles.EnumerateArray())
            {
                var style = (Bool(s, "bold") ? Style.Bold : 0) | (Bool(s, "italic") ? Style.Italic : 0)
                    | (Bool(s, "underlined") ? Style.Underline : 0) | (Bool(s, "strikethrough") ? Style.Strike : 0);
                if (style == 0) continue;
                int start = Math.Clamp(Int(s, "offset"), 0, text.Length);
                int end = Math.Clamp(start + Int(s, "length"), start, text.Length);
                for (int i = start; i < end; i++) flags[i] |= style;
            }

        var sb = new StringBuilder();
        if (block.TryGetProperty("blockStyle", out var bs) && Bool(bs, "bullet")) sb.Append("• ");
        var on = Style.None;
        for (int i = 0; i <= text.Length; i++)
        {
            var want = i < text.Length ? flags[i] : Style.None; // everything off at the end of the line
            if (want != on)
            {
                Switch(sb, on, want, Style.Bold, "b", "b0");
                Switch(sb, on, want, Style.Italic, "i", "i0");
                Switch(sb, on, want, Style.Underline, "ul", "ulnone");
                Switch(sb, on, want, Style.Strike, "strike", "strike0");
                on = want;
            }
            if (i == text.Length) break;
            char ch = text[i];
            if (ch is '\\' or '{' or '}') sb.Append('\\'); // keep it as text, not a code
            sb.Append(ch);
        }
        return sb.ToString();
    }

    [Flags]
    private enum Style { None = 0, Bold = 1, Italic = 2, Underline = 4, Strike = 8 }

    /// <summary>Writes the code that turns one style on or off (a code takes one space after it).</summary>
    private static void Switch(StringBuilder sb, Style from, Style to, Style which, string onCode, string offCode)
    {
        bool was = from.HasFlag(which), now = to.HasFlag(which);
        if (was != now) sb.Append('\\').Append(now ? onCode : offCode).Append(' ');
    }

    private static bool Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.TryGetInt32(out int i) ? i : 0;

    /// <summary>The new app stores times as Unix milliseconds.</summary>
    private static DateTime? FromUnixMs(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || !v.TryGetInt64(out long ms) || ms <= 0) return null;
        try { return DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime; }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    // ===== Shared =======================================================

    /// <summary>Copies a file another process may have open for writing.</summary>
    private static void CopyShared(string src, string dst)
    {
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = File.Create(dst);
        input.CopyTo(output);
    }

    /// <summary>Sticky Notes theme or colour name to an index into NotesService.Colors.</summary>
    private static int MapTheme(string? theme) => theme?.ToLowerInvariant() switch
    {
        "green" => 1,
        "pink" => 2,
        "blue" => 3,
        "purple" => 4,
        _ => 0, // yellow, gray, charcoal
    };
}
