using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vitals.Core;

namespace Vitals;

public partial class App : Application
{
    static Mutex _instanceMutex;
    static EventWaitHandle _openSignal;

    public static MainWindow Shell { get; set; }

    /// <summary>Notification-area icon, present only while Vitals lives in the tray.</summary>
    public static TrayIcon Tray { get; private set; }

    /// <summary>True when closing the window should tuck Vitals into the tray.</summary>
    public static bool KeepInTray { get; private set; }

    /// <summary>True while the tray's Exit command is unwinding the app.</summary>
    public static bool ExitRequested { get; private set; }

    /// <summary>One quiet notice to show after a recovered session.</summary>
    public static string PendingNotice { get; set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ThemeManager.Initialize();

        if (e.Args.Any(a => a.Equals("--selftest", StringComparison.OrdinalIgnoreCase)))
        {
            SelfTest.Run();
            Shutdown();
            return;
        }

#if !STORE_BUILD
        if (e.Args.Any(a => a.Equals("--avtest", StringComparison.OrdinalIgnoreCase)))
        {
            // The EICAR sample is only written when the PC owner has agreed:
            // both --avtest and --eicar-consent must be passed.
            bool consent = e.Args.Any(a => a.Equals("--eicar-consent", StringComparison.OrdinalIgnoreCase));
            AntivirusTest.Run(consent);
            Shutdown();
            return;
        }
#endif

        if (e.Args.Any(a => a.Equals("--gamingtest", StringComparison.OrdinalIgnoreCase)))
        {
            GamingRoundTrip.Run();
            Shutdown();
            return;
        }

        if (e.Args.Any(a => a.Equals("--render", StringComparison.OrdinalIgnoreCase)))
        {
            RenderPages();
            return;
        }

#if !STORE_BUILD
        if (e.Args.Any(a => a.Equals("--updatetest", StringComparison.OrdinalIgnoreCase)))
        {
            UpdateSelfTest.Run();
            Shutdown();
            return;
        }
#endif

        // Always run as administrator: when the owner turned it on in Settings,
        // restart elevated on each launch so administrator actions work without
        // a separate prompt. Headless runs (selftest, render, ...) return above
        // and are never elevated here; an already-elevated instance is left alone.
        if (StateStore.State.RunAsAdmin && !Admin.IsElevated)
        {
            if (Admin.RelaunchElevated()) Shutdown();
            return;
        }

        // One Vitals at a time. A second launch just brings the first window
        // forward instead of creating a duplicate tray icon or dashboard.
        if (!AcquireSingleInstance())
        {
            SignalExistingInstance();
            Shutdown();
            return;
        }

        ListenForOpenSignal();

        // Background install watch: on by default while Vitals runs. It only
        // notices new programs and queues quiet Defender folder scans, and it
        // pauses during Gaming Mode and on battery.
        InstallWatcher.Finding += OnInstallFinding;
        try { InstallWatcher.Start(); } catch { }

        // Background intrusion watch: reads Windows' own signals for remote
        // access, unusual sign-ins, new administrators and new services while
        // Vitals runs. Read-only, and pauses during Gaming Mode and on battery.
        IntrusionWatcher.Finding += OnIntrusionFinding;
        try { IntrusionWatcher.Start(); } catch { }

        // Remove setups left by an earlier update check so the data folder
        // does not keep a 60 MB installer around. Files from the last two
        // hours are kept in case an update is still in progress.
#if !STORE_BUILD
        try { UpdateService.CleanupDownloads(); } catch { }
#endif

        // A boost cannot outlive the app or a shutdown. An active session found
        // here means the previous run never ended cleanly, so put the original
        // Windows settings back before showing anything.
        try
        {
            var recovered = GamingMode.RecoverInterruptedSession();
            if (recovered != null)
            {
                HistoryStore.Record("game", "Gaming boost ended after restart",
                    $"{recovered.SettingsRestored} setting{(recovered.SettingsRestored == 1 ? "" : "s")} restored · " +
                    "the previous session did not end normally",
                    "Gaming mode");

                PendingNotice = recovered.SettingsRestored > 0 || recovered.PlanRestored
                    ? "Recovered the settings from your last gaming session"
                    : "Cleared the gaming boost left by the last session";
            }
        }
        catch { }

        // Release any apps parked by a run that ended unexpectedly.
        try { GamingMode.RecoverParked(); } catch { }

        // Automatic gaming help: watch for a game starting or closing while
        // Vitals runs, plus the Keep game first and heat/battery checks.
        try { GamingWatch.Start(); } catch { }

        // Optional auto clean for the Cleanup page: off unless the owner picks
        // every 6, 12 or 24 hours. Only safe Everyday items are cleaned, and
        // only while Vitals is running.
        try { AutoClean.EnsureStarted(); } catch { }

        // The installer launches this copy with --updated after an in-app
        // update. A recovered-session notice takes priority over this one.
        if (string.IsNullOrWhiteSpace(PendingNotice) &&
            e.Args.Any(a => a.Equals("--updated", StringComparison.OrdinalIgnoreCase)))
            PendingNotice = $"Updated to Vitals {UpdateService.DisplayVersion}";

        // Closing Vitals ends an active boost, so Windows is never left on
        // gaming settings after the app is gone.
        Exit += (_, _) =>
        {
            try
            {
                var ended = GamingMode.EndActiveSession();
                if (ended != null)
                    HistoryStore.Record("game", "Gaming session ended when Vitals closed",
                        $"{ended.SettingsRestored} setting{(ended.SettingsRestored == 1 ? "" : "s")} restored",
                        "Gaming mode");
            }
            catch { }
        };

        // A sign-out or shutdown should also put the settings back.
        SessionEnding += (_, _) =>
        {
            try { GamingMode.EndActiveSession(); } catch { }
        };

        DispatcherUnhandledException += (_, args) =>
        {
            try
            {
                Directory.CreateDirectory(StateStore.Root);
                File.AppendAllText(Path.Combine(StateStore.Root, "error.log"),
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {args.Exception}\r\n\r\n");
            }
            catch { }

            MessageBox.Show(args.Exception.Message, "Vitals", MessageBoxButton.OK, MessageBoxImage.Error);
            args.Handled = true;
        };

        bool startHidden = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        bool tray = startHidden || StateStore.State.TrayEnabled;

        if (tray)
        {
            KeepInTray = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            EnsureTray();
        }

        // Every ordinary launch, including a sign-in launch, opens the normal
        // centered window. Only an explicit --tray launch starts hidden.
        if (!startHidden) ShowMainWindow();
    }

    public static void ShowMainWindow()
    {
        if (Current is not App app) return;

        if (app.MainWindow == null)
            app.MainWindow = new MainWindow();

        var window = app.MainWindow;
        if (!window.Dispatcher.CheckAccess())
        {
            window.Dispatcher.BeginInvoke(new Action(ShowMainWindow));
            return;
        }

        bool minimized = window.WindowState == WindowState.Minimized;
        if (!window.IsVisible)
            window.Show();

        window.ShowInTaskbar = true;

        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle != IntPtr.Zero)
            {
                // Restoring natively preserves whether the window was
                // maximized; it only changes the minimized state.
                if (minimized)
                    Native.ShowWindow(handle, Native.SW_RESTORE);

                Native.BringWindowToTop(handle);
                ForceForeground(handle);
            }
        }
        catch { }

