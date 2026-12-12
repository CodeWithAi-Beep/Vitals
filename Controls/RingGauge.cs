using System.Windows;
using System.Windows.Media;

namespace Vitals.Controls;

public class RingGauge : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeThicknessProperty = DependencyProperty.Register(
        nameof(StrokeThickness), typeof(double), typeof(RingGauge),
        new FrameworkPropertyMetadata(9.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty = DependencyProperty.Register(
        nameof(TrackBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x1B, 0x21, 0x30)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(RingGauge),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x34, 0xE0, 0xC4)), FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public double StrokeThickness
    {
        get => (double)GetValue(StrokeThicknessProperty);
        set => SetValue(StrokeThicknessProperty, value);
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
        double thickness = Math.Max(2, StrokeThickness);
        double size = Math.Min(ActualWidth, ActualHeight);
        double radius = (size - thickness) / 2.0 - 2;
        if (radius <= 0) return;

        var center = new Point(ActualWidth / 2, ActualHeight / 2);

        // Fine instrument ticks recessed inside the ring.
        double inner = radius - thickness / 2.0 - 5;
        if (inner > 26)
        {
            var tickBrush = new SolidColorBrush(Color.FromArgb(0x18, 132, 146, 170));
            tickBrush.Freeze();
            var tickPen = new Pen(tickBrush, 1);
            for (int i = 0; i < 48; i++)
            {
                double angle = -90 + i * 7.5;
                dc.DrawLine(tickPen,
                    PointAt(center, inner - 2.5, angle),
                    PointAt(center, inner, angle));
            }
        }

        // Recessed track with a hairline inner rim.
        dc.DrawEllipse(null, new Pen(TrackBrush ?? Brushes.Transparent, thickness), center, radius, radius);
        var rimBrush = new SolidColorBrush(Color.FromArgb(0x12, 170, 184, 208));
        rimBrush.Freeze();
        dc.DrawEllipse(null, new Pen(rimBrush, 1), center, radius - thickness / 2.0 + 0.5,
            radius - thickness / 2.0 + 0.5);

        double percent = Math.Clamp(Value, 0, 100) / 100.0;
        if (percent <= 0.0008) return;

        double sweep = percent * 359.99;
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(PointAt(center, radius, -90), false, false);
            ctx.ArcTo(PointAt(center, radius, -90 + sweep), new Size(radius, radius), 0,
                sweep > 180, SweepDirection.Clockwise, true, false);
        }
        geo.Freeze();

        if (FillBrush != null)
        {
            // The arc sits above the track: a tight offset shadow does the lift.
            var shade = new SolidColorBrush(Color.FromArgb(0x42, 0, 0, 0));
            shade.Freeze();
            dc.PushTransform(new TranslateTransform(0, 1.4));
            dc.DrawGeometry(null, new Pen(shade, thickness), geo);
            dc.Pop();

            var glow = FillBrush.Clone();
            glow.Opacity = 0.18;
            glow.Freeze();
            var glowPen = new Pen(glow, thickness + 11)
            {
                StartLineCap = PenLineCap.Round,
                EndLineCap = PenLineCap.Round
            };
            dc.DrawGeometry(null, glowPen, geo);
        }

        var pen = new Pen(FillBrush ?? Brushes.White, thickness)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawGeometry(null, pen, geo);

        // Glossy core and a small lit bead at the leading end.
        var coreBrush = new SolidColorBrush(Color.FromArgb(0x34, 255, 255, 255));
        coreBrush.Freeze();
        var corePen = new Pen(coreBrush, Math.Max(1, thickness * 0.26))
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawGeometry(null, corePen, geo);

        var bead = new SolidColorBrush(Color.FromArgb(0xAA, 255, 255, 255));
        bead.Freeze();
        var end = PointAt(center, radius, -90 + sweep);
        dc.DrawEllipse(bead, null, end, Math.Max(1.2, thickness * 0.16), Math.Max(1.2, thickness * 0.16));
    }

    static Point PointAt(Point center, double radius, double degrees)
    {
        double rad = degrees * Math.PI / 180.0;
        return new Point(center.X + radius * Math.Cos(rad), center.Y + radius * Math.Sin(rad));
    }
}
