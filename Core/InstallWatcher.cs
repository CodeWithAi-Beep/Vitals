using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>One entry from Windows' uninstall list, as read (never written) by the watch.</summary>
public sealed class InstalledEntry
{
    public string DisplayName { get; set; }
    public string Publisher { get; set; }
    public string Version { get; set; }
    public string InstallLocation { get; set; }
    public string InstallDate { get; set; }
    public string DisplayIcon { get; set; }
    public string UninstallString { get; set; }
    public bool SystemComponent { get; set; }
    public string ParentKeyName { get; set; }
    public string ReleaseType { get; set; }
}

/// <summary>A folder waiting for a quiet Defender folder scan.</summary>
public sealed class InstallScanJob
{
    public string Folder { get; set; }
    public string Label { get; set; }
    public string Source { get; set; } = "folder"; // registry / folder
    public DateTime QueuedAt { get; set; }
}

/// <summary>A calm notice raised only when an automatic install check found something.</summary>
public sealed class InstallFinding
{
    public string Title { get; set; }
    public string Message { get; set; }
    public string Toast { get; set; }
    public bool Review { get; set; }
    public string Label { get; set; }
    public string Folder { get; set; }
    public string Threat { get; set; }
}

/// <summary>
/// Install Watcher: notices programs installed while Vitals is running and asks
/// Windows Defender (through AntivirusScanner) to check the new app folder.
/// It watches the uninstall lists (HKCU/HKLM, 64 and 32-bit), Windows
/// Installer events and the top level of the usual program folders. It is
/// read-only: Vitals never deletes a file or changes an install, and it shows
/// a notice only when Defender flags something or a deep check wants a look.
/// Checks are deferred while Gaming Mode is on or while the PC runs on battery.
/// </summary>
public static class InstallWatcher
{
    const int TickMs = 12000;
    const int FolderSettleSeconds = 7;
    const int RecentScanMinutes = 15;
    const int MaxQueue = 16;
    const int MaxSeenFolders = 64;

    static readonly object Gate = new();
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly UTF8Encoding Utf8NoBom = new(false);

    static WatchFile _file;
    static bool _started;
    static bool _monitoring;
    static int _ticking;
    static bool _dirty;
    static bool _scanSubscribed;
    static Timer _timer;
    static readonly List<FileSystemWatcher> Watchers = new();
    static readonly List<SeenFolder> FoldersSeen = new();
    static readonly List<MsiNotice> PendingMsi = new();
    static readonly HashSet<string> RecentRegistryNames = new(StringComparer.OrdinalIgnoreCase);
    static InstallScanJob _activeJob;
    static DateTime _lastMsiCheckUtc = DateTime.UtcNow.AddSeconds(-2);
    static DateTime? _lastPolledAt;
    static string _pauseReason;

    sealed class WatchFile
    {
        public bool BaselineReady { get; set; }
        public DateTime BaselineAt { get; set; }
        public Dictionary<string, InstalledEntry> Installs { get; set; } = new();
        public List<InstallScanJob> Queue { get; set; } = new();
        public Dictionary<string, DateTime> RecentScanned { get; set; } = new();
        public string NotifiedAuditSig { get; set; }
    }

    sealed class SeenFolder
    {
        public string Folder { get; set; }
        public DateTime SeenUtc { get; set; }
        public int WaitRounds { get; set; }
    }

    sealed class MsiNotice
    {
        public string Name { get; set; }
        public DateTime SeenUtc { get; set; }
    }

    enum QueueOutcome
    {
        Queued,
        Merged,
        Duplicate
    }

    // ------------------------------------------------------------------ public surface

    /// <summary>Raised when the watch status changes (start, pause, queue, progress).</summary>
    public static event Action Changed;

    /// <summary>Raised only for a real finding from an automatic install check.</summary>
    public static event Action<InstallFinding> Finding;

    public static bool Enabled => StateStore.State.InstallWatch;

    public static string StatePath => Path.Combine(StateStore.Root, "install-watch.json");

    public static bool IsStarted
    {
        get { lock (Gate) return _started; }
    }

    public static string PauseReason
    {
        get { lock (Gate) return _pauseReason; }
    }

    public static bool IsPaused
    {
        get { lock (Gate) return _pauseReason != null; }
    }

