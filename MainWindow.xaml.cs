using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Vitals.Controls;
using Vitals.Core;
using Vitals.Views;

namespace Vitals;

public partial class MainWindow : Window
{
    public static MainWindow Shell;

    readonly MetricsService _metrics = new();
    readonly FrameworkElement[] _pages = new FrameworkElement[11];
    System.Windows.Controls.RadioButton[] _rail;
    readonly string[] _titles =
    {
        "Dashboard", "Memory", "Background services", "Startup apps",
        "Cleanup", "Optimize", "Gaming mode", "Settings", "Pulse", "History",
        "Antivirus"
    };
    readonly string[] _subtitles =
    {
        "Live view of your system",
        "Find and stop the apps eating your RAM",
        "Stop what you don't need - keep what matters",
        "Fewer apps launching every time you boot",
        "Reclaim disk space, safely",
        "Tune power and responsiveness",
        "Live HUD, pre-flight checks and one-click boost",
        "Appearance, accent and administrator access",
        "A full check of what is good and what is not",
        "What changed, what broke, and how to undo it",
        "Protection status, scans, controls and install watch"
    };

    int _pageIndex;
    CancellationTokenSource _toastCts;
    readonly List<PaletteItem> _palette = new();
    bool _paletteOpen;
    HwndSource _hwndSource;

    const double RailCollapsedWidth = 56;
    const double RailExpandedWidth = 216;
    readonly List<System.Windows.Controls.TextBlock> _railLabels = new();
    readonly List<TranslateTransform> _railLabelShifts = new();
    bool _railExpanded;

    sealed class PaletteItem
    {
        public string Title { get; set; }
        public string Sub { get; set; }
        public string Glyph { get; set; }
        public int Page { get; set; }
    }

    public MetricsService Metrics => _metrics;

    public MainWindow()
    {
        Shell = this;
        App.Shell = this;
        InitializeComponent();
        _rail = new[]
        {
            NavDashboard, NavMemory, NavServices, NavStartup, NavCleanup, NavOptimize,
            NavGaming, NavSettings, NavDiagnose, NavHistory, NavAntivirus
        };
        CenterOnPrimary();

        // The dashboard is created with the window; every other page is
        // built the first time it is opened to keep startup memory low.
        _pages[0] = DashboardPage;

        SourceInitialized += OnSourceInitialized;
        StateChanged += OnStateChanged;
        Activated += OnActivatedRestore;
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += (_, _) =>
        {
            _hwndSource?.RemoveHook(WndProc);
            _metrics.Dispose();
        };
        PreviewKeyDown += OnPreviewKeyDown;

        SyncThemeSwatches();
        BuildPalette();
    }

    void BuildPalette()
    {
        _palette.Clear();
        _palette.Add(new PaletteItem { Title = "Dashboard", Sub = "Live view of your system", Glyph = "\uE80F", Page = 0 });
        _palette.Add(new PaletteItem { Title = "Memory X-ray", Sub = "See what is using RAM, and why", Glyph = "\uE950", Page = 1 });
        _palette.Add(new PaletteItem { Title = "Background services", Sub = "Stop what you do not need", Glyph = "\uE9F5", Page = 2 });
        _palette.Add(new PaletteItem { Title = "Startup apps", Sub = "Fewer apps launching at sign-in", Glyph = "\uE768", Page = 3 });
        _palette.Add(new PaletteItem { Title = "Cleanup", Sub = "Reclaim disk space safely", Glyph = "\uE74D", Page = 4 });
        _palette.Add(new PaletteItem { Title = "Optimize", Sub = "Power and responsiveness", Glyph = "\uE9D9", Page = 5 });
        _palette.Add(new PaletteItem { Title = "Gaming mode", Sub = "Boost before you play, restore after", Glyph = "\uE7FC", Page = 6 });
        _palette.Add(new PaletteItem { Title = "Settings", Sub = "Appearance, accent and access", Glyph = "\uE713", Page = 7 });
        _palette.Add(new PaletteItem { Title = "Pulse", Sub = "Full system check - what is good and what is not", Glyph = "\uE9D9", Page = 8 });
        _palette.Add(new PaletteItem { Title = "What changed?", Sub = "Timeline, crashes and undo", Glyph = "\uE81C", Page = 9 });
        _palette.Add(new PaletteItem { Title = "Antivirus", Sub = "Scans, deep checks and install watch", Glyph = "\uEA18", Page = 10 });
    }

