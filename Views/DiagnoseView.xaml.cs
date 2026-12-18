using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Vitals.Controls;
using Vitals.Core;

namespace Vitals.Views;

public partial class DiagnoseView : UserControl, IPage
{
    sealed class ConsumerRow
    {
        public string Name { get; init; }
        public string Value { get; init; }
        public double Bar { get; init; }
    }

    DiagnoseResult _result;
    bool _busy;
    bool _spinning;
    DateTime _lastScan = DateTime.MinValue;
    double _shownScore;

    public DiagnoseView()
    {
        InitializeComponent();
    }

    public void OnActivated()
    {
        // Open with an answer, not an empty page. The check is read-only and
        // only runs when the person explicitly visits Pulse.
        if (!_busy && _result == null)
            _ = ScanAsync();
        else if (!_busy && DateTime.Now - _lastScan > TimeSpan.FromMinutes(20))
            _ = ScanAsync();
        else
            PlayEntrance();
    }

    public void OnRefresh() => _ = ScanAsync();

    async void Scan_Click(object sender, RoutedEventArgs e) => await ScanAsync();

    void PlayEntrance()
    {
        Motion.PlayEntrance(40, 120, 300, 10, PulseHero);
    }

    void PlayBodyEntrance()
    {
        Motion.PlayEntrance(0, 70, 280, 10, ChecksList, FindingsList, HealthyCard);
    }

    async Task ScanAsync()
    {
        if (_busy) return;
        _busy = true;

        ScanBtn.IsEnabled = false;
        ReportBtn.IsEnabled = false;
        ScanBtnText.Text = "Checking...";
        ScanHint.Text = "Starting the check...";
        ScanTimeText.Text = "";
        EmptyFindings.Visibility = Visibility.Collapsed;

        ScanMeter.BeginAnimation(Meter.ValueProperty, null);
        ScanMeter.Value = 0;
        StartScanMotion();

        try
        {
            var result = await Task.Run(() => Diagnose.Run((percent, message) =>
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_busy) return;
                    ScanMeter.Value = Math.Clamp(percent, 0, 100);
                    ScanHint.Text = message;
                }));
            }));

            _result = result;
            _lastScan = DateTime.Now;
            Bind(result);
            StopScanMotion();

            double from = ScanMeter.Value;
            Motion.AnimateValue(ScanMeter, Meter.ValueProperty, from, 100, 380);
            ScanHint.Text = "Check complete. Nothing was changed.";
            ReportBtn.IsEnabled = true;
        }
        catch (Exception ex)
        {
            StopScanMotion();
            ScanHint.Text = "The check could not finish. You can try again.";
            App.Shell?.Toast("Pulse check failed: " + ex.Message, false);
        }
        finally
        {
            _busy = false;
            ScanBtn.IsEnabled = true;
            ScanBtnText.Text = "Run check";
        }
    }

    void ApplyTone(string gradeKey)
    {
        string tone = gradeKey == "check" ? "Warn" : gradeKey == "attention" ? "Danger" : "Safe";
        string ring = gradeKey == "check" ? "WarnBrush"
            : gradeKey == "attention" ? "DangerBrush"
            : "AccentGrad";

        GradeChip.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
        GradeDot.SetResourceReference(Shape.FillProperty, tone + "Brush");
        GradeText.SetResourceReference(TextBlock.ForegroundProperty, tone + "Brush");
        ScoreGauge.SetResourceReference(RingGauge.FillBrushProperty, ring);
    }

    void Bind(DiagnoseResult result)
    {
        HeadlineText.Text = result.Headline;
        SummaryText.Text = result.Summary;
        SummaryText.ToolTip = result.VerdictNote;

        ApplyTone(result.GradeKey);
        GradeText.Text = result.Grade;
        GradeChip.ToolTip = result.VerdictNote;

        double fromScore = Math.Clamp(_shownScore, 0, 100);
        _shownScore = result.Score;
        Motion.AnimateValue(ScoreGauge, RingGauge.ValueProperty, fromScore, result.Score, 820);
        Motion.CountTo(ScoreText, (int)Math.Round(fromScore), result.Score, 680);

        ChecksList.ItemsSource = result.Checks;
        int note = result.ChecksTotal - result.ChecksGood;
        ChecksSummary.Text = note == 0
            ? $"all {result.ChecksTotal} checks good"
            : $"{result.ChecksGood} of {result.ChecksTotal} checks good · {note} to note";

        FindingsCount.Text = result.Findings.Count == 0
            ? $"all clear · {result.ScanSeconds:0.0}s"
            : $"{result.Findings.Count} finding{(result.Findings.Count == 1 ? "" : "s")} · {result.ScanSeconds:0.0}s";

        FindingsList.ItemsSource = result.Findings;
        EmptyFindings.Visibility = result.Findings.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        MemoryTopList.ItemsSource = result.TopMemory.Take(5)
            .Select(x => new ConsumerRow
            {
                Name = x.DisplayName,
                Value = x.MemoryText,
                Bar = result.RamTotal > 0 ? Math.Clamp(100.0 * x.Memory / result.RamTotal, 0, 100) : 0
            })
            .ToList();
        MemoryEmpty.Visibility = result.TopMemory.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        CpuTopList.ItemsSource = result.TopCpu.Where(r => r.Cpu >= 0.5).Take(5)
            .Select(x => new ConsumerRow
            {
                Name = x.DisplayName,
                Value = x.CpuText,
                Bar = Math.Clamp(x.Cpu, 0, 100)
            })
            .ToList();
        CpuEmpty.Visibility = result.TopCpu.Any(r => r.Cpu >= 0.5) ? Visibility.Collapsed : Visibility.Visible;

        HealthyList.ItemsSource = result.Healthy;
        HealthyCard.Visibility = result.Healthy.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        DataNote.Text = result.DataNote;
        ScanTimeText.Text = $"Last check {result.At:h:mm tt}";
        ScanDetail.Text = $"Read-only check · {result.ScanSeconds:0.0}s · nothing uploaded or changed.";

        PlayBodyEntrance();
    }

    // ------------------------------------------------------------- scan motion

    void StartScanMotion()
    {
        if (_spinning || !Motion.Enabled) return;
        _spinning = true;

        ScanSweep.Visibility = Visibility.Visible;
        ScanSweep.Opacity = 1;

        double width = ScanTrack.ActualWidth > 60 ? ScanTrack.ActualWidth : 780;
        SweepShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-170, width + 20, TimeSpan.FromMilliseconds(1250))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });

        ScanSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(1050))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    void StopScanMotion()
    {
        if (!_spinning) return;
        _spinning = false;

        SweepShift.BeginAnimation(TranslateTransform.XProperty, null);
        SweepShift.X = -180;
        ScanSweep.Opacity = 0;
        ScanSweep.Visibility = Visibility.Collapsed;

        ScanSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        ScanSpin.Angle = 0;
    }

    // ---------------------------------------------------------------- actions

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
