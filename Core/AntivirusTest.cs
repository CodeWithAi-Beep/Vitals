using System.Diagnostics;
using System.IO;
using System.Text;

namespace Vitals.Core;

/// <summary>
/// Internal EICAR verification, only runnable with the explicit --avtest flag
/// and only with the PC owner's consent. It writes the industry-standard,
/// harmless EICAR test string to a temporary folder, scans that folder through
/// the normal AntivirusScanner path, records what Defender and the report did,
/// then removes the folder. Defender's real-time protection may quarantine the
/// test file immediately, which is also recorded.
/// </summary>
public static class AntivirusTest
{
    public static void Run(bool consent)
    {
        var log = new StringBuilder();
        void Line(string text = "") => log.AppendLine(text);

        if (!consent)
        {
            Line("VITALS ANTIVIRUS TEST (EICAR)");
            Line("RESULT: REFUSED - run with --avtest --eicar-consent after the PC owner agrees");
            try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-avtest.txt"), log.ToString()); } catch { }
            return;
        }

        string folder = Path.Combine(Path.GetTempPath(),
            "vitals-avtest-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        string sample = Path.Combine(folder, "eicar-test.com");
        bool ok = false;

        try
        {
            Line("VITALS ANTIVIRUS TEST (EICAR)");
            Line($"consent=True started={DateTime.Now:HH:mm:ss}");
            string engine = AntivirusScanner.FindEngine(out string engineVersion);
            Line($"engine={engine ?? "not found"} version={engineVersion}");

            Directory.CreateDirectory(folder);
            DateTime beforeWrite = DateTime.Now;
            try
            {
                File.WriteAllText(sample, AntivirusScanner.EicarSignature, new ASCIIEncoding());
                Line("eicar written=True");
            }
            catch (Exception ex)
            {
                Line($"eicar write failed: {ex.GetType().Name} {ex.Message}");
            }
            Line($"exists after write={File.Exists(sample)}");
            Thread.Sleep(300);

            if (!AntivirusScanner.Start(AntivirusScanKind.Folder, folder, out string error))
            {
                Line($"start failed: {error}");
            }
            else
            {
                var clock = Stopwatch.StartNew();
                while (AntivirusScanner.IsScanning && clock.Elapsed < TimeSpan.FromMinutes(5))
                    Thread.Sleep(250);

                Line($"scan finished={!AntivirusScanner.IsScanning} in {clock.Elapsed.TotalSeconds:0.0}s");
                var report = AntivirusScanner.LastReport;
                if (report != null)
                {
                    Line($"report kind={report.Kind} target={report.Target} outcome={report.Outcome} " +
                         $"tone={report.Tone} badge={report.Badge} exit={report.ExitCode}");
                    Line($"headline={report.Headline}");
                    Line($"summary={report.Summary}");
                    Line($"note={report.Note}");
                    Line($"detections={report.Detections.Count} audit={report.AuditTotal} good={report.AuditGood} " +
                         $"notice={report.AuditNotice} review={report.AuditReview} limited={report.AuditLimited} " +
                         $"unknown={report.AuditUnknown}");
                    foreach (var d in report.Detections)
                        Line($"  DETECTION {d.Title} [{d.Badge}/{d.State}] {d.Detail}");
                    foreach (var a in report.Audit)
                        Line($"  AUDIT [{a.State}/{a.Badge}] {a.Title} - {a.Detail}");
                    ok = report.Detections.Count > 0 && report.Outcome is "handled" or "review";
                }
            }

            // Defender's own detection rows for the window are useful evidence
            // even if real-time protection caught the test file first.
            var since = AntivirusProbe.ReadDetectionsSince(beforeWrite.AddSeconds(-2));
            Line($"defender detections in window={(since == null ? "unreadable" : since.Count.ToString())}");
            if (since != null)
            {
                foreach (var d in since.Take(3))
                    Line($"  WMI {d.Title} [{d.Badge}/{d.State}] {d.Detail}");
                if (since.Count > 0) ok = true;
            }
            if (!File.Exists(sample)) Line("eicar no longer on disk (Defender handled it)");
        }
        catch (Exception ex)
        {
            Line("TEST ERROR: " + ex);
        }
        finally
        {
            try { if (File.Exists(sample)) File.Delete(sample); } catch { }
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch { }
        }

        Line(ok ? "RESULT: OK" : "RESULT: NO DETECTION RECORDED");
        try { File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-avtest.txt"), log.ToString()); } catch { }
    }
}
