#if DEBUG
using System;
using System.IO;
using System.Linq;
using Isla.Services;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Isla;

/// <summary>Debug builds only: `Isla.exe --snapshot DIR` renders the pill and every page to PNGs, then quits.</summary>
public partial class MainWindow
{
    internal async Task SnapshotAsync(string dir)
    {
        Directory.CreateDirectory(dir);
        await Task.Delay(2500); // let services report in

        Save(Compact, Path.Combine(dir, "0-pill.png"), 300, 36);

        Expanded.BeginAnimation(OpacityProperty, null);
        Expanded.Opacity = 1;
        _expanded = true;
        foreach (Page page in Enum.GetValues(typeof(Page)))
        {
            ShowPage(page);
            Pages.BeginAnimation(OpacityProperty, null);
            Pages.Opacity = 1;
            await Task.Delay(400);
            Expanded.Measure(new Size(ExpandedWidth, double.PositiveInfinity));
            Expanded.Arrange(new Rect(Expanded.DesiredSize));
            Expanded.UpdateLayout();
            Save(Expanded, Path.Combine(dir, $"{(int)page + 1}-{page}.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        }
        // Apps page with some sample favourites (in memory only, never saved), then the picker.
        var installed = await Launcher.GetInstalledAsync();
        var saved = _settings.Favorites;
        _settings.Favorites = installed.Take(7).ToList();
        ShowPage(Page.Home);
        UpdateAppsTile();
        await Task.Delay(1500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Home-with-apps.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        ShowPage(Page.Apps);
        await Task.Delay(1500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Apps.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        ShowPicker();
        await Task.Delay(2500);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Picker.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        _settings.Favorites = saved;

        // Reminders with a typed custom time (nothing is saved: Add is never pressed).
        ShowPage(Page.Reminders);
        _when = "custom";
        BuildReminders();
        ReminderText.Text = "Call mom";
        CustomTimeBox.Text = "11:45 pm";
        await Task.Delay(600);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Reminder-custom.png"), ExpandedWidth, Expanded.DesiredSize.Height);
        CustomTimeBox.Text = "7:75";
        await Task.Delay(300);
        Expanded.UpdateLayout();
        Save(Expanded, Path.Combine(dir, "9-Reminder-bad.png"), ExpandedWidth, Expanded.DesiredSize.Height);

        Application.Current.Shutdown();
    }

    private static void Save(FrameworkElement element, string path, double width, double height)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(11, 11, 12)), null, new Rect(0, 0, width, height), 26, 26);
            dc.DrawRectangle(new VisualBrush(element) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, width, height));
        }
        var bmp = new RenderTargetBitmap((int)Math.Ceiling(width), (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bmp));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
#endif