    void OpenPalette()
    {
        _paletteOpen = true;
        PaletteHost.Visibility = Visibility.Visible;
        PaletteInput.Text = "";
        FilterPalette("");
        PlayPaletteEntrance();
        Dispatcher.BeginInvoke(new Action(() =>
        {
            PaletteInput.Focus();
            if (PaletteList.Items.Count > 0) PaletteList.SelectedIndex = 0;
        }));
    }

    void PlayPaletteEntrance()
    {
        PaletteHost.BeginAnimation(OpacityProperty, null);
        PalettePanel.BeginAnimation(OpacityProperty, null);

        if (!Motion.Enabled)
        {
            PaletteHost.Opacity = 1;
            PalettePanel.Opacity = 1;
            PaletteShift.Y = 0;
            return;
        }

        PaletteHost.Opacity = 0;
        PalettePanel.Opacity = 0;
        PaletteHost.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(170))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        PalettePanel.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        Motion.SlideY(PaletteShift, -12, 0, 290);
    }

    void AnimateHeaderTitle()
    {
        HeaderTitleBlock.BeginAnimation(OpacityProperty, null);
        HeaderTitleShift.BeginAnimation(TranslateTransform.YProperty, null);

        if (!Motion.Enabled)
        {
            HeaderTitleBlock.Opacity = 1;
            HeaderTitleShift.Y = 0;
            return;
        }

        HeaderTitleBlock.Opacity = 0;
        HeaderTitleShift.Y = 7;
        HeaderTitleBlock.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(210))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            });
        HeaderTitleShift.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(7, 0, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
    }

    void ClosePalette()
    {
        _paletteOpen = false;
        PaletteHost.Visibility = Visibility.Collapsed;
        _pages[_pageIndex]?.Focus();
    }

    void FilterPalette(string query)
    {
        query = (query ?? "").Trim();
        var items = query.Length == 0
            ? _palette
            : _palette.Where(p =>
                (p.Title?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
                (p.Sub?.IndexOf(query, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0).ToList();

        PaletteList.ItemsSource = items;
        PaletteList.SelectedIndex = items.Count > 0 ? 0 : -1;
    }

    void Palette_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (_paletteOpen) FilterPalette(PaletteInput.Text);
    }

    void Palette_Activate(object sender, RoutedEventArgs e) => ActivatePalette();

    void PaletteInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        int count = PaletteList.Items.Count;
        if (count == 0) return;

        if (e.Key == Key.Down || e.Key == Key.Up)
        {
            int next = Math.Clamp(PaletteList.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, count - 1);
            PaletteList.SelectedIndex = next;
            PaletteList.ScrollIntoView(PaletteList.SelectedItem);
            e.Handled = true;
        }
    }

    void PaletteList_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            ActivatePalette();
            e.Handled = true;
        }
    }

    void ActivatePalette()
    {
        if (PaletteList.SelectedItem is not PaletteItem item) return;
        ClosePalette();
        Navigate(item.Page);
    }

    void PaletteBackdrop_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (ReferenceEquals(e.OriginalSource, PaletteHost)) ClosePalette();
    }

    public GamingView GamingPage => _pages[6] as GamingView;

    public MemoryView MemoryPage => _pages[1] as MemoryView;

    public SettingsView SettingsPage => _pages[7] as SettingsView;

    public AntivirusView AntivirusPage => _pages[10] as AntivirusView;

    public void SyncThemeSwatches() => SettingsPage?.Sync();

    public void SyncModePills() => SettingsPage?.Sync();

    public void RefreshForTheme() => SettingsPage?.Sync();

    void OnSourceInitialized(object sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        ApplyWindowFrame(handle);

        // Vitals is a compact, resizable window: maximize is intentionally
        // unavailable, so remove it from the system menu as well.
        var menu = Native.GetSystemMenu(handle, false);
        if (menu != IntPtr.Zero)
            Native.DeleteMenu(menu, Native.SC_MAXIMIZE, Native.MF_BYCOMMAND);

        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource?.AddHook(WndProc);
    }

    void OnStateChanged(object sender, EventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            // Covers double-click, Win+Up, snap and shell commands: stay windowed.
            WindowState = WindowState.Normal;
            return;
        }

        if (WindowState != WindowState.Minimized) return;

        // Return idle heap and resident pages to the OS while hidden. Do the
        // collection off the UI thread so the taskbar can restore instantly.
        _ = Task.Run(TrimWorkingSet);
    }

    void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount != 1) return;
        if (e.OriginalSource is DependencyObject source && IsInteractive(source)) return;

        try
        {
            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }
        catch { }
    }

    static bool IsInteractive(DependencyObject source)
    {
        for (var d = source; d != null; d = ParentOf(d))
        {
            if (d is System.Windows.Controls.Primitives.ButtonBase ||
                d is System.Windows.Controls.Primitives.TextBoxBase ||
                d is System.Windows.Controls.Primitives.Selector ||
                d is System.Windows.Controls.Primitives.Thumb ||
                d is System.Windows.Controls.Slider ||
                d is System.Windows.Controls.Primitives.ScrollBar)
                return true;
        }
        return false;
    }

    static DependencyObject ParentOf(DependencyObject d)
        => d is Visual || d is System.Windows.Media.Media3D.Visual3D
            ? VisualTreeHelper.GetParent(d)
            : LogicalTreeHelper.GetParent(d);

    void Minimize_Click(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    void Close_Click(object sender, RoutedEventArgs e) => Close();

    void OnActivatedRestore(object sender, EventArgs e)
    {
        if (WindowState != WindowState.Minimized) return;

        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero)
            Native.ShowWindow(handle, Native.SW_RESTORE);
        else
            WindowState = WindowState.Normal;
    }

    void OnClosing(object sender, CancelEventArgs e)
    {
        // A tray-enabled close hides the window instead of ending the app.
        // The tray's Exit command sets ExitRequested first and closes for real.
        if (!App.KeepInTray || App.ExitRequested) return;

        e.Cancel = true;
        Hide();
        _ = Task.Run(TrimWorkingSet);
        App.NotifyTrayHint();
    }

    /// <summary>
    /// Taskbar clicks arrive as SC_RESTORE. WPF normally handles this itself,
    /// but doing it explicitly keeps a minimized window from staying tucked
    /// behind the shell on slower machines.
    /// </summary>
    IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_ACTIVATE = 0x0006;
        const int WM_SYSCOMMAND = 0x0112;
        const int SC_MAXIMIZE = (int)Native.SC_MAXIMIZE;
        const int SC_RESTORE = 0xF120;
        const int WA_INACTIVE = 0;

        if (msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_MAXIMIZE)
        {
            // No maximize: Win+Up, snap and shell commands leave the window
            // in its normal resizable state.
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == WM_SYSCOMMAND && ((int)wParam & 0xFFF0) == SC_RESTORE)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (WindowState == WindowState.Minimized)
                    Native.ShowWindow(hwnd, Native.SW_RESTORE);
                Activate();
            }), DispatcherPriority.Input);
        }
        else if (msg == WM_ACTIVATE && ((int)wParam & 0xFFFF) != WA_INACTIVE &&
                 WindowState == WindowState.Minimized)
        {
            Native.ShowWindow(hwnd, Native.SW_RESTORE);
        }

        return IntPtr.Zero;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        CollectRailLabels();
        ShowPage(0);

        _metrics.Updated += OnMetrics;
        _metrics.Start();

        // Learn the baseline quietly; the History page shows differences later.
        _ = HistoryStore.CaptureSnapshotAsync();

        // Show a recovered-session notice once the layout has settled.
        if (!string.IsNullOrWhiteSpace(App.PendingNotice))
        {
            string notice = App.PendingNotice;
            App.PendingNotice = null;
            Dispatcher.BeginInvoke(new Action(() => Toast(notice)), DispatcherPriority.ApplicationIdle);
        }

        // One early trim once the startup layout has settled; this releases
        // JIT and XAML parsing pages that the app no longer touches.
        _ = Task.Delay(TimeSpan.FromSeconds(20)).ContinueWith(_ => TrimWorkingSet());
    }

    void TrimWorkingSet()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Optimized, false, false);
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Optimized, false, false);
            using var process = Process.GetCurrentProcess();
            Native.EmptyWorkingSet(process.Handle);
        }
        catch { }
    }

    void CenterOnPrimary()
    {
        var area = SystemParameters.WorkArea;
        double w = Math.Min(Width > 0 ? Width : 1220, area.Width);
        double h = Math.Min(Height > 0 ? Height : 820, area.Height);

        Width = w;
        Height = h;
        Left = area.Left + Math.Max(0, (area.Width - w) / 2);
        Top = area.Top + Math.Max(0, (area.Height - h) / 2);
    }

    void OnMetrics(MetricsSnapshot snapshot)
    {
        Dispatcher.BeginInvoke(new Action(() => DashboardPage.OnMetrics(snapshot)));
    }

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Length) return;
        _pageIndex = index;

        if (_pages[index] == null)
            _pages[index] = CreatePage(index);

        for (int i = 0; i < _pages.Length; i++)
            if (_pages[i] != null)
                _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;

        PageTitle.Text = _titles[index];
        PageSubtitle.Text = _subtitles[index];
        if (_rail != null && index < _rail.Length) _rail[index].IsChecked = true;

        if (_pages[index] is IPage page) page.OnActivated();

        // Soft-lit page arrival: fade and a short lift, visual only.
        Motion.PageIn(_pages[index]);
        AnimateHeaderTitle();
    }

    FrameworkElement CreatePage(int index)
    {
        FrameworkElement page = index switch
        {
            1 => new MemoryView(),
            2 => new ServicesView(),
            3 => new StartupView(),
            4 => new CleanupView(),
            5 => new OptimizeView(),
            6 => new GamingView(),
            7 => new SettingsView(),
            8 => new DiagnoseView(),
            9 => new HistoryView(),
            10 => new AntivirusView(),
            _ => null
        };

        if (page != null)
        {
            page.Visibility = Visibility.Collapsed;
            PageHost.Children.Add(page);
        }

        return page;
    }

    public void Navigate(int index) => ShowPage(index);

    void Home_Click(object sender, RoutedEventArgs e) => Navigate(0);

    void Rail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not string tag) return;
        if (int.TryParse(tag, out int page)) Navigate(page);
    }

    // ---- floating nav pill: expands on hover to show page names ----

    void CollectRailLabels()
    {
        _railLabels.Clear();
        _railLabelShifts.Clear();
        if (_rail == null) return;

        foreach (var item in _rail)
        {
            if (item == null) continue;
            item.ApplyTemplate();
            if (item.Template.FindName("label", item) is System.Windows.Controls.TextBlock label)
                _railLabels.Add(label);
            if (item.Template.FindName("labelShift", item) is TranslateTransform shift)
                _railLabelShifts.Add(shift);
        }
    }

    void RailHost_MouseEnter(object sender, MouseEventArgs e) => SetRailExpanded(true, animate: true);

    void RailHost_MouseLeave(object sender, MouseEventArgs e) => SetRailExpanded(false, animate: true);

    /// <summary>Used by the off-screen renderer to photograph the expanded nav pill.</summary>
    public void SetRailForRender(bool expanded) => SetRailExpanded(expanded, animate: false);

    void SetRailExpanded(bool expanded, bool animate)
    {
        if (_railExpanded == expanded) return;
        _railExpanded = expanded;
        double width = expanded ? RailExpandedWidth : RailCollapsedWidth;
        double opacity = expanded ? 1 : 0;
        double shift = expanded ? 0 : -6;
        bool motion = animate && Motion.Enabled;

        RailHost.BeginAnimation(WidthProperty, null);
        RailBrandText.BeginAnimation(OpacityProperty, null);
        RailBrandShift.BeginAnimation(TranslateTransform.XProperty, null);
        foreach (var label in _railLabels) label.BeginAnimation(OpacityProperty, null);
        foreach (var s in _railLabelShifts) s.BeginAnimation(TranslateTransform.XProperty, null);

        if (!motion)
        {
            RailHost.Width = width;
            RailBrandText.Opacity = opacity;
            RailBrandShift.X = shift;
            foreach (var label in _railLabels) label.Opacity = opacity;
            foreach (var s in _railLabelShifts) s.X = shift;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        RailHost.BeginAnimation(WidthProperty,
            new DoubleAnimation(width, TimeSpan.FromMilliseconds(expanded ? 260 : 200)) { EasingFunction = ease });
        RailBrandText.BeginAnimation(OpacityProperty,
            new DoubleAnimation(opacity, TimeSpan.FromMilliseconds(expanded ? 180 : 90)));
        RailBrandShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(shift, TimeSpan.FromMilliseconds(expanded ? 220 : 100)) { EasingFunction = ease });

        for (int i = 0; i < _railLabels.Count; i++)
        {
            var delay = expanded ? TimeSpan.FromMilliseconds(40 + i * 13) : TimeSpan.Zero;
            var duration = expanded ? TimeSpan.FromMilliseconds(190) : TimeSpan.FromMilliseconds(90);
            _railLabels[i].BeginAnimation(OpacityProperty,
                new DoubleAnimation(opacity, duration) { BeginTime = delay, EasingFunction = ease });
            if (i < _railLabelShifts.Count)
                _railLabelShifts[i].BeginAnimation(TranslateTransform.XProperty,
                    new DoubleAnimation(shift, duration) { BeginTime = delay, EasingFunction = ease });
        }
    }

    void Palette_Click(object sender, RoutedEventArgs e) => OpenPalette();

    /// <summary>Used by the off-screen renderer to photograph the palette.</summary>
    public void ShowPaletteForRender() => OpenPalette();

    void RefreshCurrent()
    {
        if (_pages[_pageIndex] is IPage page) page.OnRefresh();
        Toast("Refreshed");
    }

    void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_paletteOpen)
        {
            if (e.Key == Key.Escape) { ClosePalette(); e.Handled = true; return; }
            if (e.Key == Key.Enter) { ActivatePalette(); e.Handled = true; return; }
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.K)
        {
            if (_paletteOpen) ClosePalette(); else OpenPalette();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5)
        {
            RefreshCurrent();
            e.Handled = true;
        }

        if (Keyboard.Modifiers == ModifierKeys.Control && e.Key >= Key.D1 && e.Key <= Key.D9)
        {
            Navigate(e.Key - Key.D1);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.D0)
        {
            Navigate(0);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.H)
        {
            Navigate(9);
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && e.Key == Key.R)
        {
            RefreshCurrent();
            e.Handled = true;
        }
    }

    public async void Toast(string message, bool success = true)
    {
        try
        {
            ToastText.Text = message;
            ToastDot.Fill = success ? Theme.Safe : Theme.Danger;

            ToastHost.BeginAnimation(OpacityProperty, null);
            if (!Motion.Enabled)
            {
                ToastShift.Y = 0;
                ToastHost.Opacity = 1;
            }
            else
            {
                ToastHost.Opacity = 0;
                Motion.SlideY(ToastShift, 10, 0, 260);
                ToastHost.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
                    });
            }

            _toastCts?.Cancel();
            _toastCts = new CancellationTokenSource();
            var token = _toastCts.Token;

            await Task.Delay(3200, token);
            if (token.IsCancellationRequested) return;

            var fade = new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(240));
            fade.Completed += (_, _) =>
            {
                ToastHost.BeginAnimation(OpacityProperty, null);
                ToastHost.Opacity = 0;
            };
            ToastHost.BeginAnimation(OpacityProperty, fade);
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    void ApplyWindowFrame(IntPtr handle)
    {
        try
        {
            int dark = 1;
            Native.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));

            // Windows 11: keep the soft rounded silhouette on the frameless window.
            int round = 2; // DWMWCP_ROUND
            Native.DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
        }
        catch { }
    }
}
