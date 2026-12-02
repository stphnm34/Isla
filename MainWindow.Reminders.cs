using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Isla.Services;

namespace Isla;

/// <summary>Reminders: tile, page (add / due / upcoming), and the pop-up when one falls due.</summary>
public partial class MainWindow
{
    private const string BellGlyph = "";
    private string _when = "30m";
    /// <summary>"Pick a time": the chosen day, and the time typed in the box (null = not understood).</summary>
    private DateTime _customDay = DateTime.Today;
    private TimeSpan? _customTime;
    private bool _settingCustomText;

    private DateTime? CustomWhen => _customTime is { } t ? _customDay.Date + t : null;

    // ===== Tile & firing ==================================================

    private void UpdateRemindersTile()
    {
        var due = _reminders.Due;
        var next = _reminders.Upcoming.FirstOrDefault();
        if (due.Count > 0)
        {
            RemindersTileLabel.Text = "Reminder · now";
            RemindersTileText.Text = due[0].Text;
        }
        else if (next != null)
        {
            RemindersTileLabel.Text = "Reminders · " + ReminderService.When(next.Due);
            RemindersTileText.Text = next.Text;
        }
        else
        {
            RemindersTileLabel.Text = "Reminders";
            RemindersTileText.Text = "Add one";
        }
        RemindersTileIconBg.Background = due.Count > 0
            ? OrangeBrush : new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
    }

    private void OnRemindersChanged()
    {
        UpdateRemindersTile();
        UpdateGlow();
        if (_reminders.Due.Count == 0 && _bannerPage == Page.Reminders) HideBanner();
        if (_expanded && _page == Page.Reminders) BuildReminderLists();
    }

    private void OnReminderFired(Reminder r)
    {
        if (!TileShown("Reminders")) return;
        if (_expanded) { ShowPage(Page.Reminders); return; }
        if (_timer.State == CountdownState.Ringing) return; // the alarm banner wins; the glow stays on
        ShowMessage(null, BellGlyph, OrangeBrush, "Reminder · " + r.Due.ToString("t"), r.Text,
            "Hover to snooze or dismiss", Page.Reminders, duration: null);
    }

    private void RemindersTile_Click(object sender, RoutedEventArgs e) => ShowPage(Page.Reminders);

    // ===== Page ===========================================================

    private void BuildReminders()
    {
        if (_when == "custom" && !(CustomWhen > DateTime.Now)) ResetCustom();
        MarkChips(WhenChips, _when);
        CustomWhenRow.Visibility = Vis(_when == "custom");
        ReminderHint.Visibility = Vis(ReminderText.Text.Length == 0);
        UpdateReminderWhen();
        BuildReminderLists();
    }

