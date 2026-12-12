using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vitals.Core;

/// <summary>
/// Puts a process into Windows' efficiency mode (EcoQoS) without closing it.
/// The state is reversible: ending the gaming session restores the process to
/// normal scheduling. Foreground apps and protected processes may ignore the
/// request, so callers get a truthful true/false back instead of a guess.
/// </summary>
public static class ProcessPark
{
    const uint PROCESS_SET_INFORMATION = 0x0200;
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    const int ProcessPowerThrottling = 4;
    const uint Version = 1;
    const uint ExecutionSpeed = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    struct PROCESS_POWER_THROTTLING_STATE
    {
        public uint Version;
        public uint ControlMask;
        public uint StateMask;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool SetProcessInformation(IntPtr process, int informationClass,
        ref PROCESS_POWER_THROTTLING_STATE information, uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetProcessInformation(IntPtr process, int informationClass,
        ref PROCESS_POWER_THROTTLING_STATE information, uint size);

    /// <summary>Parks a process and reports when it started, so restore can verify the PID was not reused.</summary>
    public static bool TryPark(int pid, out long startedAtTicks)
    {
        startedAtTicks = 0;

        try
        {
            using var process = Process.GetProcessById(pid);
            if (process.Id == Environment.ProcessId) return false;

            startedAtTicks = process.StartTime.ToUniversalTime().Ticks;
            if (startedAtTicks <= 0) return false;

            IntPtr handle = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return false;

            try
            {
                // Leave a process that was already throttled before the session alone.
                var current = new PROCESS_POWER_THROTTLING_STATE { Version = Version };
                if (GetProcessInformation(handle, ProcessPowerThrottling, ref current,
                        (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()) &&
                    (current.StateMask & ExecutionSpeed) != 0)
                    return false;

                var target = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = Version,
                    ControlMask = ExecutionSpeed,
                    StateMask = ExecutionSpeed
                };

                if (!SetProcessInformation(handle, ProcessPowerThrottling, ref target,
                        (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()))
                    return false;

                // Windows may ignore EcoQoS for a foreground app. Only claim a
                // successful park when the read-back confirms it took effect.
                var check = new PROCESS_POWER_THROTTLING_STATE { Version = Version };
                return GetProcessInformation(handle, ProcessPowerThrottling, ref check,
                           (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()) &&
                       (check.ControlMask & ExecutionSpeed) != 0 &&
                       (check.StateMask & ExecutionSpeed) != 0;
            }
            finally { CloseHandle(handle); }
        }
        catch { return false; }
    }

    /// <summary>Returns a process to normal scheduling if it is still the same process.</summary>
    public static bool TryRestore(int pid, long startedAtTicks)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            if (startedAtTicks > 0 && process.StartTime.ToUniversalTime().Ticks != startedAtTicks)
                return false;

            IntPtr handle = OpenProcess(PROCESS_SET_INFORMATION | PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return false;

            try
            {
                var target = new PROCESS_POWER_THROTTLING_STATE
                {
                    Version = Version,
                    ControlMask = ExecutionSpeed,
                    StateMask = 0
                };

                return SetProcessInformation(handle, ProcessPowerThrottling, ref target,
                    (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>());
            }
            finally { CloseHandle(handle); }
        }
        catch { return false; }
    }

    /// <summary>True when the PID still belongs to the process we parked.</summary>
    public static bool IsSameProcess(int pid, long startedAtTicks)
    {
        try
        {
            if (startedAtTicks <= 0) return false;

            using var process = Process.GetProcessById(pid);
            return process.StartTime.ToUniversalTime().Ticks == startedAtTicks;
        }
        catch { return false; }
    }

    public static bool IsParked(int pid)
    {
        try
        {
            IntPtr handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return false;

            try
            {
                var state = new PROCESS_POWER_THROTTLING_STATE { Version = Version };
                return GetProcessInformation(handle, ProcessPowerThrottling, ref state,
                           (uint)Marshal.SizeOf<PROCESS_POWER_THROTTLING_STATE>()) &&
                       (state.StateMask & ExecutionSpeed) != 0;
            }
            finally { CloseHandle(handle); }
        }
        catch { return false; }
    }
}
