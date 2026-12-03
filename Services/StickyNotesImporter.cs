using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Isla.Services;

/// <summary>
/// Reads notes from the Windows Sticky Notes app (its local plum.sqlite database).
/// Works on a copy, so the Sticky Notes app and its data are never touched.
/// </summary>
public static class StickyNotesImporter
{
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Packages", "Microsoft.MicrosoftStickyNotes_8wekyb3d8bbwe", "LocalState");

    /// <summary>Each paragraph is stored as "\id=&lt;guid&gt; text".</summary>
    private static readonly Regex ParagraphId = new(@"^\\id=[0-9a-fA-F-]+ ?", RegexOptions.Multiline);

    public static bool Available => File.Exists(Path.Combine(Folder, "plum.sqlite"));

    /// <summary>The live (not deleted, not empty) notes, newest first. Throws if the database can't be read.</summary>
    public static List<Note> Read()
    {
        string temp = Path.Combine(Path.GetTempPath(), "Isla-sticky-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            // The WAL file holds recent changes, so copy it (and the shm index) alongside the database.
            foreach (var name in new[] { "plum.sqlite", "plum.sqlite-wal", "plum.sqlite-shm" })
            {
                var src = Path.Combine(Folder, name);
                if (File.Exists(src)) CopyShared(src, Path.Combine(temp, name));
            }

            var cs = new SqliteConnectionStringBuilder
            {
                DataSource = Path.Combine(temp, "plum.sqlite"),
                Pooling = false, // release the file so the copy can be deleted
            }.ToString();

            var notes = new List<Note>();
            using var db = new SqliteConnection(cs);
            db.Open();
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
            return notes.OrderByDescending(n => n.Updated).ToList();
        }
        finally
        {
            try { Directory.Delete(temp, recursive: true); } catch { }
        }
    }

    /// <summary>Copies a file another process may have open for writing.</summary>
    private static void CopyShared(string src, string dst)
    {
        using var input = new FileStream(src, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var output = File.Create(dst);
        input.CopyTo(output);
    }

    /// <summary>Sticky Notes stores times as UTC .NET ticks.</summary>
    private static DateTime? FromTicks(object? value)
    {
        if (value is not long ticks || ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return null;
        return new DateTime(ticks, DateTimeKind.Utc).ToLocalTime();
    }

    /// <summary>Sticky Notes theme name to an index into NotesService.Colors.</summary>
    private static int MapTheme(string? theme) => theme?.ToLowerInvariant() switch
    {
        "green" => 1,
        "pink" => 2,
        "blue" => 3,
        "purple" => 4,
        _ => 0, // yellow, gray, charcoal
    };
}
