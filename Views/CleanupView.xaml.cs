using System.Windows;
using System.Windows.Controls;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class CleanupView : UserControl, IPage
{
    readonly List<CleanupTarget> _targets = Cleaner.CreateDefault();
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;

    public CleanupView()
    {
        InitializeComponent();
        CleanupList.ItemsSource = _targets;
        UpdateSummary();
    }

    public void OnActivated()
    {
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(60))
            _ = ScanAsync();
    }

    public void OnRefresh() => _ = ScanAsync();

    async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true;
        RescanBtn.IsEnabled = false;
        CleanBtn.IsEnabled = false;
        Hint.Text = "Measuring reclaimable space...";

        try
        {
            var sizes = await Task.Run(() =>
            {
                var result = new long[_targets.Count];
                Parallel.For(0, _targets.Count, i => result[i] = Cleaner.Measure(_targets[i]));
                return result;
            });

            for (int i = 0; i < _targets.Count; i++)
            {
                _targets[i].Size = sizes[i];
                _targets[i].Scanned = true;
            }

            _lastScan = DateTime.Now;
        }
        catch
        {
            Hint.Text = "Could not measure some folders - try running as administrator";
        }
        finally
        {
            _busy = false;
            RescanBtn.IsEnabled = true;
            CleanBtn.IsEnabled = true;
            UpdateSummary();
        }
    }

    void UpdateSummary()
    {
        var selected = _targets.Where(t => t.IsSelected).ToList();
        long total = selected.Sum(t => t.Size);
        TotalBig.Text = Fmt.Bytes(total);

        Hint.Text = selected.Count == 0
            ? "Nothing selected"
            : total == 0
                ? "Already clean - nothing worth deleting"
                : $"{selected.Count} categories · safe files only";

        CleanBtn.Content = selected.Count > 0 ? $"Clean selected ({selected.Count})" : "Clean selected";
        CleanBtn.IsEnabled = !_busy && selected.Count > 0;
    }

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    void Rescan_Click(object sender, RoutedEventArgs e)
    {
        _lastScan = DateTime.MinValue;
        _ = ScanAsync();
    }

    async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var selected = _targets.Where(t => t.IsSelected && t.Size > 0).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Nothing selected to clean", false);
            return;
        }

        var details = selected.Select(t => $"{t.Name}  ·  {Fmt.Bytes(t.Size)}").ToList();
        details.Add($"Total: {Fmt.Bytes(selected.Sum(t => t.Size))}");

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            "Clean selected files?",
            "Temporary and cached files will be deleted. Files that are in use are skipped automatically.",
            details,
            "Clean now", "Cancel", danger: false);

        if (!ok) return;

        CleanBtn.IsEnabled = false;
        CleanBtn.Content = "Cleaning...";

        var freed = await Task.Run(() =>
        {
            long sum = 0;
            foreach (var target in selected) sum += Cleaner.Clean(target);
            return sum;
        });

        HistoryStore.Record("cleanup", $"Cleaned {Fmt.Bytes(freed)}",
            string.Join(", ", selected.Take(4).Select(t => t.Name)), "Cleanup");

        App.Shell?.Toast($"Freed {Fmt.Bytes(freed)}");
        _lastScan = DateTime.MinValue;
        await ScanAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }
}
