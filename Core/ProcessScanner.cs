using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace Vitals.Core;

public sealed class ProcessDetailRow
{
    public int Pid { get; set; }
    public long Memory { get; set; }
    public DateTime? Started { get; set; }

    public string PidText => $"PID {Pid}";
    public string MemoryText => Fmt.Bytes(Memory);
    public string StartText => Started.HasValue ? Started.Value.ToString("h:mm tt") : "—";
}

public sealed class GroupDetail
{
    public string Name { get; set; }
    public string Note { get; set; }
    public long Memory { get; set; }
    public int Count { get; set; }
    public bool Protected { get; set; }
    public string FilePath { get; set; }
    public string Company { get; set; }
    public string Product { get; set; }
    public string Version { get; set; }
    public string WindowTitle { get; set; }
    public VerdictStyle Style { get; set; }
    public List<ProcessDetailRow> Processes { get; set; } = new();

    public string MemoryText => Fmt.Bytes(Memory);
    public string CountText => Count == 1 ? "1 process" : $"{Count} processes";
    public string ActionText => Protected ? "System process" : "End app";
    public bool CanEnd => !Protected;
    public string FromText => string.IsNullOrWhiteSpace(FilePath)
        ? "Path unavailable in limited mode"
        : FilePath;
    public string MetaText
    {
        get
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(Company)) parts.Add(Company);
            if (!string.IsNullOrWhiteSpace(Product) && !string.Equals(Product, Company, StringComparison.OrdinalIgnoreCase))
                parts.Add(Product);
            if (!string.IsNullOrWhiteSpace(Version)) parts.Add("v" + Version);
            return parts.Count > 0 ? string.Join(" · ", parts) : "Publisher information unavailable";
        }
    }
}

public sealed class ProcessGroup : ObservableObject
{
    public string Name { get; set; }
    public string DisplayName { get; set; }
    public string Note { get; set; }
    public int Count { get; set; }
    public long Memory { get; set; }
    public double BarPercent { get; set; }
    public Verdict Verdict { get; set; }
    public VerdictStyle Style { get; set; }
    public bool Protected { get; set; }
    public List<int> Pids { get; } = new();

    bool _selected;
    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string MemoryText => Fmt.Bytes(Memory);
    public string CountText => Count > 1 ? $"x{Count}" : "";
    public Visibility CountVisibility => Count > 1 ? Visibility.Visible : Visibility.Collapsed;
    public string SubText => Note ?? "Background process";
    public string ActionText => Protected ? "System" : "End";
    public bool CanEnd => !Protected;
}

