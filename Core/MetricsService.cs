using System.IO;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class MetricsSnapshot
{
    public double Cpu { get; set; }
    public long RamUsed { get; set; }
    public long RamTotal { get; set; }
    public double RamPercent { get; set; }
    public double? Gpu { get; set; }
    public double? CpuTemp { get; set; }
    public double? GpuTemp { get; set; }
    public double? SystemTemp { get; set; }
    public long DiskFree { get; set; }
    public long DiskTotal { get; set; }
    public double NetDown { get; set; }
    public double NetUp { get; set; }
    public TimeSpan Uptime { get; set; }
    public int ProcessCount { get; set; }
}

public sealed class MetricsService : IDisposable
{
    public event Action<MetricsSnapshot> Updated;

    public double[] CpuHistory => _cpu.ToArray();
    public double[] RamHistory => _ram.ToArray();
    public double[] GpuHistory => _gpu.ToArray();

    readonly Queue<double> _cpu = new();
    readonly Queue<double> _ram = new();
    readonly Queue<double> _gpu = new();
    readonly object _gate = new();

    Timer _timer;
    int _busy;
    ulong _prevIdle, _prevKernel, _prevUser, _prevTotal;
    long _prevRx, _prevTx;
    DateTime _prevNet = DateTime.MinValue;
    NetworkInterface[] _interfaces = Array.Empty<NetworkInterface>();
    DriveInfo _systemDrive;
    int _processCount;
    DateTime _processCountAt = DateTime.MinValue;

    public void Start()
    {
        try
        {
            _interfaces = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                            && n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                .ToArray();

            var root = Path.GetPathRoot(Environment.SystemDirectory);
            if (!string.IsNullOrWhiteSpace(root)) _systemDrive = new DriveInfo(root);
        }
        catch { }

        _timer = new Timer(_ => Tick(), null, 400, 1500);
    }

    public MetricsSnapshot Sample()
    {
        var snap = new MetricsSnapshot();

        if (Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            ulong i = idle.Value, k = kernel.Value, u = user.Value;
            if (_prevTotal > 0)
            {
                ulong idleDelta = i - _prevIdle;
                ulong totalDelta = (k - _prevKernel) + (u - _prevUser);
                if (totalDelta > 0)
                    snap.Cpu = Math.Clamp(100.0 * (totalDelta - idleDelta) / totalDelta, 0, 100);
            }
            _prevIdle = i;
            _prevKernel = k;
            _prevUser = u;
            _prevTotal = i + k + u;
        }

        snap.Gpu = GpuProbe.ReadPercent();

        var thermal = ThermalProbe.Read();
        snap.CpuTemp = thermal.Cpu;
        snap.GpuTemp = thermal.Gpu;
        snap.SystemTemp = thermal.System;

        var mem = new Native.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (Native.GlobalMemoryStatusEx(ref mem))
        {
            snap.RamTotal = (long)mem.ullTotalPhys;
            snap.RamUsed = (long)(mem.ullTotalPhys - mem.ullAvailPhys);
            snap.RamPercent = snap.RamTotal > 0 ? 100.0 * snap.RamUsed / snap.RamTotal : 0;
        }

        try
        {
            if (_systemDrive != null)
            {
                snap.DiskFree = _systemDrive.AvailableFreeSpace;
                snap.DiskTotal = _systemDrive.TotalSize;
            }
        }
        catch { }

        try
        {
            long rx = 0, tx = 0;
            foreach (var ni in _interfaces)
            {
                var stats = ni.GetIPv4Statistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }

            if (_prevNet != DateTime.MinValue)
            {
                var seconds = Math.Max(0.2, (DateTime.UtcNow - _prevNet).TotalSeconds);
                snap.NetDown = Math.Max(0, (rx - _prevRx) / seconds);
                snap.NetUp = Math.Max(0, (tx - _prevTx) / seconds);
            }
            _prevRx = rx;
            _prevTx = tx;
            _prevNet = DateTime.UtcNow;
        }
        catch { }

        snap.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);

        // Enumerating processes allocates a Process object per entry, so keep
        // it off the 1.5s path and refresh the count every 10 seconds.
        if (_processCount == 0 || (DateTime.UtcNow - _processCountAt).TotalSeconds >= 10)
        {
            try
            {
                var procs = Process.GetProcesses();
                _processCount = procs.Length;
                foreach (var p in procs) p.Dispose();
            }
            catch { }

            _processCountAt = DateTime.UtcNow;
        }
        snap.ProcessCount = _processCount;

        lock (_gate)
        {
            _cpu.Enqueue(snap.Cpu);
            if (_cpu.Count > 60) _cpu.Dequeue();
            _ram.Enqueue(snap.RamPercent);
            if (_ram.Count > 60) _ram.Dequeue();
            _gpu.Enqueue(snap.Gpu ?? 0);
            if (_gpu.Count > 60) _gpu.Dequeue();
        }

        return snap;
    }

    void Tick()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;
        try
        {
            var snap = Sample();
            Updated?.Invoke(snap);
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
        ThermalProbe.Shutdown();
    }
}
