using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class UsageRow
{
    public string Name { get; set; }
    public int Count { get; set; }
    public double Cpu { get; set; }
    public long Memory { get; set; }
    public double IoRate { get; set; }

    public string DisplayName => Count > 1 ? $"{Name} x{Count}" : Name;
    public string CpuText => Cpu >= 0.05 ? $"{Cpu:0.#}%" : "—";
    public string MemoryText => Fmt.Bytes(Memory);
    public string IoText => IoRate >= 1024 ? Fmt.Rate(IoRate) : "—";
}

public sealed class UsageSample
{
    public List<UsageRow> ByCpu { get; set; } = new();
    public List<UsageRow> ByMemory { get; set; } = new();
    public List<UsageRow> ByIo { get; set; } = new();
    public int ProcessCount { get; set; }
}

/// <summary>
/// Short two-sample process read used by the diagnostic page. It groups
/// multi-process apps by name so browsers and Electron apps read naturally.
/// </summary>
public static class ProcessUsageProbe
{
    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    struct IO_COUNTERS
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetProcessIoCounters(IntPtr process, out IO_COUNTERS counters);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CloseHandle(IntPtr handle);

    public static UsageSample Sample(int milliseconds = 1400)
    {
        var first = Read();
        Thread.Sleep(Math.Clamp(milliseconds, 700, 3000));
        var second = Read();

        int cores = Math.Max(1, Environment.ProcessorCount);
        double seconds = Math.Max(0.2, (second.At - first.At).TotalSeconds);
        var rows = new Dictionary<string, UsageRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var now in second.Items.Values)
        {
            if (!first.Items.TryGetValue(now.Pid, out var before)) continue;

            double cpu = Math.Clamp(
                (now.Cpu - before.Cpu).TotalMilliseconds / (seconds * 1000.0 * cores) * 100.0,
                0, 100);

            double io = Math.Max(0, now.Io - before.Io) / seconds;

            if (!rows.TryGetValue(now.Name, out var row))
            {
                row = new UsageRow { Name = now.Name };
                rows[now.Name] = row;
            }

            row.Count++;
            row.Cpu += cpu;
            row.Memory += now.Memory;
            row.IoRate += io;
        }

        var list = rows.Values.ToList();
        foreach (var row in list)
            row.Cpu = Math.Clamp(row.Cpu, 0, 100);

        return new UsageSample
        {
            ProcessCount = second.Items.Count,
            ByCpu = list.OrderByDescending(r => r.Cpu)
                .ThenByDescending(r => r.Memory)
                .Take(8).ToList(),
            ByMemory = list.OrderByDescending(r => r.Memory)
                .Take(8).ToList(),
            ByIo = list.Where(r => r.IoRate > 512 * 1024)
                .OrderByDescending(r => r.IoRate)
                .Take(8).ToList()
        };
    }

    static Reading Read()
    {
        var reading = new Reading { At = DateTime.UtcNow };

        foreach (var process in Process.GetProcesses())
        {
            try
            {
                int pid = process.Id;
                string name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name) || name.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                    continue;

                TimeSpan cpu;
                long memory;
                try
                {
                    cpu = process.TotalProcessorTime;
                    memory = process.WorkingSet64;
                }
                catch { continue; }

                long io = 0;
                IntPtr handle = IntPtr.Zero;
                try
                {
                    handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                    if (handle != IntPtr.Zero && GetProcessIoCounters(handle, out var counters))
                        io = (long)(counters.ReadTransferCount + counters.WriteTransferCount + counters.OtherTransferCount);
                }
                catch { }
                finally
                {
                    if (handle != IntPtr.Zero) CloseHandle(handle);
                }

                reading.Items[pid] = new Item
                {
                    Pid = pid,
                    Name = name,
                    Cpu = cpu,
                    Memory = memory,
                    Io = io
                };
            }
            catch { }
            finally
            {
                try { process.Dispose(); } catch { }
            }
        }

        return reading;
    }

    sealed class Reading
    {
        public DateTime At { get; set; }
        public Dictionary<int, Item> Items { get; } = new();
    }

    sealed class Item
    {
        public int Pid { get; set; }
        public string Name { get; set; }
        public TimeSpan Cpu { get; set; }
        public long Memory { get; set; }
        public long Io { get; set; }
    }
}
