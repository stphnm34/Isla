using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Isla;

/// <summary>
/// The look of a pull: a drop of liquid stretches out of the top edge (or the pill), its neck thinning and its
/// tip filling with glowing colour. Far enough, it bursts into the card; let go early, it wobbles back up.
/// </summary>
public partial class MainWindow
{
    private const double ArrowCentre = 12; // the arrow's middle, down from the top of PullHint

    private static readonly DependencyProperty PulledProperty = DependencyProperty.Register(
        "Pulled", typeof(double), typeof(MainWindow),
        new PropertyMetadata(0.0, (d, _) => ((MainWindow)d).DrawDrop()));

    private readonly SolidColorBrush _chipBrush = new(Color.FromArgb(0xB3, 0x0B, 0x0B, 0x0C)); // recoloured by ApplyTheme
    private readonly GradientStop _dropTip = new(Colors.Black, 1);
    private readonly DropShadowEffect _dropGlow = new() { Color = HandleAccent, BlurRadius = 20, ShadowDepth = 0, Opacity = 0 };

    /// <summary>How far down the drop hangs right now: follows the mouse, or springs back by itself.</summary>
    private double Pulled
    {
        get => Math.Max(0, (double)GetValue(PulledProperty));
        set
        {
            BeginAnimation(PulledProperty, null);
            SetValue(PulledProperty, value);
        }
    }

    private void InitPullDrop()
    {
        var solid = Color.FromRgb(IslandColor.R, IslandColor.G, IslandColor.B);
        PullChip.Background = _chipBrush;
        PullDrop.Effect = _dropGlow;
        PullDrop.Fill = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0), EndPoint = new Point(0, 1),
            GradientStops = { new GradientStop(solid, 0.25), _dropTip },
        };
    }

    private double DropRadius => 11 + 7 * Math.Min(1, Pulled / PullOpenAt);

    private void DrawDrop()
    {
        double pulled = Pulled, part = Math.Min(1, pulled / PullOpenAt);
        PlacePullHint();
        _pullGrow.ScaleX = _pullGrow.ScaleY = 1 + 0.35 * part;
        _chipBrush.Opacity = 1 - Math.Min(1, part * 4); // the drop takes over from the arrow's little backdrop
        PullDrop.Visibility = Vis(pulled >= 0.5);
        if (pulled < 0.5) return;

        _dropTip.Color = Mix(IslandColor, HandleAccent, part);
        _dropGlow.Opacity = part * 0.9;

        double x = Width / 2, r = DropRadius;
        double top = _tucked ? 0 : Island.Margin.Top + PillHeight - 2; // tucked under the pill's edge
        double tip = PullHint.Margin.Top + ArrowCentre, h = tip - top;
        double root = 30 + 26 * part;           // half the width where it leaves the edge
        double neck = r + (4 - r) * part;       // half the width of the neck: thinner the further it's pulled

        var shape = new StreamGeometry();
        using (var g = shape.Open())
        {
            g.BeginFigure(new Point(x - root, top), isFilled: true, isClosed: true);
            g.BezierTo(new Point(x - root * 0.4, top), new Point(x - neck, top + h * 0.12), new Point(x - neck, top + h * 0.45), true, true);
            g.BezierTo(new Point(x - neck, top + h * 0.7), new Point(x - r, tip - r * 0.8), new Point(x - r, tip), true, true);
            g.ArcTo(new Point(x + r, tip), new Size(r, r), 0, false, SweepDirection.Counterclockwise, true, true);
            g.BezierTo(new Point(x + r, tip - r * 0.8), new Point(x + neck, top + h * 0.7), new Point(x + neck, top + h * 0.45), true, true);
            g.BezierTo(new Point(x + neck, top + h * 0.12), new Point(x + root * 0.4, top), new Point(x + root, top), true, true);
        }
        shape.Freeze();
        PullDrop.Data = shape;
    }

    /// <summary>Let go too early: the drop snaps back and wobbles.</summary>
    private void SpringDropBack() =>
        BeginAnimation(PulledProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(650))
        {
            EasingFunction = new ElasticEase { Oscillations = 2, Springiness = 4, EasingMode = EasingMode.EaseOut },
        });

    /// <summary>Far enough: the card starts out the size of the drop, in its colour, and springs open from there.</summary>
    private void BurstDrop()
    {
        if (_tucked && Pulled > 1)
        {
            double bottom = PullHint.Margin.Top + ArrowCentre + DropRadius;
            AnimateSize(WidthProperty, DropRadius * 2 + 30, springy: false, instant: true);
            AnimateSize(HeightProperty, bottom - Island.Margin.Top, springy: false, instant: true);
            PlaceTuck(0, animate: false);
            Slide(Compact, OpacityProperty, 0, animate: false); // no squashed clock inside the drop
        }
        PullFlash.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, 0, TimeSpan.FromMilliseconds(750))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        Pulled = 0;
    }

    private static Color Mix(Color a, Color b, double t) => Color.FromRgb(
        (byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
}
