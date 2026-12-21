using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Vitals.Controls;

/// <summary>
/// Small, render-thread-only motion helpers shared by the pages. They move
/// opacity and RenderTransform values only, never layout, so measured sizes
/// stay stable. Every helper honours Windows' "Show animations" setting and
/// settles instantly when animations are switched off.
/// </summary>
public static class Motion
{
    public static bool Enabled
    {
        get
        {
            try { return SystemParameters.ClientAreaAnimation; }
            catch { return true; }
        }
    }

    static readonly CubicEase EaseOut = CreateEase();

    static CubicEase CreateEase()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    static readonly QuadraticEase SoftOut = CreateSoftOut();

    static QuadraticEase CreateSoftOut()
    {
        var ease = new QuadraticEase { EasingMode = EasingMode.EaseOut };
        ease.Freeze();
        return ease;
    }

    // ------------------------------------------------------------------ entrance

    /// <summary>Staggered fade and slide-up for a set of top-level cards.</summary>
    public static void PlayEntrance(params FrameworkElement[] items) =>
        PlayEntrance(42, 180, 300, 12, items);

    /// <summary>Staggered fade and slide-up with explicit timing.</summary>
    public static void PlayEntrance(int stepMs, int maxDelayMs, int ms, double offset,
        params FrameworkElement[] items)
    {
        if (items == null) return;

        int index = 0;
        foreach (var item in items)
        {
            if (item == null) continue;
            int slot = index++;

            var shift = item.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen)
            {
                shift = new TranslateTransform();
                item.RenderTransform = shift;
            }

            item.BeginAnimation(UIElement.OpacityProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);

            if (!Enabled || ms <= 0)
            {
                item.Opacity = 1;
                shift.Y = 0;
                continue;
            }

            item.Opacity = 0;
            shift.Y = offset;

            var delay = TimeSpan.FromMilliseconds(Math.Min(slot * stepMs, maxDelayMs));
            item.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(Math.Min(ms, 230)))
                {
                    BeginTime = delay,
                    EasingFunction = SoftOut
                });
            shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(offset, 0, TimeSpan.FromMilliseconds(ms))
                {
                    BeginTime = delay,
                    EasingFunction = EaseOut
                });
        }
    }

    // ------------------------------------------------------------------ page

    /// <summary>
    /// Soft page arrival: the new page settles in with a short lift and a fade.
    /// Only opacity and a translate transform move (no whole-page scaling, which
    /// forces the renderer to re-rasterise every glyph on slower PCs), so
    /// measured sizes never change and the transition stays smooth.
    /// </summary>
    public static void PageIn(FrameworkElement view)
    {
        if (view == null) return;

        view.BeginAnimation(UIElement.OpacityProperty, null);

        var shift = view.RenderTransform as TranslateTransform;
        if (shift == null || shift.IsFrozen)
        {
            shift = new TranslateTransform();
            view.RenderTransform = shift;
        }

        shift.BeginAnimation(TranslateTransform.YProperty, null);

        if (!Enabled)
        {
            view.Opacity = 1;
            shift.Y = 0;
            return;
        }

        view.Opacity = 0;
        shift.Y = 10;
        view.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = SoftOut
            });
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = EaseOut
            });
    }

    /// <summary>Slides a translate transform on Y with a soft easing.</summary>
    public static void SlideY(TranslateTransform shift, double from, double to, int ms = 260,
        IEasingFunction ease = null)
    {
        if (shift == null) return;

        shift.BeginAnimation(TranslateTransform.YProperty, null);
        shift.Y = to;

        if (!Enabled || ms <= 0 || Math.Abs(from - to) < 0.01)
        {
            shift.Y = to;
            return;
        }

        shift.Y = from;
        shift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease ?? EaseOut
            });
    }

    // ------------------------------------------------------------------ list rows

    /// <summary>Staggered entrance for visible rows of a ListBox.</summary>
    public static void PlayListEntrance(ListBox list, int stepMs = 14, int maxDelayMs = 112)
    {
        if (list == null || !list.IsVisible) return;
        list.UpdateLayout();

        var rows = new List<ListBoxItem>();
        CollectRows(list, rows);

        int index = 0;
        foreach (var row in rows)
        {
            if (!row.IsVisible) continue;
            int slot = index++;

            var shift = row.RenderTransform as TranslateTransform;
            if (shift == null || shift.IsFrozen)
            {
                shift = new TranslateTransform();
                row.RenderTransform = shift;
            }

            row.BeginAnimation(UIElement.OpacityProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);

            if (!Enabled)
            {
                row.Opacity = 1;
                shift.Y = 0;
                continue;
            }

            row.Opacity = 0;
            shift.Y = 10;

            var delay = TimeSpan.FromMilliseconds(Math.Min(slot * stepMs, maxDelayMs));
            row.BeginAnimation(UIElement.OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
                {
                    BeginTime = delay,
                    EasingFunction = SoftOut
                });
            shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(10, 0, TimeSpan.FromMilliseconds(240))
                {
                    BeginTime = delay,
                    EasingFunction = EaseOut
                });
        }
    }

    static void CollectRows(DependencyObject root, List<ListBoxItem> rows)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ListBoxItem item)
            {
                rows.Add(item);
                continue;
            }
            CollectRows(child, rows);
        }
    }

    // ------------------------------------------------------------------ values

    /// <summary>Animates a gauge or meter value from its current reading.</summary>
    public static void AnimateValue(UIElement target, DependencyProperty property, double from, double to,
        int ms = 700)
    {
        if (target == null || property == null) return;

        target.BeginAnimation(property, null);
        target.SetValue(property, to);

        if (!Enabled || ms <= 0 || Math.Abs(from - to) < 0.01)
        {
            target.SetValue(property, to);
            return;
        }

        target.SetValue(property, from);
        target.BeginAnimation(property,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = EaseOut
            });
    }

    /// <summary>Animates a horizontal scale, used by sliding meter fills.</summary>
    public static void AnimateScale(ScaleTransform scale, double from, double to, int ms = 420,
        IEasingFunction ease = null)
    {
        if (scale == null) return;

        scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        scale.ScaleX = to;

        if (!Enabled || ms <= 0 || Math.Abs(from - to) < 0.0005)
        {
            scale.ScaleX = to;
            return;
        }

        scale.ScaleX = from;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease ?? EaseOut
            });
    }

    /// <summary>Slides a translate transform on X with a soft easing.</summary>
    public static void SlideX(TranslateTransform shift, double from, double to, int ms = 280,
        IEasingFunction ease = null)
    {
        if (shift == null) return;

        shift.BeginAnimation(TranslateTransform.XProperty, null);
        shift.X = to;

        if (!Enabled || ms <= 0 || Math.Abs(from - to) < 0.01)
        {
            shift.X = to;
            return;
        }

        shift.X = from;
        shift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms))
            {
                EasingFunction = ease ?? EaseOut
            });
    }

    // ------------------------------------------------------------------ count-up

    sealed class Counter
    {
        public TextBlock Target;
        public double From;
        public double To;
        public long StartMs;
        public int DurationMs;
        public Func<double, string> Format;
    }

    static readonly List<Counter> Counters = new();
    static DispatcherTimer _countTimer;
    static readonly Stopwatch Clock = Stopwatch.StartNew();

    /// <summary>
    /// Counts a text value from its previous reading to the new one with an
    /// ease-out curve. Uses one shared timer for every number on screen.
    /// </summary>
    public static void CountTo(TextBlock target, double from, double to, Func<double, string> format,
        int ms = 520)
    {
        if (target == null || format == null) return;

        Counters.RemoveAll(c => ReferenceEquals(c.Target, target));

        if (!Enabled || ms <= 0 || Math.Abs(from - to) < 0.0001)
        {
            target.Text = format(to);
            return;
        }

        target.Text = format(from);
        Counters.Add(new Counter
        {
            Target = target,
            From = from,
            To = to,
            StartMs = Clock.ElapsedMilliseconds,
            DurationMs = ms,
            Format = format
        });

        if (_countTimer == null)
        {
            _countTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _countTimer.Tick += CountTimer_Tick;
        }

        if (!_countTimer.IsEnabled) _countTimer.Start();
    }

    public static void CountTo(TextBlock target, int from, int to, int ms = 520) =>
        CountTo(target, from, to, v => ((int)Math.Round(v)).ToString(), ms);

    static void CountTimer_Tick(object sender, EventArgs e)
    {
        long now = Clock.ElapsedMilliseconds;

        for (int i = Counters.Count - 1; i >= 0; i--)
        {
            var c = Counters[i];
            double p = Math.Clamp((now - c.StartMs) / (double)c.DurationMs, 0, 1);
            double eased = 1 - Math.Pow(1 - p, 3);
            double value = c.From + (c.To - c.From) * eased;

            if (p >= 1)
            {
                c.Target.Text = c.Format(c.To);
                Counters.RemoveAt(i);
            }
            else
            {
                c.Target.Text = c.Format(value);
            }
        }

        if (Counters.Count == 0) _countTimer?.Stop();
    }
}
