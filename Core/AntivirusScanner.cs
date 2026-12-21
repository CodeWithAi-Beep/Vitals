using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vitals.Core;

public enum AntivirusScanKind
{
    Quick,
    Full,
    Folder
}

/// <summary>Live state of the scan that is running right now.</summary>
public sealed class AntivirusScanStatus
{
    public bool Running { get; set; }
    public string Kind { get; set; } = "quick";
    public string KindLabel { get; set; } = "Quick scan";
    public string Target { get; set; }
    public string Phase { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public bool Elevated { get; set; }
    public bool Stopping { get; set; }

    // True when the Install Watch asked for this scan rather than the user.
    public bool Auto { get; set; }
    public string Label { get; set; }
}

/// <summary>
/// The unified result of one scan: what Vitals Shield found, what it did,
/// and the read-only deep checks Vitals ran alongside it. Stored locally so
/// the Antivirus page can show the last result after a restart.
/// </summary>
public sealed class AntivirusScanReport
{
    public DateTime StartedAt { get; set; }
    public DateTime FinishedAt { get; set; }
    public double Seconds { get; set; }
    public string Kind { get; set; } = "quick"; // quick / full / folder
    public string Target { get; set; }
    public string Outcome { get; set; } = "clean"; // clean / handled / review / failed / stopped
    public string Tone { get; set; } = "safe"; // safe / info / warn
    public string Badge { get; set; } = "CLEAN";
    public string Headline { get; set; }
    public string Summary { get; set; }
    public string Note { get; set; }
    public int ExitCode { get; set; }
    public bool Elevated { get; set; }

    // Background install checks set these so the report says what was checked
    // and stays separate from scans the user started.
    public bool Auto { get; set; }
    public string Label { get; set; }

    public string EngineVersion { get; set; }
    public int AuditTotal { get; set; }
    public int AuditGood { get; set; }
    public int AuditNotice { get; set; }
    public int AuditReview { get; set; }
    public int AuditLimited { get; set; }
    public int AuditUnknown { get; set; }
    public List<AntivirusDetection> Detections { get; set; } = new();
    public List<AntivirusAuditItem> Audit { get; set; } = new();

    [JsonIgnore]
    public string KindLabel => Kind switch { "full" => "Full scan", "folder" => "Folder scan", _ => "Quick scan" };

    [JsonIgnore]
    public string ScopeText => Kind switch
    {
        "full" => "every file on this PC",
        "folder" => string.IsNullOrWhiteSpace(Target) ? "the chosen folder" : Target,
        _ => "the places malware usually hides"
    };

    [JsonIgnore]
    public string TitleLine => $"{KindLabel} · {StartedAt:d MMM yyyy · HH:mm}";

    [JsonIgnore]
    public string DurationText => Seconds >= 90
        ? $"{(int)(Seconds / 60)}m {(int)(Seconds % 60)}s"
        : $"{Seconds:0.#}s";

    [JsonIgnore]
    public string TimeLine => $"{DurationText} · finished {FinishedAt:HH:mm}";

    [JsonIgnore]
    public string AuditSummary
    {
        get
        {
            if (AuditTotal == 0) return "";
            var parts = new List<string> { $"{AuditGood} passed" };
            if (AuditNotice > 0) parts.Add($"{AuditNotice} note{(AuditNotice == 1 ? "" : "s")}");
            if (AuditReview > 0) parts.Add($"{AuditReview} to review");
            if (AuditLimited > 0) parts.Add($"{AuditLimited} needs administrator");
            if (AuditUnknown > 0) parts.Add($"{AuditUnknown} unknown");
            return string.Join(" · ", parts);
        }
    }

    [JsonIgnore]
    public List<AntivirusAuditItem> AuditIssues => Audit?.Where(a => !a.IsGood).ToList() ?? new();

    [JsonIgnore] public bool HasDetections => Detections != null && Detections.Count > 0;
    [JsonIgnore] public bool HasAuditIssues => Audit != null && Audit.Any(a => !a.IsGood);
    [JsonIgnore] public bool HasAudit => Audit != null && Audit.Count > 0;
}

/// <summary>
/// Runs on-demand scans with Vitals Shield's own MpCmdRun.exe. Vitals never
/// installs a second antivirus engine and never decides what to delete itself:
/// Protection scans and, when it finds something, handles it the way Windows
/// Security normally does. Cancelling closes our MpCmdRun process, which stops
/// the scan (confirmed by protection's own "scan stopped" event) or uses
/// protection's documented cancel command when Vitals is elevated.
/// </summary>
public static class AntivirusScanner
{
    static readonly object Gate = new();
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly UTF8Encoding Utf8NoBom = new(false);