    public static int PendingCount
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _file.Queue?.Count ?? 0;
            }
        }
    }

    public static string ActiveLabel
    {
        get
        {
            lock (Gate) return _activeJob?.Label;
        }
    }

    public static string ActiveFolder
    {
        get
        {
            lock (Gate) return _activeJob?.Folder;
        }
    }

    public static DateTime? BaselineAt
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _file.BaselineReady ? _file.BaselineAt : null;
            }
        }
    }

    public static int BaselineCount
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _file.Installs?.Count ?? 0;
            }
        }
    }

    public static DateTime? LastPolledAt
    {
        get { lock (Gate) return _lastPolledAt; }
    }

    /// <summary>One-line status for the tray menu and settings.</summary>
    public static string StatusShort
    {
        get
        {
            if (!Enabled) return "Install watch: off";
            lock (Gate)
            {
                if (!_started) return "Install watch: on";
                if (_pauseReason != null) return $"Install watch: paused ({_pauseReason})";
                int pending = _file?.Queue?.Count ?? 0;
                if (_activeJob != null) return $"Install watch: checking {_activeJob.Label}";
                if (pending > 0) return $"Install watch: {pending} waiting";
                return "Install watch: watching";
            }
        }
    }

    /// <summary>Wakes the watcher for a mode change (used after gaming ends).</summary>
    public static void Nudge()
    {
        if (!IsStarted || !Enabled) return;
        ThreadPool.QueueUserWorkItem(_ => Tick());
    }

    // ------------------------------------------------------------------ lifecycle

    /// <summary>Starts the watcher if the setting is on. Safe to call more than once.</summary>
    public static void Start()
    {
        bool enabled = Enabled;
        lock (Gate)
        {
            if (_started) return;
            _started = true;
            EnsureLoadedLocked();
            _pauseReason = null;
            _lastMsiCheckUtc = DateTime.UtcNow.AddSeconds(-2);
        }
        if (enabled) BeginMonitoring();
        FireChanged();
    }

    /// <summary>Stops timers and folder watchers and saves the watch state.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (!_started) return;
            _started = false;
            _pauseReason = null;
        }
        EndMonitoring();
        lock (Gate)
        {
            _activeJob = null;
            if (_scanSubscribed)
            {
                AntivirusScanner.Changed -= OnScannerChanged;
                _scanSubscribed = false;
            }
            _dirty = true;
            SaveLocked();
        }
        FireChanged();
    }

    /// <summary>Turns background install checks on or off and remembers the choice.</summary>
    public static void SetEnabled(bool enabled)
    {
        bool changed = StateStore.State.InstallWatch != enabled;
        if (changed)
        {
            StateStore.State.InstallWatch = enabled;
            StateStore.Save();
        }

        if (enabled)
        {
            lock (Gate) EnsureLoadedLocked();
            lock (Gate)
            {
                if (!_started)
                {
                    _started = true;
                    _pauseReason = null;
                    _lastMsiCheckUtc = DateTime.UtcNow.AddSeconds(-2);
                }
            }
            BeginMonitoring();
            Nudge();
        }
        else
        {
            EndMonitoring();
            lock (Gate) _pauseReason = null;
            if (_activeJob != null && AntivirusScanner.IsScanning && AntivirusScanner.Status?.Auto == true)
            {
                try { AntivirusScanner.RequestStop(); } catch { }
            }
        }
        FireChanged();
    }

    static void BeginMonitoring()
    {
        lock (Gate)
        {
            if (_monitoring) return;
            _monitoring = true;
        }

        CreateWatchers();
        if (!_scanSubscribed)
        {
            AntivirusScanner.Changed += OnScannerChanged;
            _scanSubscribed = true;
        }

        try { _timer?.Dispose(); } catch { }
        _timer = new Timer(_ => Tick(), null, 900, TickMs);
    }

    static void EndMonitoring()
    {
        lock (Gate)
        {
            if (!_monitoring) return;
            _monitoring = false;
        }
        try { _timer?.Dispose(); } catch { }
        _timer = null;
        DisposeWatchers();
    }

    static void CreateWatchers()
    {
        DisposeWatchers();
        foreach (string dir in WatchRoots())
        {
            try
            {
                if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) continue;
                string root = dir;
                var watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.DirectoryName,
                    Filter = "*",
                    InternalBufferSize = 8192
                };
                watcher.Created += (_, e) => OnFolderCreated(root, e.FullPath);
                watcher.Error += (_, _) => { };
                watcher.EnableRaisingEvents = true;
                lock (Gate) Watchers.Add(watcher);
            }
            catch { }
        }
    }

    static void DisposeWatchers()
    {
        List<FileSystemWatcher> old;
        lock (Gate)
        {
            old = new List<FileSystemWatcher>(Watchers);
            Watchers.Clear();
        }
        foreach (var watcher in old)
        {
            try { watcher.EnableRaisingEvents = false; } catch { }
            try { watcher.Dispose(); } catch { }
        }
    }

    static IEnumerable<string> WatchRoots()
    {
        var roots = new List<string>();
        void Add(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try { dir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return; }
            if (!roots.Contains(dir, StringComparer.OrdinalIgnoreCase)) roots.Add(dir);
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
        return roots;
    }

    static List<string> AllowedScanRoots()
    {
        var roots = new List<string>();
        void Add(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try { dir = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
            catch { return; }
            if (!roots.Contains(dir, StringComparer.OrdinalIgnoreCase)) roots.Add(dir);
        }

        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
        Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"));
        Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
        return roots;
    }

    // ------------------------------------------------------------------ tick

    static void Tick()
    {
        bool fire = false;
        if (!IsStarted || !Enabled) return;
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            string pause = ComputePause();
            lock (Gate)
            {
                if (pause != _pauseReason)
                {
                    _pauseReason = pause;
                    fire = true;
                }
            }

            if (_activeJob != null && !AntivirusScanner.IsScanning)
                CompleteActiveJob();

            if (pause == null)
            {
                // Installer events first so the uninstall poll right after can
                // match them; folder hits wait a few seconds for files to land.
                var msiNames = PollInstallerEvents();
                var addedNames = PollInstalls();
                MatchMsi(msiNames, addedNames, ref fire);
                if (PumpFolders()) fire = true;
                if (PumpQueue()) fire = true;
                lock (Gate) _lastPolledAt = DateTime.Now;
            }

            lock (Gate) SaveIfDirtyLocked();
            if (fire) FireChanged();
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _ticking, 0);
        }
    }

    static string ComputePause()
    {
        try
        {
            if (GamingMode.IsActive) return "Gaming Mode is on";
        }
        catch { }
        try
        {
            if (SystemParameters.PowerLineStatus == PowerLineStatus.Offline) return "on battery";
        }
        catch { }
        return null;
    }

    static void KickTick()
    {
        if (!IsStarted || !Enabled) return;
        ThreadPool.QueueUserWorkItem(_ => Tick());
    }

    // ------------------------------------------------------------------ folder events

    static void OnFolderCreated(string root, string fullPath)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(fullPath)) return;
            string name = Path.GetFileName(fullPath);
            if (string.IsNullOrWhiteSpace(name)) return;
            if (name.StartsWith("{") || name.StartsWith("~") || name.StartsWith("$") || name.StartsWith(".")) return;
            if (name.StartsWith("MSI", StringComparison.OrdinalIgnoreCase)) return;
            if (Guid.TryParse(name, out _)) return;
            if (IgnoredFolderNames.Contains(name)) return;
            if (!Directory.Exists(fullPath)) return;
            if (!IsSafeAppFolder(fullPath)) return;
            if (!IsSeverableFolder(fullPath, root)) return;

            lock (Gate)
            {
                if (FoldersSeen.Any(f => string.Equals(f.Folder, fullPath, StringComparison.OrdinalIgnoreCase))) return;
                FoldersSeen.Add(new SeenFolder { Folder = NormalizeFolder(fullPath), SeenUtc = DateTime.UtcNow });
                if (FoldersSeen.Count > MaxSeenFolders)
                    FoldersSeen.RemoveRange(0, FoldersSeen.Count - MaxSeenFolders);
            }
        }
        catch { }
    }

    static readonly HashSet<string> IgnoredFolderNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "WindowsApps", "ModifiableWindowsApps", "Common Files", "Uninstall Information",
        "Windows NT", "Internet Explorer", "Windows Defender", "Windows Defender Advanced Threat Protection",
        "WindowsPowerShell", "Reference Assemblies", "Windows Mail", "Windows Media Player",
        "Windows Multimedia Platform", "Windows Photo Viewer", "Windows Portable Devices",
        "Windows Security", "Windows Sidebar", "Windows System", "dotnet", "Temp"
    };

    static readonly HashSet<string> IgnoredProgramDataNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Package Cache", "Microsoft", "Packages", "USOShared", "USOPrivate", "Windows Defender",
        "Windows Defender Advanced Threat Protection", "Windows Security", "System32", "Temp"
    };

    /// <summary>
    /// True for a real application folder we are allowed to hand to Defender:
    /// under Program Files, Program Files (x86), LocalAppData\Programs or a
    /// sensible corner of ProgramData. Never a drive root, Windows, a profile
    /// root, a shared containers folder or something reached through a junction.
    /// </summary>
    public static bool IsSafeAppFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return false;
            string full = Path.GetFullPath(folder.Trim().Trim('"'));
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length <= 3) return false;
            string volumeRoot = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(volumeRoot) || SamePath(full, volumeRoot.TrimEnd('\\', '/'))) return false;
            if (!Directory.Exists(full)) return false;

            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (!string.IsNullOrWhiteSpace(windows))
            {
                string win = windows.TrimEnd('\\', '/');
                if (SamePath(full, win) || IsUnder(full, win)) return false;
            }

            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (!string.IsNullOrWhiteSpace(profile) && SamePath(full, profile.TrimEnd('\\', '/'))) return false;

            try
            {
                var attrs = File.GetAttributes(full);
                if ((attrs & FileAttributes.ReparsePoint) != 0) return false;
            }
            catch { return false; }

            string localPrograms = null;
            try
            {
                localPrograms = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs")
                    .TrimEnd('\\', '/');
            }
            catch { }

            string programData = null;
            try
            {
                programData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)
                    .TrimEnd('\\', '/');
            }
            catch { }

            foreach (string allowed in AllowedScanRoots())
            {
                if (string.IsNullOrWhiteSpace(allowed)) continue;
                if (SamePath(full, allowed)) return false;
                if (!IsUnder(full, allowed)) continue;

                string relative = full.Substring(allowed.Length).TrimStart('\\', '/');
                if (relative.Length == 0) return false;
                var parts = relative.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 0) return false;

                if (!string.IsNullOrWhiteSpace(localPrograms) && SamePath(allowed, localPrograms))
                    return parts.Length <= 3;

                if (!string.IsNullOrWhiteSpace(programData) && SamePath(allowed, programData))
                {
                    if (parts.Length > 2) return false;
                    return !IgnoredProgramDataNames.Contains(parts[0]);
                }

                // Program Files and Program Files (x86)
                return parts.Length <= 4;
            }
            return false;
        }
        catch { return false; }
    }

    static bool IsSeverableFolder(string folder, string root)
    {
        // Only a direct child of one of the roots is treated as a new app folder.
        try
        {
            string parent = Path.GetDirectoryName(folder.TrimEnd('\\', '/'));
            return !string.IsNullOrWhiteSpace(parent) && SamePath(parent, root);
        }
        catch { return false; }
    }

    static bool PumpFolders()
    {
        bool changed = false;
        var ready = new List<SeenFolder>();
        var now = DateTime.UtcNow;

        lock (Gate)
        {
            foreach (var seen in FoldersSeen.ToList())
            {
                if ((now - seen.SeenUtc).TotalSeconds < FolderSettleSeconds) continue;
                FoldersSeen.Remove(seen);
                ready.Add(seen);
            }
        }

        foreach (var seen in ready)
        {
            string folder = NormalizeFolder(seen.Folder);
            if (folder == null) continue;

            bool exists = false;
            bool hasFiles = false;
            try
            {
                exists = Directory.Exists(folder);
                if (exists) hasFiles = Directory.EnumerateFileSystemEntries(folder).Any();
            }
            catch { }

            if (!exists || !IsSafeAppFolder(folder)) continue;

            if (!hasFiles)
            {
                // The folder was just created; give the installer time to write.
                if (seen.WaitRounds < 5)
                {
                    seen.WaitRounds++;
                    seen.SeenUtc = DateTime.UtcNow;
                    lock (Gate)
                    {
                        if (!FoldersSeen.Any(f => string.Equals(f.Folder, folder, StringComparison.OrdinalIgnoreCase)))
                            FoldersSeen.Add(seen);
                    }
                }
                continue;
            }

            string label = Path.GetFileName(folder);
            QueueOutcome outcome;
            lock (Gate)
            {
                EnsureLoadedLocked();
                outcome = QueueJobLocked(folder, label, "folder");
            }
            if (outcome == QueueOutcome.Queued)
            {
                changed = true;
                try
                {
                    HistoryStore.Record("install", $"New program folder: {CleanLabel(label, 60)}",
                        $"{folder} · checking it with Windows Defender.", "Install watch");
                }
                catch { }
            }
        }

        return changed;
    }

    // ------------------------------------------------------------------ uninstall lists

    static List<string> PollInstalls()
    {
        var now = ReadInstalledPrograms();
        if (now == null) return null;

        var added = new List<InstalledEntry>();
        var records = new List<(string title, string detail)>();

        lock (Gate)
        {
            EnsureLoadedLocked();

            if (RecentRegistryNames.Count > 64)
            {
                foreach (string old in RecentRegistryNames.Take(RecentRegistryNames.Count - 64).ToList())
                    RecentRegistryNames.Remove(old);
            }

            if (!_file.BaselineReady || _file.Installs == null || _file.Installs.Count == 0)
            {
                _file.Installs = new Dictionary<string, InstalledEntry>(now, StringComparer.OrdinalIgnoreCase);
                _file.BaselineReady = true;
                _file.BaselineAt = DateTime.Now;
                _dirty = true;
                _lastPolledAt = DateTime.Now;
                return added.Select(e => e.DisplayName.Trim()).ToList();
            }

            var previous = _file.Installs;
            bool same = previous.Count == now.Count;
            if (same)
            {
                foreach (var pair in now)
                {
                    if (!previous.TryGetValue(pair.Key, out var old) || !SameEntry(old, pair.Value))
                    {
                        same = false;
                        break;
                    }
                }
            }

            if (!same)
            {
                foreach (var pair in now)
                {
                    if (!previous.ContainsKey(pair.Key)) added.Add(pair.Value);
                }

                _file.Installs = new Dictionary<string, InstalledEntry>(now, StringComparer.OrdinalIgnoreCase);
                _dirty = true;
            }
            _lastPolledAt = DateTime.Now;

            foreach (var entry in added)
            {
                if (!IsInterestingInstall(entry)) continue;
                string name = entry.DisplayName.Trim();
                RecentRegistryNames.Add(name);
                string folder = ResolveInstallFolder(entry);
                string detailLead = InstallDetail(entry);

                if (folder != null)
                {
                    var outcome = QueueJobLocked(folder, name, "registry");
                    if (outcome == QueueOutcome.Queued)
                    {
                        records.Add(($"New program installed: {CleanLabel(name, 60)}",
                            $"{detailLead}Checking its folder with Windows Defender."));
                    }
                }
                else
                {
                    records.Add(($"New program installed: {CleanLabel(name, 60)}",
                        $"{detailLead}No install folder was listed, so there is nothing to folder-scan. Windows Defender real-time protection still watches new files."));
                }
            }
        }

        foreach (var (title, detail) in records)
        {
            try { HistoryStore.Record("install", title, detail, "Install watch"); } catch { }
        }

        return added.Where(IsInterestingInstall).Select(e => e.DisplayName.Trim()).ToList();
    }

    static bool SameEntry(InstalledEntry a, InstalledEntry b) =>
        a != null && b != null &&
        string.Equals(a.DisplayName, b.DisplayName, StringComparison.Ordinal) &&
        string.Equals(a.InstallLocation, b.InstallLocation, StringComparison.Ordinal) &&
        string.Equals(a.Version, b.Version, StringComparison.Ordinal) &&
        string.Equals(a.Publisher, b.Publisher, StringComparison.Ordinal) &&
        string.Equals(a.DisplayIcon, b.DisplayIcon, StringComparison.Ordinal) &&
        string.Equals(a.UninstallString, b.UninstallString, StringComparison.Ordinal) &&
        a.SystemComponent == b.SystemComponent &&
        string.Equals(a.ParentKeyName, b.ParentKeyName, StringComparison.Ordinal) &&
        string.Equals(a.ReleaseType, b.ReleaseType, StringComparison.Ordinal) &&
        string.Equals(a.InstallDate, b.InstallDate, StringComparison.Ordinal);

    /// <summary>Reads every visible uninstall entry. Never writes anything.</summary>
    public static Dictionary<string, InstalledEntry> ReadInstalledPrograms()
    {
        try
        {
            var map = new Dictionary<string, InstalledEntry>(StringComparer.OrdinalIgnoreCase);
            CollectUninstall(RegistryHive.LocalMachine, RegistryView.Registry64, "HKLM64", map);
            CollectUninstall(RegistryHive.LocalMachine, RegistryView.Registry32, "HKLM32", map);
            CollectUninstall(RegistryHive.CurrentUser, RegistryView.Default, "HKCU", map);
            return map;
        }
        catch { return null; }
    }

    static void CollectUninstall(RegistryHive hive, RegistryView view, string tag, Dictionary<string, InstalledEntry> map)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var root = baseKey.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall");
            if (root == null) return;

            foreach (string name in root.GetSubKeyNames())
            {
                try
                {
                    using var key = root.OpenSubKey(name);
                    if (key == null) continue;
                    map[tag + "|" + name] = new InstalledEntry
                    {
                        DisplayName = ReadString(key, "DisplayName"),
                        Publisher = ReadString(key, "Publisher"),
                        Version = ReadString(key, "DisplayVersion"),
                        InstallLocation = ReadString(key, "InstallLocation"),
                        InstallDate = ReadString(key, "InstallDate"),
                        DisplayIcon = ReadString(key, "DisplayIcon"),
                        UninstallString = ReadString(key, "UninstallString"),
                        SystemComponent = IsOne(key, "SystemComponent"),
                        ParentKeyName = ReadString(key, "ParentKeyName"),
                        ReleaseType = ReadString(key, "ReleaseType")
                    };
                }
                catch { }
            }
        }
        catch { }
    }

    static string ReadString(RegistryKey key, string name)
    {
        try
        {
            object value = key.GetValue(name);
            if (value == null) return null;
            string text = value as string ?? Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture);
            return text?.Trim();
        }
        catch { return null; }
    }

    static bool IsOne(RegistryKey key, string name)
    {
        try
        {
            object value = key.GetValue(name);
            if (value == null) return false;
            if (value is int i) return i == 1;
            return string.Equals(value.ToString()?.Trim(), "1", StringComparison.Ordinal);
        }
        catch { return false; }
    }

    static readonly Regex KbPattern = new(@"^KB\d{6,}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static bool IsInterestingInstall(InstalledEntry e)
    {
        if (e == null) return false;
        string name = e.DisplayName?.Trim();
        if (string.IsNullOrWhiteSpace(name)) return false;
        if (e.SystemComponent) return false;
        if (!string.IsNullOrWhiteSpace(e.ParentKeyName)) return false;

        string release = e.ReleaseType ?? "";
        if (release.Contains("Update", StringComparison.OrdinalIgnoreCase) ||
            release.Contains("Hotfix", StringComparison.OrdinalIgnoreCase) ||
            release.Contains("ServicePack", StringComparison.OrdinalIgnoreCase))
            return false;

        if (name.StartsWith("Update for ", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Security Update for ", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Hotfix for ", StringComparison.OrdinalIgnoreCase))
            return false;
        if (KbPattern.IsMatch(name)) return false;
        return true;
    }

    static string InstallDetail(InstalledEntry e)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(e.Publisher)) parts.Add(e.Publisher.Trim());
        if (!string.IsNullOrWhiteSpace(e.Version)) parts.Add($"v{e.Version.Trim()}");
        return parts.Count > 0 ? string.Join(" · ", parts) + " · " : "";
    }

    static string ResolveInstallFolder(InstalledEntry e)
    {
        if (e == null) return null;
        if (TryCandidateFolder(e.InstallLocation, out string folder)) return folder;
        if (TryPathFolder(e.DisplayIcon, stripIconIndex: true, out folder)) return folder;
        if (TryPathFolder(e.UninstallString, stripIconIndex: false, out folder)) return folder;
        return null;
    }

    static bool TryCandidateFolder(string raw, out string folder)
    {
        folder = null;
        try
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string text = Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"').Trim());
            if (text.Length == 0 || !Path.IsPathRooted(text)) return false;
            if (File.Exists(text)) text = Path.GetDirectoryName(text);
            if (string.IsNullOrWhiteSpace(text)) return false;
            string full = NormalizeFolder(text);
            if (full == null || !IsSafeAppFolder(full)) return false;
            folder = full;
            return true;
        }
        catch { return false; }
    }

    static bool TryPathFolder(string raw, bool stripIconIndex, out string folder)
    {
        folder = null;
        try
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string text = raw.Trim();
            if (text.StartsWith("\""))
            {
                int end = text.IndexOf('"', 1);
                if (end > 1) text = text.Substring(1, end - 1);
            }
            else if (stripIconIndex)
            {
                int comma = text.LastIndexOf(',');
                if (comma > 2 && int.TryParse(text.Substring(comma + 1).Trim(), out _))
                    text = text.Substring(0, comma).Trim();
            }
            else
            {
                // An uninstall command: take the executable up to ".exe" if it
                // has arguments after it, otherwise the whole token.
                int exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
                if (exe > 0) text = text.Substring(0, exe + 4);
            }

            text = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
            if (!Path.IsPathRooted(text)) return false;
            if (text.Contains("msiexec", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("rundll32", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("\\Windows\\Installer\\", StringComparison.OrdinalIgnoreCase))
                return false;

            if (File.Exists(text)) text = Path.GetDirectoryName(text);
            if (string.IsNullOrWhiteSpace(text)) return false;
            string full = NormalizeFolder(text);
            if (full == null || !IsSafeAppFolder(full)) return false;
            folder = full;
            return true;
        }
        catch { return false; }
    }

    // ------------------------------------------------------------------ Windows Installer events

    static readonly Regex MsiProduct = new(@"Product:\s*(.+?)\s*--", RegexOptions.Compiled);

    static List<string> PollInstallerEvents()
    {
        var names = new List<string>();
        DateTime since = _lastMsiCheckUtc;
        _lastMsiCheckUtc = DateTime.UtcNow.AddSeconds(-1);
        try
        {
            string stamp = since.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
            string query = "*[System[Provider[@Name='MsiInstaller'] and (EventID=11707 or EventID=11728 or EventID=1033) " +
                           $"and TimeCreated[@SystemTime > '{stamp}']]]";
            using var reader = new EventLogReader(new EventLogQuery("Application", PathType.LogName, query));
            for (int i = 0; i < 12; i++)
            {
                EventRecord record = null;
                try { record = reader.ReadEvent(); } catch { break; }
                if (record == null) break;
                using (record)
                {
                    string message = null;
                    try { message = record.FormatDescription(); } catch { }
                    var match = MsiProduct.Match(message ?? "");
                    if (!match.Success) continue;
                    string product = match.Groups[1].Value.Trim();
                    if (product.Length > 0 && product.Length <= 100) names.Add(product);
                }
            }
        }
        catch { }
        return names;
    }

    static void MatchMsi(List<string> msiNames, List<string> addedNames, ref bool changed)
    {
        if (msiNames == null || msiNames.Count == 0)
        {
            // Nothing new from the Installer; just age out old pending names.
            AgePendingMsi(ref changed);
            return;
        }

        var pending = new List<MsiNotice>();
        lock (Gate)
        {
            foreach (var name in msiNames)
            {
                if (addedNames != null && addedNames.Any(a => NamesMatch(a, name))) continue;
                if (RecentRegistryNames.Any(a => NamesMatch(a, name))) continue;
                if (PendingMsi.Any(p => NamesMatch(p.Name, name))) continue;
                PendingMsi.Add(new MsiNotice { Name = name, SeenUtc = DateTime.UtcNow });
            }
            pending.AddRange(PendingMsi);
        }

        var now = DateTime.UtcNow;
        foreach (var item in pending)
        {
            bool matched = addedNames != null && addedNames.Any(a => NamesMatch(a, item.Name));
            if (!matched)
            {
                lock (Gate) matched = RecentRegistryNames.Any(a => NamesMatch(a, item.Name));
            }
            double age = (now - item.SeenUtc).TotalSeconds;
            if (!matched && age < 40) continue;

            lock (Gate) PendingMsi.Remove(item);
            if (matched) continue;

            changed = true;
            try
            {
                HistoryStore.Record("install", $"Windows Installer installed: {CleanLabel(item.Name, 60)}",
                    "Windows Installer reported the installation. Windows Defender real-time protection watches new files; no install folder was matched yet.",
                    "Install watch");
            }
            catch { }
        }
    }

    static void AgePendingMsi(ref bool changed)
    {
        List<MsiNotice> expired = null;
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            foreach (var item in PendingMsi.ToList())
            {
                bool matched = RecentRegistryNames.Any(a => NamesMatch(a, item.Name));
                if (!matched && (now - item.SeenUtc).TotalSeconds < 40) continue;
                expired ??= new List<MsiNotice>();
                expired.Add(item);
                PendingMsi.Remove(item);
            }
        }
        if (expired == null) return;
        foreach (var item in expired)
        {
            if (RecentRegistryNames.Any(a => NamesMatch(a, item.Name))) continue;
            changed = true;
            try
            {
                HistoryStore.Record("install", $"Windows Installer installed: {CleanLabel(item.Name, 60)}",
                    "Windows Installer reported the installation. Windows Defender real-time protection watches new files; no install folder was matched yet.",
                    "Install watch");
            }
            catch { }
        }
    }

    static bool NamesMatch(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        string x = Regex.Replace(a.Trim(), @"\s+", " ");
        string y = Regex.Replace(b.Trim(), @"\s+", " ");
        if (string.Equals(x, y, StringComparison.OrdinalIgnoreCase)) return true;
        if (x.Length >= 6 && y.Length >= 6 &&
            (x.Contains(y, StringComparison.OrdinalIgnoreCase) || y.Contains(x, StringComparison.OrdinalIgnoreCase)))
            return true;
        return false;
    }

    // ------------------------------------------------------------------ queue

    static QueueOutcome QueueJobLocked(string folder, string label, string source)
    {
        string full = NormalizeFolder(folder);
        if (full == null) return QueueOutcome.Duplicate;
        string clean = CleanLabel(label, 60);
        if (clean.Length == 0) clean = CleanLabel(Path.GetFileName(full), 60);

        var now = DateTime.UtcNow;
        PruneRecentLocked(now);

        if (_activeJob != null && SamePath(_activeJob.Folder, full))
        {
            if (source == "registry" && _activeJob.Source != "registry")
            {
                _activeJob.Source = source;
                _activeJob.Label = clean;
                _dirty = true;
                return QueueOutcome.Merged;
            }
            return QueueOutcome.Duplicate;
        }

        var existing = _file.Queue.FirstOrDefault(j => SamePath(j.Folder, full));
        if (existing != null)
        {
            if (source == "registry" && existing.Source != "registry")
            {
                existing.Source = source;
                existing.Label = clean;
                _dirty = true;
                return QueueOutcome.Merged;
            }
            return QueueOutcome.Duplicate;
        }

        if (_file.RecentScanned.TryGetValue(full, out var recent) &&
            (now - recent) < TimeSpan.FromMinutes(RecentScanMinutes))
            return QueueOutcome.Duplicate;

        if (_file.Queue.Count >= MaxQueue) return QueueOutcome.Duplicate;

        _file.Queue.Add(new InstallScanJob
        {
            Folder = full,
            Label = clean,
            Source = source,
            QueuedAt = DateTime.Now
        });
        _dirty = true;
        return QueueOutcome.Queued;
    }

    static void PruneRecentLocked(DateTime nowUtc)
    {
        if (_file.RecentScanned == null || _file.RecentScanned.Count == 0) return;
        foreach (var key in _file.RecentScanned.Where(p => (nowUtc - p.Value) > TimeSpan.FromMinutes(RecentScanMinutes * 4))
                     .Select(p => p.Key).ToList())
            _file.RecentScanned.Remove(key);
    }

    static void MarkRecentLocked(string folder)
    {
        string full = NormalizeFolder(folder);
        if (full == null) return;
        _file.RecentScanned ??= new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        _file.RecentScanned[full] = DateTime.UtcNow;
        PruneRecentLocked(DateTime.UtcNow);
    }

    static bool PumpQueue()
    {
        for (int guard = 0; guard < 8; guard++)
        {
            InstallScanJob job;
            lock (Gate)
            {
                EnsureLoadedLocked();
                if (_activeJob != null) return false;
                if (AntivirusScanner.IsScanning) return false;
                if (_file.Queue == null || _file.Queue.Count == 0) return false;
                job = _file.Queue[0];
            }

            if (job == null || string.IsNullOrWhiteSpace(job.Folder) ||
                !Directory.Exists(job.Folder) || !IsSafeAppFolder(job.Folder))
            {
                lock (Gate)
                {
                    _file.Queue.Remove(job);
                    if (job != null) MarkRecentLocked(job.Folder);
                    _dirty = true;
                }
                continue;
            }

            lock (Gate) _activeJob = job;

            bool started = AntivirusScanner.StartAutoScan(job.Folder, job.Label, out string error);
            if (started) return true;

            lock (Gate)
            {
                _activeJob = null;
                bool busy = !string.IsNullOrEmpty(error) &&
                            error.Contains("already", StringComparison.OrdinalIgnoreCase);
                if (!busy)
                {
                    _file.Queue.Remove(job);
                    MarkRecentLocked(job.Folder);
                }
                _dirty = true;
            }
            if (!string.IsNullOrEmpty(error) &&
                error.Contains("already", StringComparison.OrdinalIgnoreCase))
                return false;
        }
        return false;
    }

    // ------------------------------------------------------------------ completion + findings

    static void OnScannerChanged()
    {
        InstallScanJob active;
        lock (Gate) active = _activeJob;

        if (active == null)
        {
            // A manual scan just finished; give the queue a chance right away.
            if (!AntivirusScanner.IsScanning) KickTick();
            return;
        }
        if (!AntivirusScanner.IsScanning) CompleteActiveJob();
    }

    static void CompleteActiveJob()
    {
        InstallFinding finding = null;
        InstallScanJob job;

        lock (Gate)
        {
            job = _activeJob;
            if (job == null || AntivirusScanner.IsScanning) return;
            _activeJob = null;

            var report = AntivirusScanner.LastReport;
            if (report != null && report.Auto && SamePath(report.Target, job.Folder))
                finding = BuildFindingLocked(job, report);

            if (_file.Queue != null)
            {
                var queued = _file.Queue.FirstOrDefault(j => SamePath(j.Folder, job.Folder)) ?? job;
                _file.Queue.Remove(queued);
            }
            MarkRecentLocked(job.Folder);
            _dirty = true;
        }

        lock (Gate) SaveIfDirtyLocked();

        if (finding != null) FireFinding(finding);
        FireChanged();
    }

    static InstallFinding BuildFindingLocked(InstallScanJob job, AntivirusScanReport report)
    {
        var detections = report.Detections ?? new List<AntivirusDetection>();
        var attention = detections.Where(d => d.State == "review").ToList();
        if (attention.Count == 0 && !detections.Any(d => d.State == "handled"))
            attention.AddRange(detections.Where(d => d.State == "unknown"));
        var handled = detections.Where(d => d.State == "handled").ToList();

        string label = string.IsNullOrWhiteSpace(job.Label) ? "a new program" : job.Label;

        if (attention.Count > 0)
        {
            string threat = CleanLabel(attention[0].Title ?? "an item", 70);
            return new InstallFinding
            {
                Title = "New install needs a look",
                Message = $"Windows Defender flagged {threat} in {label}. Open Vitals to see what it recorded. Vitals has not changed anything.",
                Toast = $"Defender flagged a threat in {CleanLabel(label, 40)} — see Antivirus",
                Review = true,
                Label = label,
                Folder = job.Folder,
                Threat = threat
            };
        }

        if (handled.Count > 0)
        {
            string threat = CleanLabel(handled[0].Title ?? "an item", 70);
            string action = ActionWord(handled[0]);
            return new InstallFinding
            {
                Title = "Defender handled a threat from a new install",
                Message = $"Windows Defender found {threat} in {label} and {action} it. Open Vitals for the details.",
                Toast = $"Defender {action} a threat found in {CleanLabel(label, 40)} — see Antivirus",
                Review = false,
                Label = label,
                Folder = job.Folder,
                Threat = threat
            };
        }

        // Deep checks run with every scan. A new review only raises a calm
        // notice when the set of flagged deep checks actually changed, so the
        // same standing note is not announced for every install.
        var auditReview = report.Audit?.Where(a => a.State == "review").ToList() ?? new List<AntivirusAuditItem>();
        if (auditReview.Count > 0)
        {
            string signature = string.Join("|", auditReview.Select(a => $"{a.Key}:{a.Title}"));
            if (!string.Equals(signature, _file.NotifiedAuditSig, StringComparison.Ordinal))
            {
                _file.NotifiedAuditSig = signature;
                _dirty = true;
                string title = CleanLabel(auditReview[0].Title ?? "A deep check wants a look", 90);
                return new InstallFinding
                {
                    Title = "Vitals deep check wants a look",
                    Message = $"{title}. It came up while checking {label}; open Vitals to see the details.",
                    Toast = $"Deep check: {CleanLabel(title, 50)} — see Antivirus",
                    Review = true,
                    Label = label,
                    Folder = job.Folder
                };
            }
        }

        return null;
    }

    static string ActionWord(AntivirusDetection d)
    {
        string badge = (d.Badge ?? "").ToUpperInvariant();
        return badge switch
        {
            "QUARANTINED" => "quarantined",
            "REMOVED" => "removed",
            "BLOCKED" => "blocked",
            "CLEANED" => "cleaned",
            _ => "handled"
        };
    }

    // ------------------------------------------------------------------ persistence

    static void EnsureLoadedLocked()
    {
        if (_file != null) return;
        WatchFile loaded = null;
        try
        {
            if (File.Exists(StatePath))
                loaded = JsonSerializer.Deserialize<WatchFile>(File.ReadAllText(StatePath));
        }
        catch { }

        _file = loaded ?? new WatchFile();
        _file.Installs = _file.Installs != null
            ? new Dictionary<string, InstalledEntry>(_file.Installs, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, InstalledEntry>(StringComparer.OrdinalIgnoreCase);
        _file.Queue ??= new List<InstallScanJob>();
        var recent = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (_file.RecentScanned != null)
        {
            foreach (var pair in _file.RecentScanned)
            {
                string normalized = NormalizeFolder(pair.Key);
                if (normalized != null) recent[normalized] = pair.Value;
            }
        }
        _file.RecentScanned = recent;
    }

    static void SaveIfDirtyLocked()
    {
        if (!_dirty) return;
        SaveLocked();
    }

    static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(StateStore.Root);
            string json = JsonSerializer.Serialize(_file, JsonOptions);
            string temp = StatePath + ".tmp";
            File.WriteAllText(temp, json, Utf8NoBom);
            File.Move(temp, StatePath, true);
            _dirty = false;
        }
        catch { }
    }

    // ------------------------------------------------------------------ helpers

    static string NormalizeFolder(string folder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(folder)) return null;
            string full = Path.GetFullPath(folder.Trim().Trim('"'));
            return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { return null; }
    }

    static bool SamePath(string a, string b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        return string.Equals(
            a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        string r = root.TrimEnd('\\', '/');
        return path.Length > r.Length &&
               path.StartsWith(r, StringComparison.OrdinalIgnoreCase) &&
               (path[r.Length] == '\\' || path[r.Length] == '/');
    }

    static string CleanLabel(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new StringBuilder(Math.Min(text.Length, max + 1));
        foreach (char c in text.Trim())
        {
            if (char.IsControl(c)) continue;
            builder.Append(c);
            if (builder.Length > max) break;
        }
        string clean = builder.ToString();
        if (clean.Length > max) clean = clean.Substring(0, max - 1) + "…";
        return clean;
    }

    static void FireChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    static void FireFinding(InstallFinding finding)
    {
        try { Finding?.Invoke(finding); } catch { }
    }
}