    private void BuildReminderLists()
    {
        // Due now: orange cards with Snooze / Done.
        DueList.Children.Clear();
        foreach (var r in _reminders.Due.ToList())
        {
            var item = r;
            var card = new Border
            {
                Style = (Style)FindResource("Card"),
                Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0x9F, 0x0A)),
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = "Due " + ReminderService.When(r.Due), FontSize = 11, Foreground = OrangeBrush, FontWeight = FontWeights.SemiBold,
            });
            stack.Children.Add(new TextBlock
            {
                Text = r.Text, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8),
            });
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-3, 0, 0, 0) };
            var snooze = new Button { Style = (Style)FindResource("Chip"), Content = "Snooze 10 min" };
            snooze.Click += (_, _) => _reminders.Snooze(item, TimeSpan.FromMinutes(10));
            var done = new Button { Style = (Style)FindResource("Chip"), Content = "Done", Background = OrangeBrush, FontWeight = FontWeights.SemiBold };
            done.Click += (_, _) => _reminders.Dismiss(item);
            buttons.Children.Add(snooze);
            buttons.Children.Add(done);
            stack.Children.Add(buttons);
            card.Child = stack;
            DueList.Children.Add(card);
        }

        // Upcoming: one row each, with delete.
        UpcomingList.Children.Clear();
        UpcomingSection.Visibility = Vis(_reminders.Upcoming.Count > 0);
        foreach (var r in _reminders.Upcoming.ToList())
        {
            var item = r;
            var grid = new Grid { Margin = new Thickness(14, 8, 6, 8) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = r.Text, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock { Text = ReminderService.When(r.Due), FontSize = 11, Foreground = (Brush)FindResource("Dim") });
            grid.Children.Add(text);
            var delete = new Button
            {
                Style = (Style)FindResource("IconButton"), Content = "", FontSize = 12, Width = 30, Height = 30, ToolTip = "Delete",
            };
            delete.Click += (_, _) => _reminders.Delete(item);
            Grid.SetColumn(delete, 1);
            grid.Children.Add(delete);
            UpcomingList.Children.Add(new Border
            {
                Background = TileBrush, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 0, 6), Child = grid,
            });
        }
    }

    // ===== New reminder ===================================================

    private DateTime ChosenWhen()
    {
        var now = DateTime.Now;
        return _when switch
        {
            "10m" => now.AddMinutes(10),
            "1h" => now.AddHours(1),
            "evening" => now.Hour < 18 ? now.Date.AddHours(18) : now.Date.AddDays(1).AddHours(18),
            "tomorrow" => now.Date.AddDays(1).AddHours(9),
            "custom" => CustomWhen ?? DateTime.MinValue,
            _ => now.AddMinutes(30),
        };
    }

    private void UpdateReminderWhen()
    {
        var when = ChosenWhen();
        bool valid = when > DateTime.Now;

        // ---- "Pick a time" row ----
        CustomDayText.Text = DayName(_customDay);
        DayPrev.IsEnabled = _customDay.Date > DateTime.Today;
        CustomTimeHint.Visibility = Vis(CustomTimeBox.Text.Length == 0);
        string error =
            _when != "custom" ? "" :
            CustomTimeBox.Text.Trim().Length > 0 && _customTime == null ? "Try a time like 7:30 pm, 8am or 19:45" :
            _customTime != null && !valid ? "That time has passed. Pick a later time or day." :
            "";
        CustomTimeError.Text = error;
        CustomTimeError.Visibility = Vis(error.Length > 0);

        // ---- Summary + button ----
        ReminderWhenText.Text = _when switch
        {
            "10m" => "Reminds you in 10 minutes",
            "30m" => "Reminds you in 30 minutes",
            "1h" => "Reminds you in 1 hour",
            _ when valid => "Reminds you " + (when.Date == DateTime.Today ? "at " : "") + ReminderService.When(when),
            _ => "",
        };
        bool ok = ReminderText.Text.Trim().Length > 0 && valid;
        AddReminderButton.IsEnabled = ok;
        AddReminderButton.Opacity = ok ? 1 : 0.4;
    }

    /// <summary>Today and the next half hour (at least 10 minutes away), as the starting point.</summary>
    private void ResetCustom()
    {
        var now = DateTime.Now;
        var t = now.Date.AddHours(now.Hour).AddMinutes(now.Minute < 30 ? 30 : 60);
        if (t < now.AddMinutes(10)) t = t.AddMinutes(30);
        _customDay = t.Date;
        SetCustomTime(t.TimeOfDay);
    }

    private void SetCustomTime(TimeSpan time)
    {
        _customTime = time;
        _settingCustomText = true;
        CustomTimeBox.Text = DateTime.Today.Add(time).ToString("t");
        CustomTimeBox.CaretIndex = CustomTimeBox.Text.Length;
        _settingCustomText = false;
    }

    private static string DayName(DateTime day)
    {
        var today = DateTime.Today;
        if (day.Date == today) return "Today";
        if (day.Date == today.AddDays(1)) return "Tomorrow";
        if (day.Date < today.AddDays(7)) return day.ToString("dddd");
        return day.ToString("ddd, MMM d");
    }

    /// <summary>
    /// Understands what people type: "7", "7pm", "7 p", "7:30pm", "730pm", "19:45", "noon", "midnight",
    /// plus whatever the PC's own time format accepts. A bare "7" picks whichever 7 o'clock comes next.
    /// </summary>
    private TimeSpan? ParseTime(string text)
    {
        text = text.Trim().ToLowerInvariant().Replace(".", "").Replace(" ", "");
        if (text.Length == 0) return null;
        if (text == "noon") return TimeSpan.FromHours(12);
        if (text == "midnight") return TimeSpan.Zero;

        var m = System.Text.RegularExpressions.Regex.Match(text, @"^(\d{1,2})(?::?(\d{2}))?(am|pm|a|p)?$");
        if (m.Success)
        {
            int hour = int.Parse(m.Groups[1].Value);
            int minute = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
            string suffix = m.Groups[3].Value;
            if (minute > 59) return null;

            if (suffix.Length > 0)
            {
                if (hour < 1 || hour > 12) return null;
                bool pm = suffix.StartsWith('p');
                hour = hour % 12 + (pm ? 12 : 0);
                return new TimeSpan(hour, minute, 0);
            }
            if (hour > 23) return null;
            if (hour == 0 || hour >= 13) return new TimeSpan(hour, minute, 0);

            // 1–12 with no am/pm: the morning one, unless it has already passed on the chosen day.
            var morning = new TimeSpan(hour % 12, minute, 0);
            var evening = morning + TimeSpan.FromHours(12);
            return _customDay.Date + morning > DateTime.Now ? morning : evening;
        }

        return DateTime.TryParse(text, System.Globalization.CultureInfo.CurrentCulture,
            System.Globalization.DateTimeStyles.NoCurrentDateDefault, out var parsed) ? parsed.TimeOfDay : null;
    }

    private void WhenChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _when = tag;
        if (tag == "custom" && !(CustomWhen > DateTime.Now)) ResetCustom();
        MarkChips(WhenChips, tag);
        CustomWhenRow.Visibility = Vis(tag == "custom");
        UpdateReminderWhen();
        if (tag == "custom")
        {
            // Ready to type straight away.
            BeginTyping();
            CustomTimeBox.Focus();
            CustomTimeBox.SelectAll();
        }
    }

    private void CustomTimeBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_settingCustomText) return;
        _customTime = ParseTime(CustomTimeBox.Text);
        UpdateReminderWhen();
    }

    /// <summary>Scroll on the time: ±15 minutes.</summary>
    private void CustomTime_Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        var when = (CustomWhen ?? DateTime.Now).AddMinutes(e.Delta > 0 ? 15 : -15);
        when = when.Date.AddHours(when.Hour).AddMinutes(when.Minute / 15 * 15); // snap to :00/:15/:30/:45
        if (when <= DateTime.Now) return;
        _customDay = when.Date;
        SetCustomTime(when.TimeOfDay);
        UpdateReminderWhen();
    }

    private void CustomDay_Wheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        StepDay(e.Delta > 0 ? 1 : -1);
    }

    private void DayPrev_Click(object sender, RoutedEventArgs e) => StepDay(-1);
    private void DayNext_Click(object sender, RoutedEventArgs e) => StepDay(1);

    private void StepDay(int by)
    {
        var day = _customDay.Date.AddDays(by);
        if (day < DateTime.Today) return;
        _customDay = day;
        // Re-read the box: a bare "7" may mean a different 7 on another day.
        _customTime = ParseTime(CustomTimeBox.Text) ?? _customTime;
        UpdateReminderWhen();
    }

    private void ReminderText_MouseDown(object sender, MouseButtonEventArgs e) => BeginTyping();

    private void ReminderText_TextChanged(object sender, TextChangedEventArgs e)
    {
        ReminderHint.Visibility = Vis(ReminderText.Text.Length == 0);
        UpdateReminderWhen();
    }

    private void ReminderText_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) EndTyping(collapse: false);
        if (e.Key == Key.Enter && AddReminderButton.IsEnabled) AddReminder_Click(sender, e);
    }

    private void AddReminder_Click(object sender, RoutedEventArgs e)
    {
        string text = ReminderText.Text.Trim();
        var due = ChosenWhen();
        if (text.Length == 0 || due <= DateTime.Now) return;
        _reminders.Add(text, due);
        ReminderText.Text = "";
        EndTyping(collapse: false);
    }
}
