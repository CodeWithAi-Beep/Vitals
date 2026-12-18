using System.IO;
using System.Text;

namespace Vitals.Core;

/// <summary>
/// Builds a local, privacy-safe support report. It is intentionally plain text:
/// easy to read, easy to paste into a message and easy to inspect before sharing.
/// </summary>
public static class SupportReport
{
    public static string Save(DiagnoseResult result, EventLogReport events = null)
    {
        var text = Build(result, events);
        var dir = Path.Combine(StateStore.Root, "reports");
        Directory.CreateDirectory(dir);

        var path = Path.Combine(dir, $"Vitals-report-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
        File.WriteAllText(path, text, Encoding.UTF8);
        return path;
    }

    public static string Build(DiagnoseResult result, EventLogReport events = null)
    {
        var sb = new StringBuilder();
        var info = result?.Info ?? Tweaks.GetSystemInfo();
        var history = HistoryStore.Recent(30);
        var undo = UndoCenter.Build();

        void Line(string text = "") => sb.AppendLine(text);

        Line("VITALS SUPPORT REPORT");
        Line("=====================");
        Line($"Generated: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        Line($"Vitals:    {typeof(App).Assembly.GetName().Version}");
        Line("Created locally by Vitals. Nothing in this report was uploaded.");
        Line();

        Line("SYSTEM");
        Line($"Computer:  {info.MachineName}");
        Line($"Windows:   {info.OsName} {info.Version}".TrimEnd());
        Line($"CPU:       {info.CpuName}");
        Line($"Memory:    {Fmt.Bytes(info.RamTotal)}");
        Line($"Session:   {Fmt.Uptime(TimeSpan.FromMilliseconds(Environment.TickCount64))} uptime");
        Line($"Access:    {(Admin.IsElevated ? "Elevated" : "Limited")}");
        Line();

        if (result != null)
        {
            Line("CURRENT SNAPSHOT");
            Line($"CPU:       {result.Cpu:0}%");
            Line($"Memory:    {Fmt.Bytes(result.RamUsed)} / {Fmt.Bytes(result.RamTotal)} ({result.RamPercent:0}%)");
            Line($"Disk free: {Fmt.Bytes(result.DiskFree)} / {Fmt.Bytes(result.DiskTotal)} ({result.DiskUsedPercent:0}% used)");
            if (result.DiskBusy.HasValue || result.DiskQueue.HasValue)
                Line($"Storage:   {(result.DiskBusy.HasValue ? result.DiskBusy.Value.ToString("0") + "% active" : "activity unknown")}" +
                     (result.DiskQueue.HasValue ? $" · queue {result.DiskQueue.Value:0.0}" : ""));
            Line($"Thermals:  CPU {(result.CpuTemp.HasValue ? result.CpuTemp.Value.ToString("0") + " C" : "unavailable")}" +
                 $", GPU {(result.GpuTemp.HasValue ? result.GpuTemp.Value.ToString("0") + " C" : "unavailable")}");
            Line($"Processes: {result.ProcessCount}");
            Line($"Startup:   {result.StartupEnabled} enabled of {result.StartupTotal}");
            Line($"Network:   {(result.Network?.Ok == true ? $"{result.Network.Avg} ms average, {result.Network.Jitter} ms jitter" : "no reply")}");
            Line();

            if (result.Checks.Count > 0)
            {
                Line("SYSTEM PULSE");
                Line($"Score:     {result.Score}/100 - {result.Grade}");
                foreach (var check in result.Checks)
                    Line($"  [{check.Badge,-9}] {check.Name}: {check.Detail}");
                Line();
            }

            Line("WHAT VITALS FOUND");
            if (result.Findings.Count == 0)
            {
                Line("No actionable bottleneck was found.");
            }
            else
            {
                foreach (var finding in result.Findings)
                {
                    Line($"[{finding.Badge}] {finding.Title}");
                    Line($"  {finding.Detail}");
                    if (!string.IsNullOrWhiteSpace(finding.Help)) Line($"  What helps: {finding.Help}");
                    if (!string.IsNullOrWhiteSpace(finding.Dont)) Line($"  Avoid: {finding.Dont}");
                    if (!string.IsNullOrWhiteSpace(finding.Confidence)) Line($"  Evidence: {finding.Confidence}");
                    Line();
                }
            }

            if (result.Healthy.Count > 0)
            {
                Line("LOOKING HEALTHY");
                foreach (var finding in result.Healthy)
                    Line($"- {finding.Title}: {finding.Detail}");
                Line();
            }

            if (result.TopCpu.Count > 0)
            {
                Line("TOP CPU");
                foreach (var row in result.TopCpu.Take(6))
                    Line($"  {row.DisplayName,-28} CPU {row.CpuText,6}   RAM {row.MemoryText}");
                Line();
            }

            if (result.TopMemory.Count > 0)
            {
                Line("TOP MEMORY");
                foreach (var row in result.TopMemory.Take(6))
                    Line($"  {row.DisplayName,-28} RAM {row.MemoryText}");
                Line();
            }

            if (result.Posture.Count > 0)
            {
                Line("PROTECTION CHECK (READ-ONLY)");
                foreach (var check in result.Posture)
                    Line($"  [{check.Badge,-7}] {check.Title} - {check.Detail}");
                Line();
            }
        }

        events ??= result?.Events ?? EventLogProbe.Read(14);
        if (events.Findings.Count > 0)
        {
            Line("RELIABILITY (LAST 14 DAYS)");
            foreach (var finding in events.Findings.Take(10))
                Line($"  [{finding.Badge}] {finding.Title} - {finding.Detail} - last {finding.Last:yyyy-MM-dd HH:mm}");
            Line();
        }

        if (events.Boots.Count > 0)
        {
            Line("BOOT SESSIONS");
            foreach (var boot in events.Boots.Take(8))
                Line($"  {boot.TimeText} - {(boot.HasDuration ? boot.DurationText : "duration not recorded")}");
            Line();
        }

        if (events.Updates.Count > 0)
        {
            Line("RECENT UPDATES");
            foreach (var update in events.Updates.Take(6))
                Line($"  {(update.Success ? "OK" : "FAILED")} {update.At:yyyy-MM-dd} - {update.Title}");
            Line();
        }

        if (history.Count > 0)
        {
            Line("RECENT CHANGES (LAST 30 DAYS)");
            foreach (var item in history.Take(20))
                Line($"  {item.At:yyyy-MM-dd HH:mm}  {item.KindText,-10} {item.Title}" +
                     (string.IsNullOrWhiteSpace(item.Detail) ? "" : $" - {item.Detail}"));
            Line();
        }

        if (undo.Count > 0)
        {
            Line("TRACKED CHANGES THAT CAN BE UNDONE");
            foreach (var entry in undo)
                Line($"  [{entry.Kind}] {entry.Title} - {entry.Detail}");
            Line();
        }

        Line("SETTINGS");
        Line($"Theme: {ThemeManager.Current.Id} ({ThemeManager.Mode})");
        Line($"Tray:  {StateStore.State.TrayEnabled}");
        Line($"Start with Windows: {Tweaks.IsStartWithWindows()}");
        Line();

        Line("NOTES");
        Line("This report is a snapshot, not a diagnosis by a technician.");
        Line("If you share it, skim it first: it includes app names and local paths.");
        return sb.ToString();
    }
}
