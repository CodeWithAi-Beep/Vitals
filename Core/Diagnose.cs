using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Vitals.Core;

public sealed class DiagnosticFinding : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;

    public string Key { get; set; }
    public string Category { get; set; }
    public string Severity { get; set; } = "info"; // attention / notice / info / good
    public string Title { get; set; }
    public string Detail { get; set; }
    public string Meaning { get; set; }
    public string Help { get; set; }
    public string Dont { get; set; }
    public string Confidence { get; set; }
    public int ActionPage { get; set; }
    public string ActionText { get; set; }

    bool _expanded;
    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (_expanded == value) return;
            _expanded = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsExpanded)));
        }
    }

    public bool HasAction => ActionPage > 0;
    public string Badge => Severity switch
    {
        "attention" => "WORTH A LOOK",
        "notice" => "REVIEW",
        "good" => "HEALTHY",
        _ => "INFO"
    };
    public string Glyph => Category switch
    {
        "memory" => "\uE950",
        "cpu" => "\uE9F5",
        "disk" => "\uE7F4",
        "thermal" => "\uE9CA",
        "startup" => "\uE768",
        "service" => "\uE9F5",
        "reliability" => "\uE7BA",
        "security" => "\uE72E",
        "network" => "\uE774",
        "battery" => "\uE83F",
        "cleanup" => "\uE74D",
        "uptime" => "\uE945",
        _ => "\uE946"
    };
}

/// <summary>
/// One row in the Pulse checklist: a plain-language name, a short measured
/// fact, and a calm state. Nothing here changes a setting.
/// </summary>
public sealed class SystemCheck
{
    public string Key { get; set; }
    public string Name { get; set; }
    public string Detail { get; set; }
    public string State { get; set; } = "good"; // good / review / attention / info
    public string Glyph { get; set; } = "\uE946";
    public int ActionPage { get; set; }
    public string ActionText { get; set; }

    public bool HasAction => ActionPage > 0;
    public bool IsGood => State == "good";
    public string Badge => State switch
    {
        "attention" => "ATTENTION",
        "review" => "CHECK",
        "info" => "INFO",
        _ => "GOOD"
    };
}

public sealed class DiagnoseResult
{
    public DateTime At { get; set; }
    public double ScanSeconds { get; set; }
    public string Headline { get; set; }
    public string Summary { get; set; }
    public string DataNote { get; set; }
    public string Grade { get; set; } = "Checking";
    public string GradeKey { get; set; } = "healthy"; // great / healthy / check / attention
    public string VerdictNote { get; set; }
    public int Score { get; set; } = 100;
    public int ChecksGood { get; set; }
    public int ChecksTotal { get; set; }

    public SystemInfo Info { get; set; }
    public double Cpu { get; set; }
    public long RamUsed { get; set; }
    public long RamTotal { get; set; }
    public double RamPercent { get; set; }
    public long DiskFree { get; set; }
    public long DiskTotal { get; set; }
    public double DiskUsedPercent { get; set; }
    public double? Gpu { get; set; }
    public double? CpuTemp { get; set; }
    public double? GpuTemp { get; set; }
    public double? SystemTemp { get; set; }
    public double? DiskBusy { get; set; }
    public double? DiskQueue { get; set; }
    public double? CpuQueue { get; set; }
    public TimeSpan Uptime { get; set; }
    public int ProcessCount { get; set; }
    public long TempBytes { get; set; }
    public bool Elevated { get; set; }

    public int StartupEnabled { get; set; }
    public int StartupTotal { get; set; }
    public int ServicesRunning { get; set; }
    public int RecommendedServices { get; set; }
    public long ReclaimableServices { get; set; }

    public PingSummary Network { get; set; }
    public List<PostureCheck> Posture { get; set; } = new();
    public EventLogReport Events { get; set; }
    public List<UsageRow> TopCpu { get; set; } = new();
    public List<UsageRow> TopMemory { get; set; } = new();
    public List<UsageRow> TopIo { get; set; } = new();
    public List<DiagnosticFinding> Findings { get; set; } = new();
    public List<DiagnosticFinding> Healthy { get; set; } = new();
    public List<SystemCheck> Checks { get; set; } = new();

