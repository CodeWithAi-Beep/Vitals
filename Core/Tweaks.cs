using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class SystemInfo
{
    public string OsName { get; set; }
    public string Version { get; set; }
    public string CpuName { get; set; }
    public long RamTotal { get; set; }
    public string MachineName { get; set; }
}

public static class Tweaks
{
    public const string Balanced = "381b4222-f694-41f0-9685-ff5bb260df2e";
    public const string HighPerformance = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c";
    public const string PowerSaver = "a1841308-3541-4fab-bc81-f71556f20b4a";

    static readonly Regex GuidRx = new(@"[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}", RegexOptions.Compiled);

    static readonly HashSet<string> TrimSkip = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression", "secure system",
        "csrss", "wininit", "winlogon", "services", "lsass", "smss", "dwm",
        "svchost", "fontdrvhost", "msmpeng", "securityhealthservice", "logonui",
        "winlogon", "lsaiso", "sihost", "applicationframehost"
    };

    public static string GetActivePowerPlan()
    {
        var (code, output) = Run("powercfg", "/getactivescheme");
        var match = GuidRx.Match(output ?? "");
        return match.Success ? match.Value.ToLowerInvariant() : null;
    }

    public static bool SetPowerPlan(string guid)
    {
        var (code, _) = Run("powercfg", $"/setactive {guid}");
        return code == 0;
    }

    public static bool SetPowerMode(string guid)
    {
        // Windows 11 power mode slider (best performance / balanced / efficiency)
        if (guid == HighPerformance) return SetPowerPlan(HighPerformance);
        if (guid == PowerSaver) return SetPowerPlan(PowerSaver);
        return SetPowerPlan(Balanced);
    }

    public static (long freed, int touched) TrimMemory()
    {
        long freed = 0;
        int touched = 0;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == Environment.ProcessId) continue;
                if (TrimSkip.Contains(p.ProcessName)) continue;

                long before = p.WorkingSet64;
                if (before < 20L * 1024 * 1024) continue;

                var handle = Native.OpenProcess(0x0100 | 0x0400, false, p.Id);
                if (handle == IntPtr.Zero) continue;

                try
                {
                    if (Native.EmptyWorkingSet(handle))
                    {
                        try
                        {
                            using var after = Process.GetProcessById(p.Id);
                            freed += Math.Max(0, before - after.WorkingSet64);
                            touched++;
                        }
                        catch { }
                    }
                }
                finally
                {
                    Native.CloseHandle(handle);
                }
            }
            catch { }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }

        return (freed, touched);
    }

    public static void RestartExplorer()
    {
        foreach (var p in Process.GetProcessesByName("explorer"))
        {
            try { p.Kill(); } catch { }
            finally { p.Dispose(); }
        }

        Thread.Sleep(1200);

        if (Process.GetProcessesByName("explorer").Length == 0)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe") { UseShellExecute = true }); } catch { }
        }
    }

    public static bool FlushDns()
    {
        var (code, _) = Run("ipconfig", "/flushdns");
        return code == 0;
    }

#if STORE_BUILD
    // The Store package declares a StartupTask with this id. Windows owns the
    // entry, so it is removed with the app and the user can also change it in
    // Settings > Apps > Startup.
    const string StartupTaskId = "VitalsStartup";

    static Windows.ApplicationModel.StartupTask GetStartupTask() =>
        Task.Run(async () => await Windows.ApplicationModel.StartupTask.GetAsync(StartupTaskId))
            .GetAwaiter().GetResult();

    public static bool IsStartWithWindows()
    {
        try
        {
            var state = GetStartupTask().State;
            return state == Windows.ApplicationModel.StartupTaskState.Enabled ||
                   state == Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch { return false; }
    }

    public static bool SetStartWithWindows(bool enabled)
    {
        try
        {
            var task = GetStartupTask();
            if (!enabled)
            {
                task.Disable();
                return true;
            }

            var state = Task.Run(async () => await task.RequestEnableAsync()).GetAwaiter().GetResult();
            return state == Windows.ApplicationModel.StartupTaskState.Enabled ||
                   state == Windows.ApplicationModel.StartupTaskState.EnabledByPolicy;
        }
        catch
        {
            return false;
        }
    }
#else
    public static bool IsStartWithWindows()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key?.GetValue("Vitals") is not string value || string.IsNullOrWhiteSpace(value))
                return false;

            // Treat an entry that points at this executable as enabled, even if
            // it was written by an older build without the --startup argument.
            var exe = Environment.ProcessPath;
            return string.IsNullOrEmpty(exe)
                || value.Contains(exe, StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    public static bool SetStartWithWindows(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run");
            if (key == null) return false;

            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe)) return false;

                // A sign-in launch opens the normal centered window; the tray
                // icon keeps Vitals reachable after the window is closed.
                key.SetValue("Vitals", $"\"{exe}\" --startup", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue("Vitals", false);
            }
            return true;
        }
        catch
        {
            return false;
        }
    }
#endif

    /// <summary>
    /// Battery charge and charging state for the Optimize page. Returns
    /// Present=false on desktops or when Windows cannot read a battery.
    /// </summary>
    public static (bool Present, string Text) BatterySummary()
    {
        try
        {
            if (!Native.GetSystemPowerStatus(out var status)) return (false, "");
            if (status.BatteryFlag == 128 || status.BatteryLifePercent > 100) return (false, "");

            int percent = status.BatteryLifePercent;
            bool ac = status.ACLineStatus == 1;
            bool charging = (status.BatteryFlag & 8) != 0;
            string state = charging ? "charging" : ac ? "plugged in" : "on battery";

            string time = "";
            if (!ac && status.BatteryLifeTime > 0)
            {
                var left = TimeSpan.FromSeconds(status.BatteryLifeTime);
                time = left.TotalHours >= 1
                    ? $" \u00B7 about {(int)left.TotalHours}h {left.Minutes:00}m left"
                    : $" \u00B7 about {Math.Max(1, left.Minutes)}m left";
            }

            return (true, $"{percent}% \u00B7 {state}{time}");
        }
        catch
        {
            return (false, "");
        }
    }

    public static SystemInfo GetSystemInfo()
    {
        var info = new SystemInfo
        {
            OsName = "Windows",
            Version = "",
            CpuName = "Processor",
            MachineName = Environment.MachineName
        };

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            info.OsName = key?.GetValue("ProductName") as string ?? "Windows";
            var display = key?.GetValue("DisplayVersion") as string;
            var build = key?.GetValue("CurrentBuild") as string;
            info.Version = string.Join(" ", new[] { display, build }.Where(s => !string.IsNullOrWhiteSpace(s)));
            if (int.TryParse(build, out int buildNumber) && buildNumber >= 22000)
                info.OsName = info.OsName.Replace("Windows 10", "Windows 11");
        }
        catch { }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
            var cpu = key?.GetValue("ProcessorNameString") as string;
            if (!string.IsNullOrWhiteSpace(cpu)) info.CpuName = cpu.Trim();
        }
        catch { }

        var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref mem)) info.RamTotal = (long)mem.ullTotalPhys;

        return info;
    }

    static (int code, string output) Run(string exe, string args)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using var p = Process.Start(psi);
            if (p == null) return (-1, "");
            string output = p.StandardOutput.ReadToEnd() + p.StandardError.ReadToEnd();
            p.WaitForExit(10000);
            return (p.HasExited ? p.ExitCode : -1, output);
        }
        catch
        {
            return (-1, "");
        }
    }
}
