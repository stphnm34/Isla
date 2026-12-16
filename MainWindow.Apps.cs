using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Isla.Services;

namespace Isla;

/// <summary>Apps page: the user's everyday apps/files/folders, plus a searchable picker of installed apps.</summary>
public partial class MainWindow
{
    private List<FavoriteApp>? _installed;
    private bool _picking;
    /// <summary>Icon placeholders waiting for their icon, by target.</summary>
    private readonly Dictionary<string, List<Border>> _iconSlots = new(StringComparer.OrdinalIgnoreCase);

    private List<FavoriteApp> Favorites => _settings.Favorites;

    private bool IsFavorite(string target) =>
        Favorites.Any(f => string.Equals(f.Target, target, StringComparison.OrdinalIgnoreCase));

    // ===== Tile ===========================================================

    private void UpdateAppsTile()
    {
        AppsTilePreview.Children.Clear();
        // Recent ones (Settings › Tiles), or pinned ones; pinned also until the recent list has loaded.
        var first = (AppsTileShowsRecent && _recent.Count > 0
            ? _recent.Select(r => r.Item)
            : Favorites.Concat(_settings.ImportantFiles)).Take(5).ToList();
        AppsTilePreview.Visibility = Vis(first.Count > 0);
        AppsTileText.Visibility = Vis(first.Count == 0);
        foreach (var app in first)
            AppsTilePreview.Children.Add(IconSlot(app.Target, 18, new Thickness(0, 0, 5, 0)));
        LoadPendingIcons();
    }

    private void AppsTile_Click(object sender, RoutedEventArgs e) { _filesView = false; _recentView = true; ShowPage(Page.Apps); }

    // ===== Favourites grid ================================================

    private void ShowFavorites()
    {
        _picking = false;
        _filesView = false;
        _recentView = false;
        FilesView.Visibility = Visibility.Collapsed;
        RecentView.Visibility = Visibility.Collapsed;
        EndTyping(collapse: false);
        FavView.Visibility = Visibility.Visible;
        PickerView.Visibility = Visibility.Collapsed;
        NavTitle.Text = "Apps & files";
        NavActions.Children.Clear();
        AddNavAction("+ Add", (_, _) => ShowPicker());
        MarkAppsTabs();
        BuildFavorites();
    }

    private void BuildFavorites()
    {
        FavList.Children.Clear();
        FavEmpty.Visibility = Vis(Favorites.Count == 0);

        foreach (var app in Favorites.ToList())
        {
            var a = app;
            var label = new TextBlock
            {
                Text = app.Name, FontSize = 11, TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 30, Margin = new Thickness(2, 6, 2, 0),
            };
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 10, 0, 6) };
            stack.Children.Add(IconSlot(app.Target, 36, new Thickness(0)));
            stack.Children.Add(label);

            var button = new Button
            {
                Style = (Style)FindResource("Tile"),
                Background = Brushes.Transparent,
                Width = 94, Height = 86, Margin = new Thickness(2),
                VerticalContentAlignment = VerticalAlignment.Top,
                Content = stack,
                ToolTip = app.Name,
            };
            button.Click += (_, _) =>
            {
                Launcher.Launch(a);
                if (!_pinned) SetExpanded(false); // get out of the way of the app
            };

            var menu = new ContextMenu();
            menu.Items.Add(MenuItem("Move left", () => Move(a, -1), Favorites.IndexOf(a) > 0));
            menu.Items.Add(MenuItem("Move right", () => Move(a, +1), Favorites.IndexOf(a) < Favorites.Count - 1));
            menu.Items.Add(new Separator());
            menu.Items.Add(MenuItem("Remove", () => { Favorites.Remove(a); SaveFavorites(); }, true));
            button.ContextMenu = menu;

