using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Vitals.Core;

namespace Vitals.Views;

public partial class DiagnoseView : UserControl, IPage
{
    DiagnoseResult _result;
    bool _busy;
    DateTime _lastScan = DateTime.MinValue;

    public DiagnoseView()
    {
        InitializeComponent();
    }

    public void OnActivated()
    {
        // Open with an answer, not an empty page. The scan is read-only and
        // only runs when the person explicitly visits this page.
        if (!_busy && _result == null)
            _ = ScanAsync();
        else if (!_busy && DateTime.Now - _lastScan > TimeSpan.FromMinutes(20))
            _ = ScanAsync();
    }

    public void OnRefresh() => _ = ScanAsync();

    async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true;

        ScanBtn.IsEnabled = false;
        ReportBtn.IsEnabled = false;
        ScanMeter.Value = 0;
        ScanHint.Text = "Starting the check...";
        ScanTimeText.Text = "";
        EmptyFindings.Visibility = Visibility.Collapsed;

        try
        {
            var result = await Task.Run(() => Diagnose.Run((percent, message) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ScanMeter.Value = percent;
                    ScanHint.Text = message;
                }));
            }));

            _result = result;
            _lastScan = DateTime.Now;
            Bind(result);
            ScanHint.Text = "Check complete. Nothing was changed.";
            ScanMeter.Value = 100;
            ReportBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            ScanHint.Text = "The check could not finish. You can try again.";
            App.Shell?.Toast("Diagnostic check failed: " + ex.Message, false);
        }
        finally
        {
            _busy = false;
            ScanBtn.IsEnabled = true;
        }
    }

    void Bind(DiagnoseResult result)
    {
        HeadlineText.Text = result.Headline;
        SummaryText.Text = result.Summary;

        CpuValue.Text = result.CpuText;
        CpuSub.Text = "processor load";
        RamValue.Text = result.RamText;
        RamSub.Text = result.RamSub;
        DiskValue.Text = result.DiskText;
        DiskSub.Text = result.DiskSub;
        TempValue.Text = result.TempText;
        TempSub.Text = result.TempSub;
        StartupValue.Text = result.StartupText;
        StartupSub.Text = result.StartupSub;
        NetworkValue.Text = result.NetworkText;
        NetworkSub.Text = result.NetworkSub;

        FindingsCount.Text = result.Findings.Count == 0
            ? $"all clear · {result.ScanSeconds:0.0}s"
            : $"{result.Findings.Count} finding{(result.Findings.Count == 1 ? "" : "s")} · {result.ScanSeconds:0.0}s";

        FindingsList.ItemsSource = result.Findings;
        EmptyFindings.Visibility = result.Findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        MemoryTopList.ItemsSource = result.TopMemory.Take(5).ToList();
        CpuTopList.ItemsSource = result.TopCpu.Where(r => r.Cpu >= 0.5).Take(5).ToList();
        ConsumersEmpty.Visibility = result.TopMemory.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        PostureList.ItemsSource = result.Posture;
        DataNote.Text = result.DataNote;

        HealthyList.ItemsSource = result.Healthy;
        HealthyCard.Visibility = result.Healthy.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        ScanTimeText.Text = $"Last check {result.At:h:mm tt}";
        ScanDetail.Text = $"Read-only check · {result.ScanSeconds:0.0}s · nothing uploaded or changed.";
    }

    async void Report_Click(object sender, RoutedEventArgs e)
    {
        if (_result == null)
        {
            App.Shell?.Toast("Run the check first, then create a report", false);
            return;
        }

        ReportBtn.IsEnabled = false;
        try
        {
            string path = await Task.Run(() => SupportReport.Save(_result));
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
        finally
        {
            ReportBtn.IsEnabled = true;
        }
    }

    void GoAction_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not int page) return;
        if (page > 0) App.Shell?.Navigate(page);
    }

    void History_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);
}
