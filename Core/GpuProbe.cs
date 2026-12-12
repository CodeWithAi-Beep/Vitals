using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class GpuReading
{
    public double? Total { get; set; }
    public Dictionary<int, double> Pid3D { get; } = new();
}

/// <summary>
/// Reads GPU utilisation from Windows' own performance counters through
/// pdh.dll. The same counter exposes the owning process ID, which lets the
/// gaming page report which GPU a specific game is actually rendering on.
/// </summary>
public static class GpuProbe
{
    const int PDH_FMT_DOUBLE = 0x00000200;
    const uint PDH_MORE_DATA = 0x800007D2;

    static IntPtr _query;
    static IntPtr _counter;
    static bool _init;
    static bool _ok;

    static GpuReading _last;
    static DateTime _lastAt = DateTime.MinValue;
    static readonly object Gate = new();

    [StructLayout(LayoutKind.Sequential)]
    struct PDH_FMT_COUNTERVALUE
    {
        public uint CStatus;
        public double DoubleValue;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PDH_FMT_COUNTERVALUE_ITEM
    {
        public IntPtr Name;
        public PDH_FMT_COUNTERVALUE Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhOpenQuery(string dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhAddCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    static extern int PdhGetFormattedCounterArray(IntPtr counter, uint format,
        ref uint bufferSize, ref uint itemCount, IntPtr buffer);

    public static double? ReadPercent() => Read()?.Total;

    public static GpuReading Read()
    {
        lock (Gate)
        {
            if (_last != null && (DateTime.UtcNow - _lastAt).TotalMilliseconds < 900)
                return _last;

            _last = ReadCore();
            _lastAt = DateTime.UtcNow;
            return _last;
        }
    }

    /// <summary>3D-engine utilisation for a set of process IDs, clamped to 0-100.</summary>
    public static double ReadPid3D(IEnumerable<int> pids)
    {
        var reading = Read();
        if (reading == null) return 0;

        double total = 0;
        foreach (int pid in pids)
            if (reading.Pid3D.TryGetValue(pid, out double value))
                total += value;

        return Math.Clamp(total, 0, 100);
    }

    static void Init()
    {
        _init = true;

        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
            {
                _ok = false;
                return;
            }

            const string path = @"\GPU Engine(*)\Utilization Percentage";
            int rc = PdhAddEnglishCounter(_query, path, IntPtr.Zero, out _counter);
            if (rc != 0) rc = PdhAddCounter(_query, path, IntPtr.Zero, out _counter);

            _ok = rc == 0;
            if (_ok) PdhCollectQueryData(_query); // prime the rate counter
        }
        catch { _ok = false; }
    }

    static GpuReading ReadCore()
    {
        var reading = new GpuReading();
        if (!_init) Init();
        if (!_ok) return reading;

        try
        {
            if (PdhCollectQueryData(_query) != 0) return reading;

            uint size = 0, count = 0;
            int rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                ref size, ref count, IntPtr.Zero);

            if ((uint)rc != PDH_MORE_DATA || size == 0 || count == 0) return reading;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                    ref size, ref count, buffer);
                if (rc != 0) return reading;

                int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                double threeD = 0, everything = 0;
                bool saw3D = false;

                for (uint i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(
                        IntPtr.Add(buffer, (int)i * itemSize));

                    if (item.Value.CStatus != 0) continue;
                    double value = item.Value.DoubleValue;
                    if (double.IsNaN(value) || value <= 0) continue;

                    everything += value;

                    string name = item.Name == IntPtr.Zero ? "" : Marshal.PtrToStringUni(item.Name) ?? "";
                    if (!name.Contains("engtype_3D", StringComparison.OrdinalIgnoreCase)) continue;

                    threeD += value;
                    saw3D = true;

                    int pid = ParsePid(name);
                    if (pid > 0)
                    {
                        reading.Pid3D.TryGetValue(pid, out double current);
                        reading.Pid3D[pid] = current + value;
                    }
                }

                reading.Total = Math.Clamp(saw3D ? threeD : everything, 0, 100);

                foreach (var key in reading.Pid3D.Keys.ToList())
                    reading.Pid3D[key] = Math.Clamp(reading.Pid3D[key], 0, 100);
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { }

        return reading;
    }

    static int ParsePid(string instance)
    {
        int start = instance.IndexOf("pid_", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return 0;

        start += 4;
        int end = instance.IndexOf('_', start);
        if (end < 0) end = instance.Length;

        return int.TryParse(instance.AsSpan(start, end - start), out int pid) ? pid : 0;
    }
}
