using System.Diagnostics;

namespace Vitals.Core;

/// <summary>
/// "Keep game first" and the calm in-session advisories. While a Gaming mode
/// session runs, this slow check notices a background app that keeps pulling a
/// large share of the CPU and calms it (Below normal priority + efficiency
/// mode) so the game keeps the processor. Every app it calms is recorded in the
/// session and restored when the session ends. The same check reads
/// temperatures and the power source and gives one gentle notice when the GPU
/// or CPU has been hot for a while, or when the laptop drops to battery.
/// Nothing is changed for heat or battery notices, and nothing runs outside a
/// session. Callers run <see cref="Tick"/> on a worker thread.
/// </summary>
public static class GamingGuard
{
    const double HeavyCpuPercent = 35;
    const double HotCpu = 95;
    const double HotGpu = 93;
    const int HotTicks = 3;

    // Apps that should never be calmed automatically while a game is running:
    // Windows itself, Vitals, recording/streaming, voice chat, launchers and GPU
    // control tools. Vitals also leaves protected processes alone.
    static readonly HashSet<string> NeverCalm = new(StringComparer.OrdinalIgnoreCase)
    {
        // Windows shell and system services
        "vitals", "explorer", "system", "idle", "registry", "memory compression",
        "audiodg", "dwm", "csrss", "winlogon", "wininit", "services", "lsass",
        "smss", "svchost", "msmpeng", "nissrv", "securityhealthservice",
        "securityhealthsystray", "taskmgr", "applicationframehost",
        "shellexperiencehost", "startmenuexperiencehost", "searchhost",
        "searchapp", "textinputhost", "lockapp", "logonui", "systemsettings",
        "gamebar", "gamebarftserver", "xboxgamebarwidgets", "gameinputsvc",

        // Recording, streaming and voice chat
        "obs64", "obs32", "obs-browser", "streamlabs", "streamlabsdesktop",
        "xsplit.core", "xsplit.broadcaster", "discord", "teams", "msteams",
        "zoom", "zoom.us", "slack", "overwolf", "medal", "outplayed",

        // Game launchers and stores
        "steam", "steamwebhelper", "steamservice", "epicgameslauncher",
        "epicwebhelper", "riotclientservices", "riotclientux", "leagueclient",
        "leagueclientux", "battle.net", "agent", "goggalaxy", "galaxyclient",
        "origin", "eadesktop", "ealauncher", "ubisoftconnect", "uplay", "upsc",
        "rockstargameslauncher", "rockstarservice", "socialclubhelper",
        "xboxpcapp", "gamingservices", "gamingservicesnet",

        // GPU and monitoring tools
        "nvcontainer", "nvsphelper64", "nvdisplay.container", "nvidia share",
        "nvidia app", "nvapp", "rtss", "rivatuner", "msiafterburner", "armourycrate",
        "armourycrateuserprocess"
    };

    static readonly object Gate = new();
    static Dictionary<int, Snap> _prev = new();
    static DateTime _prevAt;
    static int _gpuHot;
    static int _cpuHot;
    static GamingSession _sessionRef;

    sealed class Snap
    {
        public string Name { get; set; }
        public TimeSpan Cpu { get; set; }
        public int Session { get; set; }
    }

    sealed class Group
    {
        public double Cpu { get; set; }
        public List<int> Pids { get; } = new();
    }

    public static void Tick()
    {
        if (!Monitor.TryEnter(Gate)) return;
        try { TickCore(); }
        catch { }
        finally { Monitor.Exit(Gate); }
    }

    static void Reset()
    {
        _prev = new Dictionary<int, Snap>();
        _prevAt = default;
        _gpuHot = 0;
        _cpuHot = 0;
        _sessionRef = null;
    }

    static void TickCore()
    {
        var session = StateStore.State.Gaming;
        if (session == null || !session.Active)
        {
            Reset();
            return;
        }

        if (!ReferenceEquals(session, _sessionRef))
        {
            _sessionRef = session;
            _prev = new Dictionary<int, Snap>();
            _prevAt = default;
            _gpuHot = 0;
            _cpuHot = 0;
        }

        if (StateStore.State.GamingKeepGameFirst)
            CheckHeavyApps(session);

        CheckThermals(session);
        CheckPower(session);
    }

