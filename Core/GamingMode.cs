using System.Diagnostics;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class GamingResult
{
    public bool PlanChanged { get; set; }
    public long FreedRam { get; set; }
    public int ClosedApps { get; set; }
    public bool Elevated { get; set; }
    public bool GameMode { get; set; }
    public bool CaptureOff { get; set; }
    public bool ParkMode { get; set; }
    public int ParkedApps { get; set; }
    public int ParkSkipped { get; set; }
    public bool GamePriorityRaised { get; set; }
    public bool GpuPreferenceSet { get; set; }
}

public sealed class GamingRevertResult
{
    public int SettingsRestored { get; set; }
    public bool PlanRestored { get; set; }
    public int ParkedRestored { get; set; }
    public int ParkedApps { get; set; }
    public int PrioritiesRestored { get; set; }
    public bool GpuPreferenceRestored { get; set; }
    public int GuardRestored { get; set; }
    public int GuardApps { get; set; }
}

public static class GamingMode
{
    const string GameBarKey = @"Software\Microsoft\GameBar";
    const string DvrKey = @"System\GameConfigStore";
    const string CaptureKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    // Serialises boost / revert / tracking so the background gaming watcher and
    // the page can never apply or restore settings at the same moment.
    static readonly object Gate = new();

    /// <summary>Shared lock for background helpers that update the live session.</summary>
    internal static object SyncRoot => Gate;

