using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class MemoryView : UserControl, IPage
{
    List<ProcessGroup> _items = new();
    List<ProcessGroup> _view = new();
    string _query = "";
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    ProcessGroup _detailGroup;
    int _detailVersion;
    long _shownUsed = -1;
    double _shownPercent = -1;
    bool _entrancePlayed;

    public MemoryView()
    {
        InitializeComponent();

        Loaded += (_, _) =>
        {
            if (App.Shell != null) App.Shell.Metrics.Updated += OnMetrics;
            if (!_entrancePlayed)
            {
                _entrancePlayed = true;
                PlayEntrance();
            }
        };
        Unloaded += (_, _) =>
        {
            if (App.Shell != null) App.Shell.Metrics.Updated -= OnMetrics;
        };
    }

    public void OnActivated()
    {
        PlayEntrance();
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(20))
            _ = RefreshAsync();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(55, 160, 300, 12, MemoryHero, MemoryHeader, MemoryBody);
    }

    public void OnRefresh() => _ = RefreshAsync();

    /// <summary>Used by the off-screen renderer to photograph the app X-ray.</summary>
    public void ShowFirstDetailForRender()
    {
        if (_items.Count == 0) return;
        MemoryList.SelectedIndex = 0;
    }

    void OnMetrics(MetricsSnapshot s)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            double fromPercent = _shownPercent < 0 ? 0 : _shownPercent;
            _shownPercent = s.RamPercent;
            Motion.AnimateValue(RamMeter, Meter.ValueProperty, fromPercent, s.RamPercent, 460);

            long fromUsed = _shownUsed < 0 ? 0 : _shownUsed;
            _shownUsed = s.RamUsed;
            Motion.CountTo(BigUsed, fromUsed, s.RamUsed, v => Fmt.Bytes((long)Math.Round(v)), 480);

            BigTotal.Text = $"of {Fmt.Bytes(s.RamTotal)}";
            PercentHint.Text = $"{s.RamPercent:0}% used · {Fmt.Bytes(s.RamTotal - s.RamUsed)} available";
        }));
    }

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        ReclaimHint.Text = "Scanning processes...";

        try
        {
            var items = await Task.Run(() => ProcessScanner.Scan(80));
            _items = items;
            ApplyFilter();

            var safe = items.Where(i => !i.Protected && i.Verdict == Verdict.Safe).ToList();
            long reclaim = safe.Sum(i => i.Memory);
            ReclaimHint.Text = safe.Count > 0
                ? $"Select recommended frees about {Fmt.Bytes(reclaim)} from {safe.Count} app{(safe.Count == 1 ? "" : "s")}"
                : "No obvious memory wasters running";

            _lastScan = DateTime.Now;
        }
        catch
        {
            ReclaimHint.Text = "Could not scan processes";
        }
        finally
        {
            _busy = false;
        }
    }

    void ApplyFilter()
    {
        _view = _query.Length == 0
            ? _items
            : _items.Where(i => Matches(i, _query)).ToList();

        MemoryList.ItemsSource = _view;
        EmptyText.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _items.Count > 0 && _query.Length > 0
            ? $"No apps match \"{_query}\"."
            : "Nothing is using a significant amount of memory.";

        if (_detailGroup != null && !_view.Contains(_detailGroup))
            HideDetail();

        UpdateSelection();

        if (_view.Count > 0)
            Dispatcher.BeginInvoke(new Action(() => Motion.PlayListEntrance(MemoryList)), DispatcherPriority.Loaded);
    }

    void MemoryList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (MemoryList.SelectedItem is ProcessGroup group)
            _ = LoadDetailAsync(group);
        else
            HideDetail();
    }

    async Task LoadDetailAsync(ProcessGroup group)
    {
        int version = ++_detailVersion;
        _detailGroup = group;

        try
        {
            var detail = await Task.Run(() => ProcessScanner.Describe(group));
            if (version != _detailVersion) return;

            DetailEmpty.Visibility = Visibility.Collapsed;
            DetailBody.Visibility = Visibility.Visible;

            DetailName.Text = detail.Name;
            DetailBadge.Background = detail.Style.Bg;
            DetailBadgeText.Text = detail.Style.Text;
            DetailBadgeText.Foreground = detail.Style.Brush;
            DetailNote.Text = detail.Note;
            DetailMemory.Text = detail.MemoryText;
            DetailCount.Text = detail.CountText;

            DetailProcesses.ItemsSource = detail.Processes;
            DetailPath.Text = detail.FromText;
            DetailMeta.Text = detail.MetaText;

            DetailWindow.Text = string.IsNullOrWhiteSpace(detail.WindowTitle)
                ? ""
                : $"Window: {detail.WindowTitle}";
            DetailWindow.Visibility = string.IsNullOrWhiteSpace(detail.WindowTitle)
                ? Visibility.Collapsed
                : Visibility.Visible;

            DetailEndBtn.Tag = group;
            DetailEndBtn.IsEnabled = detail.CanEnd;
            DetailEndBtn.Content = detail.CanEnd ? "End app" : "System process";
        }
        catch
        {
            HideDetail();
        }
    }

    void HideDetail()
    {
        _detailVersion++;
        _detailGroup = null;
        DetailBody.Visibility = Visibility.Collapsed;
        DetailEmpty.Visibility = Visibility.Visible;
    }

    void DetailHistory_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);

    static bool Matches(ProcessGroup item, string query) =>
        (item.DisplayName?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
        (item.SubText?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (MemoryList == null) return;
        _query = (SearchInput.Text ?? "").Trim();
        ApplyFilter();
    }

    void UpdateSelection()
    {
        var selected = _items.Where(i => i.IsSelected).ToList();
        long total = selected.Sum(i => i.Memory);

        SelText.Text = selected.Count == 0
            ? (_query.Length > 0 ? $"{_view.Count} of {_items.Count} shown" : $"{_items.Count} processes")
            : $"{selected.Count} selected · {Fmt.Bytes(total)}";

        EndBtn.Content = selected.Count > 0 ? $"End selected ({selected.Count})" : "End selected";
        EndBtn.IsEnabled = selected.Count > 0;
    }

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSelection();

    void Recommended_Click(object sender, RoutedEventArgs e)
    {
        foreach (var item in _items)
            item.IsSelected = !item.Protected && item.Verdict == Verdict.Safe && item.Memory >= 25L * 1024 * 1024;

        UpdateSelection();
    }

    async void EndSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _items.Where(i => i.IsSelected && !i.Protected).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Select at least one app first", false);
            return;
        }

        var details = selected
            .OrderByDescending(i => i.Memory)
            .Take(14)
            .Select(i => $"{i.DisplayName}  ·  {i.MemoryText}")
            .ToList();

        if (selected.Count > details.Count)
            details.Add($"...and {selected.Count - details.Count} more");

        long total = selected.Sum(i => i.Memory);
        details.Add($"Total: about {Fmt.Bytes(total)}");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"End {selected.Count} app{(selected.Count == 1 ? "" : "s")}?",
            "Unsaved work in these apps will be lost. They can be opened again normally.",
            details,
            "End processes", "Cancel", danger: true);

        if (!ok) return;

        var result = await Task.Run(() => ProcessScanner.End(selected));
        if (result.ended > 0)
            HistoryStore.Record("app", $"Ended {result.ended} app{(result.ended == 1 ? "" : "s")}",
                $"About {Fmt.Bytes(result.freed)} freed · " +
                string.Join(", ", selected.Take(4).Select(i => i.Name)), "Memory");

        App.Shell?.Toast($"Ended {result.ended} app{(result.ended == 1 ? "" : "s")} · about {Fmt.Bytes(result.freed)} freed");
        await Task.Delay(600);
        _lastScan = DateTime.MinValue;
        await RefreshAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }

    void DetailEnd_Click(object sender, RoutedEventArgs e)
    {
        if (DetailEndBtn.Tag is ProcessGroup group)
            EndGroup(group);
    }

    void EndOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ProcessGroup group) return;
        EndGroup(group);
    }

    async void EndGroup(ProcessGroup group)
    {
        if (group.Protected) return;

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"End {group.DisplayName}?",
            "The app will close now. Unsaved work will be lost.",
            new[] { $"{group.DisplayName}  ·  {group.MemoryText}" },
            "End app", "Cancel", danger: true);

        if (!ok) return;

        var result = await Task.Run(() => ProcessScanner.End(new[] { group }));
        if (result.ended > 0)
            HistoryStore.Record("app", $"Ended {group.Name}", $"{Fmt.Bytes(result.freed)} freed", "Memory");

        App.Shell?.Toast($"Freed {Fmt.Bytes(result.freed)}");
        HideDetail();
        await Task.Delay(500);
        _lastScan = DateTime.MinValue;
        await RefreshAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }
}