    // ---------------------------------------------------------- keep game first

    static void CheckHeavyApps(GamingSession session)
    {
        var now = Snapshot();
        string toast = null;

        try
        {
            if (_prevAt == default || now.At <= _prevAt) return;

            double seconds = (now.At - _prevAt).TotalSeconds;
            if (seconds < 1 || seconds > 45) return;

            int cores = Math.Max(1, Environment.ProcessorCount);
            var byName = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);

            foreach (var kv in now.Items)
            {
                if (kv.Value.Session == 0) continue;
                if (!_prev.TryGetValue(kv.Key, out var before)) continue;

                double cpu = Math.Clamp(
                    (kv.Value.Cpu - before.Cpu).TotalMilliseconds / (seconds * 1000.0 * cores) * 100.0,
                    0, 100);
                if (cpu <= 0) continue;

                if (!byName.TryGetValue(kv.Value.Name, out var group))
                {
                    group = new Group();
                    byName[kv.Value.Name] = group;
                }

                group.Cpu += cpu;
                group.Pids.Add(kv.Key);
            }

            // The session state is owned by GamingMode; hold its gate while
            // reading or changing anything so ending the session cannot race
            // with a background calm.
            lock (GamingMode.SyncRoot)
            {
                if (!ReferenceEquals(StateStore.State.Gaming, session) || !session.Active)
                    return;

                var globalCalmed = StateStore.State.CalmedApps;
                foreach (var pair in byName.OrderByDescending(p => p.Value.Cpu))
                {
                    string name = pair.Key;
                    var group = pair.Value;
                    if (group.Cpu < HeavyCpuPercent) break;
                    if (!CanCalm(name, session, globalCalmed)) continue;

                    // One calm action per pass keeps this quiet.
                    int calmed = CalmLocked(name, group.Pids, session, globalCalmed, group.Cpu,
                        out toast);
                    if (calmed > 0) break;
                }
            }
        }
        finally
        {
            _prev = now.Items;
            _prevAt = now.At;
        }

