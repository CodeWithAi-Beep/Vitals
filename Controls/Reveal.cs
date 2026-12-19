using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;

namespace Vitals.Controls;

/// <summary>
/// Border host that opens and closes smoothly. Used for the per-app rows in
/// Cleanup so expanding a category glides instead of jumping the list.
/// Only height and opacity animate, so the motion stays on the render thread.
/// </summary>
public sealed class Reveal : Border
{
    public static readonly DependencyProperty IsExpandedProperty =
        DependencyProperty.Register(
            nameof(IsExpanded),
            typeof(bool),
            typeof(Reveal),
            new PropertyMetadata(false, OnIsExpandedChanged));

    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }

    bool _loaded;
    bool _animatingOpen;

    public Reveal()
    {
        ClipToBounds = true;
        Visibility = Visibility.Collapsed;
        Loaded += OnLoaded;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        _loaded = true;
        if (!IsExpanded)
        {
            Visibility = Visibility.Collapsed;
            return;
        }

        if (_animatingOpen) return;

        BeginAnimation(HeightProperty, null);
        BeginAnimation(OpacityProperty, null);
        Height = double.NaN;
        Opacity = 1;
        Visibility = Visibility.Visible;
    }

    static void OnIsExpandedChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var reveal = (Reveal)d;
        var open = (bool)e.NewValue;

        if (!reveal._loaded)
        {
            if (open && reveal.Visibility != Visibility.Visible)
                reveal.Visibility = Visibility.Visible;
            return;
        }

        if (open) reveal.Open();
        else reveal.Close();
    }

    double AvailableWidth()
    {
        var width = ActualWidth;
        if (width > 0) return width;

        if (Parent is FrameworkElement parent && parent.ActualWidth > 0)
            width = parent.ActualWidth - Margin.Left - Margin.Right - HorizontalPadding();
        if (width > 0) return width;

        return 900;
    }

    double HorizontalPadding() =>
        Padding.Left + Padding.Right + BorderThickness.Left + BorderThickness.Right;

    double VerticalPadding() =>
        Padding.Top + Padding.Bottom + BorderThickness.Top + BorderThickness.Bottom;

    double MeasureTargetHeight()
    {
        if (Child == null) return 0;

        var width = Math.Max(80, AvailableWidth());
        var inner = Math.Max(40, width - HorizontalPadding());

        Child.InvalidateMeasure();
        Child.Measure(new Size(inner, double.PositiveInfinity));
        var height = Child.DesiredSize.Height + VerticalPadding();
        return double.IsNaN(height) || double.IsInfinity(height) ? 0 : height;
    }

    void Open()
    {
        BeginAnimation(HeightProperty, null);
        BeginAnimation(OpacityProperty, null);

        // Already fully open and showing: nothing to animate.
        if (Visibility == Visibility.Visible && double.IsNaN(Height) && Opacity >= 0.99)
            return;

        Height = double.NaN;
        Visibility = Visibility.Visible;
        _animatingOpen = true;

        if (!Motion.Enabled)
        {
            _animatingOpen = false;
            Opacity = 1;
            return;
        }

        var target = MeasureTargetHeight();
        if (target <= 0.5)
        {
            _animatingOpen = false;
            Height = double.NaN;
            Opacity = 1;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var ms = Math.Clamp(150 + target * 0.35, 200, 320);

        Height = 0;
        Opacity = 0;

        var heightAnim = new DoubleAnimation(0, target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = ease
        };
        heightAnim.Completed += (_, _) =>
        {
            _animatingOpen = false;
            if (!IsExpanded) return;
            BeginAnimation(HeightProperty, null);
            BeginAnimation(OpacityProperty, null);
            Height = double.NaN;
            Opacity = 1;
        };

        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Math.Min(ms, 220)))
        {
            EasingFunction = ease
        };

        BeginAnimation(HeightProperty, heightAnim);
        BeginAnimation(OpacityProperty, fade);
    }

    void Close()
    {
        BeginAnimation(HeightProperty, null);
        BeginAnimation(OpacityProperty, null);
        _animatingOpen = false;

        if (!Motion.Enabled)
        {
            Height = double.NaN;
            Opacity = 1;
            Visibility = Visibility.Collapsed;
            return;
        }

        if (Visibility != Visibility.Visible)
        {
            Height = double.NaN;
            Opacity = 1;
            Visibility = Visibility.Collapsed;
            return;
        }

        var from = ActualHeight;
        if (from <= 0.5)
        {
            Height = double.NaN;
            Opacity = 1;
            Visibility = Visibility.Collapsed;
            return;
        }

        Height = from;
        var ms = (int)Math.Clamp(90 + from * 0.16, 130, 230);

        var heightAnim = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        heightAnim.Completed += (_, _) =>
        {
            if (IsExpanded) return;
            BeginAnimation(HeightProperty, null);
            BeginAnimation(OpacityProperty, null);
            Height = double.NaN;
            Opacity = 1;
            Visibility = Visibility.Collapsed;
        };

        var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(ms));
        BeginAnimation(HeightProperty, heightAnim);
        BeginAnimation(OpacityProperty, fade);
    }
}
