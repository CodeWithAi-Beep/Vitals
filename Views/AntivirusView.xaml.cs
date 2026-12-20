using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class AntivirusView : UserControl, IPage
{
    AntivirusSnapshot _snapshot;
    ProtectionState _protection;
    bool _busy;
    bool _spinning;
    bool _wasScanning;
    bool _barRunning;
    bool _refreshQueued;
    bool _protectionBusy;
    DateTime _lastRead = DateTime.MinValue;
    DispatcherTimer _scanTimer;

    public AntivirusView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            PlayEntrance();
            AntivirusScanner.Changed -= OnScannerChanged;
            AntivirusScanner.Changed += OnScannerChanged;
            InstallWatcher.Changed -= OnWatchChanged;
            InstallWatcher.Changed += OnWatchChanged;
            IntrusionWatcher.Changed -= OnIntrusionChanged;
            IntrusionWatcher.Changed += OnIntrusionChanged;
            _wasScanning = AntivirusScanner.IsScanning;
            SyncScanUI();
            SyncGuardUI();
            SyncIntrusionUI();
            SyncProtectionUI();
            if (!IntrusionWatcher.IsStarted) IntrusionWatcher.RefreshNow();
        };
        Unloaded += (_, _) =>
        {
            AntivirusScanner.Changed -= OnScannerChanged;
            InstallWatcher.Changed -= OnWatchChanged;
            IntrusionWatcher.Changed -= OnIntrusionChanged;
            _scanTimer?.Stop();
        };
    }

    public AntivirusSnapshot Snapshot => _snapshot;

    public int TileCount => StatusTiles.Items.Count;

    public int CheckCount => CheckList.Items.Count;

    // Read-only views used by the off-screen render harness.
    public bool IsScanRunning => AntivirusScanner.IsScanning;
    public bool ReportVisible => ScanReportPanel.Visibility == Visibility.Visible;
    public bool RunningVisible => ScanRunningPanel.Visibility == Visibility.Visible;
    public int AuditCount => ScanAuditList.Items.Count;
    public int DetectionCount => ScanDetectionsList.Items.Count;
    public string ReportBadge => AntivirusScanner.LastReport?.Badge ?? "";
    public string GuardStatus => GuardText.Text;
    public string GuardDetail => GuardSub.Text;
    public string IntrusionStatus => IntrusionHeadline.Text;
    public string IntrusionDetail => IntrusionSummary.Text;
    public int IntrusionCount => IntrusionList.Items.Count;
    public string IntrusionBadge => IntrusionPillText.Text;
    public int ProtectionCount => ProtectionList.Items.Count;
    public int ProtectionOnCount => _protection?.OnCount ?? 0;
    public string ProtectionStatus => ProtectionSummary.Text;
    public bool ProtectionBusy => _protectionBusy;

    public void OnActivated()
    {
        PlayEntrance();
        SyncScanUI();
        SyncGuardUI();
        SyncIntrusionUI();
        SyncProtectionUI();
        if (_busy) return;
        if (AntivirusScanner.IsScanning || _lastRead == DateTime.MinValue ||
            DateTime.Now - _lastRead > TimeSpan.FromSeconds(20))
            _ = RefreshAsync();
    }

    public void OnRefresh() => _ = RefreshAsync();

    /// <summary>Used by the off-screen renderer to wait for a fresh reading.</summary>
    public Task RefreshNowAsync() => RefreshAsync();

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(45, 130, 290, 11, AntivirusHero, ProtectionCard, ScanCard);
        Motion.PlayEntrance(55, 160, 280, 10, TilesHost, DetailsCard, NoteCard);
    }

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshNowBtn.IsEnabled = false;
        RefreshBtnText.Text = "Checking...";
        StartSpin();
        var protectionTask = Task.Run(ProtectionCenter.Read);

        try
        {
            var snapshot = await Task.Run(AntivirusProbe.Read);
            _snapshot = snapshot;
            _lastRead = DateTime.Now;
            Bind(snapshot);
        }
        catch
        {
            App.Shell?.Toast("Could not check protection status", false);
            if (_snapshot == null) BindFailure();
        }
        finally
        {
            try
            {
                _protection = await protectionTask;
                BindProtection(_protection);
            }
            catch { }

            StopSpin();
            _busy = false;
            RefreshNowBtn.IsEnabled = true;
            RefreshBtnText.Text = "Check status";
            if (_refreshQueued)
            {
                _refreshQueued = false;
                _lastRead = DateTime.MinValue;
                _ = RefreshAsync();
            }
        }
    }

    void BindFailure()
    {
        HeroHeadline.Text = "Could not check protection status";
        HeroSummary.Text = "Windows did not answer the status check just now. Try Check status again in a moment.";
        StatusText.Text = "Limited view";
        ApplyStatusTone("info");
        LastCheckedText.Text = $"Attempted {DateTime.Now:HH:mm:ss}";
        EngineText.Text = "Protection status unavailable";
        ChecksSummary.Text = "status unavailable";
        ActivitySummary.Text = "Protection history could not be read.";
        ActivityList.Visibility = Visibility.Collapsed;
        ActivityEmpty.Visibility = Visibility.Visible;
        ActivityEmptyTitle.Text = "Status unavailable";
        ActivityEmptyText.Text = "Vitals could not read protection records just now.";
        ChecksTabCount.Text = "—";
        ActivityTabCount.Text = "0";
    }

    void Bind(AntivirusSnapshot snap)
    {
        HeroHeadline.Text = snap.Headline ?? "";
        HeroSummary.Text = snap.Summary ?? "";
        StatusText.Text = snap.StatusText ?? "";
        ApplyStatusTone(snap.StatusTone);
        LastCheckedText.Text = $"Checked {snap.At:HH:mm:ss}";
        EngineText.Text = snap.EngineText ?? "";

        StatusTiles.ItemsSource = snap.Tiles;
        CheckList.ItemsSource = snap.Checks;
        ChecksSummary.Text = BuildChecksSummary(snap);
        SetTabPill(ChecksTabPill, ChecksTabCount, snap.Checks.Count, snap.WarnCount > 0);
        SetTabPill(ActivityTabPill, ActivityTabCount, snap.Activity.Count, false);

        ActivitySummary.Text = snap.ActivitySummary ?? "";
        ActivitySummary.Visibility = snap.Activity.Count > 0 || !snap.ActivityKnown
            ? Visibility.Visible
            : Visibility.Collapsed;
        ActivityList.ItemsSource = snap.Activity;
        bool hasActivity = snap.Activity.Count > 0;
        ActivityList.Visibility = hasActivity ? Visibility.Visible : Visibility.Collapsed;
        ActivityEmpty.Visibility = hasActivity ? Visibility.Collapsed : Visibility.Visible;
        if (!hasActivity)
        {
            ActivityEmptyTitle.Text = snap.ActivityKnown ? "No detections recorded" : "Detection history unavailable";
            ActivityEmptyText.Text = snap.ActivityKnown
                ? "Protection has not flagged anything on this PC."
                : "Vitals could not read protection history just now.";
        }

        LimitNote.Text = "Vitals never deletes files or uploads anything. Scans run only when you ask, or quietly for a new install while Install watch is on. Your last report stays on this PC.";

        if (snap.Elevated)
        {
            AdminNoteTitle.Text = "ADMINISTRATOR VIEW";
            AdminNoteText.Text = "Running as administrator, so the exclusion list and the deep-check sources that need it are included.";
        }
        else
        {
            AdminNoteTitle.Text = "NEEDS ADMINISTRATOR";
            AdminNoteText.Text = "Windows hides some details from standard accounts, such as the exclusion list and a few deep-check sources. Vitals leaves them marked as needing administrator rather than guessing. Run Vitals as administrator to include them.";
        }
    }

    static string BuildChecksSummary(AntivirusSnapshot snap)
    {
        int warnings = snap.Checks.Count(c => c.State == "warn");
        int notes = snap.Checks.Count(c => c.State == "info");
        int limited = snap.Checks.Count(c => c.State == "limited");
        int unknown = snap.Checks.Count(c => c.State == "unknown");

        if (snap.GoodCount == 0 && warnings == 0)
            return limited > 0 || unknown > 0 ? "limited view" : "status unavailable";

        var parts = new List<string> { $"{snap.GoodCount} good" };
        if (warnings > 0) parts.Add($"{warnings} to check");
        if (notes > 0) parts.Add($"{notes} note{(notes == 1 ? "" : "s")}");
        if (limited > 0) parts.Add($"{limited} needs administrator");
        if (unknown > 0) parts.Add($"{unknown} unknown");
        return string.Join(" · ", parts);
    }

    static void SetTabPill(Border pill, TextBlock count, int value, bool alert)
    {
        if (pill == null || count == null) return;
        count.Text = value.ToString();
        pill.SetResourceReference(Border.BackgroundProperty, alert ? "WarnSoft" : "NeutralSoft");
        count.SetResourceReference(TextBlock.ForegroundProperty, alert ? "WarnBrush" : "TextMuted");
    }

    void DetailTab_Checked(object sender, RoutedEventArgs e)
    {
        if (ChecklistCard == null || IntrusionCard == null || ActivityCard == null) return;
        string tab = (sender as FrameworkElement)?.Tag as string ?? "checks";
        ChecklistCard.Visibility = tab == "checks" ? Visibility.Visible : Visibility.Collapsed;
        IntrusionCard.Visibility = tab == "watch" ? Visibility.Visible : Visibility.Collapsed;
        ActivityCard.Visibility = tab == "activity" ? Visibility.Visible : Visibility.Collapsed;
    }

    void ApplyStatusTone(string tone)
    {
        string soft, ink;
        if (tone == "warn")
        {
            soft = "WarnSoft";
            ink = "WarnBrush";
        }
        else if (tone == "info")
        {
            soft = "NeutralSoft";
            ink = "TextMuted";
        }
        else
        {
            soft = "SafeSoft";
            ink = "SafeBrush";
        }

        StatusChip.SetResourceReference(Border.BackgroundProperty, soft);
        StatusDot.SetResourceReference(Shape.FillProperty, ink);
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, ink);
    }

    // ------------------------------------------------------------- scan wiring

    void OnScannerChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnScannerChanged));
            return;
        }

        bool scanning = AntivirusScanner.IsScanning;
        SyncScanUI();
        bool finished = _wasScanning && !scanning;
        _wasScanning = scanning;
        if (finished)
        {
            // A finished scan updates Defender's own "last quick scan" details
            // and detection history, so read them again.
            _lastRead = DateTime.MinValue;
            if (_busy) _refreshQueued = true;
            else _ = RefreshAsync();
        }
    }

    void SyncScanUI()
    {
        var status = AntivirusScanner.Status;
        bool running = status != null && status.Running;

        if (running)
        {
            bool stopping = status.Stopping;
            ScanRunningPanel.Visibility = Visibility.Visible;
            ScanReportPanel.Visibility = Visibility.Collapsed;
            ScanEmptyPanel.Visibility = Visibility.Collapsed;

            string title;
            if (status.Auto)
                title = $"Checking new install · {ShortenPath(string.IsNullOrWhiteSpace(status.Label) ? (status.Target ?? "") : status.Label, 44)}";
            else if (status.Kind == "folder" && !string.IsNullOrWhiteSpace(status.Target))
                title = $"{status.KindLabel} · {ShortenPath(status.Target)}";
            else
                title = $"{status.KindLabel} in progress";
            ScanRunningTitle.Text = title;
            ScanRunningTitle.ToolTip = status.Auto
                ? (string.IsNullOrWhiteSpace(status.Target) ? title : $"{status.Label} · {status.Target}")
                : (status.Kind == "folder" ? status.Target : null);
            ScanPhaseText.Text = stopping
                ? "Stopping the scan..."
                : (string.IsNullOrWhiteSpace(status.Phase) ? "Protection is scanning..." : status.Phase);
            CancelScanBtn.IsEnabled = !stopping;
            CancelScanText.Text = stopping ? "Stopping..." : "Cancel scan";
            UpdateElapsed(status);
            SetScanButtonsEnabled(false);
            ApplyScanChip(stopping ? "STOPPING" : "SCANNING", stopping ? "muted" : "info");
            EnsureScanTimer();
            if (!_barRunning)
            {
                _barRunning = true;
                StartScanBar();
            }
            return;
        }

        if (_scanTimer != null) _scanTimer.Stop();
        if (_barRunning)
        {
            _barRunning = false;
            StopScanBar();
        }
        SetScanButtonsEnabled(true);

        var report = AntivirusScanner.LastReport;
        if (report == null)
        {
            ScanRunningPanel.Visibility = Visibility.Collapsed;
            ScanReportPanel.Visibility = Visibility.Collapsed;
            ScanEmptyPanel.Visibility = Visibility.Visible;
            ApplyScanChip("READY", "muted");
            return;
        }

        ScanRunningPanel.Visibility = Visibility.Collapsed;
        ScanEmptyPanel.Visibility = Visibility.Collapsed;
        ScanReportPanel.Visibility = Visibility.Visible;
        BindReport(report);
    }

    void BindReport(AntivirusScanReport r)
    {
        string tone = r.Tone is "warn" or "info" ? r.Tone : "safe";
        ApplyScanChip(r.Badge ?? "REPORTED", tone);

        string soft, ink, glyph;
        if (tone == "warn")
        {
            soft = "WarnSoft";
            ink = "WarnBrush";
            glyph = "\uE7BA";
        }
        else if (tone == "info")
        {
            soft = "AccentSoft";
            ink = "AccentText";
            glyph = "\uE946";
        }
        else
        {
            soft = "SafeSoft";
            ink = "SafeBrush";
            glyph = "\uE73E";
        }

        ScanResultPlaque.SetResourceReference(Border.BackgroundProperty, soft);
        ScanResultGlyph.SetResourceReference(TextBlock.ForegroundProperty, ink);
        ScanResultGlyph.Text = glyph;
        ScanResultBadge.SetResourceReference(Border.BackgroundProperty, soft);
        ScanResultBadgeText.SetResourceReference(TextBlock.ForegroundProperty, ink);
        ScanResultBadgeText.Text = r.Badge ?? "REPORTED";

        ScanResultHeadline.Text = r.Headline ?? "";
        ScanResultSummary.Text = r.Summary ?? "";
        string label = string.IsNullOrWhiteSpace(r.Label) ? "" : r.Label.Trim();
        string lead = r.Auto
            ? (label.Length > 0 ? $"New install check · {label}" : "New install check")
            : r.KindLabel;
        string meta = $"{lead} · started {r.StartedAt:d MMM yyyy · HH:mm} · took {r.DurationText}";
        if (!string.IsNullOrWhiteSpace(r.EngineVersion)) meta += $" · Engine {r.EngineVersion}";
        ScanResultMetaText.Text = meta;
        ScanResultMetaText.ToolTip = r.Auto && !string.IsNullOrWhiteSpace(r.Target) ? $"{meta}\n{r.Target}" : meta;
        ScanResultNoteText.Text = r.Note ?? "";
        ScanResultNoteText.Visibility = string.IsNullOrWhiteSpace(r.Note) ? Visibility.Collapsed : Visibility.Visible;

        var detections = r.Detections ?? new List<AntivirusDetection>();
        ScanDetectionsList.ItemsSource = detections;
        ScanDetectionsPanel.Visibility = detections.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScanDetectionsSummary.Text = detections.Count == 0
            ? ""
            : $"{detections.Count} item{(detections.Count == 1 ? "" : "s")} in protection records";

        var audit = (r.Audit ?? new List<AntivirusAuditItem>())
            .OrderBy(a => AuditRank(a.State))
            .ToList();
        ScanAuditList.ItemsSource = audit;
        ScanAuditPanel.Visibility = audit.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ScanAuditSummary.Text = BuildAuditSummary(audit);
    }

    static string BuildAuditSummary(IReadOnlyList<AntivirusAuditItem> audit)
    {
        if (audit == null || audit.Count == 0) return "";
        int good = audit.Count(a => a.State == "good");
        int notice = audit.Count(a => a.State == "notice");
        int review = audit.Count(a => a.State == "review");
        int limited = audit.Count(a => a.State == "limited");
        int unknown = audit.Count(a => a.State == "unknown");
        if (good == 0 && notice == 0 && review == 0 && limited == 0 && unknown == 0) return "";

        var parts = new List<string> { $"{good} passed" };
        if (notice > 0) parts.Add(notice == 1 ? "1 note" : $"{notice} notes");
        if (review > 0) parts.Add(review == 1 ? "1 to review" : $"{review} to review");
        if (limited > 0) parts.Add(limited == 1 ? "1 needs administrator" : $"{limited} need administrator");
        if (unknown > 0) parts.Add(unknown == 1 ? "1 unknown" : $"{unknown} unknown");
        return string.Join(" · ", parts);
    }

    static int AuditRank(string state) => state switch
    {
        "review" => 0,
        "limited" => 1,
        "unknown" => 2,
        "notice" => 3,
        _ => 4
    };

    void ApplyScanChip(string text, string tone)
    {
        ScanChipText.Text = text ?? "";
        string soft = "NeutralSoft", ink = "TextMuted";
        if (tone == "warn") { soft = "WarnSoft"; ink = "WarnBrush"; }
        else if (tone == "info") { soft = "AccentSoft"; ink = "AccentText"; }
        else if (tone == "safe") { soft = "SafeSoft"; ink = "SafeBrush"; }

        ScanChip.SetResourceReference(Border.BackgroundProperty, soft);
        ScanChipText.SetResourceReference(TextBlock.ForegroundProperty, ink);
    }

    void SetScanButtonsEnabled(bool enabled)
    {
        QuickScanBtn.IsEnabled = enabled;
        FullScanBtn.IsEnabled = enabled;
        FolderScanBtn.IsEnabled = enabled;
    }

    static string ShortenPath(string path, int max = 64)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (path.Length <= max) return path;
        return "…" + path.Substring(path.Length - (max - 1));
    }

    void EnsureScanTimer()
    {
        if (_scanTimer == null)
        {
            _scanTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _scanTimer.Tick += (_, _) =>
            {
                var status = AntivirusScanner.Status;
                if (status == null || !status.Running)
                {
                    _scanTimer.Stop();
                    return;
                }
                UpdateElapsed(status);
            };
        }
        if (!_scanTimer.IsEnabled) _scanTimer.Start();
    }

    void UpdateElapsed(AntivirusScanStatus status)
    {
        var span = DateTime.Now - status.StartedAt;
        if (span < TimeSpan.Zero) span = TimeSpan.Zero;
        ScanElapsedText.Text = span.TotalHours >= 1
            ? $"Elapsed {(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}"
            : $"Elapsed {span.Minutes}:{span.Seconds:00}";
    }

    // ------------------------------------------------------------- watch status

    void OnWatchChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnWatchChanged));
            return;
        }
        SyncGuardUI();
    }

    void SyncGuardUI()
    {
        bool enabled = InstallWatcher.Enabled;
        bool running = InstallWatcher.IsStarted;
        string pause = running ? InstallWatcher.PauseReason : null;
        int pending = InstallWatcher.PendingCount;
        string active = InstallWatcher.ActiveLabel;

        string title, sub, soft, ink;
        if (!enabled)
        {
            title = "Install watch is off";
            sub = "Turn it on in Settings to check new installs quietly in the background.";
            soft = "NeutralSoft";
            ink = "TextMuted";
        }
        else if (running && pause != null)
        {
            title = $"Install watch is paused — {pause}";
            sub = "New installs are checked once the pause ends." + (pending > 0 ? $" {pending} waiting." : "");
            soft = "NeutralSoft";
            ink = "TextMuted";
        }
        else if (running && !string.IsNullOrWhiteSpace(active))
        {
            title = $"Checking new install · {ShortenPath(active, 44)}";
            sub = "Vitals Shield is scanning it quietly in the background."
                  + (pending > 0 ? $" {pending} more waiting." : "");
            soft = "AccentSoft";
            ink = "AccentText";
        }
        else if (!running)
        {
            title = "Install watch is on";
            sub = "While Vitals is running, new installs are checked quietly by Vitals Shield.";
            soft = "SafeSoft";
            ink = "SafeBrush";
        }
        else
        {
            title = "Install watch is watching";
            sub = "New installs are checked quietly in the background; paused only for Gaming Mode or battery."
                  + (pending > 0 ? $" {pending} waiting." : "");
            soft = "SafeSoft";
            ink = "SafeBrush";
        }

        GuardText.Text = title;
        GuardSub.Text = sub;
        GuardText.ToolTip = title;
        GuardSub.ToolTip = sub;
        GuardPlaque.SetResourceReference(Border.BackgroundProperty, soft);
        GuardGlyph.SetResourceReference(TextBlock.ForegroundProperty, ink);
    }

    // --------------------------------------------------------- intrusion watch

    void OnIntrusionChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnIntrusionChanged));
            return;
        }
        SyncIntrusionUI();
    }

    void SyncIntrusionUI()
    {
        IntrusionSnapshot snap;
        try { snap = IntrusionWatcher.Snapshot; }
        catch { return; }
        if (snap == null) return;

        IntrusionHeadline.Text = snap.Headline ?? "Intrusion watch";
        IntrusionSummary.Text = snap.Summary ?? "";
        IntrusionMeta.Text = snap.MetaText ?? "";
        IntrusionPillText.Text = snap.StatusText ?? "ON";
        IntrusionHeadline.ToolTip = IntrusionHeadline.Text;
        IntrusionSummary.ToolTip = IntrusionSummary.Text;
        IntrusionPillText.ToolTip = IntrusionPillText.Text;

        string soft, ink;
        switch (snap.Tone)
        {
            case "warn":
                soft = "WarnSoft";
                ink = "WarnBrush";
                break;
            case "safe":
                soft = "SafeSoft";
                ink = "SafeBrush";
                break;
            case "info" when snap.Enabled && !snap.Paused:
                soft = "AccentSoft";
                ink = "AccentText";
                break;
            default:
                soft = "NeutralSoft";
                ink = "TextMuted";
                break;
        }
        IntrusionPill.SetResourceReference(Border.BackgroundProperty, soft);
        IntrusionPillText.SetResourceReference(TextBlock.ForegroundProperty, ink);
        IntrusionList.ItemsSource = null;
        IntrusionList.ItemsSource = snap.Items;
        SetTabPill(WatchTabPill, WatchTabCount, snap.Items?.Count ?? 0,
            snap.Items != null && snap.Items.Any(i => i.State == "review"));
    }

    // -------------------------------------------------------- protection controls

    void SyncProtectionUI()
    {
        if (_protection != null) BindProtection(_protection);
    }

    void BindProtection(ProtectionState state)
    {
        if (state == null) return;
        _protection = state;

        ProtectionSummary.Text = state.Summary ?? "";
        ProtectionSummary.ToolTip = ProtectionSummary.Text;
        ProtectionFoot.Text = state.Foot ?? "";

        ProtectionAdminText.Text = state.Elevated ? "ADMIN" : "NEEDS ADMIN";
        ProtectionAdminChip.SetResourceReference(Border.BackgroundProperty,
            state.Elevated ? "AccentSoft" : "NeutralSoft");
        ProtectionAdminText.SetResourceReference(TextBlock.ForegroundProperty,
            state.Elevated ? "AccentText" : "TextMuted");

        ProtectionList.ItemsSource = null;
        ProtectionList.ItemsSource = state.Controls;
        SetProtectionEnabled(!_protectionBusy);
    }

    void SetProtectionEnabled(bool enabled)
    {
        ProtectionList.IsEnabled = enabled;
        UpdateDefsBtn.IsEnabled = enabled;
    }

    async void ProtectionToggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle || toggle.Tag is not string key) return;
        if (_protectionBusy)
        {
            SyncProtectionUI();
            return;
        }

        var control = _protection?.Controls.FirstOrDefault(c => c.Key == key);
        if (control == null || !control.CanChange)
        {
            SyncProtectionUI();
            return;
        }

        bool want = toggle.IsChecked == true;
        if (want == control.On)
        {
            SyncProtectionUI();
            return;
        }

        string name = control.Title.ToLowerInvariant();
        string title = want ? $"Turn on {name}?" : $"Turn off {name}?";
        string message = want
            ? $"{control.Detail} This changes protection on this PC, and you can switch it back at any time."
            : $"This lowers protection on this PC. {control.Detail} You can switch it back on at any time.";
        var details = new List<string> { "Nothing is deleted, and no other setting changes." };
        if (!Admin.IsElevated) details.Add("Windows will ask for administrator approval.");

        bool ok = ConfirmWindow.Ask(Window.GetWindow(this), title, message, details,
            want ? "Turn on" : "Turn off", "Keep as is", danger: !want);
        if (!ok)
        {
            SyncProtectionUI();
            return;
        }

        if (_protectionBusy) return;
        _protectionBusy = true;
        SetProtectionEnabled(false);
        ProtectionSummary.Text = want ? "Turning it on..." : "Turning it off...";

        try
        {
            var result = await ProtectionCenter.ApplyAsync(key, want);
            _protectionBusy = false;
            if (result.State != null) BindProtection(result.State);
            App.Shell?.Toast(result.Message ?? "Protection updated", result.Ok);
            if (result.Ok)
            {
                _lastRead = DateTime.MinValue;
                if (!_busy) _ = RefreshAsync();
            }
        }
        catch
        {
            _protectionBusy = false;
            App.Shell?.Toast("The change could not be completed", false);
            SyncProtectionUI();
        }
        finally
        {
            _protectionBusy = false;
            SetProtectionEnabled(true);
        }
    }

    async void UpdateDefs_Click(object sender, RoutedEventArgs e)
    {
        if (_protectionBusy) return;

        var details = new List<string> { "This can take a moment and uses an internet connection." };
        if (!Admin.IsElevated) details.Add("Windows will ask for administrator approval.");
        bool ok = ConfirmWindow.Ask(Window.GetWindow(this), "Update threat definitions?",
            "Vitals will fetch the newest threat definitions for the shields on this PC. Nothing else changes.",
            details, "Update now", "Not now", danger: false);
        if (!ok) return;

        _protectionBusy = true;
        SetProtectionEnabled(false);
        UpdateDefsText.Text = "Updating...";
        ProtectionSummary.Text = "Fetching the newest definitions...";

        try
        {
            var result = await ProtectionCenter.UpdateDefinitionsAsync();
            _protectionBusy = false;
            if (result.State != null) BindProtection(result.State);
            App.Shell?.Toast(result.Message ?? "Definitions updated", result.Ok);
            _lastRead = DateTime.MinValue;
            if (!_busy) _ = RefreshAsync();
        }
        catch
        {
            _protectionBusy = false;
            App.Shell?.Toast("Definitions could not be updated just now", false);
            SyncProtectionUI();
        }
        finally
        {
            _protectionBusy = false;
            UpdateDefsText.Text = "Update";
            SetProtectionEnabled(true);
        }
    }

    void Settings_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(7);

    // ------------------------------------------------------------- scan motion

    void StartScanBar()
    {
        ScanBarShift.BeginAnimation(TranslateTransform.XProperty, null);
        double track = ScanBarTrack.ActualWidth;
        if (track <= 0)
        {
            ScanBarShift.X = -220;
            return;
        }

        if (!Motion.Enabled)
        {
            ScanBarShift.X = Math.Max(0, (track - ScanBarGlow.Width) * 0.35);
            return;
        }

        double from = -ScanBarGlow.Width - 12;
        double to = track + 12;
        var slide = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(Math.Max(1000, (to - from) * 1.15)))
        {
            RepeatBehavior = RepeatBehavior.Forever
        };
        ScanBarShift.BeginAnimation(TranslateTransform.XProperty, slide);
    }

    void StopScanBar()
    {
        ScanBarShift.BeginAnimation(TranslateTransform.XProperty, null);
        ScanBarShift.X = -220;
    }

    void ScanBarTrack_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_barRunning) StartScanBar();
    }

    // ------------------------------------------------------------- check motion

    void StartSpin()
    {
        if (_spinning || !Motion.Enabled) return;
        _spinning = true;
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(950))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    void StopSpin()
    {
        if (!_spinning) return;
        _spinning = false;
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        RefreshSpin.Angle = 0;
    }

    // ---------------------------------------------------------------- actions

    void RefreshNow_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    void QuickScan_Click(object sender, RoutedEventArgs e) => StartScan(AntivirusScanKind.Quick, null);

    void FullScan_Click(object sender, RoutedEventArgs e) => StartScan(AntivirusScanKind.Full, null);

    void FolderScan_Click(object sender, RoutedEventArgs e)
    {
        if (AntivirusScanner.IsScanning) return;

        string initial = null;
        var last = AntivirusScanner.LastReport;
        if (last != null && last.Kind == "folder" && !string.IsNullOrWhiteSpace(last.Target))
        {
            try
            {
                string parent = System.IO.Path.GetDirectoryName(last.Target);
                if (!string.IsNullOrWhiteSpace(parent) && System.IO.Directory.Exists(parent)) initial = parent;
            }
            catch { }
        }

        var dialog = new OpenFolderDialog
        {
            Title = "Choose a folder to check",
            Multiselect = false
        };
        if (!string.IsNullOrWhiteSpace(initial)) dialog.InitialDirectory = initial;

        bool? picked = Window.GetWindow(this) is Window owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        if (picked != true || string.IsNullOrWhiteSpace(dialog.FolderName)) return;
        StartScan(AntivirusScanKind.Folder, dialog.FolderName);
    }

    void StartScan(AntivirusScanKind kind, string folder)
    {
        if (AntivirusScanner.IsScanning)
        {
            App.Shell?.Toast("A scan is already running");
            return;
        }

        if (!AntivirusScanner.Start(kind, folder, out string error))
        {
            App.Shell?.Toast(error ?? "The scan could not start", false);
            return;
        }

        _wasScanning = true;
        SyncScanUI();
    }

    void CancelScan_Click(object sender, RoutedEventArgs e)
    {
        AntivirusScanner.RequestStop();
        SyncScanUI();
    }

    void History_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);

    void OpenSecurity_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("windowsdefender://threatsettings") { UseShellExecute = true });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true });
            }
            catch
            {
                App.Shell?.Toast("Could not open system protection settings", false);
            }
        }
    }
}
