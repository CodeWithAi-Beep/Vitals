using System.Diagnostics;

namespace Vitals.Core;

public sealed class CpuAppRow : ObservableObject
{
    public string Name { get; set; }
    public double Cpu { get; set; }
    public double BarPercent { get; set; }
    public long Memory { get; set; }
    public int Count { get; set; }
    public bool Protected { get; set; }
    public bool Self { get; set; }
    public Verdict Verdict { get; set; }
    public string Note { get; set; }
    public VerdictStyle Style { get; set; }
    public List<int> Pids { get; } = new();

    bool _isCalmed;
    public bool IsCalmed
    {
        get => _isCalmed;
        set
        {
            if (Set(ref _isCalmed, value))
            {
                Raise(nameof(ActionText));
                Raise(nameof(StateText));
            }
        }
    }

    bool _selected;
    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string DisplayName => Count > 1 ? $"{Name} x{Count}" : Name;
    public string CpuText => Cpu >= 0.1 ? $"{Cpu:0.#}%" : Cpu >= 0.01 ? "<0.1%" : "0%";
    public string MemoryText => Fmt.Bytes(Memory);
    public string SubText => Self
        ? "Vitals itself - never calmed or closed from here"
        : Protected ? Note ?? "System process" : Note ?? "Running app";
    public string ActionText => Self ? "Vitals" : Protected ? "System" : IsCalmed ? "Restore" : "Calm";
    public string StateText => IsCalmed ? "Calmed - low priority, eco mode" : SubText;
    public bool CanCalm => !Protected && !Self && Count > 0;
}

public sealed class CpuSample
{
    public List<CpuAppRow> Rows { get; set; } = new();
    public double TotalCpu { get; set; }
    public int ProcessCount { get; set; }
}

/// <summary>
/// Two-sample per-app CPU read for the CPU usage page. Processes are grouped
/// by name so multi-process apps (browsers, chat, Electron) read as one row.
/// CPU is the share of total processor capacity, so 100% means every core busy.
/// </summary>
public static class CpuUsageProbe
{
    public static CpuSample Sample(int milliseconds = 900, int limit = 32,
        ISet<string> calmedNames = null)
    {
        var first = Read();
        Thread.Sleep(Math.Clamp(milliseconds, 500, 3000));
        var second = Read();

        int cores = Math.Max(1, Environment.ProcessorCount);
        double seconds = Math.Max(0.2, (second.At - first.At).TotalSeconds);
        var rows = new Dictionary<string, CpuAppRow>(StringComparer.OrdinalIgnoreCase);
        double total = 0;

        foreach (var now in second.Items.Values)
        {
            double cpu = 0;
            if (first.Items.TryGetValue(now.Pid, out var before))
            {
                cpu = Math.Clamp(
                    (now.Cpu - before.Cpu).TotalMilliseconds / (seconds * 1000.0 * cores) * 100.0,
                    0, 100);
            }

            total += cpu;

            bool self = now.Name.Equals("vitals", StringComparison.OrdinalIgnoreCase);

            if (!rows.TryGetValue(now.Name, out var row))
            {
                row = new CpuAppRow
                {
                    Name = now.Name,
                    Self = self,
                    Protected = !self && (ProcessScanner.IsProtectedName(now.Name) || now.Session == 0)
                };
                rows[now.Name] = row;
            }

            if (!self && (now.Session == 0 || ProcessScanner.IsProtectedName(now.Name)))
                row.Protected = true;

            row.Count++;
            row.Cpu += cpu;
            row.Memory += now.Memory;
            row.Pids.Add(now.Pid);
        }

        foreach (var row in rows.Values)
        {
            row.Cpu = Math.Clamp(row.Cpu, 0, 100);

            if (row.Self)
            {
                row.Verdict = Verdict.Keep;
                row.Style = Theme.Style(Verdict.Keep);
            }
            else if (row.Protected)
            {
                row.Verdict = Verdict.Keep;
                row.Note = "Core Windows process - leave running";
                row.Style = Theme.Style(Verdict.Keep);
            }
            else if (ProcessScanner.TryKnown(row.Name, out var verdict, out var note))
            {
                row.Verdict = verdict;
                row.Note = note;
                row.Style = Theme.Style(verdict);
            }
            else
            {
                // Unknown apps get a calm neutral tag rather than an amber
                // warning; nothing is wrong with an app simply running.
                row.Verdict = Verdict.Caution;
                row.Note = row.Cpu >= 15
                    ? "Heavy CPU use right now - calm it or close it if you're done"
                    : "Running app - calm it if the PC feels slow";
                row.Style = new VerdictStyle("APP", Theme.Keep, Theme.KeepBg);
            }

            row.IsCalmed = !row.Protected && !row.Self && calmedNames != null && calmedNames.Contains(row.Name);
        }

        var list = rows.Values
            .OrderByDescending(r => r.Cpu)
            .ThenByDescending(r => r.Memory)
            .Take(limit)
            .ToList();

        // Bars are relative to the busiest app, with a 10% floor so a quiet
        // system does not magnify 0.5% of noise into a full-width bar.
        double max = Math.Max(10.0, list.Count > 0 ? list[0].Cpu : 0);
        foreach (var row in list)
            row.BarPercent = Math.Clamp(100.0 * row.Cpu / max, 0, 100);

        return new CpuSample
        {
            Rows = list,
            TotalCpu = Math.Clamp(total, 0, 100),
            ProcessCount = second.Items.Count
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
                if (string.IsNullOrWhiteSpace(name) ||
                    name.Equals("Idle", StringComparison.OrdinalIgnoreCase))
                    continue;

                TimeSpan cpu;
                long memory;
                try
                {
                    cpu = process.TotalProcessorTime;
                    memory = process.WorkingSet64;
                }
                catch { continue; }

                int session = -1;
                try { session = process.SessionId; } catch { }

                reading.Items[pid] = new Item
                {
                    Pid = pid,
                    Name = name,
                    Cpu = cpu,
                    Memory = memory,
                    Session = session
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
        public int Session { get; set; }
    }
}
