using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Vitals.Core;

namespace Vitals.Views;

public partial class StartupView : UserControl, IPage
{
    List<StartupItem> _items = new();
    DateTime _lastScan = DateTime.MinValue;
    bool _busy;

    public StartupView()
    {
        InitializeComponent();
    }

    public void OnActivated()
    {
        if (DateTime.Now - _lastScan > TimeSpan.FromSeconds(20))
            _ = RefreshAsync();
    }

    public void OnRefresh() => _ = RefreshAsync();

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        Hint.Text = "Loading startup items...";

        try
        {
            var items = await Task.Run(StartupManager.GetItems);
            _items = items;
            StartupList.ItemsSource = items;

            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            UpdateSummary();
            _lastScan = DateTime.Now;
        }
        catch
        {
            Hint.Text = "Could not read startup items";
        }
        finally
        {
            _busy = false;
        }
    }

    void UpdateSummary()
    {
        int enabled = _items.Count(i => i.Enabled);
        EnabledBig.Text = enabled.ToString();
        SelText.Text = $"{_items.Count} total entries";

        Hint.Text = enabled == 0
            ? "Fastest boot already - nothing starts automatically"
            : enabled <= 3
                ? "Lean startup - only a few apps launch at boot"
                : "Turning off unused apps speeds up boot and saves RAM";
    }

    void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton toggle) return;
        if (toggle.Tag is not StartupItem item) return;

        bool want = toggle.IsChecked == true;
        if (want == item.Enabled) return;

        bool ok = StartupManager.SetEnabled(item, want);

        if (!ok)
        {
            toggle.IsChecked = !want;
            App.Shell?.Toast("Could not change this item - try running as administrator", false);
            return;
        }

        HistoryStore.Record("startup",
            want ? $"Startup enabled: {item.Name}" : $"Startup disabled: {item.Name}",
            $"{item.Source} · {item.CommandText}", "Startup apps");

        UpdateSummary();
        App.Shell?.Toast(want
            ? $"{item.Name} will start with Windows again"
            : $"{item.Name} will no longer start with Windows");
    }
}
