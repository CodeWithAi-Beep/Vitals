using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vitals.Core;

namespace Vitals.Views;

public partial class SettingsView : UserControl, IPage
{
    public SettingsView()
    {
        InitializeComponent();
        var version = typeof(SettingsView).Assembly.GetName().Version;
        VersionText.Text = version == null ? "v1.4" : $"v{version.ToString(3)}";
        Sync();
    }

    public void OnActivated() => Sync();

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

        PreviewCaption.Text = $"{ThemeManager.Current.Name} · {(ThemeManager.IsLight ? "Light glass" : "Dark glass")}";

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
}
