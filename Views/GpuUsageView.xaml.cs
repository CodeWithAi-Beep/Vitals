using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class GpuUsageView : UserControl, IPage
{
    List<GpuAppRow> _items = new();
    List<GpuAppRow> _view = new();
    string _query = "";
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    bool _entrancePlayed;
    bool _listShown;
    bool _available;
    double _shownTotal = -1;
    double _shownVram = -1;
    int _processCount;
    readonly DispatcherTimer _timer;

    public GpuUsageView()
    {
        InitializeComponent();

        // Live refresh only while the page is on screen; the probe runs off the
        // UI thread and the row list keeps its selection by app name.
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _timer.Tick += (_, _) =>
        {
            if (IsVisible && !_busy) _ = RefreshAsync(silent: true);
        };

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
            _timer.Stop();
        };
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _timer.Start();
                if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(2))
                    _ = RefreshAsync(silent: true);
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    public void OnActivated()
    {
        PlayEntrance();
        _timer.Start();
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(2))
            _ = RefreshAsync(silent: true);
        UpdateTotalFromMetrics();
    }

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(55, 160, 300, 12, GpuHero, GpuHeader, GpuBody);
    }

    public void OnRefresh() => _ = RefreshAsync(silent: false);

    // ------------------------------------------------------------ total GPU

    void OnMetrics(MetricsSnapshot s)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!IsVisible) return;
            if (!s.Gpu.HasValue)
            {
                SetAvailable(false);
                return;
            }

            SetAvailable(true);
            SetTotal(s.Gpu.Value);
            var history = App.Shell?.Metrics.GpuHistory;
            GpuSpark.Values = history is { Length: > 0 } ? history : new[] { s.Gpu.Value };
        }));
    }

    void UpdateTotalFromMetrics()
    {
        var metrics = App.Shell?.Metrics;
        if (metrics == null) return;

        var gpu = GpuProbe.ReadPercent();
        if (!gpu.HasValue)
        {
            SetAvailable(false);
            return;
        }

        SetAvailable(true);
        var history = metrics.GpuHistory;
        if (history == null || history.Length == 0) return;
        SetTotal(gpu.Value);
        GpuSpark.Values = history;
    }

    void SetAvailable(bool available)
    {
        _available = available;
        if (available) return;

        // Stop any count-up and show a dash: Vitals never invents a GPU load.
        Motion.CountTo(BigTotal, 0, 0, _ => "—", 0);
        BigTotal.Foreground = Theme.TextDim;
        GpuSpark.Values = Array.Empty<double>();
        _shownTotal = -1;
    }

    void SetTotal(double total)
    {
        double from = _shownTotal < 0 ? 0 : _shownTotal;
        _shownTotal = total;
        Motion.CountTo(BigTotal, from, total, v => ((int)Math.Round(v)).ToString(), 420);
        BigTotal.Foreground = total >= 85 ? Theme.Danger : total >= 60 ? Theme.Warn : Theme.Text;
    }

    // ------------------------------------------------------------- scanning

    async Task RefreshAsync(bool silent)
    {
        if (_busy) return;
        _busy = true;

        if (!silent && _items.Count == 0)
            SummaryHint.Text = "Measuring what is using the graphics card...";

        try
        {
            var calmed = CpuCalm.CalmedNames();
            var sample = await Task.Run(() => GpuUsageProbe.Sample(32, calmed));
            _lastScan = DateTime.Now;
            ApplySample(sample);
        }
        catch
        {
            if (!silent) SummaryHint.Text = "Could not read GPU usage - try again";
        }
        finally
        {
            _busy = false;
        }
    }

    void ApplySample(GpuSample sample)
    {
        _processCount = sample.ProcessCount;
        _available = sample.Available;

        // Keep ticks on the same apps across the four-second refresh.
        var selected = new HashSet<string>(
            _items.Where(i => i.IsSelected).Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var row in sample.Rows)
            row.IsSelected = selected.Contains(row.Name);

        _items = sample.Rows;

        if (!sample.Available)
        {
            SetAvailable(false);
        }
        else if (_shownTotal < 0 && sample.TotalGpu.HasValue)
        {
            var history = App.Shell?.Metrics.GpuHistory;
            GpuSpark.Values = history is { Length: > 0 } ? history : new[] { sample.TotalGpu.Value };
            SetTotal(sample.TotalGpu.Value);
        }

        BigSub.Text = !sample.Available
            ? "GPU counters unavailable"
            : sample.ProcessCount == 0
                ? "3D load · idle"
                : $"3D load · {sample.ProcessCount} process{(sample.ProcessCount == 1 ? "" : "es")} active";

        UpdateVram(sample);
        UpdateSummaryHint();
        ApplyFilter();
        UpdateCalmed();
    }

    void UpdateVram(GpuSample sample)
    {
        var vram = sample.Vram;
        if (vram == null || vram.Total <= 0)
        {
            VramRow.Visibility = Visibility.Collapsed;
            _shownVram = -1;
            return;
        }

        VramRow.Visibility = Visibility.Visible;
        VramText.Text = $"{Fmt.Bytes(vram.Used)} / {Fmt.Bytes(vram.Total)}";
        double from = _shownVram < 0 ? 0 : _shownVram;
        _shownVram = vram.Percent;
        Motion.AnimateValue(VramMeter, Meter.ValueProperty, from, vram.Percent, 440);
    }

    void UpdateSummaryHint()
    {
        if (!_available)
        {
            SummaryHint.Text = "GPU usage is not available on this PC right now";
            return;
        }

        if (_items.Count == 0)
        {
            SummaryHint.Text = "No app is using the graphics card right now";
            return;
        }

        var top = _items.OrderByDescending(i => i.Gpu).FirstOrDefault();
        if (top == null || top.Gpu < 1)
        {
            SummaryHint.Text = "Everything looks calm - nothing is using much GPU";
            return;
        }

        SummaryHint.Text = $"{top.DisplayName} is using {top.GpuText} - the most right now";
    }

    void UpdateCalmed()
    {
        int count = CpuCalm.PruneAndCount();
        RestoreBtn.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        RestoreBtn.Content = $"Restore calmed ({count})";
    }

    // -------------------------------------------------------------- filtering

    void ApplyFilter()
    {
        _view = _query.Length == 0
            ? _items
            : _items.Where(i => Matches(i, _query)).ToList();

        GpuList.ItemsSource = _view;
        EmptyText.Visibility = _view.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyText.Text = _items.Count > 0 && _query.Length > 0
            ? $"No apps match \"{_query}\"."
            : !_available
                ? "Windows is not reporting GPU usage on this PC right now."
                : "No app is using the graphics card right now.";

        UpdateSelection();

        // Only the first fill animates in; the quiet four-second refresh must
        // not make the rows flash.
        if (!_listShown && _view.Count > 0)
        {
            _listShown = true;
            Dispatcher.BeginInvoke(new Action(() => Motion.PlayListEntrance(GpuList)), DispatcherPriority.Loaded);
        }
    }

    static bool Matches(GpuAppRow item, string query) =>
        (item.DisplayName?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
        (item.Name?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
        (item.StateText?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0;

    void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (GpuList == null) return;
        _query = (SearchInput.Text ?? "").Trim();
        ApplyFilter();
    }

    void UpdateSelection()
    {
        var selected = _items.Where(i => i.IsSelected && i.CanCalm).ToList();

        SelText.Text = selected.Count == 0
            ? (_query.Length > 0 ? $"{_view.Count} of {_items.Count} shown" : $"{_items.Count} apps")
            : $"{selected.Count} selected · {selected.Sum(i => i.Gpu):0.#}% GPU";

        CalmBtn.Content = selected.Count > 0 ? $"Calm selected ({selected.Count})" : "Calm selected";
        CalmBtn.IsEnabled = selected.Count > 0;
        EndBtn.Content = selected.Count > 0 ? $"End selected ({selected.Count})" : "End selected";
        EndBtn.IsEnabled = selected.Count > 0;
    }

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSelection();

    void Refresh_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync(silent: false);

    // ------------------------------------------------------------------ calm

    async void CalmOne_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not GpuAppRow row || row.Protected || row.Self) return;

        if (row.IsCalmed)
        {
            var restored = await Task.Run(() => CpuCalm.Restore(row.Name));
            if (restored.processes > 0)
            {
                HistoryStore.Record("cpu", $"Restored {row.Name}", "Back to normal priority and scheduling", "GPU usage");
                App.Shell?.Toast($"{row.Name} is back to normal speed");
            }
            else
            {
                App.Shell?.Toast($"{row.Name} had already closed");
            }

            _lastScan = DateTime.MinValue;
            await RefreshAsync(silent: true);
            return;
        }

        await CalmAsync(new List<GpuAppRow> { row });
    }

    async void CalmSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _items.Where(i => i.IsSelected && i.CanCalm).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Select at least one app first", false);
            return;
        }

        await CalmAsync(selected);
    }

    async Task CalmAsync(List<GpuAppRow> rows)
    {
        var details = rows
            .OrderByDescending(i => i.Gpu)
            .ThenByDescending(i => i.Memory)
            .Take(12)
            .Select(i => $"{i.DisplayName}  ·  {i.GpuText} GPU  ·  {i.MemoryText} RAM")
            .ToList();
        if (rows.Count > details.Count)
            details.Add($"...and {rows.Count - details.Count} more");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            rows.Count == 1 ? $"Calm {rows[0].DisplayName}?" : $"Calm {rows.Count} apps?",
            "Calming lowers CPU priority and puts these apps in Windows efficiency mode, which can ease background load on the graphics card too. Nothing closes and you can restore them at any time.",
            details,
            "Calm now", "Cancel", danger: false);

        if (!ok) return;

        // Calm is shared with the CPU usage page: hand it the same app shape.
        static CpuAppRow ToCpuRow(GpuAppRow row)
        {
            var proxy = new CpuAppRow { Name = row.Name, Protected = row.Protected, Self = row.Self };
            foreach (int pid in row.Pids) proxy.Pids.Add(pid);
            return proxy;
        }

        var result = await Task.Run(() => CpuCalm.Calm(rows.Select(ToCpuRow).ToList()));
        if (result.processes > 0)
        {
            HistoryStore.Record("cpu",
                $"Calmed {result.apps} app{(result.apps == 1 ? "" : "s")}",
                $"Below normal priority and efficiency mode · {result.processes} process{(result.processes == 1 ? "" : "es")}",
                "GPU usage");
            App.Shell?.Toast($"Calmed {result.apps} app{(result.apps == 1 ? "" : "s")} · " +
                             $"{result.processes} process{(result.processes == 1 ? "" : "es")} - Restore puts them back");
        }
        else
        {
            App.Shell?.Toast("Windows did not let Vitals calm those apps - try running as administrator", false);
        }

        await Task.Delay(350);
        _lastScan = DateTime.MinValue;
        await RefreshAsync(silent: true);
        App.Shell?.DashboardPage.OnRefresh();
    }

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        int count = CpuCalm.PruneAndCount();
        if (count == 0)
        {
            UpdateCalmed();
            return;
        }

        var names = StateStore.State.CalmedApps
            .Select(c => c.Name)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(12)
            .ToList();

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"Restore {names.Count} calmed app{(names.Count == 1 ? "" : "s")}?",
            "Their priority and scheduling return to normal. Nothing is closed or restarted.",
            names,
            "Restore", "Cancel", danger: false);

        if (!ok) return;

        var result = await Task.Run(() => CpuCalm.Restore(null));
        if (result.processes > 0)
        {
            HistoryStore.Record("cpu",
                $"Restored {result.apps} calmed app{(result.apps == 1 ? "" : "s")}",
                "Back to normal priority and scheduling", "GPU usage");
            App.Shell?.Toast($"Restored {result.apps} app{(result.apps == 1 ? "" : "s")} to normal speed");
        }
        else
        {
            App.Shell?.Toast("Those apps had already closed");
        }

        _lastScan = DateTime.MinValue;
        await RefreshAsync(silent: true);
    }

    // ------------------------------------------------------------------- end

    async void EndSelected_Click(object sender, RoutedEventArgs e)
    {
        var selected = _items.Where(i => i.IsSelected && i.CanCalm).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Select at least one app first", false);
            return;
        }

        var details = selected
            .OrderByDescending(i => i.Gpu)
            .ThenByDescending(i => i.Memory)
            .Take(14)
            .Select(i => $"{i.DisplayName}  ·  {i.GpuText} GPU  ·  {i.MemoryText} RAM")
            .ToList();
        if (selected.Count > details.Count)
            details.Add($"...and {selected.Count - details.Count} more");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            $"End {selected.Count} app{(selected.Count == 1 ? "" : "s")}?",
            "Unsaved work in these apps will be lost. They can be opened again normally.",
            details,
            "End processes", "Cancel", danger: true);

        if (!ok) return;

        var groups = selected.Select(row =>
        {
            var group = new ProcessGroup
            {
                Name = row.Name,
                DisplayName = row.DisplayName,
                Protected = false
            };
            foreach (int pid in row.Pids) group.Pids.Add(pid);
            return group;
        }).ToList();

        var result = await Task.Run(() => ProcessScanner.End(groups));
        if (result.ended > 0)
        {
            HistoryStore.Record("app",
                $"Ended {result.ended} app{(result.ended == 1 ? "" : "s")}",
                $"About {Fmt.Bytes(result.freed)} freed · " + string.Join(", ", selected.Take(4).Select(i => i.Name)),
                "GPU usage");
        }

        App.Shell?.Toast($"Ended {result.ended} process{(result.ended == 1 ? "" : "es")} · about {Fmt.Bytes(result.freed)} freed");
        await Task.Delay(600);
        _lastScan = DateTime.MinValue;
        await RefreshAsync(silent: true);
        App.Shell?.DashboardPage.OnRefresh();
    }
}
