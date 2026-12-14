using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Isla.Services;

namespace Isla;

/// <summary>
/// Hidden pill: while idle the pill slides up off the screen and three dots at the top edge mark where it is.
/// Hovering the dots' strip brings it back (or shows the pull-down arrow, see MainWindow.Pull.cs); pop-ups bring it down by themselves. The dots turn the accent
/// colour for unread notifications and pulse while a timer or music runs.
/// </summary>
public partial class MainWindow
{
    private const int TuckMs = 200;
    private static readonly Color HandleWhite = Color.FromArgb(0x99, 255, 255, 255); // 60%
    private static readonly Color HandleAccent = Color.FromRgb(0x2F, 0x7B, 0xF6);

    private readonly DispatcherTimer _tuckTimer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private readonly SolidColorBrush _handleBrush = new(HandleWhite);
    private readonly ScaleTransform _tuckScale = new();
    private readonly TranslateTransform _tuckShift = new();

    /// <summary>The pill is up off the screen and only the dots show.</summary>
    private bool _tucked;
    private bool? _handlePulsing;

    private void InitTuck()
    {
        HandleDot.Fill = _handleBrush; // the other two dots follow it
        Island.RenderTransform = new TransformGroup { Children = { _tuckScale, _tuckShift } };
        Island.ContextMenu.Closed += (_, _) => UpdateTuck(); // an open menu keeps the pill down
        _tuckTimer.Tick += (_, _) =>
        {
            _tuckTimer.Stop();
            if (CanTuck() && !MouseNearPill) SetTucked(true);
        };
    }

    /// <summary>Nothing needs the pill on screen (the same things that keep the island from closing).</summary>
    private bool CanTuck() =>
        _settings.HidePillWhenIdle && !_expanded && _banner == null && !_pinned && !_typing
        && _timer.State != CountdownState.Ringing && Island.ContextMenu is not { IsOpen: true };

    private bool MouseNearPill =>
        Island.IsMouseOver || HandleZone.IsMouseOver || PullHint.IsMouseOver || _pullSource != null;

    /// <summary>Re-checks whether the pill should hide or show; called after every size/state change.</summary>
    private void UpdateTuck()
    {
        if (!_loaded) return;
        HandleZone.Visibility = Vis(_settings.HidePillWhenIdle);
        HandleZone.Width = PillWidth;
        UpdateHandle();

        if (!CanTuck())
        {
            _tuckTimer.Stop();
            SetTucked(false);
        }
        else if (MouseNearPill) _tuckTimer.Stop();
        else if (!_tucked && !_tuckTimer.IsEnabled) _tuckTimer.Start(); // 1.5 s after the mouse leaves
        UpdatePullHint();
    }

    private void SetTucked(bool tucked, bool animate = true)
    {
        if (_tucked == tucked) return;
        _tucked = tucked;

        PlaceTuck(tucked ? 1 : 0, animate);

        bool dots = tucked && !_settings.PullToOpen; // with pull-to-open the arrow is the mark instead
        if (!animate)
        {
            Handle.BeginAnimation(OpacityProperty, null);
            Handle.Opacity = dots ? 1 : 0;
        }
        else if (dots) Fade(Handle, 1, 200, TuckMs - 60); // the dots appear as the pill arrives
        else Fade(Handle, 0, 100, 0);
        UpdatePullHint();
    }

    /// <summary>How far the pill is hidden: 0 = in place, 1 = up past the top edge (the window starts at the
    /// screen's top), shrunk towards the dots.</summary>
    private void PlaceTuck(double part, bool animate)
    {
        Slide(_tuckShift, TranslateTransform.YProperty, -(Island.ActualHeight + Island.Margin.Top + 2) * part, animate);
        Slide(_tuckScale, ScaleTransform.ScaleXProperty, 1 - 0.6 * part, animate);
        Slide(_tuckScale, ScaleTransform.ScaleYProperty, 1 - 0.6 * part, animate);
        Slide(Island, OpacityProperty, 1 - part, animate);
    }

    private static void Slide(IAnimatable target, DependencyProperty dp, double to, bool animate)
    {
        if (!animate) // set it for real, so an animation started right after begins from here
        {
            target.BeginAnimation(dp, null);
            ((DependencyObject)target).SetValue(dp, to);
            return;
        }
        var anim = new DoubleAnimation(to, TimeSpan.FromMilliseconds(TuckMs))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        target.BeginAnimation(dp, anim);
    }

    /// <summary>Accent colour = an unread notification; pulsing = a timer or music running.</summary>
    private void UpdateHandle()
    {
        bool unread = _notifications.Unread > 0 && TileShown("Notifications");
        _handleBrush.Color = unread ? HandleAccent : HandleWhite;

        bool running = CompactTimer.Visibility == Visibility.Visible || Bars.Visibility == Visibility.Visible;
        if (_handlePulsing == running) return;
        _handlePulsing = running;
        _handleBrush.BeginAnimation(Brush.OpacityProperty, running
            ? new DoubleAnimation(1, 0.3, TimeSpan.FromMilliseconds(900))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            }
            : null);
    }

    private void HandleZone_MouseEnter(object sender, MouseEventArgs e)
    {
        _tuckTimer.Stop();
        if (_settings.PullToOpen) UpdatePullHint(); // stays hidden: only the arrow shows
        else SetTucked(false);
    }

    private void HandleZone_MouseLeave(object sender, MouseEventArgs e) => LeavePullArea();

    /// <summary>Dragging a file to the top edge brings the pill down so it can be dropped on.</summary>
    private void HandleZone_DragEnter(object sender, DragEventArgs e)
    {
        _tuckTimer.Stop();
        SetTucked(false);
    }

    private void HandleZone_DragLeave(object sender, DragEventArgs e) => UpdateTuck();

    private void TuckSwitch_Click(object sender, RoutedEventArgs e)
    {
        _settings.HidePillWhenIdle = TuckSwitch.IsChecked == true;
        _settings.Save();
        UpdateTuck(); // takes effect once the island closes
    }
}
