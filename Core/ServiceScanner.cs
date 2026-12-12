using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class ServiceItem : ObservableObject
{
    public string Key { get; set; }
    public string Display { get; set; }
    public string Note { get; set; }
    public bool Running { get; set; }
    public uint StartType { get; set; }
    public long Memory { get; set; }
    public bool Shared { get; set; }
    public Verdict Verdict { get; set; }
    public VerdictStyle Style { get; set; }
    public bool CanStop { get; set; }

    bool _selected;
    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string MemoryText => Memory <= 0 ? "-" : Shared ? "shared" : Fmt.Bytes(Memory);
    public string StateText => Running ? "Running" : "Stopped";
    public System.Windows.Media.Brush StateBrush => Running ? Theme.Safe : Theme.Muted;
    public string StartTypeText => StartType switch
    {
        Scm.START_AUTO => "Automatic",
        Scm.START_MANUAL => "Manual",
        Scm.START_DISABLED => "Disabled",
        _ => "Unknown"
    };
}

public static class ServiceScanner
{
    static readonly Regex PerUser = new(@"_([0-9a-f]{4,})$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static List<ServiceItem> Scan()
    {
        var items = new List<ServiceItem>();
        var scm = Native.OpenSCManager(null, null, Scm.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return items;

        var pidMemory = new Dictionary<int, long>();
        var pidCount = new Dictionary<int, int>();
        var processCache = new Dictionary<int, long>();

        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root == null) return items;

            foreach (var keyName in root.GetSubKeyNames())
            {
                if (PerUser.IsMatch(keyName)) continue;

                RegistryKey sub = null;
                IntPtr svc = IntPtr.Zero;
                try
                {
                    sub = root.OpenSubKey(keyName);
                    if (sub == null) continue;

                    var type = sub.GetValue("Type") as int? ?? 0;
                    if ((type & 0x30) == 0) continue; // driver, not a service

                    var start = (uint)(sub.GetValue("Start") as int? ?? 3);
                    var display = sub.GetValue("DisplayName") as string ?? keyName;
                    if (display.StartsWith("@")) display = keyName;
                    var description = sub.GetValue("Description") as string;
                    if (!string.IsNullOrEmpty(description) && description.StartsWith("@")) description = null;

                    svc = Native.OpenService(scm, keyName, Scm.SERVICE_QUERY_STATUS);
                    if (svc == IntPtr.Zero) continue;

                    var status = new Native.SERVICE_STATUS_PROCESS();
                    if (!Native.QueryServiceStatusEx(svc, Scm.SC_STATUS_PROCESS_INFO, ref status,
                            Marshal.SizeOf<Native.SERVICE_STATUS_PROCESS>(), out _))
                        continue;

                    var verdictInfo = ServiceAdvisor.Lookup(keyName);
                    var running = status.dwCurrentState == Scm.SERVICE_RUNNING;
                    int pid = (int)status.dwProcessId;

                    if (running && pid > 0)
                    {
                        pidCount[pid] = pidCount.TryGetValue(pid, out var c) ? c + 1 : 1;
                    }

                    items.Add(new ServiceItem
                    {
                        Key = keyName,
                        Display = display,
                        Note = verdictInfo.note,
                        Running = running,
                        StartType = start,
                        Verdict = verdictInfo.verdict,
                        Style = Theme.Style(verdictInfo.verdict),
                        CanStop = running && verdictInfo.verdict != Verdict.Keep,
                        Memory = 0
                    });
                }
                catch { }
                finally
                {
                    if (svc != IntPtr.Zero) Native.CloseServiceHandle(svc);
                    sub?.Dispose();
                }
            }
        }
        catch { }
        finally
        {
            Native.CloseServiceHandle(scm);
        }

        // Attach real memory usage per host process (one lookup per PID).
        foreach (var item in items.Where(i => i.Running))
        {
            try
            {
                var status = GetStatus(item.Key);
                if (status.pid <= 0) continue;

                if (!processCache.TryGetValue(status.pid, out var ws))
                {
                    using var p = Process.GetProcessById(status.pid);
                    ws = p.WorkingSet64;
                    processCache[status.pid] = ws;
                }

                item.Memory = ws;
                item.Shared = pidCount.TryGetValue(status.pid, out var count) && count > 1;
            }
            catch { }
        }

        return items
            .OrderByDescending(i => i.Verdict == Verdict.Safe && i.Running)
            .ThenByDescending(i => i.Memory)
            .ThenBy(i => i.Display)
            .ToList();
    }

