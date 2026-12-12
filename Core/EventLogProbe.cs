using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Vitals.Core;

public sealed class ReliabilityFinding
{
    public string Kind { get; set; }
    public string App { get; set; }
    public string Provider { get; set; }
    public int EventId { get; set; }
    public int Count { get; set; }
    public DateTime Last { get; set; }
    public string Detail { get; set; }
    public string Severity { get; set; }
    public string Source { get; set; }

    public string Title => Kind switch
    {
        "bugcheck" => Count == 1 ? "Windows blue-screened" : $"Windows blue-screened {Count} times",
        "shutdown" => Count == 1 ? "Windows shut down unexpectedly" : $"Windows shut down unexpectedly {Count} times",
        "hang" => Count == 1 ? $"{App} stopped responding" : $"{App} stopped responding {Count} times",
        "dotnet" => Count == 1 ? $"{App} hit a .NET error" : $"{App} hit .NET errors {Count} times",
        "service" => Count == 1 ? $"{App} failed" : $"{App} reported {Count} errors",
        _ => Count == 1 ? $"{App} crashed" : $"{App} crashed {Count} times"
    };

    public string SubText => $"{Last:ddd d MMM, h:mm tt} · {Detail}";
    public string CountText => Count > 1 ? Count.ToString() : "";
    public string Badge => Severity == "high" ? "ATTENTION" : Severity == "medium" ? "REVIEW" : "NOTE";
    public string Glyph => Kind switch
    {
        "bugcheck" => "\uE7BA",
        "shutdown" => "\uE7BA",
        "hang" => "\uE769",
        "dotnet" => "\uE943",
        "service" => "\uE9F5",
        _ => "\uE7BA"
    };
}

public sealed class BootSession
{
    public DateTime At { get; set; }
    public double? Seconds { get; set; }
    public string Source { get; set; }

    public string TimeText => At.ToString("ddd d MMM, h:mm tt");
    public string DurationText => Seconds.HasValue
        ? Seconds.Value >= 60
            ? $"{(int)Seconds.Value / 60}m {Seconds.Value % 60:00}s"
            : $"{Seconds.Value:0.0}s"
        : "—";
    public bool HasDuration => Seconds.HasValue;
}

public sealed class UpdateEvent
{
    public DateTime At { get; set; }
    public string Title { get; set; }
    public bool Success { get; set; }
    public string Detail { get; set; }
}

public sealed class EventLogReport
{
    public List<ReliabilityFinding> Findings { get; set; } = new();
    public List<BootSession> Boots { get; set; } = new();
    public List<UpdateEvent> Updates { get; set; } = new();
    public bool BootTimingAvailable { get; set; }
    public DateTime? LastBoot { get; set; }
    public string Note { get; set; }
}