    public string CpuText => $"{Cpu:0}%";
    public string RamText => Fmt.Bytes(RamUsed);
    public string RamSub => $"{RamPercent:0}% of {Fmt.Bytes(RamTotal)}";
    public string DiskText => Fmt.Bytes(DiskFree);
    public string DiskSub => $"{DiskUsedPercent:0}% used";
    public string TempText => CpuTemp.HasValue ? $"{CpuTemp.Value:0}°C" : "—";
    public string TempSub => CpuTemp.HasValue
        ? (GpuTemp.HasValue ? $"GPU {GpuTemp.Value:0}°C" : "CPU temperature")
        : "sensor unavailable";
    public string StartupText => StartupEnabled.ToString();
    public string StartupSub => StartupEnabled == 0 ? "nothing starts with Windows" : "apps launch at sign-in";
    public string UptimeText => Fmt.Uptime(Uptime);
    public string UptimeSub => $"{ProcessCount} processes";
    public string NetworkText => Network != null && Network.Ok ? $"{Network.Avg} ms" : "—";
    public string NetworkSub => Network != null && Network.Ok
        ? $"{Network.Jitter} ms jitter"
        : "no reply";
    public bool HasAttention => Findings.Any(f => f.Severity == "attention");
}

/// <summary>
/// The System Pulse engine. It observes only, explains findings in
/// plain language, and attaches an explicit page link to each useful next
/// step. Nothing is changed by a scan.
/// </summary>
public static class Diagnose
{
    public static DiagnoseResult Run(Action<int, string> progress = null)
    {
        var clock = Stopwatch.StartNew();
        var result = new DiagnoseResult { At = DateTime.Now };

        void Report(int percent, string message) => progress?.Invoke(percent, message);

        Report(4, "Reading Windows and hardware...");
        result.Info = Tweaks.GetSystemInfo();
        result.Elevated = Admin.IsElevated;

        // CPU / memory / thermal ------------------------------------------------
        try
        {
            GamingProbe.Sample();
            Thread.Sleep(700);
            var probe = GamingProbe.Sample();

            result.Cpu = probe.Cpu;
            result.RamUsed = probe.RamUsed;
            result.RamTotal = probe.RamTotal;
            result.RamPercent = probe.RamPercent;
            result.Gpu = probe.Gpu;
            result.CpuTemp = probe.CpuTemp;
            result.GpuTemp = probe.GpuTemp;
            result.SystemTemp = probe.SystemTemp;
        }
        catch { }

        try
        {
            var root = System.IO.Path.GetPathRoot(Environment.SystemDirectory);
            var drive = new DriveInfo(root);
            result.DiskFree = drive.AvailableFreeSpace;
            result.DiskTotal = drive.TotalSize;
            result.DiskUsedPercent = result.DiskTotal > 0
                ? 100.0 * (result.DiskTotal - result.DiskFree) / result.DiskTotal
                : 0;
        }
        catch { }

        result.Uptime = TimeSpan.FromMilliseconds(Environment.TickCount64);

        // Disk / queue pressure -------------------------------------------------
        Report(22, "Watching storage and queue pressure...");
        try
        {
            var perf = PerfProbe.Sample(900);
            result.DiskBusy = perf.DiskBusy;
            result.DiskQueue = perf.DiskQueue;
            result.CpuQueue = perf.CpuQueue;
        }
        catch { }

        // Process usage ---------------------------------------------------------
        Report(38, "Sampling the apps using this PC...");
        UsageSample usage = null;
        try
        {
            usage = ProcessUsageProbe.Sample(1300);
            result.TopCpu = usage.ByCpu;
            result.TopMemory = usage.ByMemory;
            result.TopIo = usage.ByIo;
            result.ProcessCount = usage.ProcessCount;
        }
        catch { }

        // Reliability -----------------------------------------------------------
        Report(55, "Reading recent crashes and boot records...");
        try { result.Events = EventLogProbe.Read(14); }
        catch { result.Events = new EventLogReport { Note = "Event history unavailable" }; }

        // Startup / services ----------------------------------------------------
        Report(68, "Checking startup apps and background services...");
        try
        {
            var startup = StartupManager.GetItems();
            result.StartupTotal = startup.Count;
            result.StartupEnabled = startup.Count(i => i.Enabled);

            var services = ServiceScanner.Scan();
            result.ServicesRunning = services.Count(s => s.Running);
            var recommended = services
                .Where(s => s.Running && s.CanStop && s.Verdict == Verdict.Safe)
                .ToList();
            result.RecommendedServices = recommended.Count;
            result.ReclaimableServices = recommended.Where(s => !s.Shared).Sum(s => s.Memory);
        }
        catch { }

        // Security posture ------------------------------------------------------
        Report(80, "Checking protection and update posture...");
        try { result.Posture = Posture.Read(); }
        catch { result.Posture = new List<PostureCheck>(); }

        // Network ---------------------------------------------------------------
        Report(88, "Testing network response...");
        try
        {
            result.Network = GamingProbe.PingSeriesAsync("1.1.1.1", 4, 1000)
                .GetAwaiter().GetResult();
        }
        catch { result.Network = new PingSummary { Error = "No reply" }; }

        // Temporary files -------------------------------------------------------
        Report(94, "Measuring temporary files...");
        try { result.TempBytes = Cleaner.QuickMeasure(); }
        catch { }

        Report(97, "Writing findings...");
        BuildFindings(result);
        BuildChecks(result);

        result.ScanSeconds = clock.Elapsed.TotalSeconds;
        result.DataNote = BuildDataNote(result);
        Report(100, "Done");
        return result;
    }

