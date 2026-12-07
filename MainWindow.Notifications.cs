using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Isla.Services;

namespace Isla;

/// <summary>Notifications: tile, unread badge on the pill, the pop-up banner and the list page.</summary>
public partial class MainWindow
{
    private void UpdateNotifications()
    {
        int unread = _notifications.Unread;
        int total = _notifications.Items.Count;
        NotifTileText.Text = unread > 0 ? $"{unread} new" : total > 0 ? $"{total}" : "None";
        NotifTileIconBg.Background = unread > 0 ? RedBrush : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));

        bool badge = unread > 0 && TileShown("Notifications");
        bool badgeChanged = (CompactBadge.Visibility == Visibility.Visible) != badge;
        CompactBadge.Visibility = Vis(badge);
        CompactBadgeText.Text = unread > 9 ? "9+" : unread.ToString();
        if (badgeChanged) Resize();

        if (_expanded && _page == Page.Notifications) BuildNotifications();
    }

    private void OnNotification(IslaNotification n)
    {
        if (_expanded || _timer.State == CountdownState.Ringing || !TileShown("Notifications")) return;
        if (_settings.NotificationSeconds < 0) return; // "Don't pop up": the badge / accent dots are the only sign
        bool hide = _settings.HideNotificationContent;
        ShowMessage(n.Icon, "", Brushes.White, $"{n.App} · now",
            hide ? n.App : n.Title, hide ? "New message" : n.Body, Page.Notifications,
            // Closes by itself after the chosen time (the unread badge stays on the pill);
            // 0 = stays until the user hovers it (which opens the list).
            duration: _settings.NotificationSeconds > 0 ? TimeSpan.FromSeconds(_settings.NotificationSeconds) : null);
    }

    private void NotifTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Notifications);

    private void BuildNotifications()
    {
        NotifList.Children.Clear();
        NavActions.Children.Clear();
        var items = _notifications.Items;
        NotifEmpty.Visibility = Vis(items.Count == 0);
        if (items.Count > 0) AddNavAction("Clear all", (_, _) => _notifications.ClearAll());

        bool hide = _settings.HideNotificationContent;
        foreach (var n in items.ToList())
        {
            var tile = new Button
            {
                Style = (Style)FindResource("Tile"),
                Margin = new Thickness(0, 0, 0, 8),
                Background = n.Read ? TileBrush : new SolidColorBrush(Color.FromArgb(0x26, 255, 255, 255)),
                ToolTip = "Open " + n.App,
            };
            var item = n;
            tile.Click += (_, _) => _notifications.Open(item);
            var menu = new ContextMenu();
            var mute = new MenuItem { Header = $"Mute {n.App}" };
            mute.Click += (_, _) => _notifications.Mute(item.App);
            menu.Items.Add(mute);
            tile.ContextMenu = menu;

            var grid = new Grid { Margin = new Thickness(12, 10, 6, 10) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var icon = new Border { Width = 34, Height = 34, CornerRadius = new CornerRadius(9), VerticalAlignment = VerticalAlignment.Top };
            if (n.Icon != null) icon.Background = new ImageBrush(n.Icon) { Stretch = Stretch.UniformToFill };
            else
            {
                icon.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
                icon.Child = new TextBlock { Text = "", Style = (Style)FindResource("TileIcon"), FontSize = 14 };
            }
            grid.Children.Add(icon);

            var text = new StackPanel { Margin = new Thickness(12, 0, 6, 0) };
            text.Children.Add(new TextBlock
            {
                Text = $"{n.App} · {Ago(n.Time)}", FontSize = 11, Foreground = (Brush)FindResource("Dim"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            text.Children.Add(new TextBlock
            {
                Text = hide ? n.App : n.Title, FontSize = 13, FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            string body = hide ? "New message" : n.Body;
            if (!string.IsNullOrEmpty(body))
                text.Children.Add(new TextBlock
                {
                    Text = body, FontSize = 12, Foreground = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)),
                    TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34,
                });
            Grid.SetColumn(text, 1);
            grid.Children.Add(text);

            var dismiss = new Button
            {
                Style = (Style)FindResource("IconButton"), Content = "", FontSize = 10,
                Width = 26, Height = 26, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Dismiss",
            };
            dismiss.Click += (_, e) => { e.Handled = true; _notifications.Dismiss(item); };
            Grid.SetColumn(dismiss, 2);
            grid.Children.Add(dismiss);

            tile.Content = grid;
            NotifList.Children.Add(tile);
        }
    }

    private static string Ago(DateTimeOffset time)
    {
        var span = DateTimeOffset.Now - time;
        if (span.TotalMinutes < 1) return "now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes}m";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h";
        return time.LocalDateTime.ToString("MMM d");
    }
}
