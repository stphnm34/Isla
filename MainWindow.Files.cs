using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Isla.Services;

namespace Isla;

/// <summary>Apps page › Files: important files the user pinned, plus their recent files to pin from.</summary>
public partial class MainWindow
{
    private bool _filesView;
    private bool _dialogOpen;

    private List<FavoriteApp> ImportantFiles => _settings.ImportantFiles;

    private bool IsImportant(string path) =>
        ImportantFiles.Any(f => string.Equals(f.Target, path, StringComparison.OrdinalIgnoreCase));

    // ===== Tabs (Apps | Files) ============================================

    private void AppsTab_Click(object sender, RoutedEventArgs e) => ShowFavorites();
    private void FilesTab_Click(object sender, RoutedEventArgs e) => ShowFiles();

    /// <summary>Highlights the open tab; the tabs hide while picking apps to add.</summary>
    private void MarkAppsTabs()
    {
        AppsTabs.Visibility = Vis(!_picking);
        RecentTabButton.Background = _recentView ? AccentBrush : Brushes.Transparent;
        AppsTabButton.Background = !_recentView && !_filesView ? AccentBrush : Brushes.Transparent;
        FilesTabButton.Background = !_recentView && _filesView ? AccentBrush : Brushes.Transparent;
    }

    // ===== Page ===========================================================

    private void ShowFiles()
    {
        _filesView = true;
        _recentView = false;
        _picking = false;
        RecentView.Visibility = Visibility.Collapsed;
        FavView.Visibility = Visibility.Collapsed;
        PickerView.Visibility = Visibility.Collapsed;
        FilesView.Visibility = Visibility.Visible;
        NavTitle.Text = "Apps & files";
        NavActions.Children.Clear();
        AddNavAction("+ Add", (_, _) => AddFilesFromDialog()).ToolTip = "Choose files to keep here";
        MarkAppsTabs();
        BuildImportant();
        BuildRecent();
    }

    private void BuildImportant()
    {
        ImportantList.Children.Clear();
        ImportantEmpty.Visibility = Vis(ImportantFiles.Count == 0);
        foreach (var file in ImportantFiles.ToList())
            ImportantList.Children.Add(FileRow(file, important: true));
        LoadPendingIcons();
    }

    private async void BuildRecent()
    {
        RecentList.Children.Clear();
        RecentList.Children.Add(DimText("Loading recent files…"));
        var recent = await RecentFiles.GetAsync(12);
        if (!_filesView) return;
        RecentList.Children.Clear();
        var shown = recent.Where(f => !IsImportant(f.Target)).Take(8).ToList();
        if (shown.Count == 0) RecentList.Children.Add(DimText("No recent files."));
        foreach (var file in shown)
            RecentList.Children.Add(FileRow(file, important: false));
        LoadPendingIcons();
    }

    private TextBlock DimText(string text) => new()
    {
        Text = text, FontSize = 12, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(6, 4, 0, 8),
    };

    /// <summary>Icon, name and folder; click opens it, ☆/★ pins or unpins it, right-click for more.</summary>
    private Button FileRow(FavoriteApp file, bool important)
    {
        string path = file.Target;
        bool exists = File.Exists(path) || Directory.Exists(path);

        var grid = new Grid { Margin = new Thickness(10, 0, 4, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(IconSlot(path, 24, new Thickness(0)));

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(new TextBlock
        {
            Text = Path.GetFileName(path.TrimEnd('\\')) is { Length: > 0 } n ? n : file.Name,
            FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis,
        });
        text.Children.Add(new TextBlock
        {
            Text = exists ? Path.GetDirectoryName(path) ?? "" : "Missing: moved or deleted",
            FontSize = 11, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        var star = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = important ? "" : "", // filled / outline star
            Foreground = important ? AccentBrush : (Brush)FindResource("Dim"),
            FontSize = 14, Width = 32, Height = 32,
            ToolTip = important ? "Remove from important" : "Mark as important",
        };
        star.Click += (_, e) =>
        {
            e.Handled = true; // not a click on the row (which opens the file)
            if (important) UnpinFile(path); else PinFiles(new[] { path });
        };
        Grid.SetColumn(star, 2);
        grid.Children.Add(star);

        var row = new Button
        {
            Style = (Style)FindResource("Tile"), Height = 46, Margin = new Thickness(0, 0, 0, 4), Content = grid,
            Opacity = exists ? 1 : 0.5, ToolTip = path,
        };
        row.Click += (_, _) =>
        {
            if (!exists) return;
            Shell.Open(path);
            if (!_pinned) SetExpanded(false); // get out of the way of the file
        };

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Open", () => Shell.Open(path), exists));
        menu.Items.Add(MenuItem("Show in folder", () => ShowInFolder(path), exists));
        menu.Items.Add(MenuItem("Copy path", () => { try { Clipboard.SetText(path); } catch { } }, true));
        if (important)
        {
            int i = ImportantFiles.FindIndex(f => f.Target == path);
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Move up", () => MoveFile(path, -1), i > 0));
            menu.Items.Add(MenuItem("Move down", () => MoveFile(path, +1), i < ImportantFiles.Count - 1));
            menu.Items.Add(MenuItem("Remove from important", () => UnpinFile(path), true));
        }
        else
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Mark as important", () => PinFiles(new[] { path }), true));
        }
        row.ContextMenu = menu;
        return row;
    }

    private static void ShowInFolder(string path)
    {
        try { System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{path}\""); } catch { }
    }

    private void PinFiles(IEnumerable<string> paths)
    {
        foreach (var p in paths)
            if (!IsImportant(p)) ImportantFiles.Add(Launcher.FromPath(p));
        SaveFiles();
    }

    private void UnpinFile(string path)
    {
        ImportantFiles.RemoveAll(f => string.Equals(f.Target, path, StringComparison.OrdinalIgnoreCase));
        SaveFiles();
    }

    private void MoveFile(string path, int by)
    {
        int i = ImportantFiles.FindIndex(f => f.Target == path), j = i + by;
        if (i < 0 || j < 0 || j >= ImportantFiles.Count) return;
        (ImportantFiles[i], ImportantFiles[j]) = (ImportantFiles[j], ImportantFiles[i]);
        SaveFiles();
    }

    private void SaveFiles()
    {
        _settings.Save();
        UpdateAppsTile();
        if (_expanded && _page == Page.Apps && _filesView) { BuildImportant(); BuildRecent(); }
        if (_expanded && _page == Page.Apps && _recentView) BuildRecentView();
    }

    private void AddFilesFromDialog()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Title = "Add important files", Multiselect = true };
        _dialogOpen = true; // the island stays open while the dialog is up
        _collapseTimer.Stop();
        bool? ok;
        try { ok = dialog.ShowDialog(this); }
        finally { _dialogOpen = false; }
        if (ok == true) PinFiles(dialog.FileNames);
        if (!_pinned && !Island.IsMouseOver && !_settings.CloseOnClickOutside) _collapseTimer.Start();
    }
}
