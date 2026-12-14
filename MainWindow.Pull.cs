using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Isla;

/// <summary>
/// "Pull down to open": a small arrow marks the hidden pill (or shows under the pill on hover); dragging
/// the arrow or the pill down brings the island with it and, far enough, opens it. Letting go early puts it back.
/// </summary>
public partial class MainWindow
{
    private const double PullOpenAt = 64;  // pulled this far down = open
    private const double PullSlop = 5;     // less than this is still a click

    private readonly TranslateTransform _pullBob = new();
    private readonly ScaleTransform _pullGrow = new();
    private static readonly Brush PullCatcher = Frozen(Color.FromArgb(1, 0, 0, 0)); // invisible, but catches the mouse

    private enum PullHintState { Off, Resting, Active }
    private PullHintState? _pullHint = PullHintState.Off; // null = mid-pull look, has to be set again

    /// <summary>What the mouse went down on (it has the capture), or null when nothing is being pulled.</summary>
    private UIElement? _pullSource;
    private Point _pullStart;
    private bool _pullMoved;
    /// <summary>Size changes right now come from a pull: bouncier than usual.</summary>
    private bool _pullSpring;

    /// <summary>The pull has to start on the closed pill; pop-up messages still open when hovered.</summary>
    private bool HoverOpens => !_settings.PullToOpen || _bannerPage != null;

    private void InitPull()
    {
        PullArrow.RenderTransform = new TransformGroup { Children = { _pullGrow, _pullBob } };
        InitPullDrop();
        foreach (var el in new UIElement[] { Island, HandleZone, PullHint })
        {
            el.MouseMove += Pull_MouseMove;
            el.MouseLeftButtonUp += Pull_MouseUp;
            el.LostMouseCapture += (_, _) => { if (ReferenceEquals(_pullSource, el)) CancelPull(); };
        }
    }

