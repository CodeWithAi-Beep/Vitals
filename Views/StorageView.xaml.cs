using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Vitals.Controls;
using Vitals.Core;

namespace Vitals.Views;

public partial class StorageView : UserControl, IPage
{
    readonly ObservableCollection<DriveUsage> _drives = new();
    readonly ObservableCollection<FolderUsage> _folders = new();

    CancellationTokenSource _scanCts;
    bool _scanning;
    bool _entrancePlayed;

    public StorageView()
    {
        InitializeComponent();
        DriveList.ItemsSource = _drives;
        FolderList.ItemsSource = _folders;

        Loaded += (_, _) =>
        {
            RefreshDrives();
            if (!_entrancePlayed)
            {
                _entrancePlayed = true;
                PlayEntrance();
            }
        };
    }

    // Read-only hooks used by the render harness.
    public int DriveCount => _drives.Count;
    public int FolderCount => _folders.Count;
    public bool IsScanning => _scanning;
    public string FreeLabel => FreeText.Text;
    public string FreeDetail => FreeSub.Text;

    public void OnActivated()
    {
        PlayEntrance();
        RefreshDrives();
    }

    public void OnRefresh() => RefreshDrives();

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(55, 160, 300, 12, StorageHero, DrivesCard, FoldersCard);
    }

    // --------------------------------------------------------------- drives

    void RefreshDrives()
    {
        var drives = StorageProbe.Drives();
        _drives.Clear();
        foreach (var drive in drives) _drives.Add(drive);

        long total = drives.Sum(d => d.Total);
        long free = drives.Sum(d => d.Free);
        double usedPercent = total > 0 ? 100.0 * (total - free) / total : 0;

        FreeText.Text = drives.Count == 0 ? "-" : $"{Fmt.Bytes(free)} free";
        FreeSub.Text = drives.Count == 0
            ? "no fixed drives found"
            : $"of {Fmt.Bytes(total)} across {drives.Count} fixed drive{(drives.Count == 1 ? "" : "s")} \u00B7 {usedPercent:0}% used";

        NoDrivesText.Visibility = drives.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var low = drives.Where(StorageProbe.IsLow).OrderByDescending(d => d.UsedPercent).FirstOrDefault();
        if (low != null)
        {
            DrivesHint.Text = $"{low.Letter} is almost full \u00B7 {low.FreeText}";
            DrivesHint.SetResourceReference(TextBlock.ForegroundProperty, "WarnBrush");
        }
        else
        {
            DrivesHint.Text = "Read-only \u00B7 updated just now";
            DrivesHint.SetResourceReference(TextBlock.ForegroundProperty, "TextMuted");
        }
    }

    void OpenDrive_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: DriveUsage drive }) return;
        OpenPath(drive.Letter + "\\", $"Could not open {drive.Letter}");
    }

    // -------------------------------------------------------------- folders

    async void Scan_Click(object sender, RoutedEventArgs e)
    {
        if (_scanning)
        {
            // A second click cancels a long scan and keeps what was measured.
            try
            {
                ScanProgressText.Text = "Cancelling...";
                _scanCts?.Cancel();
            }
            catch { }
            return;
        }

        _scanning = true;
        _scanCts = new CancellationTokenSource();
        var cancel = _scanCts.Token;

        ScanBtn.Content = "Cancel scan";
        _folders.Clear();
        FolderEmpty.Visibility = Visibility.Collapsed;
        ScanProgressRow.Visibility = Visibility.Visible;
        ScanProgressText.Text = "Measuring your folders \u00B7 this can take a moment";
        FolderScanHint.Text = "Scanning...";

        var roots = StorageProbe.FolderRoots();
        var results = new List<FolderUsage>();
        bool cancelled = false;

        try
        {
            foreach (var root in roots)
            {
                if (cancel.IsCancellationRequested) { cancelled = true; break; }

                ScanProgressText.Text = $"Measuring {root.Name} \u00B7 {root.Path}";
                long bytes;
                try
                {
                    bytes = await StorageProbe.MeasureFolderAsync(root.Path, cancel);
                }
                catch (OperationCanceledException)
                {
                    cancelled = true;
                    break;
                }

                var row = new FolderUsage { Name = root.Name, Path = root.Path, Bytes = bytes };
                results.Add(row);
                _folders.Add(row);
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }
        finally
        {
            long total = results.Sum(r => r.Bytes);
            var sorted = results.OrderByDescending(r => r.Bytes).ToList();

            // Rebuild once at the end so the largest folder is always first,
            // with each bar showing its share of the measured total.
            _folders.Clear();
            foreach (var row in sorted)
            {
                row.SharePercent = total > 0 ? 100.0 * row.Bytes / total : 0;
                _folders.Add(row);
            }

            _scanning = false;
            _scanCts?.Dispose();
            _scanCts = null;

            ScanBtn.Content = "Scan again";
            ScanProgressRow.Visibility = Visibility.Collapsed;

            if (_folders.Count == 0)
            {
                EmptyTitle.Text = cancelled ? "Scan cancelled" : "Nothing could be measured";
                EmptySub.Text = cancelled
                    ? "Choose Scan folders whenever you want the folder breakdown."
                    : "Your user folders were not available to read. Drives above are still up to date.";
                FolderEmpty.Visibility = Visibility.Visible;
                FolderScanHint.Text = cancelled ? "Cancelled" : "No folders read";
            }
            else
            {
                FolderScanHint.Text = cancelled
                    ? $"Cancelled \u00B7 showing {sorted.Count} measured \u00B7 {Fmt.Bytes(total)}"
                    : $"{sorted.Count} folders \u00B7 {Fmt.Bytes(total)} measured";
            }
        }
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FolderUsage folder }) return;
        OpenPath(folder.Path, "Could not open that folder");
    }

    static void OpenPath(string path, string failure)
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch
        {
            App.Shell?.Toast(failure, false);
        }
    }

    // -------------------------------------------------------------- actions

    void Cleanup_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(4);

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:savedstoragesense") { UseShellExecute = true });
        }
        catch
        {
            App.Shell?.Toast("Could not open Windows Storage settings", false);
        }
    }
}