        if (toast != null) Vitals.App.ToastSafe(toast);
    }

    static bool CanCalm(string name, GamingSession session, List<CalmedApp> globalCalmed)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (NeverCalm.Contains(name) || ProcessScanner.IsProtectedName(name)) return false;

        if (!string.IsNullOrWhiteSpace(session.GameProcess) &&
            name.Equals(session.GameProcess, StringComparison.OrdinalIgnoreCase))
            return false;

        if (session.ParkedApps != null &&
            session.ParkedApps.Any(p => name.Equals(p.Name, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (session.GuardCalmed != null &&
            session.GuardCalmed.Any(c => name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)))
            return false;

        if (globalCalmed != null &&
            globalCalmed.Any(c => name.Equals(c.Name, StringComparison.OrdinalIgnoreCase)))
            return false;

        return true;
    }

    static int CalmLocked(string name, List<int> pids, GamingSession session,
        List<CalmedApp> globalCalmed, double cpu, out string toast)
    {
        toast = null;
        var calmed = session.GuardCalmed ??= new List<CalmedApp>();
        globalCalmed ??= new List<CalmedApp>();
        int count = 0;

        foreach (int pid in pids.Distinct())
        {
            try
            {
                using var process = Process.GetProcessById(pid);
                if (!string.Equals(process.ProcessName, name, StringComparison.OrdinalIgnoreCase)) continue;
                if (process.Id == Environment.ProcessId) continue;
                if (process.SessionId == 0) continue;

                long started = process.StartTime.ToUniversalTime().Ticks;
                if (started <= 0) continue;
                if (calmed.Any(c => c.Pid == pid && c.StartedAtTicks == started)) continue;
                if (globalCalmed.Any(c => c.Pid == pid && c.StartedAtTicks == started)) continue;

                // ProcessPark leaves a process alone when it was already parked
                // before the session, so Vitals only claims changes it made.
                bool parked = ProcessPark.TryPark(pid, out _);
                bool lowered = false;
                int original = 0;

                try
                {
                    var current = process.PriorityClass;
                    original = (int)current;
                    if (current == ProcessPriorityClass.Normal ||
                        current == ProcessPriorityClass.AboveNormal ||
                        current == ProcessPriorityClass.High)
                    {
                        process.PriorityClass = ProcessPriorityClass.BelowNormal;
                        if (process.PriorityClass == ProcessPriorityClass.BelowNormal)
                            lowered = true;
                        else
                            try { process.PriorityClass = current; } catch { }
                    }
                }
                catch { }

                if (!parked && !lowered) continue;

                calmed.Add(new CalmedApp
                {
                    Pid = pid,
                    Name = process.ProcessName,
                    StartedAtTicks = started,
                    Parked = parked,
                    PriorityLowered = lowered,
                    OriginalPriority = original,
                    At = DateTime.Now
                });
                count++;
            }
            catch { }
        }

        if (count > 0)
        {
            StateStore.Save();
            toast = $"Keep game first · calmed {name} ({cpu:0}% CPU)";
        }

        return count;
    }

    static (DateTime At, Dictionary<int, Snap> Items) Snapshot()
    {
        var items = new Dictionary<int, Snap>();
        var at = DateTime.UtcNow;

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                int pid = process.Id;
                string name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name) ||
                    name.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                    continue;

                TimeSpan cpu;
                int session;
                try
                {
                    cpu = process.TotalProcessorTime;
                    session = process.SessionId;
                }
                catch { continue; }

                items[pid] = new Snap { Name = name, Cpu = cpu, Session = session };
            }
            catch { }
            finally
            {
                try { process.Dispose(); } catch { }
            }
        }

        return (at, items);
    }

    // ------------------------------------------------------ heat and battery

    static void CheckThermals(GamingSession session)
    {
        if (session.GpuHeatWarned && session.CpuHeatWarned) return;

        var thermal = ThermalProbe.Read();
        bool gpuHot = thermal.Gpu.HasValue && thermal.Gpu.Value >= HotGpu;
        bool cpuHot = thermal.Cpu.HasValue && thermal.Cpu.Value >= HotCpu;

        _gpuHot = gpuHot ? _gpuHot + 1 : 0;
        _cpuHot = cpuHot ? _cpuHot + 1 : 0;

        bool gpuDue = !session.GpuHeatWarned && _gpuHot >= HotTicks;
        bool cpuDue = !session.CpuHeatWarned && _cpuHot >= HotTicks;
        if (!gpuDue && !cpuDue) return;

        string message = null;

        lock (GamingMode.SyncRoot)
        {
            if (!ReferenceEquals(StateStore.State.Gaming, session) || !session.Active) return;

            gpuDue = gpuDue && !session.GpuHeatWarned;
            cpuDue = cpuDue && !session.CpuHeatWarned;
            if (!gpuDue && !cpuDue) return;

            if (gpuDue) session.GpuHeatWarned = true;
            if (cpuDue) session.CpuHeatWarned = true;
            StateStore.Save();

            if (gpuDue && cpuDue)
                message = $"CPU {thermal.Cpu ?? 0:0} °C and GPU {thermal.Gpu ?? 0:0} °C for a while - " +
                          "lower settings or check airflow.";
            else if (gpuDue)
                message = $"GPU at {thermal.Gpu ?? 0:0} °C for a while - lower settings or check airflow.";
            else
                message = $"CPU at {thermal.Cpu ?? 0:0} °C for a while - close a background app or check airflow.";
        }

        if (message != null) Vitals.App.ToastSafe(message, false);
    }

    static void CheckPower(GamingSession session)
    {
        if (session.BatteryWarned) return;

        try
        {
            if (!Native.GetSystemPowerStatus(out var status)) return;
            if (status.ACLineStatus != 0) return; // 0 = running on battery

            bool warn = false;
            lock (GamingMode.SyncRoot)
            {
                if (!ReferenceEquals(StateStore.State.Gaming, session) || !session.Active) return;
                if (session.BatteryWarned) return;

                session.BatteryWarned = true;
                StateStore.Save();
                warn = true;
            }

            if (warn)
                Vitals.App.ToastSafe("On battery - High performance may drain quickly.", false);
        }
        catch { }
    }
}
