using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Vitals.Controls;
using Vitals.Core;

namespace Vitals.Views;

public partial class AntivirusView : UserControl, IPage
{
    AntivirusSnapshot _snapshot;
    bool _busy;
    bool _spinning;
    DateTime _lastRead = DateTime.MinValue;

    public AntivirusView()
    {
        InitializeComponent();
        Loaded += (_, _) => PlayEntrance();
    }

    public AntivirusSnapshot Snapshot => _snapshot;

    public int TileCount => StatusTiles.Items.Count;

    public int CheckCount => CheckList.Items.Count;

    public void OnActivated()
    {
        PlayEntrance();
        if (_busy) return;
        if (_lastRead == DateTime.MinValue || DateTime.Now - _lastRead > TimeSpan.FromSeconds(20))
            _ = RefreshAsync();
    }

    public void OnRefresh() => _ = RefreshAsync();

    /// <summary>Used by the off-screen renderer to wait for a fresh reading.</summary>
    public Task RefreshNowAsync() => RefreshAsync();

    void PlayEntrance()
    {
        if (!IsVisible) return;
        Motion.PlayEntrance(45, 140, 300, 12, AntivirusHero, TilesHost, ChecklistCard, ActivityCard);
        Motion.PlayEntrance(60, 160, 280, 10, SecurityCard, NoteCard);
    }

    async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;
        RefreshNowBtn.IsEnabled = false;
        RefreshBtnText.Text = "Checking...";
        StartSpin();

        try
        {
            var snapshot = await Task.Run(AntivirusProbe.Read);
            _snapshot = snapshot;
            _lastRead = DateTime.Now;
            Bind(snapshot);
        }
        catch
        {
            App.Shell?.Toast("Could not check protection status", false);
            if (_snapshot == null) BindFailure();
        }
        finally
        {
            StopSpin();
            _busy = false;
            RefreshNowBtn.IsEnabled = true;
            RefreshBtnText.Text = "Check status";
        }
    }

    void BindFailure()
    {
        HeroHeadline.Text = "Could not check protection status";
        HeroSummary.Text = "Windows did not answer the status check just now. Windows Security still shows the full picture, or try Check status again.";
        StatusText.Text = "Limited view";
        ApplyStatusTone("info");
        LastCheckedText.Text = $"Attempted {DateTime.Now:HH:mm:ss}";
        EngineText.Text = "Windows Defender status unavailable";
        ChecksSummary.Text = "status unavailable";
        ActivitySummary.Text = "Defender history could not be read.";
        ActivityList.Visibility = Visibility.Collapsed;
        ActivityEmpty.Visibility = Visibility.Visible;
        ActivityEmptyTitle.Text = "Status unavailable";
        ActivityEmptyText.Text = "Vitals could not read Defender's records just now.";
    }

    void Bind(AntivirusSnapshot snap)
    {
        HeroHeadline.Text = snap.Headline ?? "";
        HeroSummary.Text = snap.Summary ?? "";
        StatusText.Text = snap.StatusText ?? "";
        ApplyStatusTone(snap.StatusTone);
        LastCheckedText.Text = $"Checked {snap.At:HH:mm:ss}";
        EngineText.Text = snap.EngineText ?? "";

        StatusTiles.ItemsSource = snap.Tiles;
        CheckList.ItemsSource = snap.Checks;
        ChecksSummary.Text = BuildChecksSummary(snap);

        ActivitySummary.Text = snap.ActivitySummary ?? "";
        ActivitySummary.Visibility = snap.Activity.Count > 0 || !snap.ActivityKnown
            ? Visibility.Visible
            : Visibility.Collapsed;
        ActivityList.ItemsSource = snap.Activity;
        bool hasActivity = snap.Activity.Count > 0;
        ActivityList.Visibility = hasActivity ? Visibility.Visible : Visibility.Collapsed;
        ActivityEmpty.Visibility = hasActivity ? Visibility.Collapsed : Visibility.Visible;
        if (!hasActivity)
        {
            ActivityEmptyTitle.Text = snap.ActivityKnown ? "No detections recorded" : "Detection history unavailable";
            ActivityEmptyText.Text = snap.ActivityKnown
                ? "Windows Defender has not flagged anything on this PC."
                : "Vitals could not read Defender's detection history just now.";
        }

        LimitNote.Text = "Vitals reads Windows protection status only. Nothing is scanned, changed, disabled or uploaded from this page.";

        if (snap.Elevated)
        {
            AdminNoteTitle.Text = "ADMINISTRATOR VIEW";
            AdminNoteText.Text = "Running as administrator, so the Defender exclusion list is included in this check.";
        }
        else
        {
            AdminNoteTitle.Text = "NEEDS ADMINISTRATOR";
            AdminNoteText.Text = "Windows hides the Defender exclusion list from standard accounts. Vitals leaves it unchecked rather than guessing — run Vitals as administrator to see it.";
        }
    }

    static string BuildChecksSummary(AntivirusSnapshot snap)
    {
        int warnings = snap.Checks.Count(c => c.State == "warn");
        int notes = snap.Checks.Count(c => c.State == "info");
        int limited = snap.Checks.Count(c => c.State == "limited");
        int unknown = snap.Checks.Count(c => c.State == "unknown");

        if (snap.GoodCount == 0 && warnings == 0)
            return limited > 0 || unknown > 0 ? "limited view" : "status unavailable";

        var parts = new List<string> { $"{snap.GoodCount} good" };
        if (warnings > 0) parts.Add($"{warnings} to check");
        if (notes > 0) parts.Add($"{notes} note{(notes == 1 ? "" : "s")}");
        if (limited > 0) parts.Add($"{limited} needs administrator");
        if (unknown > 0) parts.Add($"{unknown} unknown");
        return string.Join(" · ", parts);
    }

    void ApplyStatusTone(string tone)
    {
        string soft, ink;
        if (tone == "warn")
        {
            soft = "WarnSoft";
            ink = "WarnBrush";
        }
        else if (tone == "info")
        {
            soft = "NeutralSoft";
            ink = "TextMuted";
        }
        else
        {
            soft = "SafeSoft";
            ink = "SafeBrush";
        }

        StatusChip.SetResourceReference(Border.BackgroundProperty, soft);
        StatusDot.SetResourceReference(Shape.FillProperty, ink);
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, ink);
    }

    // ------------------------------------------------------------- check motion

    void StartSpin()
    {
        if (_spinning || !Motion.Enabled) return;
        _spinning = true;
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(950))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    void StopSpin()
    {
        if (!_spinning) return;
        _spinning = false;
        RefreshSpin.BeginAnimation(RotateTransform.AngleProperty, null);
        RefreshSpin.Angle = 0;
    }

    // ---------------------------------------------------------------- actions

    void RefreshNow_Click(object sender, RoutedEventArgs e) => _ = RefreshAsync();

    void History_Click(object sender, RoutedEventArgs e) => App.Shell?.Navigate(9);

    void OpenSecurity_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo("windowsdefender://threat") { UseShellExecute = true });
        }
        catch
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:windowsdefender") { UseShellExecute = true });
            }
            catch
            {
                App.Shell?.Toast("Could not open Windows Security", false);
            }
        }
    }
}
