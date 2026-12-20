using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class HistoryView : UserControl, IPage
{
    EventLogReport _events;
    List<UndoEntry> _undo = new();
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    bool _showAllReliability;

    public HistoryView()
    {
        InitializeComponent();
    }

    public void OnActivated()
    {
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(45))
            _ = RefreshAsync();
    }

    public void OnRefresh() => _ = RefreshAsync();

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        RescanBtn.IsEnabled = false;
        HistoryState.Text = "Reading local history...";

        try
        {
            var data = await Task.Run(() =>
            {
                HistoryStore.CaptureSnapshot(true);
                return (Events: EventLogProbe.Read(14),
                        Timeline: HistoryStore.Recent(30),
                        Undo: UndoCenter.Build());
            });

            _events = data.Events;
            _undo = data.Undo;
            BindTimeline(data.Timeline);
            BindReliability(_events);
            BindBoots(_events);
            BindUpdates(_events);
            BindUndo(_undo);

            _lastScan = DateTime.Now;
            HistoryState.Text = $"Local history up to date · scanned {DateTime.Now:h:mm tt}" +
                                (string.IsNullOrWhiteSpace(_events.Note) ? "" : " · " + _events.Note);
            PlayEntrance();
        }
        catch (Exception ex)
        {
            HistoryState.Text = "Could not read all of the history.";
            App.Shell?.Toast("History could not be refreshed: " + ex.Message, false);
        }
        finally
        {
            _busy = false;
            RescanBtn.IsEnabled = true;
        }
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(50, 160, 300, 12, HistoryHero, TimelineCard, HistoryRail, UndoCard);
    }

    void BindTimeline(IReadOnlyList<HistoryEvent> timeline)
    {
        var list = timeline.Take(40).ToList();
        TimelineList.ItemsSource = list;
        TimelineEmpty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        TimelineCount.Text = list.Count == 0
            ? ""
            : $"{list.Count} {(list.Count == 1 ? "entry" : "entries")} · 30 days";

        static bool Tracked(HistoryEvent e) =>
            e.Kind is "startup" or "service" or "cleanup" or "game" or "power" or "app" or "scan" or "install" or "intrusion";

        int week = timeline.Count(e => e.At >= DateTime.Now.AddDays(-7) && Tracked(e));
        int changes = timeline.Count(Tracked);
        int reliability = _events?.Findings.Count ?? 0;

        HistorySummary.Text = week > 0
            ? $"{week} tracked change{(week == 1 ? "" : "s")} in the last 7 days · {reliability} reliability finding{(reliability == 1 ? "" : "s")}."
            : changes > 0
                ? $"No new changes this week. {changes} tracked change{(changes == 1 ? "" : "s")} in the last 30 days · {reliability} reliability finding{(reliability == 1 ? "" : "s")}."
                : "Vitals compares startup apps, services and scheduled tasks each time it opens, and keeps recent Windows reliability and boot records.";
    }

    void BindReliability(EventLogReport report)
    {
        var findings = report?.Findings ?? new List<ReliabilityFinding>();
        ReliabilityList.ItemsSource = (_showAllReliability ? findings : findings.Take(6)).ToList();
        ReliabilityCount.Text = findings.Count == 0 ? "" : $"{findings.Count} item{(findings.Count == 1 ? "" : "s")}";
        ReliabilityEmpty.Visibility = findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ReliabilityMoreBtn.Visibility = findings.Count > 6 ? Visibility.Visible : Visibility.Collapsed;
        ReliabilityMoreBtn.Content = _showAllReliability ? "Show less" : $"Show all {findings.Count}";
    }

    void ReliabilityMore_Click(object sender, RoutedEventArgs e)
    {
        _showAllReliability = !_showAllReliability;
        BindReliability(_events);
    }

    void BindBoots(EventLogReport report)
    {
        var boots = report?.Boots ?? new List<BootSession>();
        BootList.ItemsSource = boots.Take(8).ToList();
        BootCount.Text = boots.Count == 0 ? "" : $"{boots.Count} starts";

        var timed = boots.Where(b => b.HasDuration).ToList();
        if (timed.Count > 0)
        {
            double average = timed.Average(b => b.Seconds.Value);
            BootSummary.Text = $"Average {average:0.0}s across {timed.Count} recorded start{(timed.Count == 1 ? "" : "s")}.";
            BootNote.Text = "Durations come from Windows' own boot performance events. Vitals never estimates them.";
            BootNote.Visibility = Visibility.Visible;
        }
        else
        {
            BootSummary.Text = boots.Count > 0
                ? $"{boots.Count} starts · duration not recorded by Windows"
                : "No recent boot records were found.";
            BootNote.Text = boots.Count > 0
                ? "Windows is not recording boot duration on this PC, so Vitals does not invent one. The session times are still useful for spotting a slow morning."
                : "";
            BootNote.Visibility = boots.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    void BindUpdates(EventLogReport report)
    {
        var updates = report?.Updates ?? new List<UpdateEvent>();
        UpdateList.ItemsSource = updates;
        UpdatesCard.Visibility = updates.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void BindUndo(List<UndoEntry> entries)
    {
        int startup = entries.Count(e => e.Kind == "Startup");
        int services = entries.Count(e => e.Kind == "Service");

        UndoList.ItemsSource = entries;
        UndoEmpty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UndoAllBtn.Visibility = entries.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        UndoSummary.Text = entries.Count == 0
            ? "Nothing is tracked right now. This is where reversible startup and service changes will collect."
            : $"{startup} startup entr{(startup == 1 ? "y" : "ies")} and {services} service change{(services == 1 ? "" : "s")} can be restored. Every restore is verified against Windows.";

        UndoJumpBtn.Content = entries.Count > 0 ? $"Undo center ({entries.Count})" : "Undo center";
    }

    void Rescan_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    void UndoJump_Click(object sender, RoutedEventArgs e) => UndoCard.BringIntoView();

    async void Report_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = await Task.Run(() => SupportReport.Save(null, _events));
            App.Shell?.Toast($"Support report saved · {System.IO.Path.GetFileName(path)}");

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"/select,\"{path}\"",
                    UseShellExecute = true
                });
            }
            catch { }
        }
        catch
        {
            App.Shell?.Toast("Could not create the support report", false);
        }
    }

    async void UndoOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not UndoEntry entry) return;

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            entry.Kind == "Service" ? $"Restore {entry.Title}?" : $"Re-enable {entry.Title}?",
            entry.Kind == "Service"
                ? "Vitals will put the original startup setting back and verify that Windows accepted it. It will start the service again if it was running before."
                : "Vitals will put this startup entry back and verify that it is enabled again.",
            new[] { entry.Detail },
            "Restore", "Cancel", danger: false);

        if (!ok) return;

        var result = await Task.Run(() =>
        {
            bool success = UndoCenter.Restore(entry, out string message);
            return (success, message);
        });

        App.Shell?.Toast(result.message ?? (result.success ? "Restored" : "Could not restore"), result.success);
        _lastScan = DateTime.MinValue;
        await RefreshAsync();
    }

    async void UndoAll_Click(object sender, RoutedEventArgs e)
    {
        var entries = UndoCenter.Build();
        if (entries.Count == 0) return;

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"Restore {entries.Count} tracked changes?",
            "Vitals will put every startup and service setting in the undo ledger back to its original value, then verify each one.",
            entries.Take(12).Select(x => $"{x.Kind}: {x.Title}").ToList(),
            "Restore all", "Cancel", danger: false);

        if (!ok) return;

        var result = await Task.Run(() => UndoCenter.RestoreAll());
        App.Shell?.Toast(
            result.failed == 0
                ? $"Restored {result.restored} changes"
                : $"Restored {result.restored} · {result.failed} could not be verified",
            result.failed == 0);

        _lastScan = DateTime.MinValue;
        await RefreshAsync();
    }

    void Diagnose_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(8);
}
