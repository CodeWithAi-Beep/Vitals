using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class VramReading
{
    public long Used { get; set; }
    public long Total { get; set; }
    public string Source { get; set; }

    public double Percent => Total > 0 ? Math.Clamp(100.0 * Used / Total, 0, 100) : 0;
}

/// <summary>
/// Reads graphics memory in use and the card's total memory without packages
/// or drivers. NVIDIA cards are read through NVML (already loaded for
/// temperatures); anything else falls back to Windows' GPU Adapter Memory
/// performance counter plus the adapter size Windows stores in the registry.
/// When neither path answers, Read() returns null and the UI shows nothing.
/// </summary>
public static class VramProbe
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

    static readonly object Gate = new();
    static VramReading _last;
    static DateTime _lastAt = DateTime.MinValue;

    static bool _init;
    static bool _pdhOk;
    static IntPtr _query;
    static IntPtr _counter;
    static long _registryTotal = -1;

    public static VramReading Read()
    {
        lock (Gate)
        {
            if (_last != null && (DateTime.UtcNow - _lastAt).TotalMilliseconds < 1500)
                return _last;

            _last = ReadCore();
            _lastAt = DateTime.UtcNow;
            return _last;
        }
    }

    static VramReading ReadCore()
    {
        try
        {
            if (ThermalProbe.TryNvidiaMemory(out long used, out long total) && total > 0)
            {
                return new VramReading
                {
                    Used = Math.Clamp(used, 0, total),
                    Total = total,
                    Source = "nvml"
                };
            }
        }
        catch { }

        try
        {
            long used = ReadDedicatedUsage();
            long total = RegistryTotal();

            // Without a meaningful total there is no honest percentage to show.
            if (used >= 0 && total >= 512L * 1024 * 1024)
            {
                return new VramReading
                {
                    Used = Math.Clamp(used, 0, total),
                    Total = total,
                    Source = "pdh"
                };
            }
        }
        catch { }

        return null;
    }

    static long ReadDedicatedUsage()
    {
        if (!_init) InitPdh();
        if (!_pdhOk) return -1;

        try
        {
            if (PdhCollectQueryData(_query) != 0) return -1;

            uint size = 0, count = 0;
            int rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                ref size, ref count, IntPtr.Zero);
            if ((uint)rc != PDH_MORE_DATA || size == 0 || count == 0) return -1;

            IntPtr buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                rc = PdhGetFormattedCounterArray(_counter, PDH_FMT_DOUBLE,
                    ref size, ref count, buffer);
                if (rc != 0) return -1;

                int itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM>();
                double best = -1;

                for (uint i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM>(
                        IntPtr.Add(buffer, (int)i * itemSize));

                    if (item.Value.CStatus != 0) continue;
                    double value = item.Value.DoubleValue;
                    if (double.IsNaN(value) || value < 0) continue;
                    if (value > best) best = value;
                }

                return best < 0 ? -1 : (long)best;
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        catch { return -1; }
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

            const string path = @"\GPU Adapter Memory(*)\Dedicated Usage";
            int rc = PdhAddEnglishCounter(_query, path, IntPtr.Zero, out _counter);
            if (rc != 0) rc = PdhAddCounter(_query, path, IntPtr.Zero, out _counter);

            _pdhOk = rc == 0;
            if (_pdhOk) PdhCollectQueryData(_query); // prime the counter
        }
        catch { _pdhOk = false; }
    }

    /// <summary>
    /// Largest dedicated memory size reported by a display adapter driver in
    /// the registry. Only read once; 0 when Windows does not expose it.
    /// </summary>
    static long RegistryTotal()
    {
        if (_registryTotal >= 0) return _registryTotal;
        _registryTotal = 0;

        try
        {
            using var baseKey = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (baseKey == null) return _registryTotal;

            foreach (var name in baseKey.GetSubKeyNames())
            {
                if (name.Length != 4 || !name.All(char.IsDigit)) continue;

                try
                {
                    using var adapter = baseKey.OpenSubKey(name);
                    var value = adapter?.GetValue("HardwareInformation.qwMemorySize");

                    long bytes = value switch
                    {
                        long l => l,
                        int i => (uint)i,
                        byte[] b when b.Length >= 8 => BitConverter.ToInt64(b, 0),
                        _ => 0
                    };

                    if (bytes > _registryTotal) _registryTotal = bytes;
                }
                catch { }
            }
        }
        catch { }

        return _registryTotal;
    }
}
