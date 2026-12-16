using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Vitals.Core;
using Vitals.Dialogs;

namespace Vitals.Views;

public partial class CleanupView : UserControl, IPage
{
    readonly List<CleanupTarget> _targets = Cleaner.CreateDefault();
    readonly ListCollectionView _view;
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;
    bool _deepView;

    public CleanupView()
    {
        InitializeComponent();
        _view = new ListCollectionView(_targets);
        _view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CleanupTarget.Group)));
        _view.Filter = MatchesView;
        CleanupList.ItemsSource = _view;
        ApplyViewChrome();
        UpdateSummary();
    }

    /// <summary>Top-level rows; used by the render harness to report sizes.</summary>
    public IReadOnlyList<CleanupTarget> Targets => _targets;

    static IEnumerable<CleanupTarget> Leaves(CleanupTarget target) =>
        target.HasChildren ? target.Children : new[] { target };

    List<CleanupTarget> ViewLeaves() =>
        _targets.Where(t => t.IsDeep == _deepView).SelectMany(Leaves).ToList();

    bool MatchesView(object item) => item is CleanupTarget target && target.IsDeep == _deepView;

    void ApplyViewChrome()
    {
        DeepCleanBtn.Content = _deepView ? "← Everyday clean" : "Deep clean";
        DeepCleanBtn.ToolTip = _deepView
            ? "Back to everyday temp files and caches"
            : "Show optional deeper cleanup, including uninstalled app leftovers.";
        SelectSafeBtn.Visibility = _deepView ? Visibility.Visible : Visibility.Collapsed;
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
        DeepCleanBtn.IsEnabled = false;
        SelectSafeBtn.IsEnabled = false;
        CleanBtn.IsEnabled = false;
        Hint.Text = "Measuring reclaimable space...";

        try
        {
            var leftovers = await Task.Run(() => AppLeftovers.Find());
            var leftoverTarget = _targets.FirstOrDefault(t => t.IsLeftovers);
            if (leftoverTarget != null) Cleaner.ApplyLeftovers(leftoverTarget, leftovers);

            var leaves = _targets.SelectMany(Leaves).ToList();
            var sizes = await Task.Run(() =>
            {
                var result = new long[leaves.Count];
                Parallel.For(0, leaves.Count, i => result[i] = Cleaner.Measure(leaves[i]));
                return result;
            });

            for (int i = 0; i < leaves.Count; i++)
            {
                leaves[i].Size = sizes[i];
                leaves[i].Scanned = true;
            }

            foreach (var target in _targets)
            {
                if (target.HasChildren) target.RecalculateSize();
                target.Scanned = true;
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
            DeepCleanBtn.IsEnabled = true;
            UpdateSummary();
        }
    }

    void UpdateSummary()
    {
        var selected = ViewLeaves().Where(t => t.IsSelected).ToList();
        long total = selected.Sum(t => t.Size);
        int count = selected.Count(t => t.Size > 0);
        TotalBig.Text = Fmt.Bytes(total);

        Hint.Text = selected.Count == 0
            ? _deepView
                ? "Deep clean is optional - choose apps and categories to review"
                : "Nothing selected"
            : total == 0
                ? "Already clean - nothing worth deleting"
                : selected.Any(t => !t.IsSafe)
                    ? $"{count} {ItemWord(count)} · review careful items"
                    : _deepView
                        ? $"{count} {ItemWord(count)} · deep clean selected"
                        : $"{count} {ItemWord(count)} · safe files only";

        CleanBtn.Content = count > 0 ? $"Clean selected ({count})" : "Clean selected";
        CleanBtn.IsEnabled = !_busy && count > 0 && total > 0;
        SelectSafeBtn.IsEnabled = !_busy && _deepView;
    }

    static string ItemWord(int count) => count == 1 ? "item" : "items";

    void Select_Click(object sender, RoutedEventArgs e) => UpdateSummary();

    void Rescan_Click(object sender, RoutedEventArgs e)
    {
        _lastScan = DateTime.MinValue;
        _ = ScanAsync();
    }

    void DeepClean_Click(object sender, RoutedEventArgs e)
    {
        _deepView = !_deepView;
        ApplyViewChrome();
        _view.Refresh();
        CleanupList.SelectedItem = null;
        UpdateSummary();

        if (_deepView)
            App.Shell?.Toast("Deep clean · optional items, expand to pick apps");
    }

    void SelectSafe_Click(object sender, RoutedEventArgs e)
    {
        var safe = _targets.Where(t => t.IsDeep).SelectMany(Leaves)
            .Where(t => t.IsSafe && t.Size > 0)
            .ToList();
        foreach (var target in safe) target.IsChecked = true;
        UpdateSummary();

        App.Shell?.Toast(
            safe.Count == 0
                ? "No safe deep items have files to clean"
                : $"{safe.Count} safe deep items selected · review, then clean",
            safe.Count > 0);
    }

    async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var selected = ViewLeaves().Where(t => t.IsSelected && t.Size > 0).ToList();
        if (selected.Count == 0)
        {
            App.Shell?.Toast("Nothing selected to clean", false);
            return;
        }

        bool careful = selected.Any(t => !t.IsSafe);
        bool deep = selected.Any(t => t.IsDeep);

        var details = selected.Select(t => $"{t.ConfirmName}  ·  {Fmt.Bytes(t.Size)}").ToList();
        details.Add($"Total: {Fmt.Bytes(selected.Sum(t => t.Size))}");

        var message = careful
            ? "Selected files will be deleted permanently, including diagnostic dumps. Files that are in use are skipped. Review the list before continuing."
            : deep
                ? "Only the categories and apps listed will have their optional caches, logs or leftovers deleted. Some games and apps may take longer the first time they rebuild. Settings, documents and personal data are kept. Files in use are skipped."
                : "Temporary and cached files will be deleted. Files that are in use are skipped automatically.";

        var ok = ConfirmWindow.Ask(Window.GetWindow(this),
            careful ? "Delete selected files?" : deep ? "Run deep clean?" : "Clean selected files?",
            message,
            details,
            "Clean now", "Cancel", danger: careful);

        if (!ok) return;

        CleanBtn.IsEnabled = false;
        DeepCleanBtn.IsEnabled = false;
        SelectSafeBtn.IsEnabled = false;
        CleanBtn.Content = "Cleaning...";

        var freed = await Task.Run(() =>
        {
            long sum = 0;
            foreach (var target in selected) sum += Cleaner.Clean(target);
            return sum;
        });

        HistoryStore.Record("cleanup", $"Cleaned {Fmt.Bytes(freed)}",
            string.Join(", ", selected.Take(4).Select(t => t.ConfirmName)), "Cleanup");

        App.Shell?.Toast($"Freed {Fmt.Bytes(freed)}");
        _lastScan = DateTime.MinValue;
        await ScanAsync();
        App.Shell?.DashboardPage.OnRefresh();
    }

    /// <summary>Expands every deep category with children (render harness only).</summary>
    public void ExpandDeepForRender()
    {
        foreach (var target in _targets.Where(t => t.IsDeep && t.HasChildren))
            target.IsExpanded = true;
    }
}