    /// <summary>The arrow marks the hidden pill all the time, and comes alive (bobbing, easier to grab) while the
    /// mouse is on the closed pill or its spot. Called with every state change.</summary>
    private void UpdatePullHint()
    {
        if (_pullSource != null) return; // following the mouse
        var hint = !_settings.PullToOpen || _expanded || _banner != null ? PullHintState.Off
            : MouseNearPill ? PullHintState.Active
            : _tucked ? PullHintState.Resting : PullHintState.Off;
        if (hint != PullHintState.Off) PlacePullHint();
        if (_pullHint == hint) return;
        bool arriving = hint == PullHintState.Resting && _pullHint == PullHintState.Off;
        _pullHint = hint;
        bool active = hint == PullHintState.Active;

        PullHint.IsHitTestVisible = hint != PullHintState.Off;
        // Only the small arrow itself catches the mouse at rest, so it's not in the way of what's underneath.
        PullHint.Background = active ? PullCatcher : null;
        // At rest it carries the dots' signals: blue = unread, pulsing = a timer or music.
        PullArrow.Stroke = active ? Brushes.White : _handleBrush;
        Fade(PullHint, hint == PullHintState.Off ? 0 : 1, 140, arriving ? TuckMs - 60 : 0);
        _pullBob.BeginAnimation(TranslateTransform.YProperty, active
            ? new DoubleAnimation(-1.5, 2, TimeSpan.FromMilliseconds(650))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            }
            : null);
    }

    /// <summary>The arrow sits right under the pill, or at the top edge while the pill is hidden.</summary>
    private void PlacePullHint() =>
        PullHint.Margin = new Thickness(0, (_tucked ? 0 : Island.Margin.Top + PillHeight) + Pulled, 0, 0);

    private void PullHint_MouseEnter(object sender, MouseEventArgs e)
    {
        _tuckTimer.Stop();
        UpdatePullHint();
    }

    private void PullHint_MouseLeave(object sender, MouseEventArgs e) => LeavePullArea();

    /// <summary>The mouse left the strip or the arrow: hide again, or close if it was pulled open and left outside.</summary>
    private void LeavePullArea()
    {
        if (_expanded && !_pinned && !Island.IsMouseOver) _collapseTimer.Start();
        UpdateTuck();
    }

    // ===== The pull itself ================================================

    private void Pull_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled || _expanded || !_settings.PullToOpen) return;
        e.Handled = true;
        StartPull((UIElement)sender, e.GetPosition(this));
    }

    private void StartPull(UIElement source, Point at)
    {
        _tuckTimer.Stop();
        _hoverTimer.Stop();
        _pullStart = at;
        _pullMoved = false;
        PullArrow.Stroke = Brushes.White;
        if (source.CaptureMouse()) _pullSource = source;
    }

    private void Pull_MouseMove(object sender, MouseEventArgs e)
    {
        if (!ReferenceEquals(_pullSource, sender)) return;
        if (_expanded || e.LeftButton != MouseButtonState.Pressed) { CancelPull(); return; }

        var moved = e.GetPosition(this) - _pullStart;
        if (!_pullMoved)
        {
            if (moved.Length < PullSlop) return;
            // Sideways on the pill itself moves the island along the edge, as before.
            if (ReferenceEquals(sender, Island) && Math.Abs(moved.X) > Math.Abs(moved.Y))
            {
                CancelPull();
                MoveIsland(clickPins: false);
                return;
            }
            _pullMoved = true;
        }

        if (moved.Y >= PullOpenAt) OpenFromPull();
        else PullTo(Math.Max(0, moved.Y));
    }

    private void Pull_MouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(_pullSource, sender)) return;
        e.Handled = true;
        bool click = !_pullMoved;
        CancelPull();
        if (!click || _expanded) return;
        if (ReferenceEquals(sender, Island)) SetPinned(true); // a click on the pill still pins it open
        else OpenFromPull();
    }

    /// <summary>The drop and its arrow follow the mouse; a visible pill widens a little with the strain.</summary>
    private void PullTo(double pulled)
    {
        Pulled = pulled;
        if (!_tucked)
            AnimateSize(WidthProperty, (_banner?.Width ?? _closedWidth) + pulled * 0.4, springy: false, instant: true);
    }

    private void OpenFromPull()
    {
        ReleasePull();
        BurstDrop();
        _pullSpring = true;
        Open();
        _pullSpring = false;
        DropIn();
        if (!_pinned) _collapseTimer.Start(); // closes again if the mouse isn't on the opened card
    }

    /// <summary>Let go too early: everything springs back.</summary>
    private void CancelPull()
    {
        if (_pullSource == null) return;
        ReleasePull();
        SpringDropBack();
        _pullSpring = true;
        Resize(); // also re-checks the arrow and the hiding
        _pullSpring = false;
    }

    /// <summary>The opened card's parts fall into place one after another, top to bottom.</summary>
    private void DropIn()
    {
        var page = Pages.Children.OfType<FrameworkElement>().FirstOrDefault(p => p.Visibility == Visibility.Visible);
        var parts = page == HomePage
            ? HomePage.Children.OfType<UIElement>().SelectMany(c => c is Panel row ? row.Children.OfType<UIElement>() : new[] { c })
            : new UIElement[] { page! };
        int delay = 70;
        foreach (var part in parts.Where(p => p is { Visibility: Visibility.Visible }))
        {
            if (part.RenderTransform is not TranslateTransform { IsFrozen: false } shift)
                part.RenderTransform = shift = new TranslateTransform();
            shift.BeginAnimation(TranslateTransform.YProperty,
                Late(-34, 0, delay, 420, new BackEase { Amplitude = 0.5, EasingMode = EasingMode.EaseOut }));
            part.BeginAnimation(OpacityProperty, Late(0, (double)part.GetAnimationBaseValue(OpacityProperty), delay, 240,
                new CubicEase { EasingMode = EasingMode.EaseOut }));
            delay += 32;
        }
    }

    /// <summary>Holds the first value until its turn comes, then animates; lets go of the property when done.</summary>
    private static DoubleAnimationUsingKeyFrames Late(double from, double to, int delayMs, int ms, IEasingFunction ease) => new()
    {
        FillBehavior = FillBehavior.Stop,
        KeyFrames =
        {
            new DiscreteDoubleKeyFrame(from, TimeSpan.Zero),
            new DiscreteDoubleKeyFrame(from, TimeSpan.FromMilliseconds(delayMs)),
            new EasingDoubleKeyFrame(to, TimeSpan.FromMilliseconds(delayMs + ms), ease),
        },
    };

    private void ReleasePull()
    {
        var source = _pullSource;
        _pullSource = null; // first, so losing the capture isn't taken for a cancel
        source?.ReleaseMouseCapture();
        _pullHint = null;
    }

    // ===== Setting ========================================================

    private void OpenChip_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag }) return;
        _settings.PullToOpen = tag == "pull";
        _settings.Save();
        ShowOpenChoice();
    }

    /// <summary>The hover delay only matters when hovering opens the island.</summary>
    private void ShowOpenChoice()
    {
        MarkChips(OpenChips, _settings.PullToOpen ? "pull" : "hover");
        HoverDelayPanel.Visibility = Vis(!_settings.PullToOpen);
    }
}
