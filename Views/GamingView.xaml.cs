using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class GamingView : UserControl, IPage
{
    const string PingHost = "1.1.1.1";

    List<ProcessGroup> _apps = new();
    bool _busy;

    GameInfo _game;
    bool _detectBusy;
    bool _checksBusy;
    bool _checksDirty;

    readonly DispatcherTimer _timer;
    readonly Queue<double> _cpuHistory = new();
    readonly Queue<double> _gpuHistory = new();
    readonly Queue<double> _ramHistory = new();
    readonly Queue<double> _netHistory = new();

    bool _tickBusy;
    bool _pingBusy;
    int? _pingMs;
    int _tick;
    int _shownCpu = -1;
    int _shownGpu = -1;
    int _shownRam = -1;
    int _shownNet = -1;

    bool ParkMode => !string.Equals(StateStore.State.BoostMode, "close", StringComparison.OrdinalIgnoreCase);

    public GamingView()
    {
        InitializeComponent();
        LoadBoostMode();

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => HudTick();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _timer.Start();
                UpdateHud();
            }
            else
            {
                _timer.Stop();
            }
        };

        Unloaded += (_, _) => _timer.Stop();
    }

    public void OnActivated()
    {
        PlayEntrance();
        RefreshStatus();
        UpdateHud();
        _timer.Start();
        _ = LoadAppsAsync();
        _ = DetectGameAsync();
        RefreshChecks();
        _ = PingTickAsync();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(50, 140, 300, 11, GamingHero, HudCard, PreflightCard, AppsCard);
    }

    public void OnRefresh()
    {
        RefreshStatus();
        UpdateHud();
        _ = LoadAppsAsync();
        _ = DetectGameAsync();
        RefreshChecks();
        _ = PingTickAsync();
    }

    // ------------------------------------------------------------- live HUD

    void HudTick()
    {
        if (!IsVisible || _tickBusy) return;

        _tickBusy = true;
        try
        {
            UpdateHud();
            if (GamingMode.IsActive)
                StatusChipText.Text = "Active · " + ShortElapsed(DateTime.Now - GamingMode.Session.StartedAt);
        }
        finally
        {
            _tickBusy = false;
        }
    }

    void UpdateHud()
    {
        var sample = GamingProbe.Sample();

        Push(_cpuHistory, sample.Cpu);
        int cpuFrom = _shownCpu < 0 ? 0 : _shownCpu;
        _shownCpu = (int)Math.Round(sample.Cpu);
        Motion.CountTo(CpuValue, cpuFrom, _shownCpu, 360);
        CpuValue.Foreground = LoadBrush(sample.Cpu, 60, 85);
        CpuDot.Fill = CpuValue.Foreground;
        CpuSub.Text = "system load";
        CpuSpark.Values = _cpuHistory.ToArray();

        if (sample.Gpu.HasValue)
        {
            Push(_gpuHistory, sample.Gpu.Value);
            int gpuFrom = _shownGpu < 0 ? 0 : _shownGpu;
            _shownGpu = (int)Math.Round(sample.Gpu.Value);
            Motion.CountTo(GpuValue, gpuFrom, _shownGpu, 360);
            GpuValue.Foreground = LoadBrush(sample.Gpu.Value, 60, 85);
            GpuDot.Fill = GpuValue.Foreground;
        }
        else
        {
            _shownGpu = -1;
            GpuValue.Text = "—";
            GpuValue.Foreground = Theme.TextDim;
            GpuDot.Fill = Theme.TextDim;
        }
        GpuSpark.Values = _gpuHistory.ToArray();

        var route = GpuRouting.Detect(_game);
        UpdateRoute(route);
        GpuSub.Text = RouteSubtitle(route, sample.Gpu.HasValue);

        Push(_ramHistory, sample.RamPercent);
        int ramFrom = _shownRam < 0 ? 0 : _shownRam;
        _shownRam = (int)Math.Round(sample.RamPercent);
        Motion.CountTo(RamValue, ramFrom, _shownRam, 360);
        RamValue.Foreground = LoadBrush(sample.RamPercent, 75, 88);
        RamDot.Fill = RamValue.Foreground;
        RamSub.Text = $"{Fmt.Bytes(sample.RamUsed)} / {Fmt.Bytes(sample.RamTotal)}";
        RamSpark.Values = _ramHistory.ToArray();

        if (_pingMs.HasValue)
        {
            int netFrom = _shownNet < 0 ? 0 : _shownNet;
            _shownNet = _pingMs.Value;
            Motion.CountTo(NetValue, netFrom, _shownNet, 360);
            NetValue.Foreground = PingBrush(_pingMs.Value);
            NetSub.Text = "latency to " + PingHost;
        }
        else
        {
            _shownNet = -1;
            NetValue.Text = "—";
            NetValue.Foreground = Theme.TextDim;
            NetSub.Text = _pingBusy ? "testing…" : "latency to " + PingHost;
        }
        NetSpark.Values = _netHistory.ToArray();

        UpdateTemp(CpuTempValue, CpuTempDot, sample.CpuTemp, 75, 88);
        CpuTempHint.Text = sample.CpuTemp.HasValue ? "package" : "no sensor";

        UpdateTemp(GpuTempValue, GpuTempDot, sample.GpuTemp, 75, 88);
        GpuTempHint.Text = sample.GpuTemp.HasValue ? "core" : "no sensor";

        UpdateTemp(SystemTempValue, SystemTempDot, sample.SystemTemp, 60, 75);
        SystemTempHint.Text = sample.SystemTemp.HasValue ? "board" : "no sensor";

        // Ping roughly every 6 seconds so we do not spam the network.
        if (++_tick % 4 == 0) _ = PingTickAsync();
    }

    async Task PingTickAsync()
    {
        if (_pingBusy) return;
        _pingBusy = true;

        try
        {
            var ms = await GamingProbe.PingAsync(PingHost);
            if (ms.HasValue)
            {
                _pingMs = ms;
                Push(_netHistory, ms.Value);
                int netFrom = _shownNet < 0 ? 0 : _shownNet;
                _shownNet = ms.Value;
                Motion.CountTo(NetValue, netFrom, _shownNet, 360);
                NetValue.Foreground = PingBrush(ms.Value);
                NetSub.Text = "latency to " + PingHost;
                NetSpark.Values = _netHistory.ToArray();
            }
            else
            {
                NetSub.Text = "no reply";
            }
        }
        finally
        {
            _pingBusy = false;
        }
    }

    static void Push(Queue<double> queue, double value, int max = 40)
    {
        queue.Enqueue(value);
        while (queue.Count > max) queue.Dequeue();
    }

    static Brush LoadBrush(double value, double warn, double danger)
        => value >= danger ? Theme.Danger : value >= warn ? Theme.Warn : Theme.Safe;

    static void UpdateTemp(TextBlock value, Ellipse dot, double? temp, double warn, double danger)
    {
        if (temp.HasValue)
        {
            var brush = LoadBrush(temp.Value, warn, danger);
            value.Text = temp.Value.ToString("0");
            value.Foreground = brush;
            dot.Fill = brush;
        }
        else
        {
            value.Text = "—";
            value.Foreground = Theme.TextDim;
            dot.Fill = Theme.TextDim;
        }
    }

    static Brush PingBrush(int ms)
        => ms >= 90 ? Theme.Danger : ms >= 40 ? Theme.Warn : Theme.Safe;

    void UpdateRoute(GpuRoute route)
    {
        if (route.Kind == GpuRouteKind.Unavailable)
        {
            GpuRouteChip.Visibility = Visibility.Collapsed;
            return;
        }

        GpuRouteChip.Visibility = Visibility.Visible;
        GpuRouteText.Text = route.Chip;
        GpuRouteText.Foreground = route.Warn ? Theme.Warn : Theme.Muted;
        GpuRouteDot.Fill = route.Warn ? Theme.Warn
            : route.Kind == GpuRouteKind.Nvidia ? Theme.Safe
            : Theme.TextDim;
    }

    static string RouteSubtitle(GpuRoute route, bool hasGpu)
    {
        if (!hasGpu) return "not available";

        double usage = route.Usage ?? 0;

        return route.Kind switch
        {
            GpuRouteKind.Nvidia => $"{route.Name} · game {usage:0}%",
            GpuRouteKind.Integrated => $"{route.Name} · game {usage:0}%",
            GpuRouteKind.Idle => $"{route.Name} · no game",
            GpuRouteKind.Waiting => $"{route.Name} · waiting",
            _ => "3D engine"
        };
    }

    void LoadBoostMode()
    {
        bool park = ParkMode;
        ParkModePill.IsChecked = park;
        CloseModePill.IsChecked = !park;
        UpdateAppsCopy();
        UpdateSelection();
    }

    void UpdateAppsCopy()
    {
        bool park = ParkMode;

        AppsTitle.Text = park ? "PARK WHEN BOOSTING" : "CLOSE WHEN BOOSTING";
        AppsSub.Text = park
            ? "Keep apps open, but give the game priority."
            : "Pick apps you do not need while playing.";
        AppsHint.Text = park
            ? "Parking keeps your apps open and reversible."
            : "Closing an app loses unsaved work.";
    }

    void BoostMode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton button || button.Tag is not string mode) return;

        StateStore.State.BoostMode = mode;
        StateStore.Save();
        UpdateAppsCopy();
        UpdateSelection();
    }

    // -------------------------------------------------------------- status

    void RefreshStatus()
    {
        bool active = GamingMode.IsActive;
        var session = GamingMode.Session;

        StatusBig.Text = active ? "On" : "Off";
        StatusChipText.Text = active ? "Active" : "Standby";
        StatusChipText.Foreground = active ? Theme.Safe : Theme.Muted;

        StatusHint.Text = active
            ? $"Boosted {DescribeElapsed(session.StartedAt)}. End the session to restore your settings."
            : "Apply a fast, focused profile before you launch a game.";

        BoostBtn.Content = active ? "Boost again" : "Boost for gaming";
        RevertBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

        if (active)
            StatusChipText.Text = "Active · " + ShortElapsed(DateTime.Now - session.StartedAt);

        string plan = Tweaks.GetActivePowerPlan();
        bool planBoosted = active && plan == Tweaks.HighPerformance;
        bool modeBoosted = active && GamingMode.IsGameModeOn;

        PlanIcon.Foreground = planBoosted ? Theme.Safe : Theme.TextDim;
        PlanCardTitle.Text = planBoosted ? "High performance" : "Power plan normal";
        PlanCardHint.Text = planBoosted
            ? "Power plan set for speed"
            : "Boost to switch to high performance";

        ModeIcon.Foreground = modeBoosted ? Theme.Safe : Theme.TextDim;
        ModeCardTitle.Text = modeBoosted ? "Game Mode boosted" : "Game Mode off";
        ModeCardHint.Text = modeBoosted
            ? "Capture off while boosting"
            : "Boost to tune Game Mode and capture";

        RamIcon.Foreground = active ? Theme.Safe : Theme.TextDim;
        RamCardTitle.Text = active ? "Memory refreshed" : "Memory untouched";
        RamCardHint.Text = active ? "Idle pages released" : "Boost to release idle pages";

        UpdateLastSession();
    }

    void UpdateLastSession()
    {
        var last = StateStore.State.LastSession;
        if (last == null || last.EndedAt == default)
        {
            LastSessionBar.Visibility = Visibility.Collapsed;
            return;
        }

        var parts = new List<string>();
        if (last.Interrupted) parts.Add("PC restarted mid-session");
        else if (last.DurationMinutes > 0) parts.Add(ShortDuration(last.DurationMinutes));
        if (last.FreedRam > 0) parts.Add($"{Fmt.Bytes(last.FreedRam)} freed");
        if (last.ParkedApps > 0) parts.Add($"{last.ParkedApps} app{(last.ParkedApps == 1 ? "" : "s")} parked");
        if (last.ClosedApps > 0) parts.Add($"{last.ClosedApps} app{(last.ClosedApps == 1 ? "" : "s")} closed");
        parts.Add(last.SettingsRestored > 0 ? "settings restored" : "session ended");
        if (!string.IsNullOrWhiteSpace(last.Game)) parts.Add(last.Game);

        LastSessionText.Text = "Last session · " + string.Join(" · ", parts);
        LastSessionBar.Visibility = Visibility.Visible;
    }

    // ------------------------------------------------------------- detection

    async Task DetectGameAsync()
    {
        if (_detectBusy) return;
        _detectBusy = true;
        GameChipText.Text = "Scanning for games…";
        GameDot.Fill = Theme.TextDim;

        try
        {
            var game = await Task.Run(() => GameDetector.Detect());
            _game = game;

            if (game != null)
            {
                GameChipText.Text = "Game detected · " + game.Name;
                GameDot.Fill = Theme.Safe;
                if (!GamingMode.IsActive)
                    BoostBtn.Content = "Boost for " + Trim(game.Name, 18);
            }
            else
            {
                GameChipText.Text = "No game running";
                GameDot.Fill = Theme.TextDim;
                if (!GamingMode.IsActive)
                    BoostBtn.Content = "Boost for gaming";
            }
        }
        catch
        {
            GameChipText.Text = "Game scan failed";
        }
        finally
        {
            _detectBusy = false;
        }

        UpdateHud();
        RefreshChecks();
    }

    static string Trim(string text, int max)
        => string.IsNullOrEmpty(text) || text.Length <= max
            ? text
            : text.Substring(0, max - 1) + "…";

    // -------------------------------------------------------------- pre-flight

    async void RefreshChecks()
    {
        if (_checksBusy)
        {
            _checksDirty = true;
            return;
        }

        _checksBusy = true;
        CheckSummary.Text = "Checking your setup…";

        try
        {
            var game = _game;
            var ping = _pingMs;
            var checks = await Task.Run(() => GamingAdvisor.Build(game, ping));
            ApplyChecks(checks);
        }
        catch
        {
            CheckSummary.Text = "Could not run checks";
        }
        finally
        {
            _checksBusy = false;
            if (_checksDirty)
            {
                _checksDirty = false;
                RefreshChecks();
            }
        }
    }

    void ApplyChecks(List<GamingCheck> checks)
    {
        int passed = checks.Count(c => c.State == CheckState.Pass);
        int warn = checks.Count(c => c.State == CheckState.Warn || c.State == CheckState.Fail);

        CheckSummary.Text = warn == 0
            ? $"{passed} checks passed - ready to play"
            : $"{warn} thing{(warn == 1 ? "" : "s")} to improve · {passed} passed";

        var shown = checks.Where(c => c.State != CheckState.Pass).ToList();
        if (shown.Count == 0)
        {
            shown.Add(new GamingCheck
            {
                Key = "ready",
                Title = "Everything looks ready",
                Detail = "Boost, launch your game and enjoy.",
                State = CheckState.Pass
            });
        }

        CheckList.ItemsSource = shown;

        _ = Dispatcher.BeginInvoke(new Action(() => Motion.PlayListEntrance(CheckList, 16, 80)),
            DispatcherPriority.Loaded);
    }

    void CheckFix_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string key) return;

        switch (key)
        {
            case "elevate":
                if (Admin.RelaunchElevated()) Application.Current.Shutdown();
                else App.Shell?.Toast("Administrator launch was cancelled", false);
                break;

            case "trim":
                _ = TrimMemoryAsync();
                break;

            case "cleanup":
                App.Shell?.Navigate(4);
                break;

            case "graphics":
                try
                {
                    Process.Start(new ProcessStartInfo("ms-settings:display-advancedgraphics")
                    {
                        UseShellExecute = true
                    });
                }
                catch
                {
                    App.Shell?.Toast("Could not open Windows graphics settings", false);
                }
                break;

            case "latency":
                PingTest_Click(sender, e);
                break;

            case "boost":
                Boost_Click(sender, e);
                break;
        }
    }

    async Task TrimMemoryAsync()
    {
        App.Shell?.Toast("Releasing idle memory…");
        var result = await Task.Run(() => Tweaks.TrimMemory());
        App.Shell?.Toast($"Freed {Fmt.Bytes(result.freed)} from {result.touched} processes");
        UpdateHud();
        RefreshChecks();
    }

    async void Recheck_Click(object sender, RoutedEventArgs e)
    {
        App.Shell?.Toast("Rechecking your setup");
        await DetectGameAsync();
        RefreshChecks();
    }

    async void PingTest_Click(object sender, RoutedEventArgs e)
    {
        if (_pingBusy) return;
        _pingBusy = true;
        PingTestBtn.IsEnabled = false;
        NetSub.Text = "testing…";

        try
        {
            var summary = await GamingProbe.PingSeriesAsync(PingHost, 8);

            if (!summary.Ok)
            {
                NetSub.Text = summary.Error ?? "no reply";
                NetValue.Text = "—";
                NetValue.Foreground = Theme.TextDim;
                App.Shell?.Toast("Latency test got no reply", false);
            }
            else
            {
                _pingMs = summary.Avg;
                Push(_netHistory, summary.Avg);
                NetValue.Text = summary.Avg.ToString();
                NetValue.Foreground = PingBrush(summary.Avg);
                NetSub.Text = $"avg {summary.Avg} ms · jitter {summary.Jitter} ms";
                NetSpark.Values = _netHistory.ToArray();
                App.Shell?.Toast(
                    $"Latency {summary.Avg} ms · jitter {summary.Jitter} ms · {summary.Min}-{summary.Max} ms");
            }
        }
        finally
        {
            _pingBusy = false;
            PingTestBtn.IsEnabled = true;
            RefreshChecks();
        }
    }

    // -------------------------------------------------------------- apps list

    async Task LoadAppsAsync()
    {
        try
        {
            var apps = await Task.Run(() =>
                ProcessScanner.Scan(300, 150L * 1024 * 1024)
                    .Where(p => p.CanEnd)
                    .Where(p => !p.Name.Equals("vitals", StringComparison.OrdinalIgnoreCase))
                    .Take(10)
                    .ToList());

            _apps = apps;
            AppList.ItemsSource = apps;
            EmptyText.Visibility = apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSelection();

            if (apps.Count > 0)
                _ = Dispatcher.BeginInvoke(new Action(() => Motion.PlayListEntrance(AppList, 16, 80)),
                    DispatcherPriority.Loaded);
        }
        catch
        {
            EmptyText.Visibility = Visibility.Visible;
        }
    }

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSelection();

    void UpdateSelection()
    {
        var picked = _apps.Where(a => a.IsSelected).ToList();
        if (picked.Count == 0)
        {
            SelectionText.Text = ParkMode
                ? "No apps selected - boost won't park anything"
                : "No apps selected - boost won't close anything";
            return;
        }

        long memory = picked.Sum(a => a.Memory);
        SelectionText.Text = ParkMode
            ? $"{picked.Count} app{(picked.Count == 1 ? "" : "s")} will park · about {Fmt.Bytes(memory)} kept open"
            : $"{picked.Count} app{(picked.Count == 1 ? "" : "s")} will close · about {Fmt.Bytes(memory)} freed";
    }

    void Rescan_Click(object sender, RoutedEventArgs e) => _ = LoadAppsAsync();

    // -------------------------------------------------------------- boost / revert

    async void Boost_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var selected = _apps.Where(a => a.IsSelected).ToList();
        bool park = ParkMode;
        var gameName = _game?.Name;

        var details = new List<string>
        {
            "Power plan  →  High performance",
            "Windows Game Mode  →  On",
            "Background recording  →  Off",
            "Idle memory released"
        };

        if (!string.IsNullOrWhiteSpace(gameName))
            details.Insert(0, $"Tuned for  →  {gameName}");

        if (selected.Count > 0)
        {
            details.Add("");
            details.Add(park ? "Park now (nothing closes):" : "Close now:");
            details.AddRange(selected.Take(6).Select(a => park
                ? $"  {a.DisplayName}  ·  {a.MemoryText} kept open"
                : $"  {a.DisplayName}  ·  {a.MemoryText}"));
            if (selected.Count > 6) details.Add($"  ...and {selected.Count - 6} more");
        }

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            GamingMode.IsActive ? "Re-apply gaming mode?" : "Boost for gaming?",
            park
                ? "Vitals parks the apps you pick in Windows efficiency mode, so they stay open but give the game priority. Every setting and parked app is restored when you end the session."
                : "Vitals applies a fast profile for the next few hours. Nothing is uninstalled and every setting is restored when you end the session.",
            details,
            "Boost now", "Cancel", danger: false);

        if (!ok) return;

        _busy = true;
        BoostBtn.IsEnabled = false;
        BoostBtn.Content = "Boosting...";

        try
        {
            var result = await Task.Run(() => GamingMode.Apply(selected, park, gameName));
            RefreshStatus();
            UpdateHud();
            RefreshChecks();

            HistoryStore.Record("game",
                string.IsNullOrWhiteSpace(gameName) ? "Gaming boost applied" : $"Gaming boost for {gameName}",
                string.Join(" · ", new[]
                {
                    park ? "apps parked, not closed" : "selected apps closed",
                    result.FreedRam > 0 ? $"{Fmt.Bytes(result.FreedRam)} RAM released" : null,
                    result.PlanChanged ? "high performance plan" : null
                }.Where(x => x != null)), "Gaming mode");

            var parts = new List<string>();
            if (result.FreedRam > 0) parts.Add($"{Fmt.Bytes(result.FreedRam)} RAM freed");

            if (park)
            {
                if (result.ParkedApps > 0)
                    parts.Add($"{result.ParkedApps} app{(result.ParkedApps == 1 ? "" : "s")} parked");
                if (result.ParkSkipped > 0)
                    parts.Add($"{result.ParkSkipped} left alone");
            }
            else if (result.ClosedApps > 0)
            {
                parts.Add($"{result.ClosedApps} app{(result.ClosedApps == 1 ? "" : "s")} closed");
            }

            parts.Add("Game Mode on");

            if (!result.PlanChanged && !result.Elevated)
                App.Shell?.Toast("Boosted - run as administrator for the power plan", false);
            else
                App.Shell?.Toast("Gaming mode on · " + string.Join(" · ", parts));
        }
        finally
        {
            _busy = false;
            BoostBtn.IsEnabled = true;
            BoostBtn.Content = GamingMode.IsActive
                ? "Boost again"
                : string.IsNullOrWhiteSpace(gameName) ? "Boost for gaming" : "Boost for " + Trim(gameName, 18);
        }
    }

    async void Revert_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var session = GamingMode.Session;
        var details = new List<string>();
        if (session.PlanChanged && !string.IsNullOrEmpty(session.PreviousPlan))
            details.Add("Power plan restored to your previous choice");
        details.Add("Windows Game Mode and background recording restored");
        if (session.ParkedApps.Count > 0)
            details.Add($"{session.ParkedApps.Count} parked app{(session.ParkedApps.Count == 1 ? "" : "s")} return to normal speed - nothing closes");
        if (session.ClosedApps.Count > 0)
            details.Add("Closed apps stay closed - reopen them when you need them");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            "End gaming session?",
            "Vitals puts the power plan and Windows settings back the way they were.",
            details,
            "End session", "Keep playing", danger: false);

        if (!ok) return;

        _busy = true;
        RevertBtn.IsEnabled = false;
        BoostBtn.IsEnabled = false;

        try
        {
            var result = await Task.Run(GamingMode.Revert);
            RefreshStatus();
            UpdateHud();
            RefreshChecks();
            _ = DetectGameAsync();

            HistoryStore.Record("game", "Gaming session ended",
                $"{result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} restored · settings back to normal",
                "Gaming mode");

            string message;
            if (result.ParkedRestored > 0)
                message = $"Session ended · {result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} back to normal";
            else if (result.PlanRestored || result.SettingsRestored > 0)
                message = "Gaming session ended · settings restored";
            else
                message = "Session ended · power plan was already back to normal";

            App.Shell?.Toast(message);
        }
        finally
        {
            _busy = false;
            RevertBtn.IsEnabled = true;
            BoostBtn.IsEnabled = true;
        }
    }

    // -------------------------------------------------------------- helpers

    static string DescribeElapsed(DateTime started)
    {
        var span = DateTime.Now - started;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes} min ago";
        return $"{(int)span.TotalHours}h {span.Minutes}m ago";
    }

    static string ShortElapsed(TimeSpan span)
    {
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m";
        return $"{(int)span.TotalHours}h {span.Minutes}m";
    }

    static string ShortDuration(int minutes)
    {
        if (minutes < 60) return $"{minutes}m";
        return $"{minutes / 60}h {minutes % 60}m";
    }
}
