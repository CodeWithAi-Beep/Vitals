using System.IO;
using System.Text.Json;

namespace Vitals.Core;

public sealed class DisabledStartup
{
    public string Name { get; set; }
    public string Command { get; set; }
    public string Source { get; set; }
    public string Kind { get; set; }
    public string Hive { get; set; }
    public string KeyPath { get; set; }
    public string ValueName { get; set; }
    public string FilePath { get; set; }
    public string BackupPath { get; set; }
}

public sealed class ServiceChange
{
    public string Key { get; set; }
    public string Display { get; set; }
    public uint OriginalStart { get; set; }
    public bool WasRunning { get; set; }
}

public sealed class ParkedApp
{
    public int Pid { get; set; }
    public string Name { get; set; }
    public long StartedAtTicks { get; set; }
}

public sealed class GamingSession
{
    public bool Active { get; set; }
    public string PreviousPlan { get; set; }
    public bool PlanChanged { get; set; }
    public int GameModeOriginal { get; set; } = -1;
    public int CaptureOriginal { get; set; } = -1;
    public int DvrOriginal { get; set; } = -1;

    // True when the registry value was absent before we boosted, so ending the
    // session must delete it rather than leave our value behind.
    public bool GameModeAbsent { get; set; }
    public bool CaptureAbsent { get; set; }
    public bool DvrAbsent { get; set; }

    public List<string> ClosedApps { get; set; } = new();
    public List<ParkedApp> ParkedApps { get; set; } = new();
    public DateTime StartedAt { get; set; }
    public string Game { get; set; }
    public long FreedRam { get; set; }
}

/// <summary>Summary of the last completed gaming session, shown on the page.</summary>
public sealed class GamingLastSession
{
    public DateTime EndedAt { get; set; }
    public int DurationMinutes { get; set; }
    public long FreedRam { get; set; }
    public int ClosedApps { get; set; }
    public int ParkedApps { get; set; }
    public int SettingsRestored { get; set; }
    public bool PlanRestored { get; set; }
    public bool Interrupted { get; set; }
    public string Game { get; set; }
}

public sealed class AppState
{
    public string Theme { get; set; } = "aurora";
    public string ThemeMode { get; set; } = "system";
    public string BoostMode { get; set; } = "park";

    // Closing the main window keeps Vitals in the notification area by default;
    // the setting can be turned off from Settings.
    public bool TrayEnabled { get; set; } = true;

    // Background install checks are on by default: while Vitals is running it
    // notices new programs and asks Windows Defender to scan their folders,
    // pausing during Gaming Mode and on battery.
    public bool InstallWatch { get; set; } = true;

    // Intrusion watch is on by default too: while Vitals runs it reads
    // Windows' own signals for remote access, unexpected sign-ins, new local
    // administrators and new background services. Read-only, paused during
    // Gaming Mode and on battery.
    public bool IntrusionWatch { get; set; } = true;

    public List<DisabledStartup> DisabledStartup { get; set; } = new();
    public List<ServiceChange> ServiceChanges { get; set; } = new();
    public GamingSession Gaming { get; set; } = new();
    public GamingLastSession LastSession { get; set; }
}

public static class StateStore
{
    static readonly object Gate = new();
    static AppState _state;

    public static string Root => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vitals");

    public static string DisabledStartupDir => Path.Combine(Root, "startup");

    public static AppState State => _state ??= Load();

    static AppState Load()
    {
        try
        {
            var path = Path.Combine(Root, "state.json");
            if (File.Exists(path))
            {
                var state = JsonSerializer.Deserialize<AppState>(File.ReadAllText(path));
                if (state != null) return state;
            }
        }
        catch { }
        return new AppState();
    }

    public static void Save()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Root);
                var json = JsonSerializer.Serialize(State, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(Path.Combine(Root, "state.json"), json);
            }
            catch { }
        }
    }
}
