using System.Diagnostics;

namespace Vitals.Core;

/// <summary>
/// "Calm" for the CPU usage page: puts an app's processes into Windows
/// efficiency mode (EcoQoS) and lowers their CPU priority to Below normal.
/// Nothing is closed and nothing is written to disk beyond the reversible
/// record in state.json, so Restore can put each process back to normal.
/// </summary>
public static class CpuCalm
{
    /// <summary>Names of apps that currently have at least one calmed process.</summary>
    public static HashSet<string> CalmedNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var calmed = StateStore.State.CalmedApps;
        if (calmed == null) return set;
        foreach (var entry in calmed)
            if (!string.IsNullOrWhiteSpace(entry.Name)) set.Add(entry.Name);
        return set;
    }

    public static (int processes, int apps) Calm(IEnumerable<CpuAppRow> rows)
    {
        var state = StateStore.State;
        var calmed = state.CalmedApps ??= new List<CalmedApp>();
        int processes = 0;
        int apps = 0;

        foreach (var row in rows)
        {
            if (row == null || row.Protected || row.Self ||
                string.Equals(row.Name, "vitals", StringComparison.OrdinalIgnoreCase))
                continue;
            int forRow = 0;

            foreach (int pid in row.Pids.Distinct())
            {
                if (pid == Environment.ProcessId) continue;

                try
                {
                    using var process = Process.GetProcessById(pid);
                    if (!string.Equals(process.ProcessName, row.Name, StringComparison.OrdinalIgnoreCase))
                        continue;

                    long started = process.StartTime.ToUniversalTime().Ticks;
                    if (started <= 0) continue;
                    if (calmed.Any(c => c.Pid == pid && c.StartedAtTicks == started)) continue;

                    // Already-lowered apps keep their record; TryPark reports
                    // false for a process that was already in eco mode.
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
                    processes++;
                    forRow++;
                }
                catch { }
            }

            if (forRow > 0) apps++;
        }

        if (processes > 0) StateStore.Save();
        return (processes, apps);
    }

    /// <summary>
    /// Restores calmed processes to normal speed. Pass an app name to restore
    /// just that app, or null to restore everything. Entries whose process has
    /// already exited are dropped silently.
    /// </summary>
    public static (int apps, int processes) Restore(string name = null)
    {
        var state = StateStore.State;
        var calmed = state.CalmedApps ??= new List<CalmedApp>();
        if (calmed.Count == 0) return (0, 0);

        int restored = 0;
        int dead = 0;
        var restoredNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var remaining = new List<CalmedApp>();

        foreach (var entry in calmed)
        {
            bool matches = name == null ||
                string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase);
            if (!matches)
            {
                remaining.Add(entry);
                continue;
            }

            try
            {
                using var process = Process.GetProcessById(entry.Pid);
                if (entry.StartedAtTicks > 0 &&
                    process.StartTime.ToUniversalTime().Ticks != entry.StartedAtTicks)
                {
                    dead++; // the original process exited; the PID was reused
                    continue;
                }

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
                    restored++;
                    restoredNames.Add(entry.Name);
                }
                else
                {
                    remaining.Add(entry);
                }
            }
            catch
            {
                dead++; // process has exited: nothing to restore
            }
        }

        state.CalmedApps = remaining;
        if (restored > 0 || dead > 0) StateStore.Save();

        return (restoredNames.Count, restored);
    }

    /// <summary>Drops entries for apps that have exited and returns how many are still active.</summary>
    public static int PruneAndCount()
    {
        var state = StateStore.State;
        var calmed = state.CalmedApps ??= new List<CalmedApp>();
        if (calmed.Count == 0) return 0;

        int before = calmed.Count;
        calmed.RemoveAll(e => e.StartedAtTicks <= 0 || !ProcessPark.IsSameProcess(e.Pid, e.StartedAtTicks));
        if (calmed.Count != before) StateStore.Save();
        return calmed.Count;
    }
}
