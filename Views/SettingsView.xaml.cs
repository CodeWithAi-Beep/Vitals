using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class SettingsView : UserControl, IPage
{
    UpdateInfo _availableUpdate;
    CancellationTokenSource _updateCts;
    bool _updateBusy;

    public SettingsView()
    {
        InitializeComponent();
        VersionText.Text = $"v{UpdateService.DisplayVersion}";
        UpdateTitle.Text = $"Vitals {UpdateService.DisplayVersion}";
        if (Distribution.IsStore)
        {
            // The Microsoft Store installs updates; Vitals never downloads setups itself.
            UpdateSub.Text = "Updates are delivered automatically by the Microsoft Store.";
            CheckUpdateBtn.Visibility = Visibility.Collapsed;
            InstallUpdateBtn.Visibility = Visibility.Collapsed;
        }
        Sync();

        Loaded += (_, _) =>
        {
            PlayEntrance();
            InstallWatcher.Changed -= OnWatchChanged;
            InstallWatcher.Changed += OnWatchChanged;
            IntrusionWatcher.Changed -= OnIntrusionChanged;
            IntrusionWatcher.Changed += OnIntrusionChanged;
            SyncWatch();
            SyncIntrusion();
        };
        Unloaded += (_, _) =>
        {
            InstallWatcher.Changed -= OnWatchChanged;
            IntrusionWatcher.Changed -= OnIntrusionChanged;
        };
    }

    void OnIntrusionChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnIntrusionChanged));
            return;
        }
        SyncIntrusion();
    }

    void SyncIntrusion()
    {
        bool on = StateStore.State.IntrusionWatch;
        IntrusionToggle.IsChecked = on;
        string pause = on ? IntrusionWatcher.PauseReason : null;
        int review = 0;
        if (on)
        {
            try { review = IntrusionWatcher.Snapshot.Items.Count(i => i.State == "review"); } catch { }
        }
        IntrusionHint.Text = !on
            ? "Off"
            : pause != null ? $"Paused — {pause}"
            : review > 0 ? $"{review} to review" : "Watching quietly";
        IntrusionHint.ToolTip = on ? IntrusionWatcher.StatusShort : "Intrusion watch is off";
    }

    void Intrusion_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;
        bool want = toggle.IsChecked == true;
        IntrusionWatcher.SetEnabled(want);
        Sync();
        SyncIntrusion();
        App.Shell?.Toast(want
            ? "Intrusion watch is on - it only reads Windows' signals"
            : "Intrusion watch is off");
    }

    void OnWatchChanged()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(OnWatchChanged));
            return;
        }
        SyncWatch();
    }

    void SyncWatch()
    {
        bool on = StateStore.State.InstallWatch;
        WatchToggle.IsChecked = on;
        string pause = InstallWatcher.PauseReason;
        WatchHint.Text = !on
            ? "Off"
            : pause != null ? $"Paused — {pause}" : "Watching quietly";
        WatchHint.ToolTip = on ? InstallWatcher.StatusShort : "Background install checks are off";
    }

    void Watch_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;
        bool want = toggle.IsChecked == true;
        InstallWatcher.SetEnabled(want);
        Sync();
        App.Shell?.Toast(want
            ? "New installs will be checked quietly in the background"
            : "Background install checks are off");
    }

    public void OnActivated()
    {
        Sync();
        PlayEntrance();
        InstallWatcher.Changed -= OnWatchChanged;
        InstallWatcher.Changed += OnWatchChanged;
        SyncWatch();
        IntrusionWatcher.Changed -= OnIntrusionChanged;
        IntrusionWatcher.Changed += OnIntrusionChanged;
        SyncIntrusion();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(40, 160, 300, 12,
            AppearanceCard, StartupCard, WatchCard, IntrusionCard, UpdatesCard, AccessCard, AboutCard, SessionCard, RecoveryCard);
        Motion.AnimateValue(PreviewGauge, RingGauge.ValueProperty, 0, 92, 780);
    }

    public void OnRefresh() => Sync();

    /// <summary>Repoints the mode pills, accent swatches and access state.</summary>
    public void Sync()
    {
        foreach (var pill in ModeRow.Children.OfType<RadioButton>())
            pill.IsChecked = string.Equals(pill.Tag as string, ThemeManager.Mode,
                StringComparison.OrdinalIgnoreCase);

        foreach (var swatch in ThemeRow.Children.OfType<RadioButton>())
            swatch.IsChecked = string.Equals(swatch.Tag as string, ThemeManager.Current.Id,
                StringComparison.OrdinalIgnoreCase);

        bool elevated = Admin.IsElevated;
        AdminDot.Fill = elevated ? Theme.Safe : Theme.Warn;
        AdminText.Text = elevated ? "Elevated — full access" : "Limited mode";
        ElevateBtn.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        ElevatedChip.Visibility = elevated ? Visibility.Visible : Visibility.Collapsed;

        bool runAsAdmin = StateStore.State.RunAsAdmin;
        RunAsAdminToggle.IsChecked = runAsAdmin;
        RunAsAdminHint.Text = runAsAdmin
            ? "Elevates automatically on next start"
            : "One-shot elevation only";

        PreviewCaption.Text = $"{ThemeManager.Current.Name} · {(ThemeManager.IsLight ? "Soft white" : "Soft black")}";

        SyncStartup();
        SyncSession();
        SyncRecovery();
    }

    void SyncStartup()
    {
        bool startup = Tweaks.IsStartWithWindows();
        bool tray = StateStore.State.TrayEnabled;

        StartupToggle.IsChecked = startup;
        TrayToggle.IsChecked = tray;

        StartupHint.Text = startup ? "Opens at sign-in" : "Opens on demand";
        TrayHint.Text = tray ? "Close tucks it away" : "Close exits Vitals";

        StartupSummary.Text = startup && tray
            ? "Opens in a normal window at sign-in and waits in the notification area."
            : startup
                ? "Opens in a normal window at sign-in; closing exits Vitals."
                : tray
                    ? "Keeps running in the notification area when the window is closed."
                    : "Sign-in launches open a centered window, never maximized.";
    }

    void SyncRecovery()
    {
        int startup = StateStore.State.DisabledStartup.Count;
        int services = StateStore.State.ServiceChanges.Count;
        int total = startup + services;

        RecoverySub.Text = total == 0
            ? "Nothing is pending; any change you make will be tracked here."
            : $"{startup} startup entr{(startup == 1 ? "y" : "ies")} and {services} service change{(services == 1 ? "" : "s")} can be restored from the Undo Center.";
    }

    void SyncSession()
    {
        var last = StateStore.State.LastSession;
        if (last == null || last.EndedAt == default)
        {
            SessionTitle.Text = "No boost session yet";
            SessionSub.Text = "Start one from Gaming and Vitals will summarize it here.";
            SessionDuration.Text = "—";
            SessionFreed.Text = "—";
            SessionApps.Text = "—";
            SessionRestored.Text = "—";
            return;
        }

        var ended = last.EndedAt.ToLocalTime();
        int minutes = Math.Max(0, last.DurationMinutes);

        if (last.Interrupted)
        {
            SessionTitle.Text = "Boost ended by a restart";
            SessionSub.Text = $"{ended:ddd d MMM} · The PC restarted before the session ended, so Vitals restored Windows settings on the next launch.";
        }
        else
        {
            SessionTitle.Text = $"Boost session ended {ended:ddd d MMM}";
            SessionSub.Text = last.SettingsRestored > 0
                ? $"{ended:h:mm tt} · Windows settings were restored when the session ended."
                : $"{ended:h:mm tt} · The session ended cleanly.";
        }

        SessionDuration.Text = last.Interrupted
            ? "—"
            : minutes >= 60 ? $"{minutes / 60}h {minutes % 60:00}m" : $"{minutes}m";
        SessionFreed.Text = last.FreedRam > 0 ? Fmt.Bytes(last.FreedRam) : "—";
        SessionApps.Text = (last.ClosedApps + last.ParkedApps).ToString();
        SessionRestored.Text = last.SettingsRestored.ToString();
    }

    void Startup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;

        bool want = toggle.IsChecked == true;
        if (!App.SetStartWithWindows(want))
        {
            toggle.IsChecked = !want;
            App.Shell?.Toast("Could not update the Windows startup entry", false);
            return;
        }

        Sync();
        App.Shell?.Toast(want
            ? "Vitals will start with Windows and stay in the tray"
            : "Vitals removed from Windows startup");
    }

    void Tray_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;

        bool want = toggle.IsChecked == true;

        // Never strand a hidden app without a way back in.
        if (!want && App.Current?.MainWindow?.IsVisible != true)
        {
            toggle.IsChecked = true;
            return;
        }

        StateStore.State.TrayEnabled = want;
        StateStore.Save();
        App.SetTrayEnabled(want);

        Sync();
        App.Shell?.Toast(want
            ? "Vitals will keep running in the notification area"
            : "Vitals will exit when the window closes");
    }

    void GoGaming_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(6);
    void GoHistory_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);

    void OpenData_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = StateStore.Root, UseShellExecute = true });
        }
        catch
        {
            App.Shell?.Toast("Could not open the data folder", false);
        }
    }

    async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (Distribution.IsStore) return;
        if (_updateBusy) return;

        ResetCancellation();
        var token = _updateCts.Token;

        _availableUpdate = null;
        SetUpdateBusy(true);
        UpdateTitle.Text = "Checking for updates";
        UpdateSub.Text = "Asking GitHub for the latest release…";
        UpdateSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        UpdateBadge.Visibility = Visibility.Collapsed;
        UpdateProgress.Visibility = Visibility.Collapsed;
        InstallUpdateBtn.Visibility = Visibility.Collapsed;

        try
        {
            var update = await UpdateService.CheckAsync(token);
            token.ThrowIfCancellationRequested();

            if (!UpdateService.IsNewer(update))
            {
                UpdateTitle.Text = "You're up to date";
                UpdateSub.Text = $"Vitals {UpdateService.DisplayVersion} is the latest release.";
                ShowBadge("UP TO DATE", safe: true);
                return;
            }

            _availableUpdate = update;
            UpdateTitle.Text = $"Vitals {update.DisplayVersion} is available";
            UpdateSub.Text = "One click downloads, verifies and installs it. Your settings and history stay on this PC.";
            ShowBadge("UPDATE AVAILABLE", safe: false);
            if (WhatsNewPanel.Visibility == Visibility.Visible) ShowNotesFor(update);
            InstallUpdateBtn.Content = $"Update to {update.DisplayVersion}";
            InstallUpdateBtn.Visibility = Visibility.Visible;

            App.Shell?.Toast($"Vitals {update.DisplayVersion} is available");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            ShowUpdateError(ex is UpdateException
                ? ex.Message
                : "Could not reach GitHub. Check your connection and try again.");
        }
        finally
        {
            SetUpdateBusy(false);
        }
    }

    async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (Distribution.IsStore) return;
        if (_updateBusy || _availableUpdate == null) return;
        var update = _availableUpdate;

        // A boost owns Windows settings. Updating closes Vitals, which restores
        // them, so ask before ending a game session the user may still be using.
        if (StateStore.State.Gaming.Active)
        {
            bool proceed = ConfirmWindow.Ask(Window.GetWindow(this),
                "Update while gaming?",
                $"Vitals {update.DisplayVersion} is ready to install.",
                new[]
                {
                    "Installing closes Vitals and ends the current gaming boost.",
                    "Windows settings are restored first; your game keeps running.",
                    "Vitals reopens automatically when the update finishes."
                },
                "Update now", "Not now", danger: false);

            if (!proceed) return;
        }

        ResetCancellation();
        var token = _updateCts.Token;

        SetUpdateBusy(true);
        UpdateTitle.Text = $"Vitals {update.DisplayVersion}";
        UpdateSub.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        UpdateSub.Text = "Starting the download…";
        ShowBadge("DOWNLOADING", safe: false);
        UpdateProgress.Value = 0;
        UpdateProgress.Visibility = Visibility.Visible;
        InstallUpdateBtn.Visibility = Visibility.Collapsed;

        bool downloading = true;
        var progress = new Progress<double>(value =>
        {
            if (!downloading) return;
            UpdateProgress.Value = value;
            UpdateSub.Text = $"Downloading Vitals {update.DisplayVersion} · {value:P0}";
        });

        try
        {
            var setup = await UpdateService.DownloadAsync(update, progress, token);
            token.ThrowIfCancellationRequested();

            UpdateProgress.Value = 1;
            UpdateTitle.Text = "Installing update";
            UpdateSub.Text = "Checksum verified. Vitals will close, install and reopen automatically.";
            ShowBadge("VERIFIED", safe: true);
            UpdateBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "SafeBrush");

            await Task.Delay(650, token);

            UpdateService.LaunchInstaller(setup);
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException)
        {
            if (_updateCts is { IsCancellationRequested: false } &&
                Application.Current?.Dispatcher?.HasShutdownStarted != true)
            {
                ShowUpdateError("The update download was interrupted. Try again.");
                InstallUpdateBtn.Content = "Retry update";
                InstallUpdateBtn.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            ShowUpdateError(ex is UpdateException
                ? ex.Message
                : "The update could not be downloaded. Check your connection and try again.");
            InstallUpdateBtn.Content = "Retry update";
            InstallUpdateBtn.Visibility = Visibility.Visible;
        }
        finally
        {
            downloading = false;
            SetUpdateBusy(false);
        }
    }

    void ReleaseNotes_Click(object sender, RoutedEventArgs e)
    {
        if (WhatsNewPanel.Visibility == Visibility.Visible)
        {
            WhatsNewClose_Click(sender, e);
            return;
        }

        var update = _availableUpdate;
        if (update != null && !string.IsNullOrWhiteSpace(update.Notes))
            ShowNotesFor(update);
        else
        {
            WhatsNewTitle.Text = $"WHAT'S NEW IN VITALS {UpdateService.DisplayVersion}";
            WhatsNewText.Text = ReleaseNotes.Current;
        }

        WhatsNewPanel.Visibility = Visibility.Visible;
        ReleaseNotesBtn.Content = "Hide what's new";
    }

    void WhatsNewClose_Click(object sender, RoutedEventArgs e)
    {
        WhatsNewPanel.Visibility = Visibility.Collapsed;
        ReleaseNotesBtn.Content = "What's new";
    }

    void ShowNotesFor(UpdateInfo update)
    {
        string notes = FormatNotes(update.Notes);
        WhatsNewTitle.Text = $"WHAT'S NEW IN VITALS {update.DisplayVersion}";
        WhatsNewText.Text = notes.Length > 0 ? notes : ReleaseNotes.Current;
    }

    // Release notes arrive as simple Markdown from GitHub; show them as calm plain text.
    static string FormatNotes(string markdown)
    {
        if (string.IsNullOrWhiteSpace(markdown)) return "";

        var sb = new System.Text.StringBuilder();
        foreach (var raw in markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.Trim();
            if (line.Length == 0)
            {
                if (sb.Length > 0 && sb[^1] != '\n') sb.Append('\n');
                continue;
            }
            if (line.StartsWith("#")) continue;
            while (line.StartsWith(">")) line = line[1..].Trim();
            if (line.StartsWith("- ") || line.StartsWith("* "))
                line = "\u2022 " + line[2..].Trim();
            line = StripMarkdownLinks(line).Replace("**", "").Replace("__", "");
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(line);
        }
        return sb.ToString().Trim();
    }

    static string StripMarkdownLinks(string line)
    {
        int start = line.IndexOf('[');
        while (start >= 0)
        {
            int mid = line.IndexOf("](", start + 1, StringComparison.Ordinal);
            if (mid < 0) break;
            int end = line.IndexOf(')', mid + 2);
            if (end < 0) break;
            line = line[..start] + line[(start + 1)..mid] + line[(end + 1)..];
            start = line.IndexOf('[', start);
        }
        return line;
    }

    void ResetCancellation()
    {
        _updateCts?.Cancel();
        _updateCts?.Dispose();
        _updateCts = new CancellationTokenSource();
    }

    void SetUpdateBusy(bool busy)
    {
        _updateBusy = busy;
        CheckUpdateBtn.IsEnabled = !busy;
        InstallUpdateBtn.IsEnabled = !busy;
        ReleaseNotesBtn.IsEnabled = !busy;
    }

    void ShowBadge(string text, bool safe)
    {
        UpdateBadgeText.Text = text;
        UpdateBadgeText.SetResourceReference(TextBlock.ForegroundProperty,
            safe ? "SafeBrush" : "AccentGrad");
        UpdateBadge.Visibility = Visibility.Visible;
    }

    void ShowUpdateError(string message)
    {
        UpdateBadge.Visibility = Visibility.Collapsed;
        UpdateProgress.Visibility = Visibility.Collapsed;
        UpdateSub.Text = message;
        UpdateSub.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
    }

    void Mode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton pill || pill.Tag is not string mode) return;
        if (mode == ThemeManager.Mode)
        {
            Sync();
            return;
        }

        ThemeManager.SetMode(mode);
        App.Shell?.Toast(mode switch
        {
            ThemeManager.ModeLight => "Light theme",
            ThemeManager.ModeDark => "Dark theme",
            _ => "Following Windows theme"
        });
        Sync();
    }

    void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton swatch || swatch.Tag is not string id) return;
        if (id == ThemeManager.Current.Id)
        {
            Sync();
            return;
        }

        ThemeManager.Apply(id);
        App.Shell?.Toast($"Accent changed to {ThemeManager.Current.Name}");
        Sync();
    }

    void Elevate_Click(object sender, RoutedEventArgs e)
    {
        if (Admin.RelaunchElevated())
            Application.Current.Shutdown();
        else
            App.Shell?.Toast("Administrator launch was cancelled", false);
    }

    void RunAsAdmin_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;
        bool want = toggle.IsChecked == true;

        StateStore.State.RunAsAdmin = want;
        StateStore.Save();
        Sync();

        App.Shell?.Toast(want
            ? "Vitals will run as administrator when it starts"
            : "Vitals will start in limited mode");
    }
}