public static class ProcessScanner
{
    static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression", "secure system",
        "csrss", "wininit", "winlogon", "services", "lsass", "smss", "dwm",
        "svchost", "fontdrvhost", "ctfmon", "sihost", "runtimebroker",
        "startmenuexperiencehost", "shellexperiencehost", "textinputhost",
        "searchhost", "searchapp", "explorer", "msmpeng", "nissrv",
        "securityhealthservice", "securityhealthsystray", "spoolsv",
        "audiodg", "conhost", "wudfhost", "taskhostw", "dllhost",
        "applicationframehost", "lockapp", "logonui", "lsaiso"
    };

    static readonly HashSet<string> Pseudo = new(StringComparer.OrdinalIgnoreCase)
    {
        "system", "idle", "registry", "memory compression", "secure system"
    };

    static readonly Dictionary<string, (Verdict verdict, string note)> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Windows extras that are safe to close
            ["widgetservice"] = (Verdict.Safe, "Windows Widgets - safe to close"),
            ["widgets"] = (Verdict.Safe, "Windows Widgets - safe to close"),
            ["msedgewebview2"] = (Verdict.Safe, "Widgets / embedded web view - closes with the widget"),
            ["yourphone"] = (Verdict.Safe, "Phone Link companion - safe to close"),
            ["phoneexperiencehost"] = (Verdict.Safe, "Phone Link companion - safe to close"),
            ["gamebar"] = (Verdict.Safe, "Xbox Game Bar overlay - safe to close"),
            ["gamebarftserver"] = (Verdict.Safe, "Xbox Game Bar helper - safe to close"),
            ["gameinputsvc"] = (Verdict.Safe, "Game input helper - usually safe to close"),
            ["copilot"] = (Verdict.Safe, "Windows Copilot - safe to close"),
            ["msteams"] = (Verdict.Safe, "Microsoft Teams - closing frees memory"),
            ["teams"] = (Verdict.Safe, "Microsoft Teams - closing frees memory"),
            ["onedrive"] = (Verdict.Caution, "OneDrive sync - close only if syncing is idle"),
            ["dropbox"] = (Verdict.Caution, "Dropbox sync - close only if syncing is idle"),
            ["adobe creative cloud"] = (Verdict.Safe, "Adobe Creative Cloud helper - safe to close"),
            ["ccxprocess"] = (Verdict.Safe, "Adobe Creative Cloud helper - safe to close"),
            ["acrobat"] = (Verdict.Safe, "Adobe Acrobat background helper"),
            ["creative cloud helper"] = (Verdict.Safe, "Adobe helper process"),

            // Browsers / chat / media (user apps)
            ["chrome"] = (Verdict.Caution, "Browser - closing frees a lot but closes your tabs"),
            ["msedge"] = (Verdict.Caution, "Browser - closing frees a lot but closes your tabs"),
            ["firefox"] = (Verdict.Caution, "Browser - closing frees a lot but closes your tabs"),
            ["brave"] = (Verdict.Caution, "Browser - closing frees a lot but closes your tabs"),
            ["opera"] = (Verdict.Caution, "Browser - closing frees a lot but closes your tabs"),
            ["discord"] = (Verdict.Caution, "Chat app - close if you don't need it now"),
            ["slack"] = (Verdict.Caution, "Chat app - close if you don't need it now"),
            ["spotify"] = (Verdict.Caution, "Music app - close if you're not listening"),
            ["steam"] = (Verdict.Caution, "Game launcher - close when you're done playing"),
            ["steamwebhelper"] = (Verdict.Caution, "Steam helper - frees memory when Steam is idle"),
            ["epicgameslauncher"] = (Verdict.Caution, "Game launcher - close when you're done"),
            ["riotclientservices"] = (Verdict.Caution, "Riot launcher - close when you're done"),
            ["obs64"] = (Verdict.Caution, "Recording software - uses memory while running"),
            ["nvidia share"] = (Verdict.Caution, "NVIDIA overlay - safe to close if unused"),
            ["nvcontainer"] = (Verdict.Keep, "NVIDIA driver component - keep running"),
            ["razer synapse"] = (Verdict.Caution, "Peripheral software - close if unused"),
            ["predatorsense"] = (Verdict.Caution, "Fan / performance control - keep for cooling"),
            ["predatorsenseagent"] = (Verdict.Caution, "Fan / performance control - keep for cooling"),
            ["nahimic"] = (Verdict.Caution, "Audio effects - close only if you don't use it"),
            ["searchindexer"] = (Verdict.Caution, "Windows Search indexer - heavy, pauses by itself"),
            ["searchui"] = (Verdict.Keep, "Start menu search - keep running"),
        };

    /// <summary>True for Windows processes that should never be ended or calmed.</summary>
    public static bool IsProtectedName(string name) =>
        !string.IsNullOrWhiteSpace(name) && Protected.Contains(name);

    /// <summary>Looks up the short description for a well-known background app.</summary>
    public static bool TryKnown(string name, out Verdict verdict, out string note)
    {
        if (!string.IsNullOrWhiteSpace(name) &&
            Known.TryGetValue(name, out var info) && info.note != null)
        {
            verdict = info.verdict;
            note = info.note;
            return true;
        }

        verdict = default;
        note = null;
        return false;
    }

    public static List<ProcessGroup> Scan(int limit = 80, long minBytes = 12L * 1024 * 1024)
    {
        var groups = new Dictionary<string, ProcessGroup>(StringComparer.OrdinalIgnoreCase);

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                long ws = p.WorkingSet64;
                if (ws < minBytes) continue;

                string name = p.ProcessName;
                if (Pseudo.Contains(name)) continue;
                bool isProtected = Protected.Contains(name);
                int session = -1;
                try { session = p.SessionId; } catch { }
                if (session == 0) isProtected = true;

                if (!groups.TryGetValue(name, out var group))
                {
                    Known.TryGetValue(name, out var info);
                    Verdict verdict;
                    string note;

                    if (isProtected)
                    {
                        verdict = Verdict.Keep;
                        note = "Core Windows process - leave running";
                    }
                    else if (info.verdict != default || info.note != null)
                    {
                        verdict = info.verdict;
                        note = info.note;
                    }
                    else if (ws > 350L * 1024 * 1024)
                    {
                        verdict = Verdict.Caution;
                        note = "Large background app - close it if you're done";
                    }
                    else
                    {
                        verdict = Verdict.Caution;
                        note = "Running app - close only if you don't need it now";
                    }

                    group = new ProcessGroup
                    {
                        Name = name,
                        DisplayName = name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name,
                        Note = note,
                        Verdict = verdict,
                        Style = Theme.Style(verdict),
                        Protected = isProtected
                    };
                    groups[name] = group;
                }

                group.Memory += ws;
                group.Count++;
                group.Pids.Add(p.Id);
            }
            catch { }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }

        var list = groups.Values
            .Where(g => g.Memory >= minBytes)
            .OrderByDescending(g => g.Memory)
            .Take(limit)
            .ToList();

        var max = list.Count > 0 ? list[0].Memory : 1;
        foreach (var g in list)
        {
            if (g.Count > 1) g.DisplayName = $"{g.Name} x{g.Count}";
            g.BarPercent = max > 0 ? 100.0 * g.Memory / max : 0;
        }

        return list;
    }

    const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder text, ref int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Builds the read-only app X-ray: the individual processes behind a
    /// grouped row, the executable path and publisher metadata. Nothing is
    /// changed, and missing access falls back to "unavailable" instead of a
    /// wrong answer.
    /// </summary>
    public static GroupDetail Describe(ProcessGroup group)
    {
        var detail = new GroupDetail
        {
            Name = group.DisplayName,
            Note = group.Note,
            Memory = group.Memory,
            Count = group.Count,
            Protected = group.Protected,
            Style = group.Style
        };

        foreach (int pid in group.Pids.Take(8))
        {
            var row = new ProcessDetailRow { Pid = pid };
            try
            {
                using var p = Process.GetProcessById(pid);
                row.Memory = p.WorkingSet64;
                try { row.Started = p.StartTime; } catch { }

                if (string.IsNullOrWhiteSpace(detail.WindowTitle))
                {
                    try
                    {
                        var title = p.MainWindowTitle;
                        if (!string.IsNullOrWhiteSpace(title)) detail.WindowTitle = title;
                    }
                    catch { }
                }

                string path = ImagePath(pid);
                if (string.IsNullOrWhiteSpace(detail.FilePath) && !string.IsNullOrWhiteSpace(path))
                    detail.FilePath = path;
            }
            catch { }
            detail.Processes.Add(row);
        }

        if (!string.IsNullOrWhiteSpace(detail.FilePath))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(detail.FilePath);
                detail.Company = info.CompanyName;
                detail.Product = info.ProductName;
                detail.Version = info.FileVersion;
            }
            catch { }
        }

        return detail;
    }

    static string ImagePath(int pid)
    {
        IntPtr handle = IntPtr.Zero;
        try
        {
            handle = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (handle == IntPtr.Zero) return null;

            var buffer = new StringBuilder(1024);
            int size = buffer.Capacity;
            if (!QueryFullProcessImageName(handle, 0, buffer, ref size)) return null;
            return buffer.ToString(0, size);
        }
        catch { return null; }
        finally
        {
            if (handle != IntPtr.Zero) CloseHandle(handle);
        }
    }

    public static (int ended, long freed) End(IEnumerable<ProcessGroup> groups)
    {
        int ended = 0;
        long freed = 0;

        foreach (var group in groups)
        {
            if (group.Protected) continue;
            foreach (var pid in group.Pids.ToList())
            {
                try
                {
                    using var p = Process.GetProcessById(pid);
                    if (p.Id == Environment.ProcessId) continue;
                    long before = p.WorkingSet64;
                    p.Kill();
                    if (p.WaitForExit(2000)) freed += Math.Max(0, before);
                    ended++;
                }
                catch { }
            }
        }

        return (ended, freed);
    }
}
