using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class DashboardView : UserControl, IPage
{
    DateTime _lastAdvice = DateTime.MinValue;
    bool _busy;
    long _tempBytes = -1;
    MetricsSnapshot _last;
    int _shownHealth = -1;
    long _shownRam = -1;
    double _shownRamPercent = -1;

    public DashboardView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            PlayEntrance();
            if (_lastAdvice == DateTime.MinValue) RefreshAdvice();
        };
    }

    public void OnActivated()
    {
        PlayEntrance();
        if (DateTime.Now - _lastAdvice > TimeSpan.FromSeconds(45))
            RefreshAdvice();
    }

    void PlayEntrance()
    {
        var items = new List<FrameworkElement> { HealthCard, ActivityCard, AdviceCard };
        foreach (var child in QuickRow.Children)
            if (child is FrameworkElement tile) items.Add(tile);
        items.Add(TopCard);
        Motion.PlayEntrance(38, 190, 330, 13, items.ToArray());
    }

    public void OnRefresh()
    {
        _lastAdvice = DateTime.MinValue;
        RefreshAdvice();
    }

    public void OnMetrics(MetricsSnapshot s)
    {
        _last = s;

        long ramFrom = _shownRam < 0 ? 0 : _shownRam;
        _shownRam = s.RamUsed;
        Motion.CountTo(RamBig, ramFrom, s.RamUsed, v => Fmt.Bytes((long)Math.Round(v)), 480);
        RamTotalText.Text = $"of {Fmt.Bytes(s.RamTotal)}";

        double percentFrom = _shownRamPercent < 0 ? 0 : _shownRamPercent;
        _shownRamPercent = s.RamPercent;
        Motion.AnimateValue(RamMeter, Meter.ValueProperty, percentFrom, s.RamPercent, 440);

        TileMemValue.Text = Fmt.Bytes(s.RamUsed);
        TileMemSub.Text = $"{s.RamPercent:0}% of {Fmt.Bytes(s.RamTotal)}";

        UpdateHealth(s);
        UpdateActivity(s);
        UpdateCleanupTile();
    }

    // ---------------------------------------------------------------- health

    static int HealthScore(MetricsSnapshot s)
    {
        double diskUsed = s.DiskTotal > 0 ? 100.0 * (s.DiskTotal - s.DiskFree) / s.DiskTotal : 0;

        double penalty = 0;
        penalty += Math.Clamp((s.RamPercent - 45) * 1.10, 0, 42);
        penalty += Math.Clamp((s.Cpu - 45) * 0.55, 0, 26);
        penalty += Math.Clamp((diskUsed - 70) * 0.70, 0, 24);

        return (int)Math.Clamp(Math.Round(100 - penalty), 1, 100);
    }

    void UpdateHealth(MetricsSnapshot s)
    {
        int score = HealthScore(s);
        int from = _shownHealth < 0 ? 0 : _shownHealth;
        _shownHealth = score;
        Motion.CountTo(HealthScoreText, from, score, 440);
        Motion.AnimateValue(HealthGauge, RingGauge.ValueProperty, from, score, 560);

        var (label, brush) = score >= 85 ? ("Excellent", (Brush)Theme.Safe)
            : score >= 70 ? ("Good", Theme.Safe)
            : score >= 50 ? ("Fair", Theme.Warn)
            : ("Needs attention", Theme.Danger);

        HealthDot.Fill = brush;
        HealthBadgeText.Text = label;
        HealthBadgeText.Foreground = brush;

        bool lowDisk = s.DiskTotal > 0 &&
                       (s.DiskFree < 10L * 1024 * 1024 * 1024 ||
                        100.0 * s.DiskFree / s.DiskTotal <= 8);

        if (lowDisk)
        {
            HealthTitle.Text = "Drive is running low on space";
            HealthSub.Text = $"Only {Fmt.Bytes(s.DiskFree)} free. Open Storage to see what is using space.";
        }
        else if (s.RamPercent >= 88)
        {
            HealthTitle.Text = "Memory is under pressure";
            HealthSub.Text = "Close a heavy app or free up RAM to bring responsiveness back.";
        }
        else if (s.RamPercent >= 72)
        {
            HealthTitle.Text = "Memory is getting full";
            HealthSub.Text = "A quick clean-up will keep everything running smoothly.";
        }
        else if (s.Cpu > 85)
        {
            HealthTitle.Text = "Processor is working hard";
            HealthSub.Text = "That is often fine under load. See what is using it in Memory.";
        }
        else
        {
            HealthTitle.Text = "Everything looks healthy";
            HealthSub.Text = "Windows has plenty of room to breathe right now.";
        }
    }

    // -------------------------------------------------------------- activity

    void UpdateActivity(MetricsSnapshot s)
    {
        var metrics = App.Shell?.Metrics;

        if (metrics != null) CpuSpark.Values = metrics.CpuHistory;
        CpuNow.Text = $"{s.Cpu:0}%";
        CpuPeak.Text = PeakText(metrics?.CpuHistory);

        if (metrics != null) RamSpark.Values = metrics.RamHistory;
        RamNow.Text = $"{s.RamPercent:0}%";
        RamPeak.Text = PeakText(metrics?.RamHistory);

        if (s.Gpu.HasValue)
        {
            if (metrics != null) GpuSpark.Values = metrics.GpuHistory;
            GpuNow.Text = $"{s.Gpu.Value:0}%";
            GpuPeak.Text = PeakText(metrics?.GpuHistory);
        }
        else
        {
            GpuNow.Text = "—";
            GpuPeak.Text = "n/a";
        }

        ActivityFoot.Text = $"down {Fmt.Rate(s.NetDown)} · up {Fmt.Rate(s.NetUp)} · {Fmt.Uptime(s.Uptime)} uptime";
    }

    static string PeakText(double[] history)
    {
        double peak = 0;
        if (history != null)
            foreach (var v in history)
                if (v > peak) peak = v;
        return peak >= 0.5 ? $"peak {peak:0}%" : "";
    }

    void UpdateCleanupTile()
    {
        if (_tempBytes < 0) return;

        string free = _last != null && _last.DiskTotal > 0 ? Fmt.Bytes(_last.DiskFree) : null;

        TileCleanValue.Text = _tempBytes > 0 ? Fmt.Bytes(_tempBytes) : "Clean";
        TileCleanSub.Text = _tempBytes > 0
            ? (free != null ? $"{free} free · tap to review" : "tap to review")
            : "nothing worth deleting";
    }

    // ---------------------------------------------------------------- advice

    async void RefreshAdvice()
    {
        if (_busy) return;
        _busy = true;
        AdviceState.Text = "Analysing...";

        try
        {
            var data = await Task.Run(() =>
            {
                var cpu = ProcessUsageProbe.Sample(800);
                var startup = StartupManager.GetItems();
                var procs = ProcessScanner.Scan(12).Where(p => !p.Protected).Take(7).ToList();
                long temp = Cleaner.QuickMeasure();

                var hog = cpu.ByCpu.FirstOrDefault(r =>
                    !ProcessScanner.IsProtectedName(r.Name) &&
                    !r.Name.Equals("vitals", StringComparison.OrdinalIgnoreCase));

                return (TopName: hog?.Name, TopCpu: hog?.Cpu ?? 0,
                        Startup: startup.Count(i => i.Enabled), Procs: procs, Temp: temp);
            });

            AdviceServicesTitle.Text = data.TopCpu >= 10
                ? $"{data.TopName} is using {data.TopCpu:0}% CPU"
                : "CPU load is calm right now";
            AdviceServicesSub.Text = data.TopCpu >= 10
                ? "Calm it down or close it to free the processor"
                : "Nothing is competing for the processor";

            AdviceStartupTitle.Text = data.Startup > 0
                ? $"{data.Startup} apps start with Windows"
                : "Nothing starts with Windows";
            AdviceStartupSub.Text = data.Startup > 0
                ? "Turn off the ones you don't need every day"
                : "Fastest possible boot already";

            AdviceCleanupTitle.Text = data.Temp > 0
                ? $"{Fmt.Bytes(data.Temp)} of temporary files"
                : "Temporary files are already clean";
            AdviceCleanupSub.Text = data.Temp > 0
                ? "Safe to remove - nothing personal is touched"
                : "Nothing worth deleting right now";

            // quick tiles
            _tempBytes = data.Temp;
            UpdateCleanupTile();

            TileSvcValue.Text = data.TopCpu >= 1
                ? $"{data.TopCpu:0}% top app"
                : "Calm";
            TileSvcSub.Text = data.TopCpu >= 1
                ? $"{data.TopName} is the busiest"
                : "nothing heavy right now";

            TileStartValue.Text = data.Startup > 0
                ? $"{data.Startup} at boot"
                : "Clean boot";
            TileStartSub.Text = data.Startup > 0
                ? "launch with Windows · review"
                : "nothing starts with Windows";

            bool gaming = GamingMode.IsActive;
            string gameName = gaming ? GamingMode.Session?.Game : null;
            TileGameValue.Text = gaming ? "Session active" : "Ready to boost";
            TileGameSub.Text = gaming
                ? (string.IsNullOrWhiteSpace(gameName) ? "gaming mode is on" : gameName)
                : "park apps for more FPS";

            AdviceGameTitle.Text = gaming ? "Gaming session is on" : "Ready to boost a game";
            AdviceGameSub.Text = gaming
                ? (string.IsNullOrWhiteSpace(gameName) ? "Parking and right-GPU guard are active" : $"{gameName} · playing on the right GPU")
                : "Park background apps and keep the right GPU";

            TopList.ItemsSource = data.Procs;
            if (data.Procs.Count > 0)
                RamHint.Text = $"{data.Procs[0].DisplayName} is the largest at {data.Procs[0].MemoryText}";

            AdviceState.Text = data.TopCpu >= 10 || data.Temp > 0 ? "Suggestions ready" : "All clear";
            _lastAdvice = DateTime.Now;
        }
        catch
        {
            AdviceState.Text = "Could not analyse";
        }
        finally
        {
            _busy = false;
        }
    }

    // --------------------------------------------------------------- actions

    async void Trim_Click(object sender, RoutedEventArgs e)
    {
        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            "Free up RAM now?",
            "Vitals asks Windows to release idle memory back to the system. Open apps may reload data from disk briefly afterwards.",
            new[] { "Nothing is closed or uninstalled", "Best used when a few apps are idle" },
            "Free memory", "Cancel", danger: false);

        if (!ok) return;

        var result = await Task.Run(() => Tweaks.TrimMemory());
        App.Shell?.Toast($"Freed {Fmt.Bytes(result.freed)} from {result.touched} processes");
        OnRefresh();
    }

    void GoServices_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(2);
    void GoGpu_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(11);
    void GoStartup_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(3);
    void GoCleanup_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(4);
    void GoOptimize_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(5);
    void GoMemory_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(1);
    void GoGaming_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(6);
    void GoDiagnose_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(8);
    void GoHistory_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);
}