    static void BuildFindings(DiagnoseResult r)
    {
        var findings = r.Findings;
        var healthy = r.Healthy;

        void Add(string key, string category, string severity, string title, string detail,
            string meaning, string help, string dont, string confidence,
            int actionPage = 0, string actionText = null)
        {
            findings.Add(new DiagnosticFinding
            {
                Key = key,
                Category = category,
                Severity = severity,
                Title = title,
                Detail = detail,
                Meaning = meaning,
                Help = help,
                Dont = dont,
                Confidence = confidence,
                ActionPage = actionPage,
                ActionText = actionText
            });
        }

        void Good(string key, string category, string title, string detail)
        {
            healthy.Add(new DiagnosticFinding
            {
                Key = key,
                Category = category,
                Severity = "good",
                Title = title,
                Detail = detail,
                Confidence = "Measured"
            });
        }

        var topMem = r.TopMemory.FirstOrDefault();
        var topCpu = r.TopCpu.FirstOrDefault(x => x.Cpu >= 1);
        var topIo = r.TopIo.FirstOrDefault();

        // Memory ---------------------------------------------------------------
        if (r.RamPercent >= 90)
        {
            Add("memory", "memory", "attention", "Memory is nearly full",
                $"{Fmt.Bytes(r.RamUsed)} of {Fmt.Bytes(r.RamTotal)} is in use ({r.RamPercent:0}%)." +
                (topMem != null ? $" {topMem.DisplayName} is the largest app at {topMem.MemoryText}." : ""),
                "When RAM fills up, Windows starts moving data to disk. Switching apps and opening new tabs can feel slow.",
                topMem != null
                    ? $"Close {topMem.DisplayName} if you are done with it, or free idle memory from the Memory page. If this is normal for your work, more RAM is the permanent fix."
                    : "Close the apps you are not using, or free idle memory from the Memory page.",
                "Registry cleaners and “RAM booster” apps do not add memory. Do not disable the page file.",
                "High confidence · live memory measurement", 1, "Open Memory");
        }
        else if (r.RamPercent >= 80)
        {
            Add("memory", "memory", "notice", "Memory is getting full",
                $"{r.RamPercent:0}% of RAM is in use." +
                (topMem != null ? $" {topMem.DisplayName} is the largest at {topMem.MemoryText}." : ""),
                "The PC is still working, but there is less room for new apps and browser tabs.",
                "Close an app you are not using, or check the Memory page for the largest consumers.",
                "A full RAM reading is not automatically a problem. Windows uses free memory for cache.",
                "Medium confidence · live memory measurement", 1, "Open Memory");
        }
        else
        {
            Good("memory", "memory", "Memory has room to work", $"{r.RamPercent:0}% in use · {Fmt.Bytes(r.RamTotal)} installed");
        }

        // CPU -------------------------------------------------------------------
        if (r.Cpu >= 85)
        {
            Add("cpu", "cpu", "attention", "The processor is maxed out",
                $"{r.Cpu:0}% CPU in use" + (topCpu != null ? $" · {topCpu.DisplayName} is the busiest app at {topCpu.CpuText}." : "."),
                "Something is asking for more processing than the PC can deliver right now, so everything else has to wait.",
                topCpu != null
                    ? $"Let {topCpu.DisplayName} finish, close it if it is stuck, or restart it. If this repeats while idle, check its updates."
                    : "Wait for the current task to finish, or restart the app that is stuck.",
                "Do not install a “CPU optimizer”. The processor is already working; the useful question is what is using it.",
                "High confidence · sampled over a short window", 1, "See top apps");
        }
        else if (r.Cpu >= 65)
        {
            Add("cpu", "cpu", "info", "The processor is busy, not overloaded",
                $"{r.Cpu:0}% CPU in use" + (topCpu != null ? $" · {topCpu.DisplayName} leads at {topCpu.CpuText}." : "."),
                "A busy processor is normal during work, games and updates. It only explains slowness when it stays pinned near 100%.",
                "If the PC still feels slow, look at the disk and memory findings first.",
                "Do not force the power plan to High Performance just because the CPU is busy.",
                "High confidence · sampled over a short window");
        }
        else
        {
            Good("cpu", "cpu", "Processor has headroom", $"{r.Cpu:0}% in use");
        }

        // Disk space ------------------------------------------------------------
        if (r.DiskUsedPercent >= 92 || (r.DiskFree > 0 && r.DiskFree < 10L * 1024 * 1024 * 1024))
        {
            Add("diskfree", "disk", "attention", "The system drive is almost full",
                $"{Fmt.Bytes(r.DiskFree)} free of {Fmt.Bytes(r.DiskTotal)} ({r.DiskUsedPercent:0}% used).",
                "Windows needs free space for updates, temporary files and recovery. A nearly full drive can make the whole PC slow.",
                "Open Cleanup and review safe temporary files. Move large personal files to another drive or an external disk.",
                "Do not delete Windows, Program Files or recovery folders you do not recognise.",
                "High confidence · live disk measurement", 4, "Open Cleanup");
        }
        else
        {
            Good("diskfree", "disk", "System drive has room", $"{Fmt.Bytes(r.DiskFree)} free");
        }

        // Disk pressure ---------------------------------------------------------
        bool diskBusy = (r.DiskBusy ?? 0) >= 70 || (r.DiskQueue ?? 0) >= 2.5;
        if (diskBusy)
        {
            string pressure = r.DiskBusy.HasValue ? $"{r.DiskBusy.Value:0}% active" : "queueing";
            if (r.DiskQueue.HasValue) pressure += $" · queue {r.DiskQueue.Value:0.0}";
            Add("diskqueue", "disk", "attention", "The disk is the bottleneck",
                $"{pressure}." + (topIo != null ? $" {topIo.DisplayName} is doing the most I/O." : ""),
                "Storage is slower than the rest of the PC. Windows and apps are waiting for reads and writes, which shows up as freezing or late clicks.",
                topIo != null
                    ? $"Let {topIo.DisplayName} finish, or close apps doing heavy file work. If Windows Update or protection is busy, let it complete."
                    : "Let background maintenance finish. Close apps that are copying, syncing or indexing large folders.",
                "Do not disable protection, Windows Search or the page file to “fix” disk load. That trades a temporary slowdown for a real problem.",
                "Medium confidence · PDH disk counters", 4, "Review storage");
        }
        else if (r.DiskBusy.HasValue || r.DiskQueue.HasValue)
        {
            Good("diskqueue", "disk", "Storage is keeping up",
                r.DiskBusy.HasValue ? $"{r.DiskBusy.Value:0}% active · no queue pressure" : "No storage queue pressure");
        }

        // Thermal ---------------------------------------------------------------
        if (r.CpuTemp >= 92)
        {
            Add("thermal", "thermal", "attention", "The processor is running hot",
                $"CPU temperature is about {r.CpuTemp:0}°C.",
                "When a CPU gets too hot it slows itself down to protect the hardware. That can look exactly like a sudden performance drop.",
                "Check that vents and fans are clear. If the PC is a laptop, use it on a hard surface and consider a cooling pad. If it is a desktop, check case airflow.",
                "Do not change voltages or fan curves unless you know exactly what you are doing.",
                "Medium confidence · firmware sensor", 0, null);
        }
        else if (r.CpuTemp >= 85)
        {
            Add("thermal", "thermal", "notice", "The processor is warm",
                $"CPU temperature is about {r.CpuTemp:0}°C under the current load.",
                "This is not dangerous by itself, but sustained heat can reduce performance and fan noise.",
                "Keep vents clear and let the PC breathe. See whether the temperature falls when the CPU is idle.",
                "Do not assume every warm reading means throttling; the CPU decides that itself.",
                "Medium confidence · firmware sensor");
        }
        else if (r.CpuTemp.HasValue)
        {
            Good("thermal", "thermal", "Temperatures are in a normal range", $"CPU about {r.CpuTemp:0}°C");
        }

        if (r.GpuTemp >= 88)
        {
            Add("gputhermal", "thermal", "notice", "The graphics card is warm",
                $"GPU temperature is about {r.GpuTemp:0}°C.",
                "Graphics cards can run warm under load. If performance drops at the same time, the card may be limiting itself.",
                "Improve airflow around the case, or lower the graphics load for a moment.",
                "Do not judge a single temperature while a game is loading; watch it under a steady load.",
                "Medium confidence · NVIDIA sensor");
        }

        // Startup ---------------------------------------------------------------
        if (r.StartupEnabled >= 8)
        {
            string bootNote = "";
            if (r.Events != null && r.Events.BootTimingAvailable)
            {
                var recent = r.Events.Boots.Where(b => b.HasDuration).Take(5).ToList();
                if (recent.Count > 0)
                    bootNote = $" Windows recorded an average boot of {recent.Average(b => b.Seconds.Value):0.0}s.";
            }

            Add("startup", "startup", "notice", $"{r.StartupEnabled} apps start with Windows",
                $"{r.StartupEnabled} of {r.StartupTotal} startup entries are enabled.{bootNote}",
                "Every app that launches at sign-in competes for disk, CPU and memory before you can use the PC.",
                "Open Startup apps and turn off the ones you do not need every day. Games, updaters and chat auto-starts are common candidates.",
                "Keep audio, touchpad, security and GPU control software enabled.",
                "Medium confidence · count, not per-app boot timing", 3, "Open Startup");
        }
        else
        {
            Good("startup", "startup", "Startup is lean", r.StartupEnabled == 0 ? "Nothing starts automatically" : $"{r.StartupEnabled} apps start with Windows");
        }

        // Services --------------------------------------------------------------
        if (r.RecommendedServices >= 2)
        {
            Add("services", "service", "notice", $"{r.RecommendedServices} optional services are running",
                $"Up to {Fmt.Bytes(r.ReclaimableServices)} may be reclaimable, depending on what you use.",
                "Some background services are not needed for everyday work. Stopping the safe ones can free memory and reduce disk activity.",
                "Review the marked services on the Services page. Keep anything you recognise as audio, network, security or device software.",
                "Do not disable services marked KEEP. “Service tweaking” lists copied from the internet often break updates or audio.",
                "Medium confidence · Vitals service categories", 2, "Review services");
        }

        // Reliability -----------------------------------------------------------
        if (r.Events?.Findings.Count > 0)
        {
            var worst = r.Events.Findings
                .OrderByDescending(f => f.Severity == "high")
                .ThenByDescending(f => f.Count)
                .First();

            if (worst.Severity == "high" || worst.Count >= 3)
            {
                Add("reliability", "reliability", worst.Severity == "high" ? "attention" : "notice",
                    worst.Title,
                    $"{worst.Detail} · last seen {worst.Last:ddd d MMM, h:mm tt}.",
                    "Repeated crashes or failed services can make a PC feel unreliable even when the live CPU and memory numbers look normal.",
                    worst.Kind is "bugcheck" or "shutdown"
                        ? "Check power, cooling and recent driver updates. If blue screens continue, use Windows Update and the device maker's driver page."
                        : $"Update or reinstall {worst.App}, or check its event details in History. A single crash is usually not urgent.",
                    "Do not run a registry cleaner to fix crashes. It does not address the failing component.",
                    "High confidence · Windows event log", 9, "Open History");
            }
            else
            {
                Good("reliability", "reliability", "No repeated crashes found",
                    "Windows did not report a repeating application crash in the last 14 days");
            }
        }
        else
        {
            Good("reliability", "reliability", "No crash pattern found", "Recent event logs look quiet");
        }

        // Pending reboot --------------------------------------------------------
        if (Posture.PendingReboot)
        {
            Add("reboot", "security", "notice", "A restart is pending",
                "Windows has changes waiting for a restart.",
                "Pending updates can leave drivers and services in a mixed state, which sometimes affects performance.",
                "Save your work and restart when convenient.",
                "Do not force a restart while a game or a long task is running.",
                "High confidence · Windows servicing state");
        }

        // Security posture ------------------------------------------------------
        // Pending restart has its own finding; keep the security summary about
        // protection settings instead of repeating it.
        var securityWarn = r.Posture.Where(p => p.State == "warn" && p.Key != "updates").ToList();
        if (securityWarn.Count > 0)
        {
            string titles = string.Join(", ", securityWarn.Select(p => p.Title));
            Add("security", "security", "notice", "Protection needs a quick look",
                titles + ".",
                "These are read-only checks. They do not affect speed directly, but they matter for the health of the PC.",
                "Open Protection controls and review the flagged items. If you use a third-party security product, its own dashboard is authoritative.",
                "Do not turn off security features to make the PC feel faster.",
                "High confidence · local settings only");
        }

        // Network ---------------------------------------------------------------
        if (r.Network != null && r.Network.Ok)
        {
            bool loss = r.Network.Sent > 0 && r.Network.Received < r.Network.Sent;
            if (r.Network.Avg > 100 || r.Network.Jitter > 45 || loss)
            {
                Add("network", "network", "notice", "Network response is uneven",
                    $"{r.Network.Avg} ms average · {r.Network.Jitter} ms jitter" +
                    (loss ? $" · {r.Network.Sent - r.Network.Received} of {r.Network.Sent} pings lost" : "."),
                    "High latency or packet loss does not make Windows itself slow, but it makes games, video calls and remote desktops feel delayed.",
                    "Use Ethernet if possible, move closer to the router, or check whether a VPN is adding delay.",
                    "Do not blame the PC's CPU or RAM for network lag.",
                    "Medium confidence · four pings to 1.1.1.1");
            }
        }

        // Battery ---------------------------------------------------------------
        try
        {
            if (Native.GetSystemPowerStatus(out var power) && power.BatteryFlag != 128)
            {
                int battery = power.BatteryLifePercent;
                if (battery <= 25 && power.ACLineStatus == 0)
                {
                    Add("battery", "battery", "notice", "Running on low battery",
                        $"Battery is at {battery}% and the PC is not plugged in.",
                        "Windows often reduces processor speed and screen brightness to protect battery life, which can feel slower.",
                        "Plug in the charger for full performance.",
                        "Do not chase performance tweaks while the battery is nearly empty.",
                        "High confidence · battery status");
                }
            }
        }
        catch { }

        // Uptime ----------------------------------------------------------------
        if (r.Uptime.TotalDays >= 14)
        {
            Add("uptime", "uptime", "notice", "The PC has been running for a while",
                $"Uptime is {Fmt.Uptime(r.Uptime)}.",
                "Long uptimes can accumulate memory leaks and pending updates. A restart is often the simplest fix for unexplained slowness.",
                "Restart when convenient, then compare how the PC feels.",
                "Do not use “memory cleaner” apps as a substitute for a restart.",
                "Medium confidence · current session");
        }

        // Cleanup ---------------------------------------------------------------
        if (r.TempBytes >= 1024L * 1024 * 1024)
        {
            Add("cleanup", "cleanup", "info", $"{Fmt.Bytes(r.TempBytes)} of temporary files",
                "Temporary files are taking up space on the system drive.",
                "This is usually harmless, but it can matter on a small or nearly full drive.",
                "Review them from Cleanup. Nothing personal is removed by the safe categories.",
                "There is no need to delete temp files every day; Windows manages them.",
                "High confidence · measured temp folders", 4, "Open Cleanup");
        }

        // A calm closing statement ---------------------------------------------
        if (findings.Count == 0)
        {
            Good("overall", "uptime", "Nothing obvious is holding this PC back",
                "Memory, CPU, storage and recent reliability all look reasonable. If it still feels slow, describe exactly when it happens and use the support report.");
        }

        // Keep the most actionable first.
        r.Findings = findings
            .OrderBy(f => f.Severity == "attention" ? 0 : f.Severity == "notice" ? 1 : 2)
            .ThenBy(f => f.Key == "memory" ? 0 : f.Key == "diskqueue" ? 1 : f.Key == "cpu" ? 2 : 3)
            .ToList();

        r.Headline = r.Findings.FirstOrDefault()?.Title ?? "Nothing obvious is holding this PC back";
        int attention = r.Findings.Count(f => f.Severity == "attention");
        int notice = r.Findings.Count(f => f.Severity == "notice");
        r.Summary = attention > 0
            ? $"{attention} thing{(attention == 1 ? "" : "s")} worth looking at. Start with the first card; the rest can wait."
            : notice > 0
                ? $"{notice} small thing{(notice == 1 ? "" : "s")} to review. None of them is an emergency."
                : "The measured basics look healthy. Vitals did not find a bottleneck worth changing.";
    }

