using System.Runtime.InteropServices;
using System.Text;

namespace Vitals.Core;

public sealed class ThermalReading
{
    public double? Cpu { get; set; }
    public double? Gpu { get; set; }
    public double? System { get; set; }
}

/// <summary>
/// Reads temperatures without drivers or NuGet packages:
/// ACPI thermal zones through Windows' performance counters (pdh.dll) for the
/// CPU and, when the firmware exposes a second zone, the system; and NVML for
/// NVIDIA GPUs. Anything the machine does not expose stays null so the UI can
/// show a dash instead of a made-up number.
/// </summary>
public static class ThermalProbe
{
    const int PDH_FMT_DOUBLE = 0x00000200;
    const uint PDH_MORE_DATA = 0x800007D2;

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

    [DllImport("nvml.dll")]
    static extern int nvmlInit_v2();

    [DllImport("nvml.dll")]
    static extern int nvmlShutdown();

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetCount_v2(out uint count);

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetTemperature(IntPtr device, int sensorType, out uint temperature);

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetName(IntPtr device, byte[] name, uint length);

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetMemoryInfo(IntPtr device, out NVML_MEMORY memory);

    [DllImport("nvml.dll")]
    static extern int nvmlDeviceGetGraphicsRunningProcesses_v2(IntPtr device, ref uint infoCount, IntPtr infos);

    [StructLayout(LayoutKind.Sequential)]
    struct NVML_PROCESS_INFO
    {
        public uint Pid;
        public ulong UsedGpuMemory;
        public uint GpuInstanceId;
        public uint ComputeInstanceId;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct NVML_MEMORY
    {
        public ulong Total;
        public ulong Free;
        public ulong Used;
    }

    static readonly object Gate = new();

    static bool _init;
    static bool _pdhOk;
    static IntPtr _query;
    static IntPtr _counter;
    static double _divisor = 10;

    static bool _nvmlTried;
    static bool _nvmlOk;
    static IntPtr _nvmlDevice;
    static string _nvmlName;

    static HashSet<int> _nvmlPids;
    static DateTime _nvmlPidsAt = DateTime.MinValue;
    static bool _nvmlPidsOk;

    static ThermalReading _last;
    static DateTime _lastAt = DateTime.MinValue;

    public static ThermalReading Read()
    {
        lock (Gate)
        {
            if (_last != null && (DateTime.UtcNow - _lastAt).TotalMilliseconds < 1000)
                return _last;

            _last = ReadCore();
            _lastAt = DateTime.UtcNow;
            return _last;
        }
    }

    public static void Shutdown()
    {
        lock (Gate)
        {
            try
            {
                if (_nvmlOk) nvmlShutdown();
            }
            catch { }

            _nvmlOk = false;
            _nvmlTried = false;
            _nvmlName = null;
            _nvmlPids = null;
            _nvmlPidsAt = DateTime.MinValue;
            _nvmlPidsOk = false;
            _last = null;
            _lastAt = DateTime.MinValue;
        }
    }

    /// <summary>Marketing name of the NVIDIA GPU, or null when NVML is unavailable.</summary>
    public static string NvidiaName
    {
        get
        {
            if (!_nvmlTried) InitNvml();
            return _nvmlName;
        }
    }

    /// <summary>Dedicated video memory in use and in total on the NVIDIA GPU.</summary>
    public static bool TryNvidiaMemory(out long used, out long total)
    {
        used = 0;
        total = 0;

        lock (Gate)
        {
            if (!_nvmlTried) InitNvml();
            if (!_nvmlOk) return false;

            try
            {
                if (nvmlDeviceGetMemoryInfo(_nvmlDevice, out var memory) == 0 && memory.Total > 0)
                {
                    total = (long)memory.Total;
                    used = (long)memory.Used;
                    return true;
                }
            }
            catch { }
        }

        return false;
    }

    /// <summary>
    /// Process IDs that currently hold a graphics context on the NVIDIA GPU.
    /// NVML only lists processes that are actually using the card, which makes
    /// this the authoritative half of the right-GPU check.
    /// </summary>
    public static HashSet<int> NvidiaProcessIds()
        => TryNvidiaProcessIds(out var pids) ? pids : pids;

