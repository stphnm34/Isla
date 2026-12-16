using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Isla.Services;

namespace Isla;

/// <summary>Settings › Theme: Default (black and blue) or Cat (plum and pink, a cat face in the pill,
/// a cat-head logo, paw-print sliders, rounder tiles). Switching applies straight away.</summary>
public partial class MainWindow
{
    private static bool CatTheme => AppSettings.Current.Theme == "cat";

    private static readonly Color PlainAccent = Color.FromRgb(0x2F, 0x7B, 0xF6);
    private static readonly Color CatAccent = Color.FromRgb(0xEE, 0x6F, 0x9A);
    private static readonly Brush PlainAccentBrush = Frozen(PlainAccent);
    private static readonly Brush CatAccentBrush = Frozen(CatAccent);
    private static readonly Brush PlainTileBrush = Frozen(Color.FromArgb(0x16, 255, 255, 255));
    private static readonly Brush CatTileBrush = Frozen(Color.FromArgb(0x1C, 0xFF, 0xC9, 0xDD));

    private static Color AccentColor => CatTheme ? CatAccent : PlainAccent;
    private static Brush AccentBrush => CatTheme ? CatAccentBrush : PlainAccentBrush;
    private static Brush TileBrush => CatTheme ? CatTileBrush : PlainTileBrush;
    /// <summary>The island's own colour (nearly opaque).</summary>
    private static Color IslandColor => CatTheme ? Color.FromArgb(0xFA, 0x1E, 0x17, 0x22) : Color.FromArgb(0xFA, 0x0B, 0x0B, 0x0C);
    /// <summary>The hidden pill's dots when something is unread.</summary>
    private static Color HandleAccent => AccentColor;

    /// <summary>Puts the current theme on everything: the XAML's swappable resources, plus the colours set from code.</summary>
    private void ApplyTheme()
    {
        bool cat = CatTheme;
        static Brush Argb(uint v) => Frozen(Color.FromArgb((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v));

        Resources["Accent"] = AccentBrush;
        Resources["TileBg"] = TileBrush;
        Resources["Dim"] = Argb(cat ? 0xA6FFDCE8u : 0x99FFFFFFu);
        Resources["HoverTint"] = cat ? Argb(0xFFFFC9DD) : Brushes.White;
        Resources["TrackBg"] = Argb(cat ? 0x33FFC9DDu : 0x33FFFFFFu);
        Resources["SliderFg"] = cat ? AccentBrush : Brushes.White;
        Resources["CardBg"] = Argb(cat ? 0x14FFC9DDu : 0x12FFFFFFu);
        Resources["SectionFg"] = Argb(cat ? 0xB3FF9EC0u : 0x80FFFFFFu);
        Resources["TileRadius"] = new CornerRadius(cat ? 20 : 16);
        Resources["CardRadius"] = new CornerRadius(cat ? 22 : 18);
        Resources["CatOnly"] = cat ? Visibility.Visible : Visibility.Collapsed;
        Resources["PlainOnly"] = cat ? Visibility.Collapsed : Visibility.Visible;

        var island = IslandColor;
        var solid = Color.FromRgb(island.R, island.G, island.B);
        IslandBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        IslandBrush.Color = island; // the idle see-through look picks it up next time the island closes
        PillPreview.Background = new SolidColorBrush(solid);
        _chipBrush.Color = Color.FromArgb(0xB3, island.R, island.G, island.B);
        if (PullDrop.Fill is LinearGradientBrush drop && drop.GradientStops.Count > 0) drop.GradientStops[0].Color = solid;
        _dropGlow.Color = AccentColor;
        FlashStop0.Color = AccentColor;
        FlashStop1.Color = Color.FromArgb(0, AccentColor.R, AccentColor.G, AccentColor.B);
    }

    private void ThemeChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || tag == _settings.Theme) return;
        _settings.Theme = tag;
        _settings.Save();
        ApplyTheme();
        // Colours that code put on tiles and lists.
        BuildSettings();
        UpdateTiles();
        UpdateToggles();
        UpdateTimer();
        UpdateNotifications();
        UpdateHandle();
    }
}