    /// <summary>
    /// Turns the measured facts into a short, plain-language checklist and a
    /// calm score. Healthy measurements simply read "good"; nothing is
    /// inflated and nothing is framed as an emergency.
    /// </summary>
    static void BuildChecks(DiagnoseResult r)
    {
        var checks = r.Checks;
        var findings = r.Findings;

        void Add(string key, string name, string detail, string state, string glyph,
            int actionPage = 0, string actionText = null)
        {
            if (state == "good")
            {
                actionPage = 0;
                actionText = null;
            }

            checks.Add(new SystemCheck
            {
                Key = key,
                Name = name,
                Detail = detail,
                State = state,
                Glyph = glyph,
                ActionPage = actionPage,
                ActionText = actionText
            });
        }

        DiagnosticFinding Issue(string key) => findings.FirstOrDefault(f => f.Key == key);

        var topMem = r.TopMemory.FirstOrDefault();
        var topCpu = r.TopCpu.FirstOrDefault(x => x.Cpu >= 1);

        // Memory -----------------------------------------------------------------
        if (Issue("memory") is { } memoryIssue)
        {
            string largest = topMem != null ? $" · {topMem.DisplayName} is largest" : "";
            Add("memory", "Memory", $"{r.RamPercent:0}% of {Fmt.Bytes(r.RamTotal)} in use{largest}",
                memoryIssue.Severity == "attention" ? "attention" : "review", "\uE950", 1, "Open Memory");
        }
        else
        {
            Add("memory", "Memory", $"{r.RamPercent:0}% in use · {Fmt.Bytes(Math.Max(0, r.RamTotal - r.RamUsed))} free",
                "good", "\uE950");
        }

        // Processor --------------------------------------------------------------
        if (Issue("cpu") is { Severity: "attention" })
        {
            string busiest = topCpu != null ? $" · {topCpu.DisplayName} is busiest" : "";
            Add("cpu", "Processor", $"{r.Cpu:0}% in use{busiest}", "attention", "\uE9F5", 1, "See top apps");
        }
        else if (r.Cpu >= 65)
        {
            Add("cpu", "Processor", $"{r.Cpu:0}% in use · busy under current load", "info", "\uE9F5", 1, "See top apps");
        }
        else
        {
            Add("cpu", "Processor", $"{r.Cpu:0}% in use · plenty of headroom", "good", "\uE9F5");
        }

        // Storage space ----------------------------------------------------------
        Add("diskfree", "Storage space", $"{Fmt.Bytes(r.DiskFree)} free · {r.DiskUsedPercent:0}% used",
            Issue("diskfree") != null ? "attention" : "good", "\uE7F4", 4, "Open Cleanup");

        // Storage activity -------------------------------------------------------
        if (!r.DiskBusy.HasValue && !r.DiskQueue.HasValue)
        {
            Add("diskactivity", "Storage activity", "Activity counters unavailable", "info", "\uE7F4");
        }
        else if (Issue("diskqueue") != null)
        {
            string pressure = r.DiskBusy.HasValue ? $"{r.DiskBusy.Value:0}% active" : "Queueing";
            if (r.DiskQueue.HasValue) pressure += $" · queue {r.DiskQueue.Value:0.0}";
            Add("diskactivity", "Storage activity", pressure + " · drive is the bottleneck",
                "attention", "\uE7F4", 4, "Open Cleanup");
        }
        else
        {
            Add("diskactivity", "Storage activity",
                r.DiskBusy.HasValue ? $"{r.DiskBusy.Value:0}% active · keeping up" : "No queue pressure",
                "good", "\uE7F4");
        }

        // Temperatures -----------------------------------------------------------
        bool hot = r.CpuTemp >= 92;
        bool warm = r.CpuTemp >= 85 || r.GpuTemp >= 88;
        string tempDetail = r.CpuTemp.HasValue
            ? $"CPU {r.CpuTemp.Value:0}°C" + (r.GpuTemp.HasValue ? $" · GPU {r.GpuTemp.Value:0}°C" : "")
            : r.GpuTemp.HasValue ? $"GPU {r.GpuTemp.Value:0}°C" : "";
        if (tempDetail.Length > 0)
        {
            Add("thermal", "Temperatures",
                tempDetail + (hot ? " · running hot" : warm ? " · running warm" : " · normal range"),
                hot ? "attention" : warm ? "review" : "good", "\uE9CA");
        }
        else
        {
            Add("thermal", "Temperatures", "No temperature sensor exposed", "info", "\uE9CA");
        }

        // Startup ----------------------------------------------------------------
        if (Issue("startup") != null)
        {
            Add("startup", "Startup apps", $"{r.StartupEnabled} of {r.StartupTotal} enabled at sign-in",
                "review", "\uE768", 3, "Open Startup");
        }
        else
        {
            Add("startup", "Startup apps",
                r.StartupEnabled == 0 ? "Nothing starts with Windows" : $"{r.StartupEnabled} enabled at sign-in · lean",
                "good", "\uE768");
        }

        // Services ---------------------------------------------------------------
        if (Issue("services") != null)
        {
            Add("services", "Background services",
                $"{r.RecommendedServices} optional running · up to {Fmt.Bytes(r.ReclaimableServices)} reclaimable",
                "review", "\uE9F5", 2, "Review services");
        }
        else
        {
            Add("services", "Background services", $"{r.ServicesRunning} running · nothing optional flagged",
                "good", "\uE9F5");
        }

        // Stability --------------------------------------------------------------
        var worstEvent = r.Events?.Findings
            .OrderByDescending(f => f.Severity == "high")
            .ThenByDescending(f => f.Count)
            .FirstOrDefault();
        if (Issue("reliability") is { } reliability && worstEvent != null)
        {
            Add("reliability", "Stability", $"{worstEvent.Title} · last {worstEvent.Last:ddd d MMM}",
                reliability.Severity == "attention" ? "attention" : "review", "\uE7BA", 9, "Open History");
        }
        else
        {
            Add("reliability", "Stability", "No repeated crashes in the last 14 days", "good", "\uE7BA");
        }

        // Protection -------------------------------------------------------------
        var protectionWarn = r.Posture.Where(p => p.State == "warn" && p.Key != "updates").ToList();
        bool seriousProtection = protectionWarn.Any(p => p.Key is "defender" or "firewall");
        if (protectionWarn.Count > 0)
        {
            Add("protection", "Protection", string.Join(", ", protectionWarn.Select(p => p.Title)),
                seriousProtection ? "attention" : "review", "\uE72E");
        }
        else if (r.Posture.Any(p => p.State == "good" && p.Key != "updates"))
        {
            Add("protection", "Protection", "Core protection is on", "good", "\uE72E");
        }
        else
        {
            Add("protection", "Protection", "Protection state unavailable", "info", "\uE72E");
        }

        // Updates and restart ----------------------------------------------------
        var update = r.Posture.FirstOrDefault(p => p.Key == "updates");
        if (update == null || update.State == "unknown")
        {
            Add("updates", "Updates & restart", update?.Title ?? "Update status unavailable", "info", "\uE895");
        }
        else if (update.State == "warn")
        {
            Add("updates", "Updates & restart", update.Title, "review", "\uE895");
        }
        else
        {
            Add("updates", "Updates & restart", update.Detail, "good", "\uE895");
        }

        // Network ----------------------------------------------------------------
        if (r.Network != null && r.Network.Ok)
        {
            bool loss = r.Network.Sent > 0 && r.Network.Received < r.Network.Sent;
            bool uneven = r.Network.Avg > 100 || r.Network.Jitter > 45 || loss;
            string detail = $"{r.Network.Avg} ms response · {r.Network.Jitter} ms jitter" +
                            (loss ? " · packet loss" : "");
            Add("network", "Network", detail, uneven ? "review" : "good", "\uE774");
        }
        else
        {
            Add("network", "Network", "No reply from the network test", "info", "\uE774");
        }

        // Battery (only on a PC that has one) ------------------------------------
        try
        {
            if (Native.GetSystemPowerStatus(out var power) && power.BatteryFlag != 128 && power.BatteryLifePercent <= 100)
            {
                int battery = power.BatteryLifePercent;
                bool ac = power.ACLineStatus == 1;
                if (battery <= 25 && !ac)
                {
                    Add("battery", "Battery", $"On battery at {battery}% · plug in for full speed", "review", "\uE83F");
                }
                else
                {
                    Add("battery", "Battery", ac ? $"Battery {battery}% · plugged in" : $"Battery {battery}% · on battery",
                        "good", "\uE83F");
                }
            }
        }
        catch { }

        // Temporary files and uptime ---------------------------------------------
        if (r.TempBytes >= 1024L * 1024 * 1024)
        {
            Add("tempfiles", "Temporary files", $"{Fmt.Bytes(r.TempBytes)} can be reviewed safely",
                "info", "\uE74D", 4, "Open Cleanup");
        }
        else
        {
            Add("tempfiles", "Temporary files",
                r.TempBytes <= 0 ? "Temporary files are minimal" : $"{Fmt.Bytes(r.TempBytes)} of temporary files · modest",
                "good", "\uE74D");
        }

        if (r.Uptime.TotalDays >= 14)
        {
            Add("uptime", "Uptime", $"{Fmt.Uptime(r.Uptime)} running · a restart refreshes Windows",
                "review", "\uE945");
        }
        else
        {
            Add("uptime", "Uptime", $"{Fmt.Uptime(r.Uptime)} running", "good", "\uE945");
        }

        // Score and grade --------------------------------------------------------
        int penalty = checks.Sum(c => c.State == "attention" ? 15 : c.State == "review" ? 5 : 0);
        r.Score = Math.Clamp(100 - penalty, 5, 100);
        r.ChecksTotal = checks.Count;
        r.ChecksGood = checks.Count(c => c.State == "good");

        int attentionCount = checks.Count(c => c.State == "attention");
        int reviewCount = checks.Count(c => c.State == "review");

        r.Grade = r.Score >= 90 ? "Running great"
            : r.Score >= 75 ? "Mostly healthy"
            : r.Score >= 55 ? "A few things to check"
            : "Needs attention";
        r.GradeKey = r.Score >= 90 ? "great"
            : r.Score >= 75 ? "healthy"
            : r.Score >= 55 ? "check"
            : "attention";
        r.VerdictNote = attentionCount > 0
            ? $"{attentionCount} item{(attentionCount == 1 ? "" : "s")} need{(attentionCount == 1 ? "s" : "")} attention - start there, the rest can wait."
            : reviewCount > 0
                ? $"{reviewCount} small item{(reviewCount == 1 ? "" : "s")} to check - nothing urgent."
                : "Every check passed - nothing needs changing.";
    }

    static string BuildDataNote(DiagnoseResult r)
    {
        var parts = new List<string>
        {
            "CPU, memory, disk and processes measured live",
            "14 days of Windows event history"
        };

        if (r.Events?.BootTimingAvailable == true)
            parts.Add("Windows boot timing available");
        else
            parts.Add("boot duration not recorded by Windows");

        if (!r.Elevated) parts.Add("limited mode - some device details unavailable");
        return string.Join(" · ", parts);
    }
}