            FavList.Children.Add(button);
        }
        LoadPendingIcons();
    }

    private void Move(FavoriteApp app, int by)
    {
        int i = Favorites.IndexOf(app), j = i + by;
        if (i < 0 || j < 0 || j >= Favorites.Count) return;
        (Favorites[i], Favorites[j]) = (Favorites[j], Favorites[i]);
        SaveFavorites();
    }

    private void SaveFavorites()
    {
        _settings.Save();
        UpdateAppsTile();
        if (_expanded && _page == Page.Apps && !_picking) BuildFavorites();
        if (_expanded && _page == Page.Apps && _recentView) BuildRecentView();
    }

    private static MenuItem MenuItem(string header, Action onClick, bool enabled)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled };
        item.Click += (_, _) => onClick();
        return item;
    }

    // ===== Picker =========================================================

    private async void ShowPicker()
    {
        _picking = true;
        _filesView = false;
        _recentView = false;
        FilesView.Visibility = Visibility.Collapsed;
        RecentView.Visibility = Visibility.Collapsed;
        FavView.Visibility = Visibility.Collapsed;
        PickerView.Visibility = Visibility.Visible;
        MarkAppsTabs();
        NavTitle.Text = "Add apps";
        NavActions.Children.Clear();
        AddNavAction("Done", (_, _) => ShowFavorites());
        PickerSearch.Text = "";

        if (_installed == null)
        {
            PickerList.Children.Clear();
            PickerList.Children.Add(new TextBlock
            {
                Text = "Loading apps…", FontSize = 12, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(6, 8, 0, 8),
            });
            try { _installed = await Launcher.GetInstalledAsync(); }
            catch { _installed = new(); }
        }
        if (_picking) BuildPicker();
    }

    private void BuildPicker()
    {
        PickerList.Children.Clear();
        string query = PickerSearch.Text.Trim();
        PickerHint.Visibility = Vis(query.Length == 0);

        var apps = (_installed ?? new())
            .Where(a => query.Length == 0 || a.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .ToList();
        if (apps.Count == 0)
            PickerList.Children.Add(new TextBlock
            {
                Text = "No apps found", FontSize = 12, Foreground = (Brush)FindResource("Dim"), Margin = new Thickness(6, 8, 0, 8),
            });

        foreach (var app in apps)
        {
            var a = app;
            var grid = new Grid { Margin = new Thickness(10, 0, 12, 0) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Children.Add(IconSlot(app.Target, 24, new Thickness(0)));
            var name = new TextBlock
            {
                Text = app.Name, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(10, 0, 8, 0),
            };
            Grid.SetColumn(name, 1);
            grid.Children.Add(name);
            var check = new TextBlock
            {
                FontFamily = (FontFamily)FindResource("Icons"), FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(check, 2);
            grid.Children.Add(check);

            var row = new Button
            {
                Style = (Style)FindResource("Tile"), Height = 42, Margin = new Thickness(0, 0, 0, 4), Content = grid,
            };
            void Paint()
            {
                bool on = IsFavorite(a.Target);
                check.Text = on ? "" : ""; // ✓ or +
                check.Foreground = on ? AccentBrush : (Brush)FindResource("Dim");
            }
            Paint();
            row.Click += (_, _) =>
            {
                var existing = Favorites.FirstOrDefault(f => string.Equals(f.Target, a.Target, StringComparison.OrdinalIgnoreCase));
                if (existing != null) Favorites.Remove(existing);
                else Favorites.Add(new FavoriteApp { Name = a.Name, Target = a.Target });
                SaveFavorites();
                Paint();
            };
            PickerList.Children.Add(row);
        }
        LoadPendingIcons();
    }

    private void PickerSearch_MouseDown(object sender, MouseButtonEventArgs e) => BeginTyping();
    private void PickerSearch_TextChanged(object sender, TextChangedEventArgs e) { if (_picking) BuildPicker(); }

    private void PickerSearch_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) EndTyping(collapse: false);
        // Enter adds the first match.
        if (e.Key == Key.Enter && PickerList.Children.OfType<Button>().FirstOrDefault() is { } first)
            first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
    }

    // ===== Drag & drop onto the island ===================================

    private void Island_DragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop);
        e.Effects = files ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
        if (!files) return;

        _collapseTimer.Stop();
        if (!_expanded) { HideBanner(); ShowPage(Page.Apps); SetExpanded(true); }
        else if (_page != Page.Apps) ShowPage(Page.Apps);
        else if (_picking) ShowFavorites(); // (the Files view keeps its drops: they become important files)
    }

    private void Island_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths)
        {
            var real = paths.Where(p => File.Exists(p) || Directory.Exists(p)).ToList();
            if (_filesView) PinFiles(real);
            else
            {
                foreach (var path in real)
                    if (!IsFavorite(path)) Favorites.Add(Launcher.FromPath(path));
                SaveFavorites();
            }
        }
        if (!_pinned && !Island.IsMouseOver) _collapseTimer.Start();
    }

    // ===== Icons ==========================================================

    /// <summary>A square that shows the target's icon (now if cached, else once it has loaded).</summary>
    private Border IconSlot(string target, double size, Thickness margin)
    {
        var slot = new Border { Width = size, Height = size, Margin = margin, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(slot, BitmapScalingMode.HighQuality);
        if (Launcher.TryGetCachedIcon(target, out var icon)) SetIcon(slot, icon);
        else
        {
            if (!_iconSlots.TryGetValue(target, out var list)) _iconSlots[target] = list = new();
            list.Add(slot);
        }
        return slot;
    }

    private static void SetIcon(Border slot, BitmapSource? icon) =>
        slot.Background = icon != null
            ? new ImageBrush(icon) { Stretch = Stretch.Uniform }
            : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));

    private void LoadPendingIcons()
    {
        if (_iconSlots.Count == 0) return;
        _ = Launcher.LoadIconsAsync(_iconSlots.Keys.ToList(), (target, icon) =>
        {
            if (!_iconSlots.Remove(target, out var slots)) return;
            foreach (var slot in slots) SetIcon(slot, icon);
        }, Dispatcher);
    }
}
