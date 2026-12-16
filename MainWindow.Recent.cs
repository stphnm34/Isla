using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Isla.Services;

namespace Isla;

/// <summary>Apps page › Recent (the page opens here): apps and files opened lately, newest first,
/// then everything pinned. The home tile's icons show the recent ones too, unless Settings says pinned.</summary>
public partial class MainWindow
{
    private const int RecentShown = 10;

    /// <summary>The Apps page is on its Recent view.</summary>
    private bool _recentView = true;
    private List<RecentItem> _recent = new();
    private DateTime _recentLoaded;
    private bool _recentLoading;

    private bool AppsTileShowsRecent => _settings.AppsTileShows != "pinned";

    /// <summary>Re-reads Windows' recent apps and files (at most every 15 s unless forced), then updates the tile.</summary>
    private async Task RefreshRecentAsync(bool force = false)
    {
        if (_recentLoading || (!force && DateTime.Now - _recentLoaded < TimeSpan.FromSeconds(15))) return;
        _recentLoading = true;
        try
        {
            if (_installed == null)
            {
                try { _installed = await Launcher.GetInstalledAsync(); }
                catch { _installed = new(); }
            }
            var apps = RecentApps.GetAsync(_installed, RecentShown);
            var files = RecentFiles.GetTimedAsync(RecentShown);
            await Task.WhenAll(apps, files);
            _recent = apps.Result.Concat(files.Result).OrderByDescending(r => r.Opened).ToList();
            _recentLoaded = DateTime.Now;
        }
        finally { _recentLoading = false; }
        UpdateAppsTile();
        if (_expanded && _page == Page.Apps && _recentView) BuildRecentView();
    }

    private void RecentTab_Click(object sender, RoutedEventArgs e) => ShowRecent();

    private void ShowRecent()
    {
        _recentView = true;
        _filesView = false;
        _picking = false;
        EndTyping(collapse: false);
        FavView.Visibility = Visibility.Collapsed;
        PickerView.Visibility = Visibility.Collapsed;
        FilesView.Visibility = Visibility.Collapsed;
        RecentView.Visibility = Visibility.Visible;
        NavTitle.Text = "Apps & files";
        NavActions.Children.Clear();
        MarkAppsTabs();
        BuildRecentView();
        _ = RefreshRecentAsync(force: true);
    }

    private void BuildRecentView()
    {
        RecentAllList.Children.Clear();
        var shown = _recent.Take(RecentShown).ToList();
        if (shown.Count == 0)
            RecentAllList.Children.Add(DimText(_recentLoaded == default ? "Loading…" : "Nothing opened lately."));
        foreach (var r in shown)
            RecentAllList.Children.Add(ItemRow(r.Item, r.IsApp ? Favorites : ImportantFiles, r.Opened));

        PinnedAllList.Children.Clear();
        foreach (var app in Favorites.ToList()) PinnedAllList.Children.Add(ItemRow(app, Favorites, null));
        foreach (var file in ImportantFiles.ToList()) PinnedAllList.Children.Add(ItemRow(file, ImportantFiles, null));
        PinnedEmpty.Visibility = Vis(PinnedAllList.Children.Count == 0);
        LoadPendingIcons();
    }

    /// <summary>One app or file: icon, name, what/where and when; click opens it, ☆/★ pins or unpins it
    /// (apps to the Apps tab, files to Files › Important).</summary>
    private Button ItemRow(FavoriteApp item, List<FavoriteApp> pinList, DateTime? opened)
    {
        string target = item.Target;
        bool isShell = target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
        bool isFolder = !isShell && Directory.Exists(target);
        bool exists = isShell || isFolder || File.Exists(target);
        bool pinned = pinList.Any(f => string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase));

        var grid = new Grid { Margin = new Thickness(10, 0, 4, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(IconSlot(target, 24, new Thickness(0)));

        string name = isShell ? item.Name : Path.GetFileName(target.TrimEnd('\\')) is { Length: > 0 } n ? n : item.Name;
        string where = isShell ? "App"
            : !exists ? "Missing: moved or deleted"
            : target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "App"
            : Path.GetDirectoryName(target) ?? "";
        if (opened is { } when) where = WhenText(when) + " · " + where; // time first: long folder paths get cut off

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 8, 0) };
        text.Children.Add(new TextBlock { Text = name, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock
        {
            Text = where, FontSize = 11, Foreground = (Brush)FindResource("Dim"), TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(text, 1);
        grid.Children.Add(text);

        void TogglePin()
        {
            if (pinned) pinList.RemoveAll(f => string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase));
            else pinList.Add(item);
            _settings.Save();
            UpdateAppsTile();
            BuildRecentView();
        }

        var star = new Button
        {
            Style = (Style)FindResource("IconButton"),
            Content = pinned ? "" : "", // filled / outline star
            Foreground = pinned ? AccentBrush : (Brush)FindResource("Dim"),
            FontSize = 14, Width = 32, Height = 32,
            ToolTip = pinned ? "Unpin" : "Pin",
        };
        star.Click += (_, e) => { e.Handled = true; TogglePin(); };
        Grid.SetColumn(star, 2);
        grid.Children.Add(star);

        var row = new Button
        {
            Style = (Style)FindResource("Tile"), Height = 46, Margin = new Thickness(0, 0, 0, 4), Content = grid,
            Opacity = exists ? 1 : 0.5, ToolTip = isShell ? item.Name : target,
        };
        row.Click += (_, _) =>
        {
            if (!exists) return;
            Launcher.Launch(item);
            if (!_pinned) SetExpanded(false); // get out of the way
        };

        var menu = new ContextMenu();
        menu.Items.Add(MenuItem("Open", () => Launcher.Launch(item), exists));
        if (!isShell)
        {
            menu.Items.Add(MenuItem("Show in folder", () => ShowInFolder(target), exists));
            menu.Items.Add(MenuItem("Copy path", () => { try { Clipboard.SetText(target); } catch { } }, true));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(pinned ? "Unpin" : "Pin", TogglePin, true));
        row.ContextMenu = menu;
        return row;
    }

    /// <summary>"3:05 PM" today, "Yesterday", else "Dec 12".</summary>
    private static string WhenText(DateTime when)
    {
        var today = DateTime.Today;
        if (when >= today) return when.ToString("t");
        if (when >= today.AddDays(-1)) return "Yesterday";
        return when.ToString(when.Year == today.Year ? "MMM d" : "MMM d, yyyy");
    }

    private void AppsTileChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _settings.AppsTileShows = tag;
        _settings.Save();
        MarkChips(AppsTileChips, tag);
        UpdateAppsTile();
        if (AppsTileShowsRecent) _ = RefreshRecentAsync();
    }
}
