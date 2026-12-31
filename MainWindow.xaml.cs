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
    readonly FrameworkElement[] _pages = new FrameworkElement[13];
    System.Windows.Controls.RadioButton[] _rail;
    readonly string[] _titles =
    {
        "Dashboard", "Memory", "CPU usage", "Startup apps",
        "Cleanup", "Optimize", "Gaming mode", "Settings", "Pulse", "History",
        "Antivirus", "GPU usage", "Storage"
    };
    readonly string[] _subtitles =
    {
        "Live view of your system",
        "Find and stop the apps eating your RAM",
        "See what is using the CPU and calm it down",
        "Fewer apps launching every time you boot",
        "Reclaim disk space, safely",
        "Tune power and responsiveness",
        "Live HUD, smart boost and automatic help while you play",
        "Appearance, accent and administrator access",
        "A full check of what is good and what is not",
        "What changed, what broke, and how to undo it",
        "Protection status, scans, controls and install watch",
        "See which apps are using the graphics card and how much",
        "See what is using your drive space, safely"
    };

    int _pageIndex;
    readonly List<int> _history = new();
    CancellationTokenSource _toastCts;
    readonly List<PaletteItem> _palette = new();
    bool _paletteOpen;
    HwndSource _hwndSource;

    System.Windows.Controls.Control _railHotItem;
    FrameworkElement _railTipItem;
    bool _railTipOn;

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
            NavGaming, NavSettings, NavDiagnose, NavHistory, NavAntivirus, NavGpu, NavStorage
        };
        foreach (var item in _rail)
        {
            item.MouseEnter += RailItem_MouseEnter;
            item.MouseLeave += RailItem_MouseLeave;
        }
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
        PreviewMouseDown += OnPreviewMouseDown;

        SyncThemeSwatches();
        BuildPalette();
    }

    void BuildPalette()
    {
        _palette.Clear();
        _palette.Add(new PaletteItem { Title = "Dashboard", Sub = "Live view of your system", Glyph = "\uE80F", Page = 0 });
        _palette.Add(new PaletteItem { Title = "Memory X-ray", Sub = "See what is using RAM, and why", Glyph = "\uE950", Page = 1 });
        _palette.Add(new PaletteItem { Title = "CPU usage", Sub = "Find apps using the CPU and calm them down", Glyph = "\uE964", Page = 2 });
        _palette.Add(new PaletteItem { Title = "GPU usage", Sub = "See who is using the graphics card and how much", Glyph = "\uE7F4", Page = 11 });
        _palette.Add(new PaletteItem { Title = "Startup apps", Sub = "Fewer apps launching at sign-in", Glyph = "\uE768", Page = 3 });
        _palette.Add(new PaletteItem { Title = "Cleanup", Sub = "Reclaim disk space safely", Glyph = "\uE74D", Page = 4 });
        _palette.Add(new PaletteItem { Title = "Optimize", Sub = "Power and responsiveness", Glyph = "\uE9D9", Page = 5 });
        _palette.Add(new PaletteItem { Title = "Storage", Sub = "See drives and the folders using the most space", Glyph = "\uEDA2", Page = 12 });
        _palette.Add(new PaletteItem { Title = "Gaming mode", Sub = "Smart boost, auto-clean, auto-end and restore", Glyph = "\uE7FC", Page = 6 });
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

    public GpuUsageView GpuPage => _pages[11] as GpuUsageView;

    public StorageView StoragePage => _pages[12] as StorageView;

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
        StartBrandMotion();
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

    public void ShowPage(int index) => ShowPage(index, fromHistory: false);

    void ShowPage(int index, bool fromHistory)
    {
        if (index < 0 || index >= _pages.Length) return;

        // Remember where we came from so the header Back button can return in
        // one step. Going back itself never adds to the trail.
        if (!fromHistory && index != _pageIndex)
        {
            if (_history.Count == 0 || _history[^1] != _pageIndex)
                _history.Add(_pageIndex);
            if (_history.Count > 40) _history.RemoveAt(0);
        }

        _pageIndex = index;

        if (_pages[index] == null)
            _pages[index] = CreatePage(index);

        for (int i = 0; i < _pages.Length; i++)
            if (_pages[i] != null)
                _pages[i].Visibility = i == index ? Visibility.Visible : Visibility.Collapsed;

        PageTitle.Text = _titles[index];
        PageSubtitle.Text = _subtitles[index];
        if (_rail != null && index < _rail.Length) _rail[index].IsChecked = true;
        if (BackBtn != null) BackBtn.IsEnabled = _history.Count > 0;

        if (_pages[index] is IPage page) page.OnActivated();

        // Soft-lit page arrival: fade and a short lift, visual only.
        Motion.PageIn(_pages[index]);
        AnimateHeaderTitle();
    }

    void Back_Click(object sender, RoutedEventArgs e) => GoBack();

    /// <summary>Returns to the previously visited page in one step.</summary>
    public void GoBack()
    {
        if (_history.Count == 0) return;
        int previous = _history[^1];
        _history.RemoveAt(_history.Count - 1);
        ShowPage(previous, fromHistory: true);
    }

    FrameworkElement CreatePage(int index)
    {
        FrameworkElement page = index switch
        {
            1 => new MemoryView(),
            2 => new CpuUsageView(),
            3 => new StartupView(),
            4 => new CleanupView(),
            5 => new OptimizeView(),
            6 => new GamingView(),
            7 => new SettingsView(),
            8 => new DiagnoseView(),
            9 => new HistoryView(),
            10 => new AntivirusView(),
            11 => new GpuUsageView(),
            12 => new StorageView(),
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

    void Rail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement el || el.Tag is not string tag) return;
        if (int.TryParse(tag, out int page)) Navigate(page);
    }

    // ---- minimal icon rail: the pill never widens. Hovering an icon zooms the
    // ---- icon a little and pops its page name out beside it in a small bubble.

    void RailItem_MouseEnter(object sender, MouseEventArgs e)
    {
        if (sender is not System.Windows.Controls.Control item) return;
        ZoomRailIcon(item, 1.22);
        ShowRailTip(item, animate: true);
    }

    void RailItem_MouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not System.Windows.Controls.Control item) return;
        ZoomRailIcon(item, 1.0);
        if (ReferenceEquals(_railTipItem, item)) HideRailTip(animate: true);
    }

    void ZoomRailIcon(System.Windows.Controls.Control item, double target)
    {
        item.ApplyTemplate();
        if (item.Template?.FindName("iconZoom", item) is not ScaleTransform zoom) return;

        zoom.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        if (target > 1) _railHotItem = item;
        else if (ReferenceEquals(_railHotItem, item)) _railHotItem = null;

        if (!Motion.Enabled)
        {
            zoom.ScaleX = target;
            zoom.ScaleY = target;
            return;
        }

        double from = double.IsNaN(zoom.ScaleX) ? 1 : zoom.ScaleX;
        IEasingFunction ease = target > 1
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(target > 1 ? 220 : 160);

        // Base value is the resting value; the animation carries it there.
        zoom.ScaleX = target;
        zoom.ScaleY = target;
        zoom.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease });
        zoom.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease });
    }

    void ShowRailTip(FrameworkElement item, bool animate)
    {
        string name = System.Windows.Automation.AutomationProperties.GetName(item);
        if (string.IsNullOrWhiteSpace(name)) name = item.ToolTip as string;
        if (string.IsNullOrWhiteSpace(name)) return;

        _railTipItem = item;
        _railTipOn = true;
        RailTipText.Text = name;
        RailTipLayer.Visibility = Visibility.Visible;

        // Measure the bubble first so it sits centered on the hovered icon.
        RailTip.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double height = RailTip.DesiredSize.Height > 0 ? RailTip.DesiredSize.Height : 30;

        var root = (FrameworkElement)Content;
        Point center = item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), root);
        Point pillRight = RailPill.TranslatePoint(new Point(RailPill.ActualWidth, 0), root);

        System.Windows.Controls.Canvas.SetLeft(RailTip, pillRight.X + 10);
        System.Windows.Controls.Canvas.SetTop(RailTip,
            Math.Clamp(center.Y - height / 2, 10, Math.Max(10, root.ActualHeight - height - 10)));

        RailTip.BeginAnimation(OpacityProperty, null);
        RailTipScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RailTipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RailTipShift.BeginAnimation(TranslateTransform.XProperty, null);

        if (!animate || !Motion.Enabled)
        {
            RailTip.Opacity = 1;
            RailTipScale.ScaleX = 1;
            RailTipScale.ScaleY = 1;
            RailTipShift.X = 0;
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.35 };

        RailTip.Opacity = 1;
        RailTip.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });

        RailTipScale.ScaleX = 1;
        RailTipScale.ScaleY = 1;
        RailTipScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = pop });
        RailTipScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.82, 1, TimeSpan.FromMilliseconds(230)) { EasingFunction = pop });

        RailTipShift.X = 0;
        RailTipShift.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(-8, 0, TimeSpan.FromMilliseconds(210)) { EasingFunction = ease });
    }

    void HideRailTip(bool animate)
    {
        _railTipItem = null;
        _railTipOn = false;

        RailTip.BeginAnimation(OpacityProperty, null);
        RailTipScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        RailTipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RailTipShift.BeginAnimation(TranslateTransform.XProperty, null);

        if (!animate || !Motion.Enabled)
        {
            RailTip.Opacity = 0;
            RailTipLayer.Visibility = Visibility.Collapsed;
            return;
        }

        double fromOpacity = RailTip.Opacity;
        RailTip.Opacity = 0;
        RailTipScale.ScaleX = 0.9;
        RailTipScale.ScaleY = 0.9;
        var fade = new DoubleAnimation(fromOpacity, 0, TimeSpan.FromMilliseconds(110))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        fade.Completed += (_, _) =>
        {
            // A new icon may have been hovered while this fade was running.
            if (_railTipOn) return;
            RailTipLayer.Visibility = Visibility.Collapsed;
            RailTipScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RailTipScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RailTipScale.ScaleX = 1;
            RailTipScale.ScaleY = 1;
            RailTipShift.X = 0;
        };
        RailTip.BeginAnimation(OpacityProperty, fade);
    }

    /// <summary>Used by the off-screen renderer to photograph the rail hover bubble.</summary>
    public void ShowRailHoverForRender(int index = 0)
    {
        if (_rail == null || index < 0 || index >= _rail.Length) return;
        var item = _rail[index];
        item.ApplyTemplate();
        item.UpdateLayout();
        ZoomRailIcon(item, 1.22);
        ShowRailTip(item, animate: false);
    }

    public void HideRailHoverForRender()
    {
        if (_railHotItem != null) ZoomRailIcon(_railHotItem, 1.0);
        HideRailTip(animate: false);
    }

    // ---- Vitals mark: its own tile in the top-left corner with a slow ripple ----

    void Brand_MouseEnter(object sender, MouseEventArgs e) => ZoomBrand(1.09, animate: true);

    void Brand_MouseLeave(object sender, MouseEventArgs e) => ZoomBrand(1.0, animate: true);

    void ZoomBrand(double target, bool animate)
    {
        BrandPlaqueScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        BrandPlaqueScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

        if (!animate || !Motion.Enabled)
        {
            BrandPlaqueScale.ScaleX = target;
            BrandPlaqueScale.ScaleY = target;
            return;
        }

        double from = double.IsNaN(BrandPlaqueScale.ScaleX) ? 1 : BrandPlaqueScale.ScaleX;
        IEasingFunction ease = target > 1
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };
        var duration = TimeSpan.FromMilliseconds(220);

        BrandPlaqueScale.ScaleX = target;
        BrandPlaqueScale.ScaleY = target;
        BrandPlaqueScale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease });
        BrandPlaqueScale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(from, target, duration) { EasingFunction = ease });
    }

    /// <summary>
    /// Slow, calm loop for the Vitals mark: a thin accent ring ripples outward
    /// and fades while the bolt breathes slightly. Only opacity and render
    /// transforms animate, and nothing runs when Windows motion is off.
    /// </summary>
    void StartBrandMotion()
    {
        if (!Motion.Enabled) return;

        var loop = TimeSpan.FromSeconds(3.6);
        var rippleEase = new CubicEase { EasingMode = EasingMode.EaseOut };

        static DoubleAnimationUsingKeyFrames RippleScale()
        {
            var scale = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(3.6),
                RepeatBehavior = RepeatBehavior.Forever
            };
            scale.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.82, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            scale.KeyFrames.Add(new EasingDoubleKeyFrame(1.62, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5)))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
            scale.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.82, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.6))));
            return scale;
        }

        BrandRippleScale.BeginAnimation(ScaleTransform.ScaleXProperty, RippleScale());
        BrandRippleScale.BeginAnimation(ScaleTransform.ScaleYProperty, RippleScale());

        var fade = new DoubleAnimationUsingKeyFrames { Duration = loop, RepeatBehavior = RepeatBehavior.Forever };
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(0.72, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(0.28))));
        fade.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.5)))
        {
            EasingFunction = rippleEase
        });
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(loop)));
        BrandRipple.BeginAnimation(OpacityProperty, fade);

        static DoubleAnimationUsingKeyFrames Breath()
        {
            var breath = new DoubleAnimationUsingKeyFrames
            {
                Duration = TimeSpan.FromSeconds(3.6),
                RepeatBehavior = RepeatBehavior.Forever
            };
            breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.15, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.2)))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2.6)))
            {
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            });
            breath.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.6))));
            return breath;
        }

        BrandGlyphScale.BeginAnimation(ScaleTransform.ScaleXProperty, Breath());
        BrandGlyphScale.BeginAnimation(ScaleTransform.ScaleYProperty, Breath());
    }

    void OnPreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.XButton1)
        {
            GoBack();
            e.Handled = true;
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

        // Back one step: Alt+Left, Backspace or the browser-style mouse button
        // (handled in OnPreviewMouseDown). Never while typing in a text box.
        bool typing = Keyboard.FocusedElement is System.Windows.Controls.TextBox;
        if (!typing && ((Keyboard.Modifiers == ModifierKeys.Alt && e.SystemKey == Key.Left) ||
                        (Keyboard.Modifiers == ModifierKeys.None && e.Key == Key.Back)))
        {
            if (_history.Count > 0) { GoBack(); e.Handled = true; return; }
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