/// <summary>
/// Reads Windows' own event logs without drivers or packages. All queries are
/// bounded by time and count, and every failure is treated as "unknown" rather
/// than as a problem.
/// </summary>
public static class EventLogProbe
{
    static readonly Regex AppRx = new(
        @"(?:Faulting application name|Application|App):\s*([^,\r\n]+?\.exe)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static EventLogReport Read(int days = 14)
    {
        var report = new EventLogReport();
        long ms = Math.Max(1, days) * 24L * 60 * 60 * 1000;

        try
        {
            var groups = new Dictionary<string, ReliabilityFinding>(StringComparer.OrdinalIgnoreCase);

            ReadEvents("Application", ReliabilityQuery(ms), 300, rec =>
            {
                int id = rec.Id;
                if (id != 1000 && id != 1002 && id != 1026) return;

                var data = Data(rec);
                string app = First(data, "AppName", "FaultingApplicationName", "Application");
                if (string.IsNullOrWhiteSpace(app))
                {
                    var message = SafeMessage(rec);
                    var match = AppRx.Match(message ?? "");
                    if (match.Success) app = match.Groups[1].Value;
                }

                app = CleanApp(app) ?? CleanApp(rec.ProviderName) ?? "An application";
                string kind = id == 1002 ? "hang" : id == 1026 ? "dotnet" : "crash";
                string key = kind + "|" + app.ToLowerInvariant();

                string detail = kind switch
                {
                    "hang" => "Stopped responding",
                    "dotnet" => First(data, "ExceptionType", "ExceptionMessage") ?? "A managed exception was not handled",
                    _ => BuildCrashDetail(data)
                };

                Add(groups, key, kind, app, rec.ProviderName, id, rec.TimeCreated ?? DateTime.Now, detail,
                    kind == "hang" ? "medium" : "medium");
            });

            ReadEvents("System", ReliabilityQuery(ms), 300, rec =>
            {
                int id = rec.Id;
                var data = Data(rec);
                string provider = rec.ProviderName ?? "Windows";

                if (id == 41 || id == 6008 || id == 1001)
                {
                    string kind = id == 1001 ? "bugcheck" : "shutdown";
                    string label = id == 1001 ? "Windows BugCheck" : "Unexpected shutdown";
                    string detail = id == 1001
                        ? First(data, "BugcheckCode", "param1") ?? "A blue-screen event was recorded"
                        : id == 41
                            ? "The previous shutdown was not clean"
                            : "Windows did not shut down cleanly";

                    Add(groups, kind + "|" + id, kind, label, provider, id, rec.TimeCreated ?? DateTime.Now, detail, "high");
                    return;
                }

                if (id == 7000 || id == 7009 || id == 7023 || id == 7034)
                {
                    string service = First(data, "ServiceName", "param1", "param2");
                    service = CleanService(service) ?? provider;
                    string detail = id switch
                    {
                        7000 => "A service failed to start",
                        7009 => "A service timed out while starting",
                        7023 => "A service terminated with an error",
                        _ => "A service terminated unexpectedly"
                    };
                    Add(groups, "service|" + service.ToLowerInvariant(), "service", service,
                        provider, id, rec.TimeCreated ?? DateTime.Now, detail, "medium");
                }
            });

            report.Findings = groups.Values
                .Where(f => f.Count > 0)
                .OrderBy(f => f.Severity == "high" ? 0 : f.Severity == "medium" ? 1 : 2)
                .ThenByDescending(f => f.Count)
                .ThenByDescending(f => f.Last)
                .Take(14)
                .ToList();

            report.Boots = ReadBoots(30);
            report.BootTimingAvailable = report.Boots.Any(b => b.HasDuration);
            report.LastBoot = report.Boots.Count > 0 ? report.Boots[0].At : null;
            report.Updates = ReadUpdates(30);
        }
        catch (Exception ex)
        {
            report.Note = "Windows event history is unavailable: " + ex.Message;
        }

        return report;
    }

    static string ReliabilityQuery(long ms) =>
        $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {ms}]]]";

    static void ReadEvents(string log, string query, int max, Action<EventRecord> handle)
    {
        try
        {
            using var reader = new EventLogReader(new EventLogQuery(log, PathType.LogName, query));
            for (int i = 0; i < max; i++)
            {
                EventRecord rec = null;
                try
                {
                    rec = reader.ReadEvent();
                    if (rec == null) break;
                    handle(rec);
                }
                catch { }
                finally { rec?.Dispose(); }
            }
        }
        catch { }
    }

    static List<BootSession> ReadBoots(int days)
    {
        var sessions = new List<BootSession>();
        long ms = Math.Max(1, days) * 24L * 60 * 60 * 1000;

        var perf = new List<(DateTime At, double Seconds)>();
        ReadEvents("Microsoft-Windows-Diagnostics-Performance/Operational",
            $"*[System[(EventID=100) and TimeCreated[timediff(@SystemTime) <= {ms}]]]", 80, rec =>
            {
                var data = Data(rec);
                double? seconds = BootSeconds(data);
                if (seconds.HasValue) perf.Add((rec.TimeCreated ?? DateTime.Now, seconds.Value));
            });

        ReadEvents("Microsoft-Windows-Kernel-Boot/Operational",
            $"*[System[(EventID=27) and TimeCreated[timediff(@SystemTime) <= {ms}]]]", 80, rec =>
            {
                var data = Data(rec);
                double? seconds = BootSeconds(data);
                if (seconds.HasValue) perf.Add((rec.TimeCreated ?? DateTime.Now, seconds.Value));
            });

        var boots = new List<DateTime>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName,
                $"*[System[(EventID=6005 or EventID=6009) and TimeCreated[timediff(@SystemTime) <= {ms}]]]"));
            for (int i = 0; i < 120; i++)
            {
                using var rec = reader.ReadEvent();
                if (rec == null) break;
                boots.Add(rec.TimeCreated ?? DateTime.Now);
            }
        }
        catch { }

        // Some PCs keep Fast Startup enabled or clear the System log. The
        // current session is still a fact we can state honestly.
        if (boots.Count == 0 && perf.Count == 0)
        {
            sessions.Add(new BootSession
            {
                At = DateTime.Now - TimeSpan.FromMilliseconds(Environment.TickCount64),
                Seconds = null,
                Source = "Current session"
            });
        }

        foreach (var at in boots)
        {
            var match = perf
                .Where(p => Math.Abs((p.At - at).TotalMinutes) <= 20)
                .OrderBy(p => Math.Abs((p.At - at).TotalSeconds))
                .FirstOrDefault();

            sessions.Add(new BootSession
            {
                At = at,
                Seconds = match.Seconds > 0 ? match.Seconds : null,
                Source = match.Seconds > 0 ? "Windows boot timing" : "Boot event"
            });
        }

        foreach (var item in perf)
        {
            if (sessions.Any(s => Math.Abs((s.At - item.At).TotalMinutes) <= 20)) continue;
            sessions.Add(new BootSession { At = item.At, Seconds = item.Seconds, Source = "Windows boot timing" });
        }

        return sessions
            .GroupBy(s => new DateTime(s.At.Year, s.At.Month, s.At.Day, s.At.Hour, s.At.Minute, 0))
            .Select(g => g.OrderByDescending(s => s.Seconds.HasValue).First())
            .OrderByDescending(s => s.At)
            .Take(20)
            .ToList();
    }

    static double? BootSeconds(Dictionary<string, string> data)
    {
        foreach (var name in new[] { "BootTime", "BootDuration", "MainPathBootTime", "BootPostBootTime" })
        {
            if (!data.TryGetValue(name, out var raw)) continue;
            if (!double.TryParse(raw, out var value) || value <= 0) continue;

            double seconds = value > 1000 ? value / 1000.0 : value;
            if (seconds >= 3 && seconds <= 1800) return seconds;
        }

        return null;
    }

    static List<UpdateEvent> ReadUpdates(int days)
    {
        var list = new List<UpdateEvent>();
        long ms = Math.Max(1, days) * 24L * 60 * 60 * 1000;

        ReadEvents("Microsoft-Windows-WindowsUpdateClient/Operational",
            $"*[System[(EventID=19 or EventID=20) and TimeCreated[timediff(@SystemTime) <= {ms}]]]", 40, rec =>
            {
                var data = Data(rec);
                string title = First(data, "updateTitle", "Title", "updateName");
                if (string.IsNullOrWhiteSpace(title))
                {
                    const string prefix = "Installation ";
                    var message = SafeMessage(rec);
                    var at = message?.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) ?? -1;
                    title = at >= 0 ? message.Substring(at).Trim() : "Windows update";
                }

                list.Add(new UpdateEvent
                {
                    At = rec.TimeCreated ?? DateTime.Now,
                    Title = title,
                    Success = rec.Id == 19,
                    Detail = rec.Id == 19 ? "Installed successfully" : "Installation failed"
                });
            });

        return list
            .GroupBy(u => u.Title)
            .Select(g => g.OrderByDescending(u => u.At).First())
            .OrderByDescending(u => u.At)
            .Take(10)
            .ToList();
    }

    static void Add(Dictionary<string, ReliabilityFinding> groups, string key, string kind,
        string app, string provider, int id, DateTime at, string detail, string severity)
    {
        if (!groups.TryGetValue(key, out var finding))
        {
            finding = new ReliabilityFinding
            {
                Kind = kind,
                App = app,
                Provider = provider,
                EventId = id,
                Count = 0,
                Last = at,
                Detail = detail,
                Severity = severity,
                Source = $"Event log · {provider} ({id})"
            };
            groups[key] = finding;
        }

        finding.Count++;
        if (at > finding.Last)
        {
            finding.Last = at;
            finding.Detail = detail;
        }

        // Repeated crashes are more than noise.
        if (finding.Count >= 3 && finding.Severity != "high")
            finding.Severity = "medium";
    }

    static Dictionary<string, string> Data(EventRecord rec)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var doc = XDocument.Parse(rec.ToXml());
            foreach (var data in doc.Descendants().Where(e => e.Name.LocalName == "Data"))
            {
                var name = (string)data.Attribute("Name");
                if (string.IsNullOrWhiteSpace(name) || map.ContainsKey(name)) continue;
                map[name] = data.Value;
            }
        }
        catch { }
        return map;
    }

    static string First(Dictionary<string, string> data, params string[] names)
    {
        foreach (var name in names)
        {
            if (data.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value))
                return value.Trim();
        }
        return null;
    }

    static string SafeMessage(EventRecord rec)
    {
        try { return rec.FormatDescription(); }
        catch { return null; }
    }

    static string CleanApp(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim().Trim('"');
        try { value = Path.GetFileName(value); } catch { }
        if (value.Length > 60) value = value.Substring(0, 57) + "…";
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    static string CleanService(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        if (value.Length > 60) value = value.Substring(0, 57) + "…";
        return value;
    }

    static string BuildCrashDetail(Dictionary<string, string> data)
    {
        string module = First(data, "ModName", "FaultingModuleName");
        string code = First(data, "ExceptionCode", "ExceptionCodeValue");
        if (!string.IsNullOrWhiteSpace(module) && !string.IsNullOrWhiteSpace(code))
            return $"Faulting module {module} · {code}";
        if (!string.IsNullOrWhiteSpace(module)) return $"Faulting module {module}";
        if (!string.IsNullOrWhiteSpace(code)) return $"Exception {code}";
        return "Windows recorded an application crash";
    }
}
