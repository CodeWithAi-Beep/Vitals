using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class OptimizeView : UserControl, IPage
{
    bool _syncing;

    public OptimizeView()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            RefreshInfo();
            _ = RefreshPlanAsync();
            SyncStartup();
            PlayEntrance();
        };
    }

    public void OnActivated()
    {
        PlayEntrance();
        RefreshInfo();
        _ = RefreshPlanAsync();
        SyncStartup();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(55, 150, 300, 12, OptimizeHero, ActionCard, PcCard);
    }

    public void OnRefresh()
    {
        RefreshInfo();
        _ = RefreshPlanAsync();
        SyncStartup();
    }

    void SyncStartup() => AutoStartToggle.IsChecked = Tweaks.IsStartWithWindows();

    void RefreshInfo()
    {
        try
        {
            var info = Tweaks.GetSystemInfo();
            OsText.Text = string.IsNullOrWhiteSpace(info.Version)
                ? info.OsName
                : $"{info.OsName} {info.Version}";
            CpuText.Text = info.CpuName;
            RamText.Text = $"{Fmt.Bytes(info.RamTotal)} installed";
        }
        catch
        {
            OsText.Text = "Unavailable";
            CpuText.Text = "Unavailable";
            RamText.Text = "Unavailable";
        }

        try
        {
            var battery = Tweaks.BatterySummary();
            BatteryBlock.Visibility = battery.Present ? Visibility.Visible : Visibility.Collapsed;
            BatteryText.Text = battery.Text;
        }
        catch
        {
            BatteryBlock.Visibility = Visibility.Collapsed;
        }
    }

    async Task RefreshPlanAsync()
    {
        _syncing = true;
        try
        {
            string active = await Task.Run(Tweaks.GetActivePowerPlan);

            PlanBalanced.IsChecked = active == Tweaks.Balanced;
            PlanHigh.IsChecked = active == Tweaks.HighPerformance;
            PlanSaver.IsChecked = active == Tweaks.PowerSaver;

            PlanHint.Text = active switch
            {
                Tweaks.HighPerformance => "High performance is active",
                Tweaks.PowerSaver => "Power saver is active",
                Tweaks.Balanced => "Balanced is active",
                null => "Could not read the active plan",
                _ => "Custom power plan is active"
            };
        }
        finally
        {
            _syncing = false;
        }
    }

    async void Plan_Click(object sender, RoutedEventArgs e)
    {
        if (_syncing) return;
        if (sender is not RadioButton radio || radio.Tag is not string tag) return;

        string guid = tag switch
        {
            "high" => Tweaks.HighPerformance,
            "saver" => Tweaks.PowerSaver,
            _ => Tweaks.Balanced
        };

        bool ok = await Task.Run(() => Tweaks.SetPowerPlan(guid));
        if (ok)
            HistoryStore.Record("power", "Power plan changed",
                tag switch { "high" => "High performance", "saver" => "Power saver", _ => "Balanced" },
                "Optimize");

        App.Shell?.Toast(ok ? "Power plan updated" : "Could not change the power plan", ok);
        await RefreshPlanAsync();
    }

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
    }

    void Explorer_Click(object sender, RoutedEventArgs e)
    {
        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            "Restart Windows Explorer?",
            "The taskbar and desktop will disappear for a second and come back. Open apps are not affected.",
            new[] { "Fixes a frozen taskbar, missing icons or laggy desktop" },
            "Restart Explorer", "Cancel", danger: false);

        if (!ok) return;

        Tweaks.RestartExplorer();
        App.Shell?.Toast("Explorer restarted");
    }

    void Dns_Click(object sender, RoutedEventArgs e)
    {
        bool ok = Tweaks.FlushDns();
        App.Shell?.Toast(ok ? "DNS cache flushed" : "Could not flush DNS cache", ok);
    }

    void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;

        bool want = toggle.IsChecked == true;
        if (!App.SetStartWithWindows(want))
        {
            toggle.IsChecked = !want;
            App.Shell?.Toast("Could not update the startup entry", false);
            return;
        }

        SyncStartup();
        App.Shell?.Toast(want
            ? "Vitals will start with Windows and stay in the tray"
            : "Vitals removed from startup");
    }
}
