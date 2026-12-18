using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class ServicesView : UserControl, IPage
{
    List<ServiceItem> _all = new();
    string _query = "";
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    int _shownRunning = -1;

    public ServicesView()
    {
        InitializeComponent();
        Loaded += (_, _) => PlayEntrance();
    }

    public void OnActivated()
    {
        PlayEntrance();
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(30))
            _ = RefreshAsync();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(55, 160, 300, 12, ServicesHero, ServicesHeader, ServicesBody);
    }

    public void OnRefresh() => _ = RefreshAsync();

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        SummaryHint.Text = "Scanning services...";

        try
        {
            var items = await Task.Run(() => ServiceScanner.Scan());
            _all = items;
            ApplyFilter();
            UpdateSummary();
            _lastScan = DateTime.Now;
        }
        catch
        {
            SummaryHint.Text = "Could not read services - try running as administrator";
        }
        finally
        {
            _busy = false;
        }
    }

    void ApplyFilter()
    {
        bool showStopped = ShowStopped.IsChecked == true;
        bool showAll = ShowAll.IsChecked == true;

        IEnumerable<ServiceItem> view = _query.Length > 0
            ? _all.Where(i => Matches(i, _query))
            : _all.Where(i => showAll || i.Verdict != Verdict.Keep);

        if (_query.Length == 0 && !showStopped)
            view = view.Where(i => i.Running);

        var list = view.ToList();
        ServiceList.ItemsSource = list;

        EmptyText.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _query.Length > 0
            ? $"No services match \"{_query}\"."
            : showAll
                ? "No services to show."
                : !showStopped && _all.Any(i => i.Running && i.Verdict != Verdict.Keep)
                    ? "Nothing safe to stop right now. Tick \"Show all services\" to inspect everything."
                    : "No optional services are running. Tick \"Show all services\" to inspect everything.";

        UpdateSelection();

        if (list.Count > 0)
            Dispatcher.BeginInvoke(new Action(() => Motion.PlayListEntrance(ServiceList)), DispatcherPriority.Loaded);
    }

    static bool Matches(ServiceItem item, string query) =>
        (item.Display?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
        (item.Key?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
        (item.Note?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (ServiceList == null) return;
        _query = (SearchInput.Text ?? "").Trim();
        ApplyFilter();
    }

    void UpdateSummary()
    {
        int running = _all.Count(i => i.Running);
        var recommended = _all.Where(i => i.Running && i.CanStop && i.Verdict == Verdict.Safe).ToList();
        long potential = recommended.Where(i => !i.Shared).Sum(i => i.Memory);

        int from = _shownRunning < 0 ? 0 : _shownRunning;
        _shownRunning = running;
        Motion.CountTo(RunningBig, from, running, 440);
        SummaryHint.Text = recommended.Count > 0
            ? $"{recommended.Count} can be stopped safely · up to {Fmt.Bytes(potential)} reclaimable"
            : "No optional services are running";

        var changes = StateStore.State.ServiceChanges.Count;
        RestoreBtn.Visibility = changes > 0 ? Visibility.Visible : Visibility.Collapsed;
        RestoreBtn.Content = $"Restore defaults ({changes})";
    }

    void UpdateSelection()
    {
        var selected = _all.Where(i => i.IsSelected && i.CanStop).ToList();
        long total = selected.Where(i => !i.Shared).Sum(i => i.Memory);

        SelText.Text = selected.Count == 0
            ? $"{_all.Count(i => i.Running)} running"
            : $"{selected.Count} selected · {Fmt.Bytes(total)}";

        StopBtn.Content = selected.Count > 0 ? $"Stop selected ({selected.Count})" : "Stop selected";
        StopBtn.IsEnabled = selected.Count > 0;
    }

    void Filter_Click(object sender, RoutedEventArgs e) => ApplyFilter();
    void Select_Click(object sender, RoutedEventArgs e) => UpdateSelection();

    void Recommended_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _all)
            item.IsSelected = item.Running && item.CanStop && item.Verdict == Verdict.Safe;

        UpdateSelection();
    }

    void StopOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ServiceItem item) return;
        _ = StopItemsAsync(new List<ServiceItem> { item });
    }

    void StopSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _all.Where(i => i.IsSelected && i.CanStop).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Select at least one service first", false);
            return;
        }
        _ = StopItemsAsync(selected);
    }

    async Task StopItemsAsync(List<ServiceItem> items)
    {
        bool disable = DisableToggle.IsChecked == true;

        var details = items
            .OrderByDescending(i => i.Memory)
            .Take(14)
            .Select(i => $"{i.Display}  ({i.Key}){(i.Shared ? "  · shared host" : "  · " + i.MemoryText)}")
            .ToList();

        if (items.Count > details.Count)
            details.Add($"...and {items.Count - details.Count} more");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            items.Count == 1 ? $"Stop {items[0].Display}?" : $"Stop {items.Count} services?",
            disable
                ? "These services will stop now and will not start at boot. You can restore them from this page at any time."
                : "These services will stop now, but may start again after a reboot.",
            details,
            disable ? "Stop & disable" : "Stop now",
            "Cancel",
            danger: true);

        if (!ok) return;

        var stopped = await Task.Run(() => ServiceScanner.StopMany(items, disable));

        if (stopped > 0)
        {
            string names = string.Join(", ", items.Take(4).Select(i => i.Display));
            if (items.Count > 4) names += $" +{items.Count - 4}";
            HistoryStore.Record("service",
                $"{(disable ? "Stopped and disabled" : "Stopped")} {stopped} service{(stopped == 1 ? "" : "s")}",
                names, "Services");
            App.Shell?.Toast($"Stopped {stopped} service{(stopped == 1 ? "" : "s")}{(disable ? " · disabled at boot" : "")}");
        }
        else
        {
            App.Shell?.Toast("Nothing was stopped - run Vitals as administrator", false);
        }

        _lastScan = DateTime.MinValue;
        await RefreshAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        int count = StateStore.State.ServiceChanges.Count;
        if (count == 0) return;

        var details = StateStore.State.ServiceChanges
            .Take(14)
            .Select(c => $"{c.Display}  ({c.Key})")
            .ToList();

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"Restore {count} service{(count == 1 ? "" : "s")}?",
            "Original startup settings will be applied and running services will be started again.",
            details,
            "Restore", "Cancel", danger: false);

        if (!ok) return;

        var result = await Task.Run(() =>
        {
            int restored = ServiceScanner.RestoreAll(out int restarted);
            return (restored, restarted);
        });

        HistoryStore.Record("service",
            $"Restored {result.restored} service settings",
            $"{result.restarted} started again", "Services");

        App.Shell?.Toast($"Restored {result.restored} services · {result.restarted} running again");
        _lastScan = DateTime.MinValue;
        await RefreshAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }
}