    static AntivirusScanStatus _status;
    static AntivirusScanReport _last;
    static bool _lastLoaded;
    static Process _process;
    static volatile bool _cancelRequested;

#if !STORE_BUILD
    // Kept out of the Store build so the shipped binary never carries the
    // antivirus test signature that store malware scanners look for.
    /// <summary>The industry-standard, harmless antivirus test string (EICAR).</summary>
    public const string EicarSignature =
        @"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*";
#endif

    public static event Action Changed;

    public static string ReportPath => Path.Combine(StateStore.Root, "antivirus-scan.json");

    public static AntivirusScanStatus Status
    {
        get { lock (Gate) return _status; }
    }

    public static bool IsScanning
    {
        get { lock (Gate) return _status != null && _status.Running; }
    }

    public static AntivirusScanReport LastReport
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _last;
            }
        }
    }

    // ------------------------------------------------------------------ start / stop

    public static bool Start(AntivirusScanKind kind, string folder, out string error) =>
        StartCore(kind, folder, null, false, out error);

    /// <summary>
    /// Asks Protection to check one folder that appeared on its own (a new
    /// program installed while Vitals was running). Same engine and same calm
    /// report as a manual folder scan; the report is marked as automatic.
    /// </summary>
    public static bool StartAutoScan(string folder, string label, out string error) =>
        StartCore(AntivirusScanKind.Folder, folder, label, true, out error);

    static bool StartCore(AntivirusScanKind kind, string folder, string label, bool auto, out string error)
    {
        error = null;

        if (kind == AntivirusScanKind.Folder)
        {
            if (string.IsNullOrWhiteSpace(folder))
            {
                error = "Choose a folder first.";
                return false;
            }

            try
            {
                folder = Path.GetFullPath(folder.Trim());
                string root = Path.GetPathRoot(folder);
                if (!string.Equals(folder, root, StringComparison.OrdinalIgnoreCase))
                    folder = folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            }
            catch
            {
                error = "That folder path is not valid.";
                return false;
            }

            if (!Directory.Exists(folder))
            {
                error = "That folder no longer exists.";
                return false;
            }
        }

        lock (Gate)
        {
            if (_status != null && _status.Running)
            {
                error = "A scan is already running.";
                return false;
            }

            var labelText = auto
                ? (string.IsNullOrWhiteSpace(label) ? (kind == AntivirusScanKind.Folder ? System.IO.Path.GetFileName(folder) : null) : label.Trim())
                : null;

            _cancelRequested = false;
            _status = new AntivirusScanStatus
            {
                Running = true,
                Kind = KindKey(kind),
                KindLabel = KindLabel(kind),
                Target = kind == AntivirusScanKind.Folder ? folder : null,
                Phase = "Starting protection...",
                StartedAt = DateTime.Now,
                Elevated = Admin.IsElevated,
                Auto = auto,
                Label = labelText
            };
        }

        FireChanged();
        _ = Task.Run(async () =>
        {
            try
            {
                await RunAsync(kind, kind == AntivirusScanKind.Folder ? folder : null).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                FailScan(ex);
            }
        });
        return true;
    }

    /// <summary>Last-resort recovery so a run can never leave the page stuck scanning.</summary>
    static void FailScan(Exception ex)
    {
        AntivirusScanReport report;
        lock (Gate)
        {
            var startedAt = _status?.StartedAt ?? DateTime.Now;
            report = new AntivirusScanReport
            {
                StartedAt = startedAt,
                FinishedAt = DateTime.Now,
                Seconds = Math.Max(0, (DateTime.Now - startedAt).TotalSeconds),
                Kind = _status?.Kind ?? "quick",
                Target = _status?.Target,
                Elevated = _status?.Elevated ?? false,
                Auto = _status?.Auto ?? false,
                Label = _status?.Label
            };
            if (_status != null)
            {
                _status.Stopping = false;
                _status.Phase = "The scan could not finish";
            }
            _process = null;
            _cancelRequested = false;
        }

        report.Outcome = "failed";
        report.Tone = "info";
        report.Badge = "NOT FINISHED";
        report.Headline = report.Auto ? "The new install check could not finish" : "The scan could not finish";
        report.Summary = "Something unexpected interrupted the scan. Nothing was changed. You can try again, or run a scan here.";
        report.Note = $"{ex.GetType().Name}: {ex.Message}";

        lock (Gate)
        {
            _last = report;
            _lastLoaded = true;
        }
        try { SaveReport(report); } catch { }
        try { RecordHistory(report); } catch { }
        lock (Gate)
        {
            if (_status != null) _status.Running = false;
        }
        FireChanged();
    }

    /// <summary>Asks the running scan to stop; safe to call when nothing is running.</summary>
    public static void RequestStop()
    {
        bool fire = false;
        lock (Gate)
        {
            if (_status == null || !_status.Running || _status.Stopping) return;
            _cancelRequested = true;
            _status.Stopping = true;
            _status.Phase = "Stopping the scan...";
            fire = true;
        }
        if (fire) FireChanged();
    }

    // ------------------------------------------------------------------ engine lookup

    public static string FindEngine(out string version)
    {
        version = null;

        string platform = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Microsoft\Windows Defender\Platform");

        try
        {
            if (Directory.Exists(platform))
            {
                var candidates = new List<(string dir, string name, Version ver)>();
                foreach (var dir in Directory.GetDirectories(platform))
                {
                    string name = Path.GetFileName(dir);
                    var ver = ParsePlatformVersion(name);
                    if (ver == null) continue;
                    if (!File.Exists(Path.Combine(dir, "MpCmdRun.exe"))) continue;
                    candidates.Add((dir, name, ver));
                }

                var best = candidates.OrderByDescending(c => c.ver).FirstOrDefault();
                if (best.dir != null)
                {
                    version = best.name;
                    return Path.Combine(best.dir, "MpCmdRun.exe");
                }
            }
        }
        catch { }

        try
        {
            string legacy = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                @"Windows Defender\MpCmdRun.exe");
            if (File.Exists(legacy))
            {
                version = "legacy";
                return legacy;
            }
        }
        catch { }

        return null;
    }

    static Version ParsePlatformVersion(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        int dash = name.IndexOf('-');
        string text = dash > 0 ? name.Substring(0, dash) : name;
        return Version.TryParse(text, out var parsed) ? parsed : null;
    }

    // ------------------------------------------------------------------ scan run

    static async Task RunAsync(AntivirusScanKind kind, string folder)
    {
        DateTime startedAt;
        bool elevated;
        bool auto;
        string autoLabel;
        lock (Gate)
        {
            startedAt = _status.StartedAt;
            elevated = _status.Elevated;
            auto = _status.Auto;
            autoLabel = _status.Label;
        }

        var clock = Stopwatch.StartNew();
        var report = new AntivirusScanReport
        {
            StartedAt = startedAt,
            Kind = KindKey(kind),
            Target = kind == AntivirusScanKind.Folder ? folder : null,
            Elevated = elevated,
            Auto = auto,
            Label = autoLabel
        };

        string engine = FindEngine(out string engineVersion);
        report.EngineVersion = engineVersion;

        // Deep checks are read-only and independent of Defender, so they run
        // while Protection is scanning instead of adding a separate wait.
        Task<List<AntivirusAuditItem>> auditTask = Task.Run(() => AntivirusAudit.Run());

        bool canceled = false;
        bool engineMissing = engine == null;
        int exitCode = -1;
        string output = "";

        if (engineMissing)
        {
            report.Note = "The protection scan tool was not found on this PC.";
        }
        else
        {
            var psi = new ProcessStartInfo
            {
                FileName = engine,
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("-Scan");
            psi.ArgumentList.Add("-ScanType");
            psi.ArgumentList.Add(kind == AntivirusScanKind.Quick ? "1" : kind == AntivirusScanKind.Full ? "2" : "3");
            if (kind == AntivirusScanKind.Folder)
            {
                psi.ArgumentList.Add("-File");
                psi.ArgumentList.Add(folder);
            }
            // Protection documents CPU throttling for custom folder scans, so
            // only pass it there. Quick and full scans already follow Windows
            // Security's own scan policies.
            if (kind == AntivirusScanKind.Folder)
                psi.ArgumentList.Add("-CpuThrottling");

            var process = new Process { StartInfo = psi };
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (stdout) { if (stdout.Length < 16000) stdout.AppendLine(e.Data); }
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data == null) return;
                lock (stderr) { if (stderr.Length < 4000) stderr.AppendLine(e.Data); }
            };

            bool started = false;
            try
            {
                started = process.Start();
            }
            catch (Exception ex)
            {
                report.Note = $"{ex.GetType().Name}: {ex.Message}";
            }

            if (!started)
            {
                report.Outcome = "failed";
                report.Tone = "info";
                report.Badge = "NOT FINISHED";
                report.Headline = "The scan could not start";
                report.Summary = "The protection scan tool did not start on this PC. Nothing was changed. You can try again, or run a scan here.";
            }
            else
            {
                lock (Gate) _process = process;
                process.BeginOutputReadLine();
                process.BeginErrorReadLine();

                if (!_cancelRequested)
                {
                    SetPhase("Protection is scanning...");
                    while (!process.WaitForExit(200))
                    {
                        if (_cancelRequested) break;
                    }
                }

                // Only a scan that is still running when stop was requested is
                // treated as cancelled; one that already finished keeps its result.
                if (_cancelRequested && !process.HasExited)
                {
                    canceled = true;
                    await StopProcessAsync(process, engine, elevated).ConfigureAwait(false);
                }

                try { process.WaitForExit(); } catch { }
                exitCode = SafeExitCode(process);
                output = SnapshotOutput(stdout, stderr);

                try { process.Dispose(); } catch { }
                lock (Gate) _process = null;
            }
        }

        if (!canceled)
            SetPhase("Running Vitals deep checks...");

        List<AntivirusAuditItem> audit = null;
        try
        {
            audit = await auditTask.ConfigureAwait(false);
        }
        catch { }
        report.Audit = audit ?? new List<AntivirusAuditItem>();
        report.AuditTotal = report.Audit.Count;
        report.AuditGood = report.Audit.Count(a => a.State == "good");
        report.AuditNotice = report.Audit.Count(a => a.State == "notice");
        report.AuditReview = report.Audit.Count(a => a.State == "review");
        report.AuditLimited = report.Audit.Count(a => a.State == "limited");
        report.AuditUnknown = report.Audit.Count(a => a.State == "unknown");

        report.FinishedAt = DateTime.Now;
        report.Seconds = clock.Elapsed.TotalSeconds;
        report.ExitCode = exitCode;

        if (canceled)
        {
            ComposeStopped(report);
        }
        else if (engineMissing || report.Outcome == "failed")
        {
            if (string.IsNullOrWhiteSpace(report.Headline)) ComposeStartFailure(report);
        }
        else
        {
            List<AntivirusDetection> detections = null;
            try { detections = AntivirusProbe.ReadDetectionsSince(startedAt.AddSeconds(-5)); }
            catch { }
            report.Detections = detections ?? new List<AntivirusDetection>();
            ComposeResult(report, exitCode, output, detections != null);
        }

        lock (Gate)
        {
            _last = report;
            _lastLoaded = true;
            _cancelRequested = false;
        }

        SaveReport(report);
        RecordHistory(report);

        // Only report the scan as finished once the report and timeline entry
        // are stored, so "not scanning" always means the result is ready.
        lock (Gate)
        {
            if (_status != null)
            {
                _status.Running = false;
                _status.Stopping = false;
                _status.Phase = report.Headline ?? "Finished";
            }
        }
        FireChanged();
    }

    static async Task StopProcessAsync(Process process, string engine, bool elevated)
    {
        try
        {
            if (process.HasExited) return;
        }
        catch { return; }

        if (elevated)
        {
            // The documented cancel command needs administrator rights; fall
            // through to closing our own client process if it does not finish.
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = engine,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("-Scan");
                psi.ArgumentList.Add("-Cancel");

                using var cancel = Process.Start(psi);
                if (cancel != null)
                {
                    _ = cancel.StandardOutput.ReadToEndAsync();
                    _ = cancel.StandardError.ReadToEndAsync();
                    bool done = await Task.Run(() => cancel.WaitForExit(8000)).ConfigureAwait(false);
                    if (!done)
                    {
                        try { cancel.Kill(true); } catch { }
                    }
                }
            }
            catch { }

            bool exited = await Task.Run(() =>
            {
                try { return process.WaitForExit(10000); }
                catch { return true; }
            }).ConfigureAwait(false);
            if (exited) return;
        }

        // Closing the MpCmdRun client stops the scan; Protection records its own
        // "scan stopped" event.
        try { process.Kill(true); } catch { }
        try { await Task.Run(() => process.WaitForExit(6000)).ConfigureAwait(false); } catch { }
    }

    // ------------------------------------------------------------------ reports

    static void ComposeResult(AntivirusScanReport r, int exitCode, string output, bool detectionsKnown)
    {
        int count = r.Detections.Count;
        bool needsReview = r.Detections.Any(d => d.State == "review");
        bool unknown = r.Detections.Any(d => d.State == "unknown");
        bool handled = r.Detections.Any(d => d.State == "handled");
        bool auto = r.Auto;
        string install = NewInstallSubject(r.Label);
        string scope = auto ? $"the new installation {install}" : r.ScopeText;

        if (count > 0)
        {
            if (needsReview)
            {
                r.Outcome = "review";
                r.Tone = "warn";
                r.Badge = "REVIEW";
                if (auto)
                {
                    r.Headline = count == 1
                        ? "Protection found 1 item to review from a new install"
                        : $"Protection found {count} items to review from a new install";
                    r.Summary = $"Vitals Shield flagged {count} item{(count == 1 ? "" : "s")} while checking {scope}. " +
                                "Review the details below or in system protection settings to finish any action it asks for. Vitals has not changed anything.";
                }
                else
                {
                    r.Headline = count == 1 ? "Protection found 1 item to review" : $"Protection found {count} items to review";
                    r.Summary = $"Vitals Shield flagged {count} item{(count == 1 ? "" : "s")} during the {r.KindLabel.ToLowerInvariant()}. " +
                                "Review the details below or in system protection settings to finish any action it asks for. Vitals has not changed anything.";
                }
            }
            else if (unknown && !handled)
            {
                r.Outcome = "review";
                r.Tone = "warn";
                r.Badge = "REVIEW";
                r.Headline = auto
                    ? (count == 1 ? "Protection reported 1 item from a new install" : $"Protection reported {count} items from a new install")
                    : (count == 1 ? "Protection reported 1 item" : $"Protection reported {count} items");
                r.Summary = auto
                    ? $"Vitals Shield recorded a detection in {scope} but did not say what it did next. Review it in system protection settings."
                    : "Vitals Shield recorded a detection but did not say what it did next. Review it in system protection settings.";
            }
            else
            {
                r.Outcome = "handled";
                r.Tone = "info";
                r.Badge = "HANDLED";
                if (auto)
                {
                    r.Headline = count == 1 ? "Protection handled 1 item from a new install" : $"Protection handled {count} items from a new install";
                    r.Summary = $"Vitals Shield found {count} item{(count == 1 ? "" : "s")} while checking {scope} and took care of {(count == 1 ? "it" : "them")}. " +
                                "Details are below; the full record stays on this PC.";
                }
                else
                {
                    r.Headline = count == 1 ? "Protection handled 1 item" : $"Protection handled {count} items";
                    r.Summary = $"Vitals Shield found {count} item{(count == 1 ? "" : "s")} during the {r.KindLabel.ToLowerInvariant()} and took care of {(count == 1 ? "it" : "them")}. " +
                                "Details are below; the full record stays on this PC.";
                }
            }
            return;
        }

        if (exitCode == 0)
        {
            r.Outcome = "clean";
            string limitLine = r.AuditLimited > 0
                ? $" {r.AuditLimited} deep check{(r.AuditLimited == 1 ? "" : "s")} need{(r.AuditLimited == 1 ? "s" : "")} administrator access."
                : "";
            string unknownLine = r.AuditUnknown > 0 ? $" {r.AuditUnknown} deep check{(r.AuditUnknown == 1 ? "" : "s")} could not be read." : "";

            if (r.AuditReview > 0)
            {
                r.Tone = "warn";
                r.Badge = "REVIEW";
                r.Headline = auto ? "No threats found in the new install" : "No threats found in the scan";
                r.Summary = $"Vitals Shield found nothing in {scope}. Vitals deep checks flagged " +
                            $"{(r.AuditReview == 1 ? "1 item" : $"{r.AuditReview} items")} worth a look below.{limitLine}{unknownLine}";
            }
            else
            {
                r.Tone = "safe";
                r.Badge = "CLEAN";
                r.Headline = auto ? "New install checked — no threats" : "No threats found";
                string auditLine = r.AuditTotal > 0 ? "Vitals deep checks found nothing unusual." : "";
                string noteLine = r.AuditNotice > 0
                    ? $" {(r.AuditNotice == 1 ? "1 note is" : $"{r.AuditNotice} notes are")} below."
                    : "";
                string readLine = detectionsKnown
                    ? ""
                    : " Protection history could not be re-read, so this rests on the scanner's own result.";
                r.Summary = $"Vitals Shield checked {scope} and found nothing. {auditLine}{noteLine}{limitLine}{unknownLine}{readLine}";
            }
            return;
        }

        if (exitCode == 2 && !detectionsKnown)
        {
            r.Outcome = "review";
            r.Tone = "warn";
            r.Badge = "CHECK";
            r.Headline = auto ? "A new install has something to review" : "Protection has a result to check";
            r.Summary = (auto ? $"Vitals Shield finished checking {scope}" : "Vitals Shield finished the scan") +
                        " but reported something Vitals could not read in detail. " +
                        "Review it in system protection settings to see what it found or what it needs. Vitals has not changed anything.";
            return;
        }

        if (exitCode == 2)
        {
            r.Outcome = "failed";
            r.Tone = "info";
            r.Badge = "CHECK";
            r.Headline = "Protection has a result to check";
            r.Summary = "Vitals Shield finished the scan but reported that something needs attention or that it could not finish. " +
                        "Review the details in system protection settings. Vitals has not changed anything.";
        }
        else
        {
            r.Outcome = "failed";
            r.Tone = "info";
            r.Badge = "NOT FINISHED";
            r.Headline = auto ? "The new install check could not finish" : "The scan could not finish";
            r.Summary = auto
                ? $"The check did not finish on {scope}. Nothing was changed. " +
                  "You can try again, or run a scan here."
                : $"The scan did not finish during the {r.KindLabel.ToLowerInvariant()}. Nothing was changed. " +
                  "You can try again, or run a scan here.";
        }

        string last = LastLine(output);
        r.Note = string.IsNullOrWhiteSpace(last) ? $"MpCmdRun exit code {exitCode}" : $"exit code {exitCode} · {last}";
    }

    static string NewInstallSubject(string label)
    {
        string clean = string.IsNullOrWhiteSpace(label) ? "" : label.Trim();
        if (clean.Length > 60) clean = clean.Substring(0, 59) + "…";
        return clean.Length == 0 ? "a new program" : $"\"{clean}\"";
    }

    static void ComposeStartFailure(AntivirusScanReport r)
    {
        r.Outcome = "failed";
        r.Tone = "info";
        r.Badge = "NOT FINISHED";
        r.Headline = r.Auto ? "The new install check could not start" : "The scan could not start";
        r.Summary = r.Auto
            ? $"The protection scan tool was not found or did not start on this PC, so the new installation {NewInstallSubject(r.Label)} was not checked. Nothing was changed. " +
              "You can still start a scan from the Antivirus page."
            : "The protection scan tool was not found or did not start on this PC. Nothing was changed. " +
              "You can still start a scan from the Antivirus page.";
    }

    static void ComposeStopped(AntivirusScanReport r)
    {
        r.Outcome = "stopped";
        r.Tone = "info";
        r.Badge = "STOPPED";
        r.Headline = "Scan stopped";
        r.Summary = $"You stopped the {r.KindLabel.ToLowerInvariant()} before it finished, and protection stopped scanning too. " +
                    "Anything it already flagged is listed below." +
                    (r.AuditTotal > 0 ? " Vitals deep checks still ran and are shown below." : "") +
                    " Nothing else was changed.";
    }

    static string SnapshotOutput(StringBuilder stdout, StringBuilder stderr)
    {
        string text;
        lock (stdout) text = stdout.ToString();
        string err;
        lock (stderr) err = stderr.ToString();
        return string.IsNullOrWhiteSpace(text) ? err : text;
    }

    static string LastLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var line = text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim())
            .LastOrDefault(l => l.Length > 0);
        if (line == null) return "";
        return line.Length > 200 ? line.Substring(0, 199) + "…" : line;
    }

    static int SafeExitCode(Process process)
    {
        try { return process.ExitCode; } catch { return -1; }
    }

    static string KindKey(AntivirusScanKind kind) => kind switch
    {
        AntivirusScanKind.Full => "full",
        AntivirusScanKind.Folder => "folder",
        _ => "quick"
    };

    static string KindLabel(AntivirusScanKind kind) => kind switch
    {
        AntivirusScanKind.Full => "Full scan",
        AntivirusScanKind.Folder => "Folder scan",
        _ => "Quick scan"
    };

    // ------------------------------------------------------------------ state helpers

    static void SetPhase(string phase)
    {
        lock (Gate)
        {
            if (_status == null || !_status.Running || _status.Stopping) return;
            _status.Phase = phase;
        }
        FireChanged();
    }

    static void FireChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    static void EnsureLoadedLocked()
    {
        if (_lastLoaded) return;
        _lastLoaded = true;
        try
        {
            if (!File.Exists(ReportPath)) return;
            var loaded = JsonSerializer.Deserialize<AntivirusScanReport>(File.ReadAllText(ReportPath));
            if (loaded == null) return;
            loaded.Detections ??= new List<AntivirusDetection>();
            loaded.Audit ??= new List<AntivirusAuditItem>();
            _last = loaded;
        }
        catch { }
    }

    static void SaveReport(AntivirusScanReport report)
    {
        try
        {
            Directory.CreateDirectory(StateStore.Root);
            string json = JsonSerializer.Serialize(report, JsonOptions);
            string temp = ReportPath + ".tmp";
            File.WriteAllText(temp, json, Utf8NoBom);
            File.Move(temp, ReportPath, true);
        }
        catch { }
    }

    static void RecordHistory(AntivirusScanReport r)
    {
        string kind = r.Auto ? "New install scan" : r.KindLabel;
        string label = string.IsNullOrWhiteSpace(r.Label) ? "New install" : r.Label.Trim();
        if (label.Length > 56) label = label.Substring(0, 55) + "…";
        string title;
        string detail;

        switch (r.Outcome)
        {
            case "clean":
                title = $"{kind} found no threats";
                var parts = new List<string>();
                if (r.Auto) parts.Add(label); else parts.Add(r.ScopeText);
                parts.Insert(0, r.DurationText);
                if (r.AuditReview > 0)
                    parts.Add(r.AuditReview == 1 ? "1 deep check to review" : $"{r.AuditReview} deep checks to review");
                if (r.AuditNotice > 0)
                    parts.Add(r.AuditNotice == 1 ? "1 note" : $"{r.AuditNotice} notes");
                if (r.AuditLimited > 0)
                    parts.Add(r.AuditLimited == 1 ? "1 deep check needs admin" : $"{r.AuditLimited} deep checks need admin");
                if (r.AuditUnknown > 0)
                    parts.Add(r.AuditUnknown == 1 ? "1 deep check unreadable" : $"{r.AuditUnknown} deep checks unreadable");
                if (r.AuditGood > 0 && r.AuditReview == 0 && r.AuditLimited == 0 && r.AuditUnknown == 0)
                    parts.Add("deep checks clear");
                detail = string.Join(" · ", parts);
                break;
            case "handled":
                title = r.Detections.Count == 1
                    ? $"{kind}: Protection handled 1 item"
                    : $"{kind}: Protection handled {r.Detections.Count} items";
                detail = string.Join(" · ", r.Detections.Take(2).Select(d => $"{d.Title} ({d.Badge.ToLowerInvariant()})"));
                if (r.Auto) detail = $"{label} · {detail}";
                break;
            case "review":
                title = r.Detections.Count > 0
                    ? (r.Detections.Count == 1 ? $"{kind} found 1 item to review" : $"{kind} found {r.Detections.Count} items to review")
                    : $"{kind} has a result to review";
                detail = r.Detections.Count > 0
                    ? string.Join(" · ", r.Detections.Take(2).Select(d => $"{d.Title} ({d.Badge.ToLowerInvariant()})"))
                    : "Review the details in system protection settings.";
                if (r.Auto) detail = $"{label} · {detail}";
                break;
            case "stopped":
                title = $"{kind} stopped";
                detail = $"Stopped after {r.DurationText}" + (r.Auto ? $" · {label}" : "");
                break;
            default:
                title = $"{kind} could not finish";
                detail = "The scan did not complete." + (r.Auto ? $" · {label}" : "");
                break;
        }

        try { HistoryStore.Record("scan", title, detail, "Antivirus"); } catch { }
    }
}