    /// <summary>
    /// Reads the NVIDIA graphics-process list and reports whether the read
    /// actually succeeded. An empty set alone cannot be trusted: it could mean
    /// "nothing is on the card" or "NVML refused the query", and the routing
    /// check must not call the second case a wrong GPU.
    /// </summary>
    public static bool TryNvidiaProcessIds(out HashSet<int> pids)
    {
        lock (Gate)
        {
            if (_nvmlPids != null && (DateTime.UtcNow - _nvmlPidsAt).TotalSeconds < 2)
            {
                pids = _nvmlPids;
                return _nvmlPidsOk;
            }

            var found = new HashSet<int>();
            bool ok = false;

            if (!_nvmlTried) InitNvml();
            if (_nvmlOk)
            {
                try
                {
                    uint count = 0;
                    int rc = nvmlDeviceGetGraphicsRunningProcesses_v2(_nvmlDevice, ref count, IntPtr.Zero);

                    if (count > 0 && count < 4096)
                    {
                        int itemSize = Marshal.SizeOf<NVML_PROCESS_INFO>();
                        IntPtr buffer = Marshal.AllocHGlobal((int)count * itemSize);
                        try
                        {
                            if (nvmlDeviceGetGraphicsRunningProcesses_v2(_nvmlDevice, ref count, buffer) == 0)
                            {
                                for (uint i = 0; i < count; i++)
                                {
                                    var info = Marshal.PtrToStructure<NVML_PROCESS_INFO>(
                                        IntPtr.Add(buffer, (int)i * itemSize));

                                    if (info.Pid > 0 && info.Pid != uint.MaxValue)
                                        found.Add((int)info.Pid);
                                }

                                ok = true;
                            }
                        }
                        finally { Marshal.FreeHGlobal(buffer); }
                    }
                    else if (rc == 0)
                    {
                        ok = true; // NVML answered, and no process holds the card.
                    }
                }
                catch { }
            }

            _nvmlPids = found;
            _nvmlPidsAt = DateTime.UtcNow;
            _nvmlPidsOk = ok;

            pids = found;
            return ok;
        }
    }

    static ThermalReading ReadCore()
    {
        var reading = new ThermalReading();

        var zones = ReadZones();
        if (zones.Count > 0) reading.Cpu = zones[0];
        if (zones.Count > 1) reading.System = zones[1];

        reading.Gpu = ReadGpu();
        return reading;
    }

    static List<double> ReadZones()
    {
        var zones = new List<double>();
        if (!_init) InitPdh();
        if (!_pdhOk) return zones;

        try
        {
            if (PdhCollectQueryData(_query) != 0) return zones;

            uint size = 0, count = 0;
            int rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                ref size, ref count, IntPtr.Zero);

            if ((uint)rc != PDH_MORE_DATA || size == 0 || count == 0) return zones;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                    ref size, ref count, buffer);
                if (rc != 0) return zones;

                int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                var found = new List<(string Name, double Value)>();

                for (uint i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(
                        IntPtr.Add(buffer, (int)i * itemSize));

                    if (item.Value.CStatus != 0) continue;

                    double kelvin = item.Value.DoubleValue / _divisor;
                    double celsius = kelvin - 273.15;
                    if (celsius < -10 || celsius > 130) continue;

                    string name = item.Name == IntPtr.Zero
                        ? ""
                        : Marshal.PtrToStringUni(item.Name) ?? "";

                    found.Add((name, celsius));
                }

                // TZ00, TZ01... keep a stable order so the labels do not swap.
                zones.AddRange(found
                    .OrderBy(z => z.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(z => z.Value));
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { }

        return zones;
    }

    static void InitPdh()
    {
        _init = true;

        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) != 0)
            {
                _pdhOk = false;
                return;
            }

            const string highPrecision = @"\Thermal Zone Information(*)\High Precision Temperature";
            const string plain = @"\Thermal Zone Information(*)\Temperature";

            int rc = PdhAddEnglishCounter(_query, highPrecision, IntPtr.Zero, out _counter);
            if (rc != 0) rc = PdhAddCounter(_query, highPrecision, IntPtr.Zero, out _counter);

            if (rc == 0)
            {
                _divisor = 10;
            }
            else
            {
                rc = PdhAddEnglishCounter(_query, plain, IntPtr.Zero, out _counter);
                if (rc != 0) rc = PdhAddCounter(_query, plain, IntPtr.Zero, out _counter);
                _divisor = 1;
            }

            _pdhOk = rc == 0;
            if (_pdhOk) PdhCollectQueryData(_query); // prime the counter
        }
        catch { _pdhOk = false; }
    }

    static double? ReadGpu()
    {
        if (!_nvmlTried) InitNvml();
        if (!_nvmlOk) return null;

        try
        {
            if (nvmlDeviceGetTemperature(_nvmlDevice, 0, out uint temp) == 0 && temp > 0 && temp < 130)
                return temp;
        }
        catch { }

        return null;
    }

    static void InitNvml()
    {
        _nvmlTried = true;

        try
        {
            if (nvmlInit_v2() != 0)
            {
                _nvmlOk = false;
                return;
            }

            if (nvmlDeviceGetCount_v2(out uint count) != 0 || count == 0)
            {
                _nvmlOk = false;
                return;
            }

            if (nvmlDeviceGetHandleByIndex_v2(0, out _nvmlDevice) != 0)
            {
                _nvmlOk = false;
                return;
            }

            var name = new byte[96];
            if (nvmlDeviceGetName(_nvmlDevice, name, (uint)name.Length) == 0)
                _nvmlName = Encoding.ASCII.GetString(name).TrimEnd('\0', ' ');

            _nvmlOk = true;
        }
        catch { _nvmlOk = false; }
    }
}