    public static (uint state, int pid) GetStatus(string name)
    {
        var scm = Native.OpenSCManager(null, null, Scm.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return (0, 0);
        try
        {
            var svc = Native.OpenService(scm, name, Scm.SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero) return (0, 0);
            try
            {
                var status = new Native.SERVICE_STATUS_PROCESS();
                if (Native.QueryServiceStatusEx(svc, Scm.SC_STATUS_PROCESS_INFO, ref status,
                        Marshal.SizeOf<Native.SERVICE_STATUS_PROCESS>(), out _))
                    return (status.dwCurrentState, (int)status.dwProcessId);
            }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
        return (0, 0);
    }

    public static bool Stop(string name, out string error)
    {
        error = null;
        var scm = Native.OpenSCManager(null, null, Scm.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) { error = "Could not open the service manager (run as administrator)."; return false; }

        try
        {
            var svc = Native.OpenService(scm, name, Scm.SERVICE_STOP | Scm.SERVICE_QUERY_STATUS);
            if (svc == IntPtr.Zero)
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            try
            {
                var status = new Native.SERVICE_STATUS();
                if (!Native.ControlService(svc, Scm.SERVICE_CONTROL_STOP, ref status))
                {
                    error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return false;
                }

                for (int i = 0; i < 80; i++)
                {
                    var current = new Native.SERVICE_STATUS_PROCESS();
                    if (!Native.QueryServiceStatusEx(svc, Scm.SC_STATUS_PROCESS_INFO, ref current,
                            Marshal.SizeOf<Native.SERVICE_STATUS_PROCESS>(), out _)) break;
                    if (current.dwCurrentState == Scm.SERVICE_STOPPED) return true;
                    Thread.Sleep(100);
                }
                return true;
            }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    public static bool Start(string name)
    {
        var scm = Native.OpenSCManager(null, null, Scm.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            var svc = Native.OpenService(scm, name, Scm.SERVICE_START);
            if (svc == IntPtr.Zero) return false;
            try { return Native.StartService(svc, 0, IntPtr.Zero); }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    public static bool SetStartType(string name, uint startType)
    {
        var scm = Native.OpenSCManager(null, null, Scm.SC_MANAGER_CONNECT);
        if (scm == IntPtr.Zero) return false;
        try
        {
            var svc = Native.OpenService(scm, name, Scm.SERVICE_CHANGE_CONFIG);
            if (svc == IntPtr.Zero) return false;
            try
            {
                return Native.ChangeServiceConfig(svc, Scm.SERVICE_NO_CHANGE, startType, Scm.SERVICE_NO_CHANGE,
                    null, null, IntPtr.Zero, null, null, null, null);
            }
            finally { Native.CloseServiceHandle(svc); }
        }
        finally { Native.CloseServiceHandle(scm); }
    }

    public static int StopMany(IEnumerable<ServiceItem> items, bool disableAtStartup)
    {
        int ok = 0;
        foreach (var item in items.ToList())
        {
            if (!item.CanStop) continue;
            if (!Stop(item.Key, out _)) continue;

            ok++;
            item.Running = false;
            item.CanStop = false;
            item.Memory = 0;

            if (disableAtStartup && item.StartType != Scm.START_DISABLED)
            {
                if (SetStartType(item.Key, Scm.START_DISABLED))
                {
                    var state = StateStore.State;
                    if (!state.ServiceChanges.Any(c => c.Key.Equals(item.Key, StringComparison.OrdinalIgnoreCase)))
                    {
                        state.ServiceChanges.Add(new ServiceChange
                        {
                            Key = item.Key,
                            Display = item.Display,
                            OriginalStart = item.StartType,
                            WasRunning = true
                        });
                    }
                    StateStore.Save();
                }
            }
        }
        return ok;
    }

    public static int RestoreAll(out int restarted)
    {
        restarted = 0;
        var state = StateStore.State;
        if (state.ServiceChanges.Count == 0) return 0;

        int restored = 0;
        foreach (var change in state.ServiceChanges.ToList())
        {
            if (SetStartType(change.Key, change.OriginalStart))
            {
                restored++;
                if (change.WasRunning && Start(change.Key)) restarted++;
                state.ServiceChanges.Remove(change);
            }
        }
        StateStore.Save();
        return restored;
    }
}
