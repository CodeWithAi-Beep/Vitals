using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class ProbeSample
{
    public double Cpu { get; set; }
    public long RamUsed { get; set; }
    public long RamTotal { get; set; }
    public double RamPercent { get; set; }
    public double? Gpu { get; set; }
    public double? CpuTemp { get; set; }
    public double? GpuTemp { get; set; }
    public double? SystemTemp { get; set; }
    public long? VramUsed { get; set; }
    public long? VramTotal { get; set; }
    public double? VramPercent { get; set; }
}

public sealed class PingSummary
{
    public int Sent { get; set; }
    public int Received { get; set; }
    public int Min { get; set; }
    public int Max { get; set; }
    public int Avg { get; set; }
    public int Jitter { get; set; }
    public string Error { get; set; }

    public bool Ok => Received > 0;
}

/// <summary>
/// Small, dependency-free probe used by the gaming page: CPU load, physical
/// memory, GPU utilisation and network latency.
/// </summary>
public static class GamingProbe
{
    // ------------------------------------------------------------------ CPU
    static ulong _prevIdle, _prevKernel, _prevUser, _prevTotal;

    public static ProbeSample Sample()
    {
        var thermal = ThermalProbe.Read();
        var vram = VramProbe.Read();

        var sample = new ProbeSample
        {
            Cpu = SampleCpu(),
            Gpu = GpuProbe.ReadPercent(),
            CpuTemp = thermal.Cpu,
            GpuTemp = thermal.Gpu,
            SystemTemp = thermal.System,
            VramUsed = vram?.Used,
            VramTotal = vram?.Total,
            VramPercent = vram?.Percent
        };

        try
        {
            var mem = new Native.MEMORYSTATUSEX
            {
                dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>()
            };

            if (Native.GlobalMemoryStatusEx(ref mem))
            {
                sample.RamTotal = (long)mem.ullTotalPhys;
                sample.RamUsed = sample.RamTotal - (long)mem.ullAvailPhys;
                sample.RamPercent = sample.RamTotal > 0 ? 100.0 * sample.RamUsed / sample.RamTotal : 0;
            }
        }
        catch { }

        return sample;
    }

    static double SampleCpu()
    {
        try
        {
            if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;

            ulong i = idle.Value, k = kernel.Value, u = user.Value;
            double cpu = 0;

            if (_prevTotal > 0)
            {
                ulong idleDelta = i - _prevIdle;
                ulong totalDelta = (k - _prevKernel) + (u - _prevUser);
                if (totalDelta > 0)
                    cpu = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
            }

            _prevIdle = i;
            _prevKernel = k;
            _prevUser = u;
            _prevTotal = i + k + u;
            return cpu;
        }
        catch { return 0; }
    }

    // --------------------------------------------------------------- Network
    public static async Task<int?> PingAsync(string host = "1.1.1.1", int timeout = 1500)
    {
        try
        {
            using var ping = new Ping();
            var reply = await ping.SendPingAsync(host, timeout).ConfigureAwait(false);
            if (reply != null && reply.Status == IPStatus.Success)
                return (int)reply.RoundtripTime;
        }
        catch { }
        return null;
    }

    public static async Task<PingSummary> PingSeriesAsync(string host = "1.1.1.1", int count = 8, int timeout = 1500)
    {
        var summary = new PingSummary { Sent = count };
        var times = new List<int>();

        try
        {
            using var ping = new Ping();

            for (int i = 0; i < count; i++)
            {
                try
                {
                    var reply = await ping.SendPingAsync(host, timeout).ConfigureAwait(false);
                    if (reply != null && reply.Status == IPStatus.Success)
                        times.Add((int)reply.RoundtripTime);
                }
                catch { }
            }
        }
        catch (Exception ex)
        {
            summary.Error = ex.Message;
        }

        if (times.Count == 0)
        {
            summary.Error ??= "No reply";
            return summary;
        }

        summary.Received = times.Count;
        summary.Min = times.Min();
        summary.Max = times.Max();
        summary.Avg = (int)Math.Round(times.Average());

        int jitter = 0;
        for (int i = 1; i < times.Count; i++)
            jitter += Math.Abs(times[i] - times[i - 1]);
        summary.Jitter = times.Count > 1 ? (int)Math.Round((double)jitter / (times.Count - 1)) : 0;

        return summary;
    }
}
