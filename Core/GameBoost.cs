using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>
/// Extra per-game tuning applied while a gaming session runs and undone when
/// it ends: raises the game's CPU priority and asks Windows to run the game
/// on the high-performance GPU through its DirectX graphics preference.
/// Both changes are recorded in the session so End session puts them back.
/// </summary>
public static class GameBoost
{
    public const string GpuPrefKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    const string HighPerfPref = "GpuPreference=2";

    // ------------------------------------------------------------ priority

    /// <summary>Start time of a process, used to tell a live game from a reused PID.</summary>
    public static long StartedTicks(int pid)
    {
        if (pid <= 0) return 0;
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.StartTime.ToUniversalTime().Ticks;
        }
        catch { return 0; }
    }

    /// <summary>
    /// True while the exact process (same PID, start time and name) is still
    /// running, so automatic session end does not fire on a reused PID.
    /// </summary>
    public static bool IsProcessAlive(int pid, long startedTicks, string processName)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.HasExited) return false;

            if (!string.IsNullOrWhiteSpace(processName) &&
                !process.ProcessName.Equals(processName, StringComparison.OrdinalIgnoreCase))
                return false;

            if (startedTicks > 0 &&
                process.StartTime.ToUniversalTime().Ticks != startedTicks)
                return false;

            return true;
        }
        catch { return false; }
    }

    /// <summary>Raises a running game to High priority. Returns true when it changed.</summary>
    public static bool ApplyGamePriority(GameInfo game, GamingSession session)
    {
        if (game == null || game.Pid <= 0) return false;

        try
        {
            using var process = Process.GetProcessById(game.Pid);
            if (process.HasExited) return false;

            if (!string.IsNullOrWhiteSpace(game.ProcessName) &&
                !string.Equals(process.ProcessName, game.ProcessName, StringComparison.OrdinalIgnoreCase))
                return false;

            long started = process.StartTime.ToUniversalTime().Ticks;
            if (started <= 0) return false;

            var list = session.PriorityChanges ??= new List<PriorityChange>();
            if (list.Any(c => c.Pid == process.Id && c.StartedAtTicks == started)) return false;

            ProcessPriorityClass current = process.PriorityClass;
            if (current == ProcessPriorityClass.High || current == ProcessPriorityClass.RealTime) return false;

            process.PriorityClass = ProcessPriorityClass.High;

            // Read it back: some protected processes silently ignore the request.
            if (process.PriorityClass != ProcessPriorityClass.High)
            {
                try { process.PriorityClass = current; } catch { }
                return false;
            }

            list.Add(new PriorityChange
            {
                Pid = process.Id,
                Name = process.ProcessName,
                StartedAtTicks = started,
                PreviousPriority = (int)current
            });
            return true;
        }
        catch { return false; }
    }

    /// <summary>Puts every game process we raised back to its original priority.</summary>
    public static int RestorePriorities(GamingSession session)
    {
        int restored = 0;
        if (session?.PriorityChanges == null) return 0;

        foreach (var change in session.PriorityChanges)
        {
            try
            {
                using var process = Process.GetProcessById(change.Pid);
                if (change.StartedAtTicks > 0 &&
                    process.StartTime.ToUniversalTime().Ticks != change.StartedAtTicks)
                    continue;

                // Leave it alone if something else (the user or Windows) changed it since.
                if (process.PriorityClass != ProcessPriorityClass.High) continue;

                process.PriorityClass = (ProcessPriorityClass)change.PreviousPriority;
                restored++;
            }
            catch { }
        }

        return restored;
    }

    // ------------------------------------------------------- GPU preference

    /// <summary>True when the game already carries the High performance preference.</summary>
    public static bool HasHighPerformancePreference(string exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return false;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(GpuPrefKey);
            var value = key?.GetValue(exePath) as string;
            return value != null && value.Contains(HighPerfPref, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Sets the per-game Windows graphics preference to High performance. The
    /// previous value (or its absence) is recorded so End session restores it.
    /// Returns true only when the preference was written.
    /// </summary>
    public static bool ApplyGpuPreference(GameInfo game, GamingSession session, out string exeName)
    {
        exeName = null;
        if (game == null || string.IsNullOrWhiteSpace(game.Path)) return false;

        string exe = game.Path;
        try
        {
            // A re-boost keeps the original record from the first apply.
            if (session.GpuPreferenceChanged &&
                string.Equals(session.GpuPreferenceKey, exe, StringComparison.OrdinalIgnoreCase))
                return false;

            string existing;
            using (var read = Registry.CurrentUser.OpenSubKey(GpuPrefKey))
                existing = read?.GetValue(exe) as string;

            if (existing != null && existing.Contains(HighPerfPref, StringComparison.OrdinalIgnoreCase))
                return false;

            using var key = Registry.CurrentUser.CreateSubKey(GpuPrefKey);
            if (key == null) return false;

            key.SetValue(exe, MergeHighPerformance(existing), RegistryValueKind.String);

            session.GpuPreferenceKey = exe;
            session.GpuPreferenceOriginal = existing;
            session.GpuPreferenceAbsent = existing == null;
            session.GpuPreferenceChanged = true;
            exeName = Path.GetFileName(exe);
            return true;
        }
        catch { return false; }
    }

    /// <summary>Puts the DirectX GPU preference back to what it was before the boost.</summary>
    public static bool RestoreGpuPreference(GamingSession session)
    {
        if (session == null || !session.GpuPreferenceChanged ||
            string.IsNullOrWhiteSpace(session.GpuPreferenceKey))
            return false;

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(GpuPrefKey, writable: true);
            if (key == null) return false;

            if (session.GpuPreferenceAbsent)
                key.DeleteValue(session.GpuPreferenceKey, throwOnMissingValue: false);
            else
                key.SetValue(session.GpuPreferenceKey, session.GpuPreferenceOriginal ?? "",
                    RegistryValueKind.String);

            return true;
        }
        catch { return false; }
    }

    static string MergeHighPerformance(string existing)
    {
        var parts = (existing ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !p.TrimStart().StartsWith("GpuPreference=", StringComparison.OrdinalIgnoreCase))
            .ToList();
        parts.Add(HighPerfPref);
        return string.Join(";", parts) + ";";
    }
}
