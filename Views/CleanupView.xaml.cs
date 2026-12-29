using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class CleanupView : UserControl, IPage
{
    const double SegmentWidth = 106;

    readonly List<CleanupTarget> _targets = Cleaner.CreateDefault();
    readonly ListCollectionView _view;
    readonly DispatcherTimer _countTimer;
    readonly DispatcherTimer _statusTimer;

    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    bool _deepView;
    bool _cleaning;
    bool _sizesReady;
    bool _spinning;
    string _scanNote;

    double _totalDisplayed;
    double _countFrom;
    long _countTo;
    DateTime _countStart;
    int _countMs = 420;

    public CleanupView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_targets);
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupTarget.Group)));
        _view.Filter = MatchesView;
        CleanupList.ItemsSource = _view;

        _countTimer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16)
        };
        _countTimer.Tick += CountTimer_Tick;

        // The next-clean countdown only needs a gentle half-minute refresh, and
        // only while the page is on screen.
        _statusTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _statusTimer.Tick += (_, _) =>
        {
            if (IsVisible) RefreshAutoCleanStatus();
        };

        AutoClean.Ran += OnAutoCleaned;
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                LoadAutoClean();
                _statusTimer.Start();
            }
            else
            {
                _statusTimer.Stop();
            }
        };

        ApplyViewChrome(animate: false);
        UpdateSummary();
        LoadAutoClean();
    }

    /// <summary>Top-level rows; used by the render harness to report sizes.</summary>
    public IReadOnlyList<CleanupTarget> Targets => _targets;

    static IEnumerable<CleanupTarget> Leaves(CleanupTarget target) =>
        target.HasChildren ? target.Children : new[] { target };

    List<CleanupTarget> ViewLeaves() =>
        _targets.Where(t => t.IsDeep == _deepView).SelectMany(Leaves).ToList();

    bool MatchesView(object item) => item is CleanupTarget target && target.IsDeep == _deepView;

    void ApplyViewChrome(bool animate)
    {
        EverydayBtn.Tag = _deepView ? null : "on";
        DeepCleanBtn.Tag = _deepView ? "on" : null;
        SelectSafeBtn.Visibility = _deepView ? Visibility.Visible : Visibility.Collapsed;

        // Auto clean only applies to Everyday safe items, so its strip is part
        // of the Everyday view and stays out of the way in Deep clean.
        AutoCleanBar.Visibility = _deepView ? Visibility.Collapsed : Visibility.Visible;

        double target = _deepView ? SegmentWidth : 0;
        double from = double.IsNaN(SegShift.X) ? 0 : SegShift.X;
        SegShift.BeginAnimation(TranslateTransform.XProperty, null);
        SegShift.X = from;

        if (!animate || Math.Abs(from - target) < 0.5)
        {
            SegShift.X = target;
            return;
        }

        SegShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            });
    }

    public void OnActivated()
    {
        LoadAutoClean();
        _statusTimer.Start();
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(60))
            _ = ScanAsync();
    }

    public void OnRefresh() => _ = ScanAsync();

    async Task ScanAsync()
    {
        if (_busy || _cleaning) return;
        _busy = true;
        _scanNote = null;
        StartScanMotion();
        UpdateSummary();

        try
        {
            var leftovers = await Task.Run(() => AppLeftovers.Find());
            var leftoverRoots = new HashSet<string>(
                leftovers.Select(a => a.Root), StringComparer.OrdinalIgnoreCase);

            var appCachesTask = Task.Run(() => AppCaches.Find(leftoverRoots));
            var profilesTask = Task.Run(OtherProfiles.Find);
            await Task.WhenAll(appCachesTask, profilesTask);
            var appCaches = appCachesTask.Result;
            var profiles = profilesTask.Result;

            var leftoverTarget = _targets.FirstOrDefault(t => t.IsLeftovers);
            if (leftoverTarget != null) Cleaner.ApplyLeftovers(leftoverTarget, leftovers);

            var appTarget = _targets.FirstOrDefault(t => t.Id == "appdeep");
            if (appTarget != null) Cleaner.ApplyAppCaches(appTarget, appCaches);

            var profileTarget = _targets.FirstOrDefault(t => t.Id == "profiles");
            if (profileTarget != null) Cleaner.ApplyProfiles(profileTarget, profiles);

            var leaves = _targets.SelectMany(Leaves).ToList();
            var sizes = await Task.Run(() =>
            {
                var result = new long[leaves.Count];
                Parallel.For(0, leaves.Count, i => result[i] = Cleaner.Measure(leaves[i]));
                return result;
            });

            for (int i = 0; i < leaves.Count; i++)
            {
                leaves[i].Size = sizes[i];
                leaves[i].Scanned = true;
            }

            foreach (var target in _targets)
            {
                if (target.HasChildren) target.RecalculateSize();
                target.Scanned = true;
            }

            _lastScan = DateTime.Now;
            _sizesReady = true;
        }
        catch
        {
            _scanNote = "Could not measure some folders - try running as administrator";
        }
        finally
        {
            _busy = false;
            StopScanMotion();
            UpdateSummary();
            _ = Dispatcher.BeginInvoke(new Action(PlayListEntrance), DispatcherPriority.Loaded);
        }
    }

    void UpdateSummary()
    {
        var visible = ViewLeaves();
        var selected = visible.Where(t => t.IsSelected).ToList();
        long selectedTotal = selected.Sum(t => t.Size);
        long measuredTotal = visible.Sum(t => t.Size);
        int count = selected.Count(t => t.Size > 0);
        bool careful = selected.Any(t => !t.IsSafe && t.Size > 0);

        if (!_sizesReady)
        {
            _countTimer.Stop();
            _totalDisplayed = 0;
            TotalBig.Text = "—";
        }
        else
        {
            AnimateTotal(selectedTotal);
        }

        double ratio = measuredTotal > 0 ? (double)selectedTotal / measuredTotal : 0;
        AnimateMeter(ratio);
        MeterFill.SetResourceReference(Border.BackgroundProperty, careful ? "WarnBrush" : "AccentGrad");

        MeterCaption.Text = _busy
            ? "Measuring..."
            : measuredTotal > 0
                ? $"{Fmt.Bytes(selectedTotal)} of {Fmt.Bytes(measuredTotal)} measured"
                : _sizesReady ? "Nothing to measure" : "Measuring...";

        if (_busy)
            Hint.Text = "Measuring reclaimable space...";
        else if (_cleaning)
            Hint.Text = "Cleaning selected files...";
        else if (!string.IsNullOrEmpty(_scanNote))
            Hint.Text = _scanNote;
        else if (!_sizesReady)
            Hint.Text = "Ready to measure";
        else if (selected.Count == 0)
            Hint.Text = _deepView
                ? "Deep clean is optional - expand a category to pick apps"
                : "Nothing selected";
        else if (selectedTotal == 0)
            Hint.Text = measuredTotal == 0
                ? "Already clean - nothing worth deleting"
                : "Selected items have nothing to clean";
        else if (careful)
            Hint.Text = $"{count} {ItemWord(count)} · includes careful items - review first";
        else if (_deepView)
            Hint.Text = $"{count} {ItemWord(count)} · deep clean selected";
        else
            Hint.Text = $"{count} {ItemWord(count)} · safe files only";

        bool idle = !_busy && !_cleaning;
        RescanBtn.IsEnabled = idle;
        EverydayBtn.IsEnabled = idle;
        DeepCleanBtn.IsEnabled = idle;
        SelectSafeBtn.IsEnabled = idle && _deepView;
        CleanBtn.IsEnabled = idle && count > 0 && selectedTotal > 0;
        CleanBtn.Content = _cleaning
            ? "Cleaning..."
            : count > 0 ? $"Clean selected ({count})" : "Clean selected";
    }

    void AnimateTotal(long to)
    {
        if (Math.Abs(_totalDisplayed - to) < 0.5)
        {
            _countTimer.Stop();
            _totalDisplayed = to;
            TotalBig.Text = Fmt.Bytes(to);
            return;
        }

        _countFrom = _totalDisplayed;
        _countTo = to;
        _countStart = DateTime.UtcNow;
        _countMs = 420;
        _countTimer.Start();
    }

    void CountTimer_Tick(object sender, EventArgs e)
    {
        double p = Math.Clamp((DateTime.UtcNow - _countStart).TotalMilliseconds / _countMs, 0, 1);
        double eased = 1 - Math.Pow(1 - p, 3);
        _totalDisplayed = _countFrom + (_countTo - _countFrom) * eased;

        if (p >= 1)
        {
            _totalDisplayed = _countTo;
            TotalBig.Text = Fmt.Bytes(_countTo);
            _countTimer.Stop();
            return;
        }

        TotalBig.Text = Fmt.Bytes((long)Math.Round(_totalDisplayed));
    }

    void AnimateMeter(double ratio)
    {
        ratio = Math.Clamp(ratio, 0, 1);
        double from = double.IsNaN(MeterScale.ScaleX) ? 0 : MeterScale.ScaleX;

        MeterScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        MeterScale.ScaleX = from;

        if (Math.Abs(from - ratio) < 0.0005)
        {
            MeterScale.ScaleX = ratio;
            return;
        }

        MeterScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(from, ratio, TimeSpan.FromMilliseconds(460))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    void StartScanMotion()
    {
        if (_spinning) return;
        _spinning = true;

        ScanSweep.Visibility = Visibility.Visible;
        ScanSweep.Opacity = 1;

        double width = MeterTrack.ActualWidth > 40 ? MeterTrack.ActualWidth : 1000;
        SweepShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-190, width + 20, TimeSpan.FromMilliseconds(1300))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });

        RescanSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1100))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    void StopScanMotion()
    {
        if (!_spinning) return;
        _spinning = false;

        SweepShift.BeginAnimation(TranslateTransform.XProperty, null);
        SweepShift.X = -200;
        ScanSweep.Opacity = 0;
        ScanSweep.Visibility = Visibility.Collapsed;

        RescanSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        RescanSpin.Angle = 0;
    }

    void PlayListEntrance()
    {
        if (!IsVisible || CleanupList == null) return;
        CleanupList.UpdateLayout();

        var rows = new List<ListBoxItem>();
        CollectRows(CleanupList, rows);

        int index = 0;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        foreach (var row in rows)
        {
            if (!row.IsVisible) continue;

            if (row.RenderTransform is not TranslateTransform shift || shift.IsFrozen)
            {
                shift = new TranslateTransform();
                row.RenderTransform = shift;
            }

            row.BeginAnimation(OpacityProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            row.Opacity = 0;
            shift.Y = 12;

            var delay = TimeSpan.FromMilliseconds(Math.Min(index * 14, 112));
            row.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
            shift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(240))
                {
                    BeginTime = delay,
                    EasingFunction = ease
                });
            index++;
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

    static string ItemWord(int count) => count == 1 ? "item" : "items";

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    void Rescan_Click(object sender, RoutedEventArgs e)
    {
        _lastScan = DateTime.MinValue;
        _ = ScanAsync();
    }

    void Everyday_Click(object sender, RoutedEventArgs e) => SetDeepView(false);

    void DeepClean_Click(object sender, RoutedEventArgs e) => SetDeepView(true);

    void SetDeepView(bool deep)
    {
        if (_deepView == deep) return;
        _deepView = deep;
        ApplyViewChrome(animate: true);

        _view.Refresh();
        CleanupList.SelectedItem = null;
        UpdateSummary();
        _ = Dispatcher.BeginInvoke(new Action(PlayListEntrance), DispatcherPriority.Loaded);

        if (deep)
            App.Shell?.Toast("Deep clean · optional items - expand to pick apps");
    }

    void SelectSafe_Click(object sender, RoutedEventArgs e)
    {
        var safe = _targets.Where(t => t.IsDeep).SelectMany(Leaves)
            .Where(t => t.IsSafe && t.Size > 0)
            .ToList();
        foreach (var target in safe) target.IsChecked = true;
        UpdateSummary();

        App.Shell?.Toast(
            safe.Count == 0
                ? "No safe deep items have files to clean"
                : $"{safe.Count} safe deep items selected · review, then clean",
            safe.Count > 0);
    }

    async void Clean_Click(object sender, RoutedEventArgs e)
    {
        if (_cleaning) return;

        var selected = ViewLeaves().Where(t => t.IsSelected && t.Size > 0).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Nothing selected to clean", false);
            return;
        }

        bool careful = selected.Any(t => !t.IsSafe);
        bool deep = selected.Any(t => t.IsDeep);

        var details = selected.Select(t => $"{t.ConfirmName}  ·  {Fmt.Bytes(t.Size)}").ToList();
        details.Add($"Total: {Fmt.Bytes(selected.Sum(t => t.Size))}");

        var message = careful
            ? "Selected files will be deleted permanently, including diagnostic dumps. Files that are in use are skipped. Review the list before continuing."
            : deep
                ? "Only the categories and apps listed will have their optional caches, logs or leftovers deleted. Some games and apps may take longer the first time they rebuild. Settings, documents and personal data are kept. Files in use are skipped."
                : "Temporary and cached files will be deleted. Files that are in use are skipped automatically.";

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            careful ? "Delete selected files?" : deep ? "Run deep clean?" : "Clean selected files?",
            message,
            details,
            "Clean now", "Cancel", danger: careful);

        if (!ok) return;

        // An automatic clean may have started while the confirmation was open.
        if (!Cleaner.TryBeginRun())
        {
            App.Shell?.Toast("A cleanup is already running - try again in a moment", false);
            return;
        }

        _cleaning = true;
        StartScanMotion();
        UpdateSummary();

        long freed;
        try
        {
            freed = await Task.Run(() =>
            {
                long sum = 0;
                foreach (var target in selected) sum += Cleaner.Clean(target);
                return sum;
            });
        }
        finally
        {
            Cleaner.EndRun();
        }

        HistoryStore.Record("cleanup", $"Cleaned {Fmt.Bytes(freed)}",
            string.Join(", ", selected.Take(4).Select(t => t.ConfirmName)), "Cleanup");

        App.Shell?.Toast($"Freed {Fmt.Bytes(freed)}");
        _lastScan = DateTime.MinValue;
        _cleaning = false;
        await ScanAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }

    // ------------------------------------------------------------ auto clean

    void LoadAutoClean()
    {
        int hours = AutoClean.NormalizeHours(StateStore.State.CleanupAutoHours);
        AutoCleanOff.IsChecked = hours == 0;
        AutoClean6.IsChecked = hours == 6;
        AutoClean12.IsChecked = hours == 12;
        AutoClean24.IsChecked = hours == 24;
        RefreshAutoCleanStatus();
    }

    void RefreshAutoCleanStatus()
    {
        var now = DateTime.Now;
        AutoCleanStatus.Text = AutoClean.StatusText(now);
        string tip = AutoClean.StatusTooltip(now);
        AutoCleanStatus.ToolTip = tip;
        AutoCleanBar.ToolTip = tip;
    }

    void AutoClean_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton button || button.Tag is not string tag ||
            !int.TryParse(tag, out int hours)) return;

        hours = AutoClean.NormalizeHours(hours);
        int current = AutoClean.NormalizeHours(StateStore.State.CleanupAutoHours);
        if (hours == current)
        {
            LoadAutoClean();
            return;
        }

        if (hours == 0)
        {
            AutoClean.Configure(0, DateTime.Now);
            LoadAutoClean();
            App.Shell?.Toast("Auto clean is off");
            return;
        }

        string every = $"every {hours} hours";
        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"Turn on auto clean {every}?",
            "Vitals will clean safe Everyday items automatically while it is running: temporary files, browser caches, thumbnails, update and setup leftovers, and app crash dumps. Files in use are skipped. The Recycle Bin, Deep clean items and anything marked CAREFUL are never touched automatically.",
            new[]
            {
                $"Runs {every} while Vitals is open, including in the tray",
                "If Vitals is closed, the PC is asleep or Gaming mode is on, it catches up on the next check",
                "A calm notice shows what was freed and History records each run",
                "Off is one click away on this same switch"
            },
            "Turn on auto clean", "Cancel", danger: false);

        if (!ok)
        {
            // Put the pills back on the saved choice.
            LoadAutoClean();
            return;
        }

        AutoClean.Configure(hours, DateTime.Now);
        LoadAutoClean();
        App.Shell?.Toast($"Auto clean on · {every} · next clean in {hours}h");
    }

    void OnAutoCleaned(AutoCleanResult result)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            LoadAutoClean();
            _lastScan = DateTime.MinValue;
            if (!IsVisible) return;
            _ = ScanAsync();
            App.Shell?.DashboardPage.OnRefresh();
        }));
    }

    /// <summary>Expands every deep category with children (render harness only).</summary>
    public void ExpandDeepForRender()
    {
        foreach (var target in _targets.Where(t => t.IsDeep && t.HasChildren))
            target.IsExpanded = true;
    }
}