        window.Activate();
        window.Topmost = true;
        window.Topmost = false;
        window.Focus();

        // Give the shell a moment to process the restore, then re-assert the
        // foreground. This also covers a window that was hidden while minimized.
        window.Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                var handle = new WindowInteropHelper(window).Handle;
                if (window.WindowState == WindowState.Minimized)
                    Native.ShowWindow(handle, Native.SW_RESTORE);
                if (handle != IntPtr.Zero)
                    ForceForeground(handle);
                window.Activate();
            }
            catch { }
        }), System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>
    /// SetForegroundWindow is restricted unless the caller already owns the
    /// foreground queue. Sharing input briefly makes the restore reliable.
    /// </summary>
    static void ForceForeground(IntPtr handle)
    {
        try
        {
            var foreground = Native.GetForegroundWindow();
            uint foregroundThread = Native.GetWindowThreadProcessId(foreground, out _);
            uint currentThread = Native.GetCurrentThreadId();
            bool attached = false;

            if (foregroundThread != 0 && foregroundThread != currentThread)
                attached = Native.AttachThreadInput(currentThread, foregroundThread, true);

            Native.BringWindowToTop(handle);
            Native.SetForegroundWindow(handle);

            if (attached)
                Native.AttachThreadInput(currentThread, foregroundThread, false);
        }
        catch { }
    }

    /// <summary>
    /// Enables or disables Windows startup. Turning it on also keeps Vitals in
    /// the notification area, so a sign-in launch stays reachable after close.
    /// </summary>
    public static bool SetStartWithWindows(bool enabled)
    {
        if (!Tweaks.SetStartWithWindows(enabled)) return false;

        if (enabled && !StateStore.State.TrayEnabled)
        {
            StateStore.State.TrayEnabled = true;
            StateStore.Save();
            SetTrayEnabled(true);
        }

        return true;
    }

    /// <summary>Adds or removes the notification-area icon as the setting changes.</summary>
    public static void SetTrayEnabled(bool enabled)
    {
        if (enabled)
        {
            EnsureTray();
            return;
        }

        // Never strand a hidden app without a way back in.
        if (Current?.MainWindow?.IsVisible != true) return;

        KeepInTray = false;
        var tray = Tray;
        Tray = null;
        tray?.Dispose();

        if (Current != null) Current.ShutdownMode = ShutdownMode.OnMainWindowClose;
    }

    /// <summary>One gentle balloon the first time the window is tucked away.</summary>
    public static void NotifyTrayHint() => Tray?.Hint();

    public static void RefreshTrayTheme() => Tray?.Restyle();

    static void EnsureTray()
    {
        Tray ??= new TrayIcon(ShowMainWindow, ExitApplication, OpenAntivirusPage);
        KeepInTray = true;
        if (Current != null) Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    /// <summary>Opens (or restores) Vitals on the Antivirus page, e.g. from a tray notice.</summary>
    static void OpenAntivirusPage()
    {
        ShowMainWindow();
        Current?.Dispatcher?.BeginInvoke(new Action(() => Shell?.Navigate(10)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Only real findings from background install checks reach this: Defender
    /// flagged or handled something, or a deep check wants a look. If the
    /// window is on screen it gets a calm in-app toast; otherwise the tray
    /// shows one quiet balloon that opens Antivirus when clicked.
    /// </summary>
    static void OnInstallFinding(InstallFinding finding)
    {
        if (finding == null) return;

        void Show()
        {
            try
            {
                var win = Current?.MainWindow as MainWindow;
                if (win != null && win.IsVisible && win.WindowState != WindowState.Minimized)
                {
                    win.Toast(finding.Toast ?? finding.Title ?? "New install checked", !finding.Review);
                }
                else
                {
                    Tray?.Notify(finding.Title ?? "Vitals", finding.Message ?? finding.Toast ?? "", OpenAntivirusPage);
                }
            }
            catch { }
        }

        var dispatcher = Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) Show();
        else dispatcher.BeginInvoke(new Action(Show));
    }

    /// <summary>
    /// Only real break-in signs from Intrusion watch reach this: a remote
    /// sign-in while Remote Desktop is off, a new administrator, a weakened
    /// remote-access setting, a new service from an unusual folder, or a
    /// failed sign-in burst. Same calm toast or tray balloon as install checks.
    /// </summary>
    static void OnIntrusionFinding(IntrusionFinding finding)
    {
        if (finding == null) return;

        void Show()
        {
            try
            {
                var win = Current?.MainWindow as MainWindow;
                if (win != null && win.IsVisible && win.WindowState != WindowState.Minimized)
                {
                    win.Toast(finding.Toast ?? finding.Title ?? "Intrusion watch", !finding.Review);
                }
                else
                {
                    Tray?.Notify(finding.Title ?? "Vitals", finding.Message ?? finding.Toast ?? "", OpenAntivirusPage);
                }
            }
            catch { }
        }

        var dispatcher = Current?.Dispatcher;
        if (dispatcher == null) return;
        if (dispatcher.CheckAccess()) Show();
        else dispatcher.BeginInvoke(new Action(Show));
    }

    /// <summary>
    /// Calm in-app toast when the window is on screen, otherwise a quiet tray
    /// balloon. Safe to call from a background worker.
    /// </summary>
    public static void ToastSafe(string message, bool success = true)
    {
        var app = Current;
        if (app == null) return;

        void Show()
        {
            try
            {
                var win = app.MainWindow as MainWindow;
                if (win != null && win.IsVisible && win.WindowState != WindowState.Minimized)
                    win.Toast(message, success);
                else
                    Tray?.Notify("Vitals", message);
            }
            catch { }
        }

        if (app.Dispatcher.CheckAccess()) Show();
        else app.Dispatcher.BeginInvoke(new Action(Show));
    }

    static void ExitApplication()
    {
        ExitRequested = true;
        var tray = Tray;
        Tray = null;
        tray?.Dispose();
        Current?.Shutdown();
    }

    static bool AcquireSingleInstance()
    {
        try
        {
            var mutex = new Mutex(true, @"Local\Vitals.SingleInstance", out bool created);
            if (!created)
            {
                mutex.Dispose();
                return false;
            }

            _instanceMutex = mutex;
            return true;
        }
        catch { return true; }
    }

    static void ListenForOpenSignal()
    {
        try
        {
            _openSignal = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\Vitals.Open");
            var thread = new Thread(() =>
            {
                try
                {
                    while (_openSignal.WaitOne())
                        Current?.Dispatcher.BeginInvoke(new Action(ShowMainWindow));
                }
                catch { }
            })
            {
                IsBackground = true,
                Name = "Vitals open signal"
            };
            thread.Start();
        }
        catch { }
    }

    static void SignalExistingInstance()
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(@"Local\Vitals.Open");
            signal.Set();
        }
        catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            InstallWatcher.Finding -= OnInstallFinding;
            InstallWatcher.Stop();
        }
        catch { }

        try
        {
            IntrusionWatcher.Finding -= OnIntrusionFinding;
            IntrusionWatcher.Stop();
        }
        catch { }

        try { GamingWatch.Stop(); } catch { }

        try { AutoClean.Stop(); } catch { }

        try
        {
            Tray?.Dispose();
            Tray = null;
        }
        catch { }

        try { _openSignal?.Dispose(); } catch { }

        try
        {
            if (_instanceMutex != null)
            {
                _instanceMutex.ReleaseMutex();
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
        }
        catch { }

        base.OnExit(e);
    }

    async void RenderPages()
    {
        var dir = Path.Combine(Path.GetTempPath(), "vitals-render");
        Directory.CreateDirectory(dir);

        var window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -4000,
            Top = -4000,
            ShowInTaskbar = false
        };

        window.Show();
        var names = new[] { "dashboard", "memory", "cpu", "startup", "cleanup", "optimize", "gaming", "settings", "diagnose", "history", "antivirus", "gpu", "storage" };
        var layout = new StringBuilder();

        for (int i = 0; i < names.Length; i++)
        {
            window.Navigate(i);
            await Task.Delay(i == 0 ? 2500
                : i == 8 ? 14000
                : i == 9 ? 6500
                : 3800);

            if (i == 1)
            {
                window.MemoryPage?.ShowFirstDetailForRender();
                await Task.Delay(900);
            }

            window.UpdateLayout();
            var content = (FrameworkElement)window.Content;
            layout.AppendLine($"{names[i]}: content {Math.Max(1, (int)content.ActualWidth)}x{Math.Max(1, (int)content.ActualHeight)}");

            if (i == 6) DescribeGaming(window, layout);
            if (i == 10) DescribeAntivirus(window, layout);
            if (i == 11) DescribeGpu(window, layout);
            if (i == 12) DescribeStorage(window, layout);

            Snap(window, dir, $"{i}-{names[i]}.png", null);

            if (i == 4)
            {
                DescribeCleanup(window, layout, "everyday");
                var cleanup = FindChild<Vitals.Views.CleanupView>(window);
                if (cleanup?.FindName("DeepCleanBtn") is Button deepButton)
                {
                    deepButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Task.Delay(500);
                    window.UpdateLayout();
                    DescribeCleanup(window, layout, "deep");
                    Snap(window, dir, "4b-cleanup-deep.png", layout, "cleanup-deep");

                    cleanup.ExpandDeepForRender();
                    await Task.Delay(400);
                    window.UpdateLayout();
                    DescribeCleanup(window, layout, "deep-expanded");
                    Snap(window, dir, "4c-cleanup-deep-expanded.png", layout, "cleanup-deep-expanded");
                }
            }
        }

        // Photograph the icon rail with one page-name bubble popped out.
        window.Navigate(0);
        await Task.Delay(700);
        window.ShowRailHoverForRender(0);
        await Task.Delay(450);
        window.UpdateLayout();
        Snap(window, dir, "10-rail-hover.png", null);
        window.HideRailHoverForRender();
        await Task.Delay(300);

        // Photograph the command palette too.
        window.ShowPaletteForRender();
        await Task.Delay(700);
        window.UpdateLayout();
        Snap(window, dir, "10-palette.png", layout, "palette");

        try { File.WriteAllText(Path.Combine(dir, "layout.txt"), layout.ToString()); } catch { }

        Shutdown();
    }

    static void Snap(Window window, string dir, string file, StringBuilder layout, string label = null)
    {
        try
        {
            var content = (FrameworkElement)window.Content;
            if (content is System.Windows.Controls.Panel panel && panel.Background == null)
                panel.Background = window.Background;

            int width = Math.Max(1, (int)content.ActualWidth);
            int height = Math.Max(1, (int)content.ActualHeight);
            if (label != null) layout?.AppendLine($"{label}: content {width}x{height}");

            var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(content);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));

            using var stream = File.Create(Path.Combine(dir, file));
            encoder.Save(stream);
        }
        catch (Exception ex)
        {
            try { File.WriteAllText(Path.Combine(dir, "error.txt"), ex.ToString()); } catch { }
        }
    }

    static void DescribeCleanup(MainWindow window, StringBuilder layout, string mode)
    {
        var cleanup = FindChild<Vitals.Views.CleanupView>(window);
        var list = cleanup?.FindName("CleanupList") as ListBox;
        var scroll = FindChild<ScrollViewer>(list);
        var hint = cleanup?.FindName("Hint") as TextBlock;
        if (list != null && scroll != null)
            layout.AppendLine($"  cleanup-{mode}: viewport={scroll.ViewportHeight:0.#} extent={scroll.ExtentHeight:0.#} " +
                              $"scrollable={scroll.ScrollableHeight:0.#} items={list.Items.Count} " +
                              $"vbar={scroll.ComputedVerticalScrollBarVisibility} hint='{hint?.Text}'");

        if (mode is "everyday" or "deep")
        {
            var autoStatus = cleanup?.FindName("AutoCleanStatus") as TextBlock;
            var autoBar = cleanup?.FindName("AutoCleanBar") as FrameworkElement;
            layout.AppendLine($"  cleanup-auto: hours={AutoClean.NormalizeHours(StateStore.State.CleanupAutoHours)} " +
                              $"barVisible={autoBar?.Visibility == Visibility.Visible} " +
                              $"status='{autoStatus?.Text}'");
        }

        if (mode is "deep" or "deep-expanded" && cleanup?.Targets != null)
        {
            foreach (var t in cleanup.Targets.Where(t => t.IsDeep && t.HasChildren))
            {
                var children = string.Join(", ", t.Children.Select(c => $"{c.Name}={c.SizeText}"));
                layout.AppendLine($"  cleanup-children [{t.Name}]: {children}");
            }
        }
    }

    static void DescribeAntivirus(MainWindow window, StringBuilder layout)
    {
        var page = window.AntivirusPage;
        if (page == null) return;

        var scroll = page.FindName("AntivirusScroll") as ScrollViewer;
        if (scroll != null)
            layout.AppendLine($"  antivirus: viewport={scroll.ViewportHeight:0.#} extent={scroll.ExtentHeight:0.#} " +
                              $"scrollable={scroll.ScrollableHeight:0.#} vbar={scroll.ComputedVerticalScrollBarVisibility} " +
                              $"tiles={page.TileCount} checks={page.CheckCount}");
        var snap = page.Snapshot;
        layout.AppendLine($"  antivirus status='{snap?.StatusText}' tone='{snap?.StatusTone}' headline='{snap?.Headline}'");
        layout.AppendLine($"  antivirus counts: good={snap?.GoodCount} warn={snap?.WarnCount} notes={snap?.NoteCount} limited={snap?.LimitedCount} " +
                          $"elevated={snap?.Elevated}");
        layout.AppendLine($"  antivirus scan: running={page.IsScanRunning} runningPanel={page.RunningVisible} " +
                          $"reportVisible={page.ReportVisible} badge='{page.ReportBadge}' audit={page.AuditCount} " +
                          $"detections={page.DetectionCount} last='{AntivirusScanner.LastReport?.Headline}'");
        layout.AppendLine($"  antivirus guard: status='{page.GuardStatus}' detail='{page.GuardDetail}'");
        layout.AppendLine($"  antivirus intrusion: status='{page.IntrusionStatus}' detail='{page.IntrusionDetail}' " +
                          $"items={page.IntrusionCount} badge='{page.IntrusionBadge}'");
        layout.AppendLine($"  antivirus controls: count={page.ProtectionCount} on={page.ProtectionOnCount} " +
                          $"busy={page.ProtectionBusy} status='{page.ProtectionStatus}'");
    }

    static void DescribeGaming(MainWindow window, StringBuilder layout)
    {
        var scroll = FindChild<ScrollViewer>(window.GamingPage);
        if (scroll != null)
            layout.AppendLine($"  viewport={scroll.ViewportHeight:0.#} extent={scroll.ExtentHeight:0.#} " +
                              $"scrollable={scroll.ScrollableHeight:0.#}");

        if (window.GamingPage.FindName("ThermalsRow") is FrameworkElement thermals)
            layout.AppendLine($"  thermals height={thermals.ActualHeight:0.#}");

        string Temp(string name)
            => window.GamingPage.FindName(name) is TextBlock t ? t.Text : "?";

        layout.AppendLine($"  temps cpu='{Temp("CpuTempValue")}' " +
                          $"gpu='{Temp("GpuTempValue")}' sys='{Temp("SystemTempValue")}'");
        layout.AppendLine($"  hints cpu='{Temp("CpuTempHint")}' " +
                          $"gpu='{Temp("GpuTempHint")}' sys='{Temp("SystemTempHint")}'");

        layout.AppendLine($"  chip row width={window.ChipRow.ActualWidth:0.#}");
        if (window.GamingPage.FindName("GpuRouteChip") is FrameworkElement rc)
            layout.AppendLine($"  route chip='{Temp("GpuRouteText")}' " +
                              $"visible={rc.Visibility == Visibility.Visible} width={rc.ActualWidth:0.#}");
        layout.AppendLine($"  apps title='{Temp("AppsTitle")}' sub='{Temp("AppsSub")}'");
        layout.AppendLine($"  apps hint='{Temp("AppsHint")}' selection='{Temp("SelectionText")}'");

        if (window.GamingPage.FindName("GpuVramText") is TextBlock vram)
            layout.AppendLine($"  vram='{vram.Text}' visible={vram.Visibility == Visibility.Visible}");
        layout.AppendLine($"  auto help: boost={StateStore.State.GamingAutoBoost} " +
                          $"end={StateStore.State.GamingAutoEnd} keepFirst={StateStore.State.GamingKeepGameFirst}");
    }

    static void DescribeStorage(MainWindow window, StringBuilder layout)
    {
        var page = window.StoragePage;
        if (page == null) return;

        var scroll = FindChild<ScrollViewer>(page);
        layout.AppendLine($"  storage: counts drives={page.DriveCount} folders={page.FolderCount} scanning={page.IsScanning} " +
                          $"free='{page.FreeLabel}' sub='{page.FreeDetail}' " +
                          $"extent={(scroll != null ? scroll.ExtentHeight.ToString("0.#") : "?")}");
    }

    static void DescribeGpu(MainWindow window, StringBuilder layout)
    {
        var page = window.GpuPage;
        if (page == null) return;

        string Text(string name) => page.FindName(name) is TextBlock t ? t.Text : "?";
        var list = page.FindName("GpuList") as ListBox;
        var vramRow = page.FindName("VramRow") as FrameworkElement;
        var empty = page.FindName("EmptyText") as TextBlock;

        layout.AppendLine($"  gpu: total='{Text("BigTotal")}' sub='{Text("BigSub")}' " +
                          $"rows={(list?.Items.Count ?? 0)} empty={empty?.Visibility == Visibility.Visible} " +
                          $"hint='{Text("SummaryHint")}' selection='{Text("SelText")}' " +
                          $"vram='{Text("VramText")}' vramVisible={vramRow?.Visibility == Visibility.Visible}");
    }

    static T FindChild<T>(DependencyObject root) where T : DependencyObject
    {
        if (root == null) return null;
        if (root is T match) return match;

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            var found = FindChild<T>(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }

        return null;
    }
}
