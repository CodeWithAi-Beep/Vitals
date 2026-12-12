using System.Windows;
using System.Windows.Media;

namespace Vitals.Controls;

public class Sparkline : FrameworkElement
{
    public static readonly DependencyProperty ValuesProperty = DependencyProperty.Register(
        nameof(Values), typeof(IEnumerable<double>), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty LineBrushProperty = DependencyProperty.Register(
        nameof(LineBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x34, 0xE0, 0xC4)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillBrushProperty = DependencyProperty.Register(
        nameof(FillBrush), typeof(Brush), typeof(Sparkline),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty MaxValueProperty = DependencyProperty.Register(
        nameof(MaxValue), typeof(double), typeof(Sparkline),
        new FrameworkPropertyMetadata(100.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable<double> Values
    {
        get => (IEnumerable<double>)GetValue(ValuesProperty);
        set => SetValue(ValuesProperty, value);
    }

    public Brush LineBrush
    {
        get => (Brush)GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    public Brush FillBrush
    {
        get => (Brush)GetValue(FillBrushProperty);
        set => SetValue(FillBrushProperty, value);
    }

    public double MaxValue
    {
        get => (double)GetValue(MaxValueProperty);
        set => SetValue(MaxValueProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var list = Values?.ToList();
        if (list == null || list.Count < 2) return;

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 4 || h < 4) return;

        double max = Math.Max(1, MaxValue);
        double step = w / (list.Count - 1);
        double top = 2;
        double usable = Math.Max(1, h - 4);

        var points = new Point[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            double v = Math.Clamp(list[i], 0, max);
            points[i] = new Point(i * step, top + usable - usable * v / max);
        }

        var line = new StreamGeometry();
        using (var ctx = line.Open())
        {
            ctx.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length; i++) ctx.LineTo(points[i], true, false);
        }
        line.Freeze();

        // Subtle instrument grid under the data.
        if (h > 22 && LineBrush != null)
        {
            var grid = LineBrush.Clone();
            grid.Opacity = 0.10;
            grid.Freeze();
            var gridPen = new Pen(grid, 1);
            dc.DrawLine(gridPen, new Point(0, h / 3), new Point(w, h / 3));
            dc.DrawLine(gridPen, new Point(0, h * 2 / 3), new Point(w, h * 2 / 3));
        }

        if (FillBrush != null)
        {
            var area = new StreamGeometry();
            using (var ctx = area.Open())
            {
                ctx.BeginFigure(new Point(0, h), true, true);
                ctx.LineTo(points[0], false, false);
                for (int i = 1; i < points.Length; i++) ctx.LineTo(points[i], true, false);
                ctx.LineTo(new Point(w, h), true, false);
            }
            area.Freeze();
            dc.DrawGeometry(FillBrush, null, area);
        }

        if (LineBrush != null)
        {
            var glow = LineBrush.Clone();
            glow.Opacity = 0.16;
            glow.Freeze();
            dc.DrawGeometry(null, new Pen(glow, 5) { LineJoin = PenLineJoin.Round }, line);
        }

        var pen = new Pen(LineBrush ?? Brushes.White, 1.6) { LineJoin = PenLineJoin.Round };
        dc.DrawGeometry(null, pen, line);

        // Live tip.
        var tipBrush = LineBrush ?? Brushes.White;
        dc.DrawEllipse(tipBrush, null, points[^1], 2.1, 2.1);
        dc.DrawEllipse(Brushes.White, null, points[^1], 0.8, 0.8);
    }
}
