using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;

namespace Vitals.Core;

public static class SelfTest
{
    public static void Run()
    {
        var log = new StringBuilder();
        void Line(string text = "") => log.AppendLine(text);

        try
        {
            Line($"VITALS SELF TEST  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line($"Elevated: {Admin.IsElevated}");
            Line();

            var metrics = new MetricsService();
            metrics.Start();
            Thread.Sleep(1400);
            var snap = metrics.Sample();
            Line($"CPU: {snap.Cpu:0.0}%   RAM: {Fmt.Bytes(snap.RamUsed)} / {Fmt.Bytes(snap.RamTotal)} ({snap.RamPercent:0}%)");
            Line($"Disk free: {Fmt.Bytes(snap.DiskFree)} / {Fmt.Bytes(snap.DiskTotal)}");
            Line($"Processes: {snap.ProcessCount}   Uptime: {Fmt.Uptime(snap.Uptime)}");
            metrics.Dispose();
            Line();

            var procs = ProcessScanner.Scan(10);
            Line("TOP PROCESSES");
            foreach (var p in procs)
                Line($"  {p.DisplayName,-28} {p.MemoryText,10}  {p.Verdict}");
            Line();

            var services = ServiceScanner.Scan();
            var running = services.Count(s => s.Running);
            var recommended = services.Where(s => s.Running && s.Verdict == Verdict.Safe).ToList();
            long potential = recommended.Where(s => !s.Shared).Sum(s => s.Memory);

            Line($"SERVICES: total {services.Count}, running {running}, recommended {recommended.Count}, potential {Fmt.Bytes(potential)}");

            foreach (var s in recommended.OrderByDescending(s => s.Memory).Take(8))
                Line($"  {s.Key,-28} {s.MemoryText,10}  {(s.Shared ? "(shared)" : "")}  {s.Note}");
            Line();

            var startup = StartupManager.GetItems();
            Line($"STARTUP: {startup.Count(i => i.Enabled)} enabled, {startup.Count(i => !i.Enabled)} disabled by Vitals");
            foreach (var s in startup.Where(i => i.Enabled).Take(8))
                Line($"  {s.Name,-30} {s.Source}");
            Line();

            var targets = Cleaner.CreateDefault();
            var leftovers = AppLeftovers.Find();
            foreach (var t in targets.Where(t => t.IsLeftovers)) Cleaner.ApplyLeftovers(t, leftovers);

            var leftoverRoots = new HashSet<string>(
                leftovers.Select(a => a.Root), StringComparer.OrdinalIgnoreCase);
            var appCaches = AppCaches.Find(leftoverRoots);
            var appTarget = targets.FirstOrDefault(t => t.Id == "appdeep");
            if (appTarget != null) Cleaner.ApplyAppCaches(appTarget, appCaches);

            var profiles = OtherProfiles.Find();
            var profileTarget = targets.FirstOrDefault(t => t.Id == "profiles");
            if (profileTarget != null) Cleaner.ApplyProfiles(profileTarget, profiles);

            Line("CLEANUP");
            foreach (var t in targets)
            {
                if (t.HasChildren)
                {
                    foreach (var c in t.Children)
                    {
                        c.Size = Cleaner.Measure(c);
                        c.Scanned = true;
                    }
                    t.RecalculateSize();
                }
                else
                {
                    t.Size = Cleaner.Measure(t);
                }
                t.Scanned = true;
                Line($"  {t.Name,-30} {t.SizeText,10}  {t.RiskText}");
                if (t.HasChildren)
                {
                    foreach (var c in t.Children)
                        Line($"      {c.Name,-32} {Fmt.Bytes(c.Size),10}  {c.Description}");
                }
            }
            if (leftovers.Count > 0)
            {
                Line($"  Leftover apps: {string.Join(", ", leftovers.Select(a => $"{a.Name} ({Fmt.Bytes(a.Size)})"))}");
                foreach (var a in leftovers) Line($"    {a.Name}: {string.Join(" | ", a.Dirs)}");
            }
            if (appCaches.Count > 0)
            {
                Line($"  Extra app caches: {string.Join(", ", appCaches.Take(8).Select(a => $"{a.Name} ({Fmt.Bytes(a.Size)})"))}");
            }
            Line(profiles.Count == 0
                ? "  Other profiles: none (Default, Public and system accounts protected)"
                : $"  Other profiles: {string.Join(", ", profiles.Select(p => $"{p.Name} ({Fmt.Bytes(p.Size)})"))}");
            var group = targets.FirstOrDefault(t => t.HasChildren);
            if (group != null)
            {
                group.Children[0].IsChecked = true;
                bool partial = group.IsChecked == null;
                group.IsChecked = true;
                bool all = group.Children.All(c => c.IsSelected);
                group.IsChecked = false;
                bool none = group.Children.All(c => !c.IsSelected);
                Line($"  Selection check [{group.Name}]: partial={partial} all={all} none={none}");
            }
            Line();

            var autoTargets = AutoClean.SafeTargets();
            Line($"AUTO CLEAN: {AutoClean.StatusText(DateTime.Now)}  |  " +
                 $"every {string.Join("/", AutoClean.Intervals.Where(h => h > 0))}h  |  " +
                 $"safe targets={autoTargets.Count} careful={autoTargets.Count(t => !t.IsSafe)} " +
                 $"deep={autoTargets.Count(t => t.IsDeep)} recycle={autoTargets.Count(t => t.RecycleBin)}");
            Line();

            Line($"POWER PLAN: {Tweaks.GetActivePowerPlan()}");

            var storageDrives = StorageProbe.Drives();
            Line($"STORAGE: {storageDrives.Count} fixed drives, " +
                 $"{Fmt.Bytes(storageDrives.Sum(d => d.Free))} free of {Fmt.Bytes(storageDrives.Sum(d => d.Total))}");
            foreach (var d in storageDrives)
                Line($"  {d.Letter,-4} {Fmt.Bytes(d.Free),10} free / {Fmt.Bytes(d.Total),10}  {d.UsedPercent:0}% used  low={d.IsLow}");
            var storageRoots = StorageProbe.FolderRoots();
            Line($"STORAGE FOLDERS: {storageRoots.Count} roots  [{string.Join(", ", storageRoots.Select(r => r.Name))}]");

            // Measure a throwaway folder tree to prove the Storage scanner counts
            // bytes without touching real user folders.
            string storageProbe = Path.Combine(Path.GetTempPath(), "vitals-storage-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(storageProbe, "nested"));
                File.WriteAllBytes(Path.Combine(storageProbe, "one.bin"), new byte[1024]);
                File.WriteAllBytes(Path.Combine(storageProbe, "nested", "two.bin"), new byte[2048]);
                long measured = StorageProbe.MeasureFolder(storageProbe);
                Line($"STORAGE FOLDER TEST: measured={measured} expected=3072 ok={measured == 3072}");
            }
            catch (Exception ex)
            {
                Line("STORAGE FOLDER TEST: failed - " + ex.Message);
            }
            finally
            {
                try { Directory.Delete(storageProbe, true); } catch { }
            }

            var battery = Tweaks.BatterySummary();
            Line($"BATTERY: {(battery.Present ? battery.Text : "not present")}");

            // Gaming probe: prime the GPU rate counter, then read it.
            GamingProbe.Sample();
            Thread.Sleep(900);
            var probe = GamingProbe.Sample();
            Line();
            Line($"GAMING PROBE: CPU {probe.Cpu:0}%  " +
                 $"GPU {(probe.Gpu.HasValue ? probe.Gpu.Value.ToString("0") + "%" : "unavailable")}  " +
                 $"RAM {probe.RamPercent:0}% ({Fmt.Bytes(probe.RamUsed)} / {Fmt.Bytes(probe.RamTotal)})");
            Line($"THERMALS: CPU {TempText(probe.CpuTemp)}  GPU {TempText(probe.GpuTemp)}  " +
                 $"SYSTEM {TempText(probe.SystemTemp)}");

            var game = GameDetector.Detect();
            Line($"DETECTED GAME: {(game == null ? "none" : game.Name + "  (" + game.ProcessName + ")")}");

            Line($"NVIDIA: {ThermalProbe.NvidiaName ?? "unavailable"}  " +
                 $"graphics processes: {ThermalProbe.NvidiaProcessIds().Count}");

            var route = GpuRouting.Detect(game);
            Line($"GPU ROUTE: {route.Kind}  chip='{route.Chip}'  " +
                 $"usage={(route.Usage.HasValue ? route.Usage.Value.ToString("0") + "%" : "n/a")}  {route.Detail}");

            var vram = VramProbe.Read();
            Line($"VRAM: {(vram == null ? "unavailable" : $"{Fmt.Bytes(vram.Used)} / {Fmt.Bytes(vram.Total)} ({vram.Percent:0}%) via {vram.Source}")}");

            var gpuApps = GpuUsageProbe.Sample(8, CpuCalm.CalmedNames());
            Line($"GPU APPS: {(gpuApps.Available ? $"{gpuApps.Rows.Count} shown · {gpuApps.ProcessCount} active" : "unavailable")}" +
                 (gpuApps.Rows.Count > 0 ? $"  top={gpuApps.Rows[0].DisplayName} {gpuApps.Rows[0].GpuText}" : ""));

            // Prove the park / unpark cycle on a throwaway process.
            try
            {
                var child = Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 20 /nobreak >nul")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });

                bool parked = ProcessPark.TryPark(child.Id, out long ticks);
                bool verified = ProcessPark.IsParked(child.Id);
                bool restored = ProcessPark.TryRestore(child.Id, ticks);
                bool cleared = !ProcessPark.IsParked(child.Id);

                Line($"PARK TEST: park={parked}  verified={verified}  restore={restored}  cleared={cleared}");
                try { child.Kill(); child.WaitForExit(2000); } catch { }
            }
            catch (Exception ex)
            {
                Line("PARK TEST: failed - " + ex.Message);
            }

            var ping = GamingProbe.PingSeriesAsync("1.1.1.1", 4).GetAwaiter().GetResult();
            Line($"NETWORK: {(ping.Ok ? $"{ping.Avg} ms avg · {ping.Jitter} ms jitter · {ping.Min}-{ping.Max} ms" : ping.Error)}");

            var checks = GamingAdvisor.Build(game, ping.Ok ? ping.Avg : (int?)null);
            Line($"PRE-FLIGHT: {checks.Count(c => c.State == CheckState.Pass)} passed, " +
                 $"{checks.Count(c => c.State != CheckState.Pass)} to review");
            foreach (var check in checks.Where(c => c.State != CheckState.Pass))
                Line($"  [{check.State}] {check.Title} - {check.Detail}");

            var info = Tweaks.GetSystemInfo();
            Line($"SYSTEM: {info.OsName} {info.Version}  |  {info.CpuName}  |  {Fmt.Bytes(info.RamTotal)}  |  {info.MachineName}");
            Line();

            Line("DIAGNOSTIC SERVICES");
            var events = EventLogProbe.Read(14);
            Line($"EVENTS: {events.Findings.Count} findings  |  {events.Boots.Count} boots  |  " +
                 $"timing={(events.BootTimingAvailable ? "yes" : "no")}  |  {events.Updates.Count} updates");
            foreach (var boot in events.Boots.Take(4))
                Line($"  BOOT {boot.TimeText}  {boot.DurationText}  ({boot.Source})");
            foreach (var finding in events.Findings.Take(4))
                Line($"  [{finding.Severity}] {finding.Title} - {finding.Detail}");
            if (!string.IsNullOrWhiteSpace(events.Note)) Line("  NOTE: " + events.Note);

            var perf = PerfProbe.Sample(700);
            Line($"PERF: disk={(perf.DiskBusy.HasValue ? perf.DiskBusy.Value.ToString("0") + "%" : "n/a")}  " +
                 $"queue={(perf.DiskQueue.HasValue ? perf.DiskQueue.Value.ToString("0.0") : "n/a")}  " +
                 $"cpuqueue={(perf.CpuQueue.HasValue ? perf.CpuQueue.Value.ToString("0.0") : "n/a")}");

            var usage = ProcessUsageProbe.Sample(900);
            Line($"USAGE: {usage.ProcessCount} processes; top CPU {usage.ByCpu.FirstOrDefault()?.DisplayName ?? "none"}");
            foreach (var row in usage.ByCpu.Take(3))
                Line($"  CPU {row.DisplayName,-24} {row.CpuText,6}  RAM {row.MemoryText}");

            var posture = Posture.Read();
            Line($"POSTURE: {posture.Count(p => p.State == "good")} good, {posture.Count(p => p.State == "warn")} warn, " +
                 $"{posture.Count(p => p.State == "unknown")} unknown; pending reboot={Posture.PendingReboot}");

            var antivirus = AntivirusProbe.Read();
            Line($"ANTIVIRUS: {antivirus.StatusText} | {antivirus.Headline} ({antivirus.At:HH:mm:ss})");
            Line($"  tiles={antivirus.Tiles.Count} checks={antivirus.Checks.Count} good={antivirus.GoodCount} " +
                 $"warn={antivirus.WarnCount} notes={antivirus.NoteCount} limited={antivirus.LimitedCount} " +
                 $"elevated={antivirus.Elevated} defender={antivirus.DefenderAvailable}");
            foreach (var tile in antivirus.Tiles)
                Line($"  TILE {tile.Label,-22} {tile.Value,-14} [{tile.State}/{tile.Badge}] {tile.Detail}");
            foreach (var check in antivirus.Checks.Where(c => c.State != "good"))
                Line($"  [{check.State}] {check.Title} - {check.Detail}");
            Line($"  {antivirus.ActivitySummary}");

            var controls = ProtectionCenter.Read();
            Line($"PROTECTION CONTROLS: available={controls.Available} on={controls.OnCount}/{controls.KnownCount} " +
                 $"elevated={controls.Elevated} tamper={controls.Tamper} status='{controls.Summary}'");
            foreach (var control in controls.Controls)
                Line($"  CONTROL {control.Key,-8} on={control.On} known={control.Known} state={control.State} {control.Title}");

            var audit = AntivirusAudit.Run();
            Line($"ANTIVIRUS DEEP CHECKS: {audit.Count} rules, {audit.Count(a => a.State == "good")} clear, " +
                 $"{audit.Count(a => a.State == "review")} review, {audit.Count(a => a.State == "notice")} notes, " +
                 $"{audit.Count(a => a.State == "limited")} need admin, {audit.Count(a => a.State == "unknown")} unknown");
            foreach (var item in audit.Where(a => !a.IsGood))
                Line($"  [{item.State}/{item.Badge}] {item.Title} - {item.Detail}");
            string enginePath = AntivirusScanner.FindEngine(out string engineVersion);
            Line($"  ENGINE: {(enginePath ?? "MpCmdRun.exe not found")} ({engineVersion ?? "n/a"})");
            var lastScan = AntivirusScanner.LastReport;
            Line(lastScan == null
                ? "  LAST SCAN: none recorded"
                : $"  LAST SCAN: {lastScan.Headline} [{lastScan.Badge}] · {lastScan.KindLabel} · {lastScan.DurationText} · " +
                  $"detections={lastScan.Detections.Count} audit={lastScan.AuditSummary}");

            Line($"INSTALL WATCH: enabled={InstallWatcher.Enabled} " +
                 $"baseline={(InstallWatcher.BaselineAt?.ToString("yyyy-MM-dd HH:mm") ?? "not yet")} " +
                 $"({InstallWatcher.BaselineCount} programs) pending={InstallWatcher.PendingCount} " +
                 $"paused={(InstallWatcher.IsPaused ? InstallWatcher.PauseReason : "no")}");

            var intrusion = IntrusionWatcher.ReadSnapshotNow();
            Line($"INTRUSION WATCH: enabled={IntrusionWatcher.Enabled} " +
                 $"baseline={(IntrusionWatcher.BaselineAt?.ToString("yyyy-MM-dd HH:mm") ?? "not yet")} " +
                 $"status='{intrusion.StatusText}' review={intrusion.Items.Count(i => i.State == "review")} " +
                 $"limited={intrusion.Items.Count(i => i.State == "limited")} " +
                 $"paused={(IntrusionWatcher.IsPaused ? IntrusionWatcher.PauseReason : "no")}");
            foreach (var item in intrusion.Items)
                Line($"  SIGNAL {item.Title,-20} {item.Value,-20} [{item.State}/{item.Badge}] {item.Detail}");

            var diagnosis = Diagnose.Run((_, _) => { });
            Line($"DIAGNOSE: {diagnosis.Headline}  ({diagnosis.ScanSeconds:0.0}s, {diagnosis.Findings.Count} findings, " +
                 $"{diagnosis.Healthy.Count} healthy)");
            if (!string.IsNullOrWhiteSpace(diagnosis.DataNote)) Line("  " + diagnosis.DataNote);

            Line($"HISTORY: {HistoryStore.Recent(30).Count} events tracked");
            var undo = UndoCenter.Build();
            Line($"UNDO: {undo.Count(e => e.Kind == "Startup")} startup, {undo.Count(e => e.Kind == "Service")} services");

            var report = SupportReport.Build(diagnosis, events);
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-report-sample.txt"), report); } catch { }
            Line($"REPORT: {report.Length} chars, {report.Split('\n').Length} lines, local only");

            Line();
            Line("RESULT: OK");
        }
        catch (Exception ex)
        {
            Line("RESULT: FAILED");
            Line(ex.ToString());
        }

        try
        {
            Directory.CreateDirectory(StateStore.Root);
            File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-selftest.txt"), log.ToString());
        }
        catch { }

        try
        {
            if (Native.AttachConsole(-1))
            {
                var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                Console.SetOut(stdout);
                Console.Write(log.ToString());
            }
        }
        catch { }
    }

    static string TempText(double? value)
        => value.HasValue ? value.Value.ToString("0.0") + " C" : "unavailable";
}
