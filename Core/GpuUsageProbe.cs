using System.Diagnostics;

namespace Vitals.Core;

public sealed class GpuAppRow : ObservableObject
{
    public string Name { get; set; }
    public double Gpu { get; set; }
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
    public string GpuText => Gpu >= 0.1 ? $"{Gpu:0.#}%" : Gpu >= 0.01 ? "<0.1%" : "0%";
    public string MemoryText => Fmt.Bytes(Memory);
    public string SubText => Self
        ? "Vitals itself - never calmed or closed from here"
        : Protected ? Note ?? "System process" : Note ?? "Running app";
    public string ActionText => Self ? "Vitals" : Protected ? "System" : IsCalmed ? "Restore" : "Calm";
    public string StateText => IsCalmed ? "Calmed - low priority, eco mode" : SubText;
    public bool CanCalm => !Protected && !Self && Count > 0;
}

public sealed class GpuSample
{
    public List<GpuAppRow> Rows { get; set; } = new();
    public double? TotalGpu { get; set; }
    public bool Available { get; set; }
    public int ProcessCount { get; set; }
    public VramReading Vram { get; set; }
}

/// <summary>
/// Per-app GPU read for the GPU usage page. The shared GpuProbe supplies the
/// 3D engine percentage Windows reports per process ID; this probe joins those
/// IDs with process names and working memory, then groups them by app so
/// multi-process apps (browsers, chat, Electron) read as one row. Card-wide
/// VRAM in use comes from VramProbe. When Windows does not expose the GPU
/// counters, Available is false and the page says so calmly.
/// </summary>
public static class GpuUsageProbe
{
    public static GpuSample Sample(int limit = 32, ISet<string> calmedNames = null)
    {
        var reading = GpuProbe.Read();
        var sample = new GpuSample
        {
            Available = reading?.Total.HasValue == true,
            TotalGpu = reading?.Total
        };
        if (reading == null) return sample;

        try { sample.Vram = VramProbe.Read(); } catch { }

        int activeProcesses = 0;
        var rows = new Dictionary<string, GpuAppRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var entry in reading.Pid3D)
        {
            int pid = entry.Key;
            double gpu = entry.Value;
            if (pid <= 0 || double.IsNaN(gpu) || gpu <= 0) continue;

            string name;
            long memory = 0;
            int session = -1;
            try
            {
                using var process = Process.GetProcessById(pid);
                name = process.ProcessName;
                if (string.IsNullOrWhiteSpace(name)) continue;
                try { memory = process.WorkingSet64; } catch { }
                try { session = process.SessionId; } catch { }
            }
            catch { continue; } // the process exited after the counters were read

            activeProcesses++;
            bool self = name.Equals("vitals", StringComparison.OrdinalIgnoreCase);

            if (!rows.TryGetValue(name, out var row))
            {
                row = new GpuAppRow
                {
                    Name = name,
                    Self = self,
                    Protected = !self && (ProcessScanner.IsProtectedName(name) || session == 0)
                };
                rows[name] = row;
            }

            if (!self && (session == 0 || ProcessScanner.IsProtectedName(name)))
                row.Protected = true;

            row.Count++;
            row.Gpu += gpu;
            row.Memory += Math.Max(0, memory);
            row.Pids.Add(pid);
        }

        foreach (var row in rows.Values)
        {
            row.Gpu = Math.Clamp(row.Gpu, 0, 100);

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
                // Unknown apps keep the same calm neutral tag as the CPU page.
                row.Verdict = Verdict.Caution;
                row.Note = row.Gpu >= 15
                    ? "Heavy GPU use right now - calm it or close it if you're done"
                    : "Using the graphics card right now";
                row.Style = new VerdictStyle("APP", Theme.Keep, Theme.KeepBg);
            }

            row.IsCalmed = !row.Protected && !row.Self && calmedNames != null && calmedNames.Contains(row.Name);
        }

        var list = rows.Values
            .OrderByDescending(r => r.Gpu)
            .ThenByDescending(r => r.Memory)
            .Take(limit)
            .ToList();

        // Bars are relative to the busiest app, with a 10% floor so a quiet
        // system does not magnify a fraction of a percent into a full bar.
        double max = Math.Max(10.0, list.Count > 0 ? list[0].Gpu : 0);
        foreach (var row in list)
            row.BarPercent = Math.Clamp(100.0 * row.Gpu / max, 0, 100);

        sample.Rows = list;
        sample.ProcessCount = activeProcesses;
        return sample;
    }
}
