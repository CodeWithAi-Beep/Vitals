using System.Windows;
using System.Windows.Media;

namespace Vitals.Controls;

public class Meter : FrameworkElement
{
    static readonly LinearGradientBrush Gloss = CreateGloss();
    static readonly SolidColorBrush Rim = Frozen(Color.FromArgb(0x30, 0, 0, 0));
    static readonly SolidColorBrush Tip = Frozen(Color.FromArgb(0x45, 255, 255, 255));

    static LinearGradientBrush CreateGloss()
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0),
            EndPoint = new Point(0, 1),
            GradientStops =
            {
                new GradientStop(Color.FromArgb(0x42, 255, 255, 255), 0),
                new GradientStop(Color.FromArgb(0x00, 255, 255, 255), 0.55),
                new GradientStop(Color.FromArgb(0x1E, 0, 0, 0), 1)
            }
        };
        brush.Freeze();
        return brush;
    }

    static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(Meter),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BarHeightProperty = DependencyProperty.Register(
        nameof(BarHeight), typeof(double), typeof(Meter),
        new FrameworkPropertyMetadata(8.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(Meter),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x1A, 0x20, 0x30)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(Meter),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x2F, 0xE0, 0xC8)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double BarHeight
    {
        get => (double)GetValue(BarHeightProperty);
        set => SetValue(BarHeightProperty, value);
    }

    public Brush TrackBrush
    {
        get => (Brush)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    public Brush FillBrush
    {
        get => (Brush)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = Math.Min(BarHeight, ActualHeight);
        if (w <= 0 || h <= 0) return;

        double y = (ActualHeight - h) / 2;
        double radius = h / 2;

        var track = new Rect(0, y, w, h);
        dc.DrawRoundedRectangle(TrackBrush ?? Brushes.Transparent, null, track, radius, radius);

        // A hairline inside the top of the track reads as a recessed channel.
        dc.DrawLine(new Pen(Rim, 1), new Point(radius, y + 0.5), new Point(w - radius, y + 0.5));

        double percent = Math.Clamp(Value, 0, 100);
        double fill = w * percent / 100.0;
        if (fill <= 0.4) return;

        fill = Math.Max(fill, h);
        var lit = new Rect(0, y, fill, h);
        dc.DrawRoundedRectangle(FillBrush ?? Brushes.White, null, lit, radius, radius);

        // Gloss and a small specular tip make the bar feel extruded.
        dc.PushClip(new RectangleGeometry(lit, radius, radius));
        dc.DrawRectangle(Gloss, null, lit);
        dc.Pop();

        double tipX = Math.Max(radius, fill - radius);
        dc.DrawEllipse(Tip, null, new Point(tipX, y + h / 2), Math.Max(0.8, h * 0.18), Math.Max(0.8, h * 0.18));
    }
}