    static readonly HashSet<string> NeverClose = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "vitals", "dwm", "winlogon", "csrss", "wininit", "services",
        "lsass", "smss", "svchost", "audiodg", "msmpeng", "securityhealthservice",
        "taskmgr", "applicationframehost", "shellexperiencehost", "startmenuexperiencehost",
        "searchhost", "textinputhost", "ctfmon", "systemsettings", "lockapp"
    };

    public static GamingSession Session
    {
        get
        {
            var state = StateStore.State;
            if (state.Gaming == null) state.Gaming = new GamingSession();
            return state.Gaming;
        }
    }

    public static bool IsActive => Session.Active;

    public static bool IsGameModeOn => Read(GameBarKey, "AutoGameModeEnabled") == 1;

    public static bool IsCaptureOff => Read(CaptureKey, "AppCaptureEnabled") == 0;

    public static GamingResult Apply(IEnumerable<ProcessGroup> targets, bool park, string gameName = null,
        GameInfo game = null, bool autoStarted = false)
    {
        lock (Gate) return ApplyCore(targets, park, gameName, game, autoStarted);
    }

    static GamingResult ApplyCore(IEnumerable<ProcessGroup> targets, bool park, string gameName,
        GameInfo game, bool autoStarted)
    {
        var previous = Session;
        bool reapply = previous.Active;

        // Re-boosting must keep the original settings from the first boost and
        // must not orphan apps that were parked by it.
        if (reapply && previous.ParkedApps != null)
        {
            foreach (var parked in previous.ParkedApps)
                ProcessPark.TryRestore(parked.Pid, parked.StartedAtTicks);
        }

        var session = new GamingSession
        {
            Active = true,
            StartedAt = reapply && previous.StartedAt != default ? previous.StartedAt : DateTime.Now,
            Game = gameName ?? previous.Game,
            FreedRam = reapply ? previous.FreedRam : 0,
            PreviousPlan = previous.PreviousPlan,
            PlanChanged = previous.PlanChanged,
            GameModeOriginal = previous.GameModeOriginal,
            GameModeAbsent = previous.GameModeAbsent,
            CaptureOriginal = previous.CaptureOriginal,
            CaptureAbsent = previous.CaptureAbsent,
            DvrOriginal = previous.DvrOriginal,
            DvrAbsent = previous.DvrAbsent,
            ClosedApps = reapply && previous.ClosedApps != null
                ? new List<string>(previous.ClosedApps)
                : new List<string>(),
            PriorityChanges = reapply && previous.PriorityChanges != null
                ? new List<PriorityChange>(previous.PriorityChanges)
                : new List<PriorityChange>(),
            GpuPreferenceKey = reapply ? previous.GpuPreferenceKey : null,
            GpuPreferenceOriginal = reapply ? previous.GpuPreferenceOriginal : null,
            GpuPreferenceAbsent = reapply && previous.GpuPreferenceAbsent,
            GpuPreferenceChanged = reapply && previous.GpuPreferenceChanged,
            AutoTrimCount = reapply ? previous.AutoTrimCount : 0,
            AutoTrimFreed = reapply ? previous.AutoTrimFreed : 0,
            LastAutoTrimAt = reapply ? previous.LastAutoTrimAt : default,
            GameProcess = game != null
                ? game.ProcessName
                : reapply ? previous.GameProcess : null,
            GamePid = game != null ? game.Pid : reapply ? previous.GamePid : 0,
            GameStartedAtTicks = game != null
                ? GameBoost.StartedTicks(game.Pid)
                : reapply ? previous.GameStartedAtTicks : 0,
            AutoStarted = reapply ? previous.AutoStarted : autoStarted,
            GuardCalmed = reapply && previous.GuardCalmed != null
                ? new List<CalmedApp>(previous.GuardCalmed)
                : new List<CalmedApp>(),
            GpuHeatWarned = reapply && previous.GpuHeatWarned,
            CpuHeatWarned = reapply && previous.CpuHeatWarned,
            BatteryWarned = reapply && previous.BatteryWarned
        };

        var result = new GamingResult { Elevated = Admin.IsElevated, ParkMode = park };

        // 1. Power plan -> High performance
        try
        {
            var plan = Tweaks.GetActivePowerPlan();
            if (!reapply)
            {
                session.PreviousPlan = plan;
            }

            if (Tweaks.SetPowerPlan(Tweaks.HighPerformance))
            {
                if (!reapply)
                    session.PlanChanged = plan != null && plan != Tweaks.HighPerformance;

                result.PlanChanged = true;
            }
        }
        catch { }

        // 2. Windows Game Mode on, background recording off
        try
        {
            if (!reapply)
            {
                var (modeValue, modePresent) = Read2(GameBarKey, "AutoGameModeEnabled");
                session.GameModeOriginal = modeValue;
                session.GameModeAbsent = !modePresent;
            }

            Write(GameBarKey, "AutoGameModeEnabled", 1);
            result.GameMode = true;
        }
        catch { }

        try
        {
            if (!reapply)
            {
                var (dvrValue, dvrPresent) = Read2(DvrKey, "GameDVR_Enabled");
                session.DvrOriginal = dvrValue;
                session.DvrAbsent = !dvrPresent;

                var (capValue, capPresent) = Read2(CaptureKey, "AppCaptureEnabled");
                session.CaptureOriginal = capValue;
                session.CaptureAbsent = !capPresent;
            }

            Write(DvrKey, "GameDVR_Enabled", 0);
            Write(CaptureKey, "AppCaptureEnabled", 0);
            result.CaptureOff = true;
        }
        catch { }

        // 3. Release standby / idle working sets
        try
        {
            var (freed, _) = Tweaks.TrimMemory();
            result.FreedRam = freed;
            session.FreedRam += freed;
        }
        catch { }

        // 4. Park the apps in Windows' efficiency mode, or close them, as chosen.
        if (targets != null)
        {
            foreach (var group in targets)
            {
                if (group == null || group.Protected) continue;

                bool tried = false;
                bool groupParked = false;

                foreach (int pid in group.Pids.Distinct())
                {
                    try
                    {
                        using var p = Process.GetProcessById(pid);
                        if (NeverClose.Contains(p.ProcessName)) continue;
                        if (p.Id == Environment.ProcessId) continue;

                        tried = true;

                        if (park)
                        {
                            if (ProcessPark.TryPark(pid, out long startedAt))
                            {
                                session.ParkedApps.Add(new ParkedApp
                                {
                                    Pid = pid,
                                    Name = p.ProcessName,
                                    StartedAtTicks = startedAt
                                });
                                groupParked = true;
                            }
                        }
                        else
                        {
                            session.ClosedApps.Add(p.ProcessName);
                            p.Kill();
                            result.ClosedApps++;
                        }
                    }
                    catch { }
                }

                if (park && tried)
                {
                    if (groupParked) result.ParkedApps++;
                    else result.ParkSkipped++;
                }
            }
        }

        // 5. Give the detected game itself a boost: high CPU priority and, when
        //    it is known, a High performance graphics preference in Windows.
        if (game != null)
        {
            try
            {
                bool raised = GameBoost.ApplyGamePriority(game, session);
                result.GamePriorityRaised = raised ||
                    (session.PriorityChanges?.Any(c => c.Pid == game.Pid) ?? false);

                if (GameBoost.ApplyGpuPreference(game, session, out _))
                    result.GpuPreferenceSet = true;
            }
            catch { }
        }

        StateStore.State.Gaming = session;
        StateStore.Save();

        // Start the automatic idle-memory clean for the duration of the session.
        GamingAutoTrim.EnsureStarted();
        return result;
    }

    /// <summary>
    /// Tunes a game that launched while a session is already running (for
    /// example a manual boost before the game started) and remembers it so
    /// auto-end can notice when it closes.
    /// </summary>
    public static bool AttachGame(GameInfo game, bool retarget = false)
    {
        lock (Gate)
        {
            if (game == null || game.Pid <= 0) return false;

            var session = StateStore.State.Gaming;
            if (session == null || !session.Active) return false;
            if (!retarget && !string.IsNullOrWhiteSpace(session.GameProcess)) return false;
            if (string.Equals(session.GameProcess, game.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                session.GamePid == game.Pid)
                return false;

            session.Game = game.Name;
            session.GameProcess = game.ProcessName;
            session.GamePid = game.Pid;
            session.GameStartedAtTicks = GameBoost.StartedTicks(game.Pid);

            bool changed = false;
            try { changed |= GameBoost.ApplyGamePriority(game, session); } catch { }
            try { changed |= GameBoost.ApplyGpuPreference(game, session, out _); } catch { }

            StateStore.Save();
            return changed;
        }
    }

    /// <summary>
    /// Releases any apps parked by a previous run. Used at startup so a closed
    /// Vitals session cannot leave background apps throttled indefinitely.
    /// </summary>
    public static int RecoverParked()
    {
        lock (Gate) return RecoverParkedCore();
    }

    static int RecoverParkedCore()
    {
        var session = Session;
        if (session.ParkedApps == null || session.ParkedApps.Count == 0) return 0;

        int restored = 0;
        var remaining = new List<ParkedApp>();

        foreach (var parked in session.ParkedApps)
        {
            if (ProcessPark.TryRestore(parked.Pid, parked.StartedAtTicks) &&
                !ProcessPark.IsParked(parked.Pid))
            {
                restored++;
            }
            else if (ProcessPark.IsSameProcess(parked.Pid, parked.StartedAtTicks) &&
                     ProcessPark.IsParked(parked.Pid))
            {
                // Still throttled and still running: keep it so a later attempt
                // (or End session) can release it instead of forgetting it.
                remaining.Add(parked);
            }
        }

        session.ParkedApps = remaining;
        StateStore.Save();
        return restored;
    }

    /// <summary>
    /// An active session found at startup means the previous run never ended
    /// cleanly (shutdown, power loss or a crash). A clean exit always ends the
    /// session, so anything still active here is orphaned and safe to restore.
    /// </summary>
    public static GamingRevertResult RecoverInterruptedSession() =>
        Session.Active ? RevertCore(interrupted: true) : null;

    public static GamingRevertResult Revert() => RevertCore(interrupted: false);

    /// <summary>Ends an active session while Vitals is closing.</summary>
    public static GamingRevertResult EndActiveSession() =>
        Session.Active ? RevertCore(interrupted: false) : null;

    static GamingRevertResult RevertCore(bool interrupted)
    {
        lock (Gate) return RevertCoreLocked(interrupted);
    }

    static GamingRevertResult RevertCoreLocked(bool interrupted)
    {
        var session = Session;
        if (!session.Active) return new GamingRevertResult();

        // Stop the automatic memory clean first so a late tick cannot record
        // into the summary while we are closing the session.
        GamingAutoTrim.Stop();

        int settings = 0;
        bool plan = false;

        // Put the game back on normal priority and its original GPU preference.
        int priorities = 0;
        try { priorities = GameBoost.RestorePriorities(session); } catch { }
        bool gpuPref = false;
        try { gpuPref = GameBoost.RestoreGpuPreference(session); } catch { }

        // Release parked apps first. If the process already exited, its PID may
        // have been reused, so ProcessPark checks the original start time.
        var restoredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (session.ParkedApps != null)
        {
            foreach (var parked in session.ParkedApps)
                if (ProcessPark.TryRestore(parked.Pid, parked.StartedAtTicks))
                    restoredNames.Add(parked.Name);
        }

        // Release background apps calmed by Keep game first, back to normal
        // priority and out of efficiency mode.
        int guardRestored = 0;
        var guardNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (session.GuardCalmed != null)
        {
            foreach (var entry in session.GuardCalmed)
            {
                try
                {
                    using var process = Process.GetProcessById(entry.Pid);
                    if (entry.StartedAtTicks > 0 &&
                        process.StartTime.ToUniversalTime().Ticks != entry.StartedAtTicks)
                        continue;

                    bool done = true;

                    if (entry.PriorityLowered)
                    {
                        try
                        {
                            if (process.PriorityClass == ProcessPriorityClass.BelowNormal)
                                process.PriorityClass = (ProcessPriorityClass)entry.OriginalPriority;
                        }
                        catch { done = false; }
                    }

                    if (entry.Parked)
                    {
                        ProcessPark.TryRestore(entry.Pid, entry.StartedAtTicks);
                        if (ProcessPark.IsParked(entry.Pid)) done = false;
                    }

                    if (done)
                    {
                        guardRestored++;
                        if (!string.IsNullOrWhiteSpace(entry.Name)) guardNames.Add(entry.Name);
                    }
                }
                catch { }
            }
        }

        // Restore each value we changed. When the value did not exist before the
        // boost we delete it, so Windows falls back to its own default instead of
        // keeping the value Vitals wrote.
        try
        {
            if (session.GameModeAbsent)
            {
                if (Delete(GameBarKey, "AutoGameModeEnabled")) settings++;
            }
            else if (session.GameModeOriginal >= 0)
            {
                Write(GameBarKey, "AutoGameModeEnabled", session.GameModeOriginal);
                settings++;
            }

            if (session.DvrAbsent)
            {
                if (Delete(DvrKey, "GameDVR_Enabled")) settings++;
            }
            else if (session.DvrOriginal >= 0)
            {
                Write(DvrKey, "GameDVR_Enabled", session.DvrOriginal);
                settings++;
            }

            if (session.CaptureAbsent)
            {
                if (Delete(CaptureKey, "AppCaptureEnabled")) settings++;
            }
            else if (session.CaptureOriginal >= 0)
            {
                Write(CaptureKey, "AppCaptureEnabled", session.CaptureOriginal);
                settings++;
            }
        }
        catch { }

        try
        {
            if (session.PlanChanged && !string.IsNullOrEmpty(session.PreviousPlan) &&
                Tweaks.SetPowerPlan(session.PreviousPlan))
                plan = true;
        }
        catch { }

        int parkedApps = session.ParkedApps?
            .Select(p => p.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count() ?? 0;

        // Keep a short summary so the page can show what the last session did.
        try
        {
            int minutes = 0;
            if (!interrupted && session.StartedAt != default)
                minutes = (int)Math.Round(Math.Max(0, (DateTime.Now - session.StartedAt).TotalMinutes));

            StateStore.State.LastSession = new GamingLastSession
            {
                EndedAt = DateTime.Now,
                DurationMinutes = minutes,
                FreedRam = session.FreedRam,
                ClosedApps = session.ClosedApps?.Count ?? 0,
                ParkedApps = parkedApps,
                SettingsRestored = settings,
                PlanRestored = plan,
                Interrupted = interrupted,
                Game = session.Game,
                AutoTrimCount = session.AutoTrimCount,
                AutoTrimFreed = session.AutoTrimFreed,
                GamePriorityRaised = session.PriorityChanges != null && session.PriorityChanges.Count > 0,
                GuardCalmed = guardNames.Count,
                AutoStarted = session.AutoStarted
            };
        }
        catch { }

        StateStore.State.Gaming = new GamingSession();
        StateStore.Save();

        return new GamingRevertResult
        {
            SettingsRestored = settings,
            PlanRestored = plan,
            ParkedRestored = restoredNames.Count,
            ParkedApps = parkedApps,
            PrioritiesRestored = priorities,
            GpuPreferenceRestored = gpuPref,
            GuardRestored = guardRestored,
            GuardApps = guardNames.Count
        };
    }

    static int Read(string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            var value = key?.GetValue(name);
            return value is int i ? i : value == null ? -1 : Convert.ToInt32(value);
        }
        catch { return -1; }
    }

    /// <summary>Reads a value and reports whether it was actually present.</summary>
    static (int value, bool present) Read2(string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            var value = key?.GetValue(name);
            if (value == null) return (-1, false);
            return (value is int i ? i : Convert.ToInt32(value), true);
        }
        catch { return (-1, false); }
    }

    static bool Delete(string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path, writable: true);
            if (key?.GetValue(name) == null) return false;
            key.DeleteValue(name, throwOnMissingValue: false);
            return true;
        }
        catch { return false; }
    }

    static void Write(string path, string name, int value)
    {
        using var key = Registry.CurrentUser.CreateSubKey(path);
        key?.SetValue(name, value, RegistryValueKind.DWord);
    }
}
