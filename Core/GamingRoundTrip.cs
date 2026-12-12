using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>
/// Exercises the gaming boost / revert round-trip and reports whether every
/// setting Vitals touched is back to its original state. Used by --gamingtest.
/// </summary>
public static class GamingRoundTrip
{
    const string GameBarKey = @"Software\Microsoft\GameBar";
    const string DvrKey = @"System\GameConfigStore";
    const string CaptureKey = @"Software\Microsoft\Windows\CurrentVersion\GameDVR";

    public static void Run()
    {
        var log = new StringBuilder();
        void Line(string text = "") => log.AppendLine(text);

        // A round-trip changes the saved session while it runs. Keep the real
        // file so testing never replaces the user's last-session summary.
        string statePath = null;
        string stateBackup = null;
        try
        {
            statePath = Path.Combine(StateStore.Root, "state.json");
            if (File.Exists(statePath)) stateBackup = File.ReadAllText(statePath);
        }
        catch { }

        try
        {
            Line($"VITALS GAMING ROUND-TRIP  {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            Line($"Elevated: {Admin.IsElevated}");
            Line();

            if (GamingMode.IsActive)
            {
                Line("RESULT: SKIPPED - end the active gaming session first");
                return;
            }

            // Snapshot the original state so we can prove it comes back.
            var before = Snapshot();
            Line("BEFORE");
            foreach (var e in before) Line($"  {e.Key,-24} = {e.Value}");
            Line();

            // A throwaway process proves the park / unpark half of the session.
            Process child = null;
            try
            {
                child = Process.Start(new ProcessStartInfo("cmd.exe", "/c timeout /t 30 /nobreak >nul")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                });
            }
            catch { }

            var group = new ProcessGroup { Name = "parktest", DisplayName = "Park test", Protected = false };
            if (child != null) group.Pids.Add(child.Id);

            Line("BOOST");
            var result = GamingMode.Apply(
                child == null ? Array.Empty<ProcessGroup>() : new[] { group },
                park: true, "park round-trip");
            Line($"  PlanChanged={result.PlanChanged}  FreedRam={Fmt.Bytes(result.FreedRam)}  " +
                 $"GameMode={result.GameMode}  CaptureOff={result.CaptureOff}");
            Line($"  ParkMode={result.ParkMode}  ParkedApps={result.ParkedApps}  ParkSkipped={result.ParkSkipped}");
            if (child != null) Line($"  child parked={ProcessPark.IsParked(child.Id)}");
            foreach (var e in Snapshot()) Line($"  {e.Key,-24} = {e.Value}");
            Line();

            Line("REVERT");
            var revert = GamingMode.Revert();
            Line($"  settings restored={revert.SettingsRestored}  plan restored={revert.PlanRestored}  " +
                 $"parked restored={revert.ParkedRestored}");
            if (child != null) Line($"  child cleared={!ProcessPark.IsParked(child.Id)}");
            foreach (var e in Snapshot()) Line($"  {e.Key,-24} = {e.Value}");
            Line();

            try { if (child != null) { child.Kill(); child.WaitForExit(2000); } } catch { }

            // Compare against the original snapshot.
            var after = Snapshot();
            int mismatches = 0;
            Line("COMPARISON");
            foreach (var pair in before)
            {
                var now = after.Where(a => a.Key == pair.Key).Select(a => a.Value).FirstOrDefault() ?? "<MISSING>";
                bool same = now == pair.Value;
                if (!same) mismatches++;
                Line($"  {(same ? "OK  " : "DIFF")}  {pair.Key,-24} was '{pair.Value}'  now '{now}'");
            }

            Line();
            Line(mismatches == 0
                ? "RESULT: OK - every setting returned to its original state"
                : $"RESULT: FAILED - {mismatches} setting(s) did not return to original");
        }
        catch (Exception ex)
        {
            Line("RESULT: FAILED");
            Line(ex.ToString());
        }
        finally
        {
            // Put the user's real session summary back exactly as it was.
            try
            {
                if (statePath != null)
                {
                    if (stateBackup != null) File.WriteAllText(statePath, stateBackup);
                    else if (File.Exists(statePath)) File.Delete(statePath);
                }
            }
            catch { }

            try
            {
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "vitals-gamingtest.txt"), log.ToString());
            }
            catch { }
        }

        try
        {
            if (Native.AttachConsole(-1))
            {
                var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
                Console.SetOut(stdout);
                Console.Write(log.ToString());
            }
        }
        catch { }
    }

    static List<(string Key, string Value)> Snapshot()
    {
        var list = new List<(string, string)>
        {
            ( "AutoGameModeEnabled", Read(GameBarKey, "AutoGameModeEnabled") ),
            ( "GameDVR_Enabled", Read(DvrKey, "GameDVR_Enabled") ),
            ( "AppCaptureEnabled", Read(CaptureKey, "AppCaptureEnabled") ),
            ("PowerPlan", Tweaks.GetActivePowerPlan() ?? "<unavailable>")
        };
        return list;
    }

    static string Read(string path, string name)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(path);
            var value = key?.GetValue(name);
            return value == null ? "<absent>" : Convert.ToString(value);
        }
        catch { return "<error>"; }
    }
}