using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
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

    bool _lastActive;
    string _profileKey;
    GameProfile _profile;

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
        LoadAutoClean();
        LoadAutoHelp();
        _lastActive = GamingMode.IsActive;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _timer.Tick += (_, _) => HudTick();
        GamingAutoTrim.Trimmed += OnAutoTrimmed;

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
            // Automatic help can start or end a session while this page is
            // open; keep the hero, checklist and last-session bar in step.
            bool active = GamingMode.IsActive;
            if (active != _lastActive)
            {
                _lastActive = active;
                RefreshStatus();
                RefreshChecks();
                _ = DetectGameAsync();
            }

            UpdateHud();
            if (GamingMode.IsActive)
                StatusChipText.Text = "Active · " + ShortElapsed(DateTime.Now - GamingMode.Session.StartedAt);
            UpdateAutoCleanStatus();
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

        if (sample.VramTotal is long vramTotal && vramTotal > 0 && sample.VramUsed is long vramUsed)
        {
            double vramPercent = sample.VramPercent ?? 0;
            GpuVramText.Text = $"VRAM {Fmt.Bytes(vramUsed)} / {Fmt.Bytes(vramTotal)}";
            GpuVramText.Foreground = vramPercent >= 90 ? Theme.Danger
                : vramPercent >= 80 ? Theme.Warn : Theme.Muted;
            GpuVramText.Visibility = Visibility.Visible;
        }
        else
        {
            GpuVramText.Visibility = Visibility.Collapsed;
        }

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

    // ------------------------------------------------- auto memory clean

    static int NormalizeAutoClean(int minutes) =>
        GamingAutoTrim.Intervals.Contains(minutes) ? minutes : 10;

    void LoadAutoClean()
    {
        int minutes = NormalizeAutoClean(StateStore.State.GamingAutoCleanMinutes);
        AutoCleanOff.IsChecked = minutes == 0;
        AutoClean5.IsChecked = minutes == 5;
        AutoClean10.IsChecked = minutes == 10;
        AutoClean15.IsChecked = minutes == 15;
        AutoClean30.IsChecked = minutes == 30;
        UpdateAutoCleanStatus();
    }

    void AutoClean_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton button || button.Tag is not string tag ||
            !int.TryParse(tag, out int minutes)) return;

        minutes = NormalizeAutoClean(minutes);
        StateStore.State.GamingAutoCleanMinutes = minutes;
        StateStore.Save();
        LoadAutoClean();

        if (minutes == 0)
            App.Shell?.Toast("Automatic memory clean is off");
        else if (GamingMode.IsActive)
            App.Shell?.Toast($"Memory will be cleaned automatically every {minutes} min");
        else
            App.Shell?.Toast($"While boosting, memory will be cleaned every {minutes} min");
    }

    void UpdateAutoCleanStatus()
    {
        int minutes = NormalizeAutoClean(StateStore.State.GamingAutoCleanMinutes);
        var session = GamingMode.Session;

        if (minutes == 0)
        {
            AutoCleanStatus.Text = "Off - memory is freed only when you boost or click Free memory";
            return;
        }

        if (!session.Active)
        {
            AutoCleanStatus.Text = $"While boosting, free idle memory every {minutes} min";
            return;
        }

        var due = GamingAutoTrim.NextDue(session, minutes, DateTime.Now);
        string next = due.HasValue ? ShortWait(due.Value - DateTime.Now) : "";
        string done = session.AutoTrimCount > 0
            ? $"{session.AutoTrimCount} done · {Fmt.Bytes(session.AutoTrimFreed)} freed"
            : "first clean coming up";
        AutoCleanStatus.Text = $"Every {minutes} min · next in {next} · {done}";
    }

    static string ShortWait(TimeSpan span)
    {
        if (span.TotalSeconds <= 1) return "a moment";
        if (span.TotalMinutes < 1) return $"<1m";
        int minutes = (int)Math.Ceiling(span.TotalMinutes);
        if (minutes < 60) return $"{minutes}m";
        return $"{minutes / 60}h {minutes % 60}m";
    }

    void OnAutoTrimmed(long freed)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            // The session may have ended between the worker tick and this call.
            if (!GamingMode.IsActive) return;
            if (IsVisible)
            {
                RefreshStatus();
                UpdateHud();
            }
            UpdateAutoCleanStatus();
            if (freed > 0)
                App.Shell?.Toast($"Auto memory clean · {Fmt.Bytes(freed)} freed");
        }));
    }

    // ------------------------------------------------------- automatic help

    void LoadAutoHelp()
    {
        var state = StateStore.State;
        AutoBoostPill.IsChecked = state.GamingAutoBoost;
        AutoEndPill.IsChecked = state.GamingAutoEnd;
        KeepFirstPill.IsChecked = state.GamingKeepGameFirst;
    }

    void AutoHelp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton button || button.Tag is not string key) return;

        bool on = button.IsChecked == true;
        var state = StateStore.State;

        switch (key)
        {
            case "autoboost":
                state.GamingAutoBoost = on;
                break;
            case "autoend":
                state.GamingAutoEnd = on;
                break;
            case "keepfirst":
                state.GamingKeepGameFirst = on;
                break;
            default:
                return;
        }

        StateStore.Save();

        string message = key switch
        {
            "autoboost" => on
                ? "Auto-boost on · games you launch get their saved setup"
                : "Auto-boost off",
            "autoend" => on
                ? "Auto-end on · setting restore when your game closes"
                : "Auto-end off",
            _ => on
                ? "Keep game first on · background spikes are calmed while you play"
                : "Keep game first off"
        };

        App.Shell?.Toast(message);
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
            : "Boost: high performance";

        ModeIcon.Foreground = modeBoosted ? Theme.Safe : Theme.TextDim;
        ModeCardTitle.Text = modeBoosted ? "Game Mode boosted" : "Game Mode off";
        ModeCardHint.Text = modeBoosted
            ? "Capture off while boosting"
            : "Boost: tune Game Mode";

        bool prioRaised = active && session.PriorityChanges != null && session.PriorityChanges.Count > 0;
        PrioIcon.Foreground = prioRaised ? Theme.Safe : Theme.TextDim;
        PrioCardTitle.Text = prioRaised ? "Game priority high" : "Game priority normal";
        PrioCardHint.Text = prioRaised
            ? "More CPU time for the game"
            : "Boost: high priority for game";

        RamIcon.Foreground = active ? Theme.Safe : Theme.TextDim;
        RamCardTitle.Text = active ? "Memory refreshed" : "Memory untouched";
        RamCardHint.Text = active ? "Idle pages released" : "Boost: release idle pages";

        UpdateAutoCleanStatus();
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
        if (last.AutoTrimCount > 0) parts.Add($"auto-clean {last.AutoTrimCount}x · {Fmt.Bytes(last.AutoTrimFreed)}");
        if (last.GamePriorityRaised) parts.Add("game priority boosted");
        if (last.GuardCalmed > 0) parts.Add($"kept game first · {last.GuardCalmed} calmed");
        parts.Add(last.SettingsRestored > 0 ? "settings restored" : "session ended");
        if (last.AutoStarted) parts.Add("auto-boosted");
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
            TryApplyProfile();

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

    // ------------------------------------------------------- per-game profiles

    /// <summary>
    /// Loads the setup last used for the detected game the first time that game
    /// is seen here, so the page already matches what the player chose before.
    /// </summary>
    void TryApplyProfile()
    {
        if (_game == null)
        {
            _profileKey = null;
            _profile = null;
            UpdateSelection();
            return;
        }

        string key = GameProfiles.Key(_game);
        if (key.Length == 0 || key == _profileKey)
        {
            UpdateSelection();
            return;
        }

        _profileKey = key;
        _profile = GameProfiles.Find(_game);

        if (_profile != null)
        {
            var state = StateStore.State;
            state.BoostMode = _profile.Park ? "park" : "close";
            state.GamingAutoCleanMinutes = NormalizeAutoClean(_profile.AutoCleanMinutes);
            StateStore.Save();

            LoadBoostMode();
            LoadAutoClean();
            ApplyProfileSelection();
        }

        UpdateSelection();
    }

    void ApplyProfileSelection()
    {
        if (_profile == null || _apps == null) return;
        var wanted = new HashSet<string>(_profile.Apps ?? new List<string>(),
            StringComparer.OrdinalIgnoreCase);
        foreach (var app in _apps)
            app.IsSelected = wanted.Contains(app.Name);
    }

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

            case "cpu":
                App.Shell?.Navigate(2);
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
            ApplyProfileSelection();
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
        string text;

        if (picked.Count == 0)
        {
            text = ParkMode
                ? "No apps selected - boost won't park anything"
                : "No apps selected - boost won't close anything";
        }
        else
        {
            long memory = picked.Sum(a => a.Memory);
            text = ParkMode
                ? $"{picked.Count} app{(picked.Count == 1 ? "" : "s")} will park · about {Fmt.Bytes(memory)} kept open"
                : $"{picked.Count} app{(picked.Count == 1 ? "" : "s")} will close · about {Fmt.Bytes(memory)} freed";
        }

        if (_profile != null && _game != null &&
            string.Equals(_profile.Key, GameProfiles.Key(_game), StringComparison.OrdinalIgnoreCase))
            text = $"Saved setup for {Trim(_game.Name, 16)} · {text}";

        SelectionText.Text = text;
    }

    void Rescan_Click(object sender, RoutedEventArgs e) => _ = LoadAppsAsync();

    // -------------------------------------------------------------- boost / revert

    async void Boost_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var selected = _apps.Where(a => a.IsSelected).ToList();
        bool park = ParkMode;
        var gameName = _game?.Name;

        int autoMinutes = NormalizeAutoClean(StateStore.State.GamingAutoCleanMinutes);
        var details = new List<string>
        {
            "Power plan  →  High performance",
            "Windows Game Mode  →  On",
            "Background recording  →  Off",
            "Idle memory released"
        };

        if (!string.IsNullOrWhiteSpace(gameName))
            details.Insert(0, $"Tuned for  →  {gameName}");

        if (_game != null)
        {
            details.Add($"Game priority  →  High · {Trim(_game.Name, 26)}");
            if (!string.IsNullOrWhiteSpace(_game.Path))
                details.Add("Graphics preference  →  High performance");
        }

        details.Add(autoMinutes > 0
            ? $"Auto memory clean  →  Every {autoMinutes} min while playing"
            : "Auto memory clean  →  Off");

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
            var game = _game;
            var result = await Task.Run(() => GamingMode.Apply(selected, park, gameName, game));

            // Remember this game's setup for next time and for auto-boost.
            if (game != null)
            {
                _profile = GameProfiles.Save(game, park, selected.Select(a => a.Name), autoMinutes);
                _profileKey = GameProfiles.Key(game);
            }

            RefreshStatus();
            UpdateHud();
            RefreshChecks();
            UpdateSelection();

            HistoryStore.Record("game",
                string.IsNullOrWhiteSpace(gameName) ? "Gaming boost applied" : $"Gaming boost for {gameName}",
                string.Join(" · ", new[]
                {
                    park ? "apps parked, not closed" : "selected apps closed",
                    result.FreedRam > 0 ? $"{Fmt.Bytes(result.FreedRam)} RAM released" : null,
                    result.PlanChanged ? "high performance plan" : null,
                    result.GamePriorityRaised ? "game priority high" : null,
                    result.GpuPreferenceSet ? "high-performance GPU set" : null,
                    autoMinutes > 0 ? $"auto memory clean every {autoMinutes} min" : null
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

            if (result.GamePriorityRaised) parts.Add("game priority high");
            if (result.GpuPreferenceSet) parts.Add("high-performance GPU set");
            parts.Add("Game Mode on");
            if (autoMinutes > 0) parts.Add($"auto memory clean every {autoMinutes} min");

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
        if (session.PriorityChanges != null && session.PriorityChanges.Count > 0)
            details.Add("The game returns to its normal CPU priority");
        if (session.GpuPreferenceChanged)
            details.Add("Windows graphics preference for the game is restored");
        if (session.AutoTrimCount > 0)
            details.Add($"Automatic memory clean ran {session.AutoTrimCount} time{(session.AutoTrimCount == 1 ? "" : "s")} and freed {Fmt.Bytes(session.AutoTrimFreed)}");
        if (session.GuardCalmed != null && session.GuardCalmed.Count > 0)
        {
            int keptFirst = session.GuardCalmed
                .Select(c => c.Name)
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();
            details.Add($"Keep game first returns {keptFirst} background app{(keptFirst == 1 ? "" : "s")} to normal speed");
        }
        details.Add("Automatic memory clean stops until the next boost");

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
                $"{result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} restored · " +
                $"{result.SettingsRestored} setting{(result.SettingsRestored == 1 ? "" : "s")} back to normal" +
                (result.GpuPreferenceRestored ? " · GPU preference restored" : "") +
                (result.GuardApps > 0
                    ? $" · {result.GuardApps} background app{(result.GuardApps == 1 ? "" : "s")} back to normal"
                    : ""),
                "Gaming mode");

            string message;
            if (result.ParkedRestored > 0)
                message = $"Session ended · {result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} back to normal";
            else if (result.PlanRestored || result.SettingsRestored > 0)
                message = "Gaming session ended · settings restored";
            else
                message = "Session ended · power plan was already back to normal";

            if (result.GuardApps > 0)
                message += $" · {result.GuardApps} background app{(result.GuardApps == 1 ? "" : "s")} back to normal";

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
