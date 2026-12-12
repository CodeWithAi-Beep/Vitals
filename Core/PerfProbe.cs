using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class PerfSample
{
    public double? DiskBusy { get; set; }
    public double? DiskQueue { get; set; }
    public double? CpuQueue { get; set; }
    public double? PagesPerSecond { get; set; }
    public bool Available => DiskBusy.HasValue || DiskQueue.HasValue || CpuQueue.HasValue || PagesPerSecond.HasValue;
}

/// <summary>
/// Two-sample PDH read of the handful of counters that explain a slow PC:
/// storage pressure, processor queueing and memory paging. Uses the same
/// dependency-free PDH approach as the thermal probe.
/// </summary>
public static class PerfProbe
{
    const int PDH_FMT_DOUBLE = 0x00000200;

    [StructLayout(LayoutKind.Sequential)]
    struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhAddCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll")]
    static extern int PdhGetFormattedCounterValue(IntPtr counter, uint format, out uint type, out PDH_FMT_COUNTERVALUE value);

    [DllImport("pdh.dll")]
    static extern int PdhCloseQuery(IntPtr query);

    public static PerfSample Sample(int milliseconds = 800)
    {
        var result = new PerfSample();

        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out var query) != 0) return result;

            try
            {
                IntPtr diskTime = Add(query, @"\PhysicalDisk(_Total)\% Disk Time");
                IntPtr diskQueue = Add(query, @"\PhysicalDisk(_Total)\Avg. Disk Queue Length");
                IntPtr cpuQueue = Add(query, @"\System\Processor Queue Length");
                IntPtr pages = Add(query, @"\Memory\Pages/sec");

                if (PdhCollectQueryData(query) != 0) return result;
                Thread.Sleep(Math.Clamp(milliseconds, 300, 2000));
                if (PdhCollectQueryData(query) != 0) return result;

                result.DiskBusy = Read(diskTime);
                if (result.DiskBusy.HasValue)
                    result.DiskBusy = Math.Clamp(result.DiskBusy.Value, 0, 100);

                result.DiskQueue = Read(diskQueue);
                result.CpuQueue = Read(cpuQueue);
                result.PagesPerSecond = Read(pages);
            }
            finally { PdhCloseQuery(query); }
        }
        catch { }

        return result;
    }

    static IntPtr Add(IntPtr query, string path)
    {
        int rc = PdhAddEnglishCounter(query, path, IntPtr.Zero, out var counter);
        if (rc != 0) rc = PdhAddCounter(query, path, IntPtr.Zero, out counter);
        return rc == 0 ? counter : IntPtr.Zero;
    }

    static double? Read(IntPtr counter)
    {
        if (counter == IntPtr.Zero) return null;
        try
        {
            if (PdhGetFormattedCounterValue(counter, PDH_FMT_DOUBLE, out _, out var value) != 0) return null;
            if (value.CStatus != 0) return null;
            if (double.IsNaN(value.DoubleValue) || double.IsInfinity(value.DoubleValue)) return null;
            return value.DoubleValue;
        }
        catch { return null; }
    }
}
