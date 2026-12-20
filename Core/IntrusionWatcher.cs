using System.Diagnostics;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Xml.Linq;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>One read-only signal shown on the Antivirus page's Intrusion watch card.</summary>
public sealed class IntrusionItem
{
    public string Key { get; set; }
    public string Glyph { get; set; }
    public string Title { get; set; }
    public string Value { get; set; }
    public string Detail { get; set; }
    public string State { get; set; } = "good"; // good / notice / review / limited / unknown
    public string Badge { get; set; } = "CLEAR";
}

/// <summary>A calm, read-only picture of what Intrusion watch sees right now.</summary>
public sealed class IntrusionSnapshot
{
    public DateTime At { get; set; }
    public bool Enabled { get; set; }
    public bool Running { get; set; }
    public bool Paused { get; set; }
    public string PauseReason { get; set; }
    public string Headline { get; set; }
    public string Summary { get; set; }
    public string StatusText { get; set; } = "OFF";
    public string Tone { get; set; } = "info"; // safe / info / warn
    public string MetaText { get; set; }
    public DateTime? BaselineAt { get; set; }
    public List<IntrusionItem> Items { get; set; } = new();
}

/// <summary>A calm notice raised only when Intrusion watch sees a real sign worth mentioning.</summary>
public sealed class IntrusionFinding
{
    public string Title { get; set; }
    public string Message { get; set; }
    public string Toast { get; set; }
    public bool Review { get; set; }
    public string Kind { get; set; } = "Intrusion watch";
}

/// <summary>A new service that was started from an unusual location.</summary>
public sealed class IntrusionRiskyService
{
    public string Name { get; set; }
    public string Path { get; set; }
    public DateTime At { get; set; }
}

/// <summary>
/// Intrusion Watch: looks for signs someone is trying to get into or stay on
/// this PC. It reads Windows' own signals only — Remote Desktop and remote
/// access ports, remote-control apps, remote sign-ins, failed sign-in bursts
/// (when Windows lets an administrator read them), local administrator
/// changes and new background services. Vitals never changes a setting,
/// closes a port, disables an account or deletes anything; notices are raised
/// only for real findings. Checks pause during Gaming Mode and on battery.
/// </summary>
public static class IntrusionWatcher
{
    const int TickMs = 12000;
    const int NotifyTtlHours = 12;
    const int MaxSeenEvents = 80;
    const int MaxNotified = 100;
    const int FailedBurst = 5;

    static readonly object Gate = new();
    static readonly object PostureGate = new();
    static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    static readonly UTF8Encoding Utf8NoBom = new(false);

    static WatchFile _file;
    static bool _started;
    static bool _monitoring;
    static int _ticking;
    static bool _dirty;
    static Timer _timer;
    static Posture _posture;
    static IntrusionSnapshot _snapshot;
    static string _pauseReason;
    static DateTime _lastCheck;
    static bool _securityReadable;
    static bool _securityChecked;
    static readonly List<FailedAttempt> RecentFailures = new();

    static DateTime _lastAccountsAt = DateTime.MinValue;
    static bool _cachedAccountsKnown;
    static bool _cachedGuestEnabled;
    static List<string> _cachedAdmins = new();

    sealed class WatchFile
    {
        public bool BaselineReady { get; set; }
        public DateTime BaselineAt { get; set; }
        public List<string> Admins { get; set; } = new();
        public List<int> Ports { get; set; } = new();
        public bool RdpEnabled { get; set; }
        public bool NlaRequired { get; set; } = true;
        public bool AutoLogon { get; set; }
        public bool GuestEnabled { get; set; }
        public bool WinRmRunning { get; set; }
        public bool RemoteRegistryRunning { get; set; }
        public List<string> RemoteApps { get; set; } = new();
        public DateTime LastSystemUtc { get; set; }
        public DateTime LastSessionUtc { get; set; }
        public DateTime LastRcmUtc { get; set; }
        public DateTime LastSecurityUtc { get; set; }
        public List<string> SeenEvents { get; set; } = new();
        public Dictionary<string, DateTime> Notified { get; set; } = new();
        public DateTime? LastRemoteAt { get; set; }
        public string LastRemoteUser { get; set; }
        public string LastRemoteAddress { get; set; }
        public bool LastRemoteWhileOff { get; set; }
        public DateTime? LastServiceAt { get; set; }
        public string LastServiceName { get; set; }
        public int ServicesSeen { get; set; }
        public List<IntrusionRiskyService> RiskyServices { get; set; } = new();
    }

    sealed class Posture
    {
        public bool RdpKnown;
        public bool RdpEnabled;
        public int RdpPort = 3389;
        public bool NlaKnown;
        public bool NlaRequired;
        public List<int> Ports = new();
        public bool AppsKnown;
        public List<string> RemoteApps = new();
        public bool ServicesKnown;
        public bool WinRmRunning;
        public bool RemoteRegistryRunning;
        public bool AccountsKnown;
        public List<string> Admins = new();
        public bool GuestKnown;
        public bool GuestEnabled;
        public bool AutoLogonKnown;
        public bool AutoLogon;
    }

    sealed class FailedAttempt
    {
        public DateTime At;
        public string User;
        public string Address;
    }

    sealed class ServiceEvent
    {
        public string Key;
        public string Name;
        public string ImagePath;
        public string ServiceType;
        public string StartType;
        public string Account;
        public DateTime At;
    }

    sealed class RemoteEvent
    {
        public string Key;
        public string User;
        public string Address;
        public DateTime At;
    }

    sealed class AccountEvent
    {
        public string Key;
        public string Kind; // failed / created
        public string User;
        public string Address;
        public DateTime At;
    }

    enum QueueOutcome
    {
        Queued,
        Done
    }

    static readonly Dictionary<int, string> RemotePortLabels = new()
    {
        [3389] = "Remote Desktop",
        [5985] = "WinRM",
        [5986] = "WinRM (secure)",
        [5900] = "VNC",
        [5901] = "VNC",
        [22] = "SSH",
        [5938] = "TeamViewer",
        [7070] = "AnyDesk",
        [4899] = "Radmin"
    };

    static readonly Dictionary<string, string> RemoteAppNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["teamviewer"] = "TeamViewer",
        ["tv_w32"] = "TeamViewer",
        ["tv_x64"] = "TeamViewer",
        ["anydesk"] = "AnyDesk",
        ["rustdesk"] = "RustDesk",
        ["vncserver"] = "VNC",
        ["winvnc"] = "VNC",
        ["tvnserver"] = "TightVNC",
        ["uvnc_service"] = "UltraVNC",
        ["radmin"] = "Radmin",
        ["rserver3"] = "Radmin",
        ["screenconnect.clientservice"] = "ScreenConnect",
        ["logmein"] = "LogMeIn",
        ["lmi_rescue"] = "LogMeIn Rescue",
        ["splashtop"] = "Splashtop",
        ["sragent"] = "Splashtop",
        ["srsterm"] = "Splashtop",
        ["parsec"] = "Parsec",
        ["sshd"] = "OpenSSH server",
        ["remoting_host"] = "Chrome Remote Desktop",
        ["quickassist"] = "Quick Assist"
    };

    // ------------------------------------------------------------------ public surface

    /// <summary>Raised when the watch status changes (start, pause, new signals).</summary>
    public static event Action Changed;

    /// <summary>Raised only for a real finding from intrusion checks.</summary>
    public static event Action<IntrusionFinding> Finding;

    public static bool Enabled => StateStore.State.IntrusionWatch;

    public static string StatePath => Path.Combine(StateStore.Root, "intrusion-watch.json");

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

    public static int BaselineAdminCount
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _file.Admins?.Count ?? 0;
            }
        }
    }

    public static IntrusionSnapshot Snapshot
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _snapshot ??= BuildSnapshotLocked(_posture);
            }
        }
    }

    /// <summary>One-line status for the tray menu and settings.</summary>
    public static string StatusShort
    {
        get
        {
            if (!Enabled) return "Intrusion watch: off";
            lock (Gate)
            {
                if (!_started) return "Intrusion watch: on";
                if (_pauseReason != null) return $"Intrusion watch: paused ({_pauseReason})";
                int review = _snapshot?.Items?.Count(i => i.State == "review") ?? 0;
                if (review > 0) return $"Intrusion watch: {review} to review";
                return "Intrusion watch: watching";
            }
        }
    }

    /// <summary>Reads the current signals without waiting for a background tick or saving anything.</summary>
    public static IntrusionSnapshot ReadSnapshotNow()
    {
        var posture = ReadPosture();
        lock (Gate)
        {
            EnsureLoadedLocked();
            _posture = posture;
            _snapshot = BuildSnapshotLocked(posture);
            return _snapshot;
        }
    }

    /// <summary>Asks for a fresh read of the signals. Safe to call from the UI.</summary>
    public static void RefreshNow()
    {
        if (IsStarted && Enabled)
        {
            KickTick();
            return;
        }

        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                var posture = ReadPosture();
                lock (Gate)
                {
                    EnsureLoadedLocked();
                    _posture = posture;
                    _snapshot = BuildSnapshotLocked(posture);
                }
                FireChanged();
            }
            catch { }
        });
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
            _pauseReason = null;
            _snapshot = null;
            EnsureLoadedLocked();
        }
        if (enabled) BeginMonitoring();
        FireChanged();
    }

    /// <summary>Stops timers and saves the watch state.</summary>
    public static void Stop()
    {
        lock (Gate)
        {
            if (!_started) return;
            _started = false;
            _pauseReason = null;
            _snapshot = null;
        }
        EndMonitoring();
        lock (Gate)
        {
            _dirty = true;
            SaveLocked();
        }
        FireChanged();
    }

    /// <summary>Turns intrusion checks on or off and remembers the choice.</summary>
    public static void SetEnabled(bool enabled)
    {
        bool changed = StateStore.State.IntrusionWatch != enabled;
        if (changed)
        {
            StateStore.State.IntrusionWatch = enabled;
            StateStore.Save();
        }

        if (enabled)
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                _snapshot = null;
                if (!_started)
                {
                    _started = true;
                    _pauseReason = null;
                }
            }
            BeginMonitoring();
            Nudge();
        }
        else
        {
            EndMonitoring();
            lock (Gate)
            {
                _pauseReason = null;
                _snapshot = null;
                if (_started) _dirty = true;
            }
            lock (Gate) SaveIfDirtyLocked();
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

        try { _timer?.Dispose(); } catch { }
        _timer = new Timer(_ => Tick(), null, 1000, TickMs);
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
    }

    /// <summary>Wakes the watcher for a mode change (used after gaming ends).</summary>
    public static void Nudge()
    {
        if (!IsStarted || !Enabled) return;
        ThreadPool.QueueUserWorkItem(_ => Tick());
    }

    static void KickTick()
    {
        if (!IsStarted || !Enabled) return;
        ThreadPool.QueueUserWorkItem(_ => Tick());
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

    // ------------------------------------------------------------------ tick

    static void Tick()
    {
        if (!IsStarted || !Enabled) return;
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            IntrusionSnapshot previous;
            lock (Gate)
            {
                EnsureLoadedLocked();
                previous = _snapshot;
            }

            bool fire = false;
            string pause = ComputePause();
            var posture = ReadPosture();
            var findings = new List<IntrusionFinding>();
            var histories = new List<(string title, string detail)>();
            var events = new EventBatch();
            bool poll = false;
            DateTime sysCursor = default, lsmCursor = default, rcmCursor = default, secCursor = default;

            lock (Gate)
            {
                if (pause != _pauseReason)
                {
                    _pauseReason = pause;
                    fire = true;
                }

                EnsureLoadedLocked();
                _posture = posture;

                if (pause == null)
                {
                    var nowUtc = DateTime.UtcNow;
                    if (!_file.BaselineReady)
                    {
                        InitializeBaselineLocked(posture, nowUtc);
                        _lastCheck = DateTime.Now;
                        fire = true;
                    }
                    else
                    {
                        ComparePostureLocked(posture, findings, histories, ref fire);
                        sysCursor = _file.LastSystemUtc;
                        lsmCursor = _file.LastSessionUtc;
                        rcmCursor = _file.LastRcmUtc;
                        secCursor = _file.LastSecurityUtc;
                        poll = true;
                    }
                }

                _snapshot = BuildSnapshotLocked(posture);
            }

            if (poll)
            {
                var nowUtc = DateTime.UtcNow;
                bool sysOk = PollServices(sysCursor, events);
                bool lsmOk = PollSessions(lsmCursor, events);
                bool rcmOk = PollRemoteConnections(rcmCursor, events);
                bool secOk = PollSecurity(secCursor, events);

                lock (Gate)
                {
                    if (sysOk) _file.LastSystemUtc = nowUtc.AddSeconds(-8);
                    if (lsmOk) _file.LastSessionUtc = nowUtc.AddSeconds(-8);
                    if (rcmOk) _file.LastRcmUtc = nowUtc.AddSeconds(-8);
                    if (secOk) _file.LastSecurityUtc = nowUtc.AddSeconds(-8);

                    ProcessEventsLocked(posture, events, findings, histories);
                    _lastCheck = DateTime.Now;
                    _snapshot = BuildSnapshotLocked(posture);
                    if (_dirty) SaveLocked();
                }
            }
            else
            {
                lock (Gate)
                {
                    if (_dirty) SaveLocked();
                }
            }

            foreach (var (title, detail) in histories)
            {
                try { HistoryStore.Record("intrusion", title, detail, "Intrusion watch"); } catch { }
            }

            foreach (var finding in findings)
                FireFinding(finding);

            IntrusionSnapshot current;
            lock (Gate) current = _snapshot;
            bool uiChanged = !SameSnapshot(previous, current);
            if (fire || findings.Count > 0 || uiChanged) FireChanged();
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _ticking, 0);
        }
    }

    static bool SameSnapshot(IntrusionSnapshot a, IntrusionSnapshot b)
    {
        if (ReferenceEquals(a, b)) return true;
        if (a == null || b == null) return false;
        if (a.Headline != b.Headline || a.Summary != b.Summary ||
            a.StatusText != b.StatusText || a.Tone != b.Tone ||
            a.Enabled != b.Enabled || a.Running != b.Running ||
            a.Paused != b.Paused || a.PauseReason != b.PauseReason)
            return false;

        var ai = a.Items ?? new List<IntrusionItem>();
        var bi = b.Items ?? new List<IntrusionItem>();
        if (ai.Count != bi.Count) return false;
        for (int i = 0; i < ai.Count; i++)
        {
            if (ai[i].Key != bi[i].Key || ai[i].Value != bi[i].Value ||
                ai[i].Detail != bi[i].Detail || ai[i].State != bi[i].State ||
                ai[i].Badge != bi[i].Badge)
                return false;
        }
        return true;
    }

    sealed class EventBatch
    {
        public List<ServiceEvent> Services = new();
        public List<RemoteEvent> Remotes = new();
        public List<AccountEvent> Accounts = new();
    }

    // ------------------------------------------------------------------ baseline + posture compare

    static void InitializeBaselineLocked(Posture p, DateTime nowUtc)
    {
        _file.BaselineReady = true;
        _file.BaselineAt = DateTime.Now;
        _file.Admins = (p.Admins ?? new()).Where(a => !string.IsNullOrWhiteSpace(a))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
        _file.Ports = (p.Ports ?? new()).Distinct().OrderBy(x => x).ToList();
        _file.RdpEnabled = p.RdpKnown && p.RdpEnabled;
        _file.NlaRequired = p.NlaKnown ? p.NlaRequired : true;
        _file.AutoLogon = p.AutoLogonKnown && p.AutoLogon;
        _file.GuestEnabled = p.GuestKnown && p.GuestEnabled;
        _file.WinRmRunning = p.ServicesKnown && p.WinRmRunning;
        _file.RemoteRegistryRunning = p.ServicesKnown && p.RemoteRegistryRunning;
        _file.RemoteApps = (p.RemoteApps ?? new()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        _file.LastSystemUtc = nowUtc;
        _file.LastSessionUtc = nowUtc;
        _file.LastRcmUtc = nowUtc;
        _file.LastSecurityUtc = nowUtc;
        _file.SeenEvents = new();
        _file.ServicesSeen = 0;
        _file.LastServiceName = null;
        _file.LastServiceAt = null;
        _file.RiskyServices = new();
        _dirty = true;
    }

    static void ComparePostureLocked(Posture p, List<IntrusionFinding> findings,
        List<(string title, string detail)> histories, ref bool fire)
    {
        bool changed = false;

        if (p.AccountsKnown)
        {
            var current = (p.Admins ?? new()).Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
            var previous = new HashSet<string>(_file.Admins ?? new(), StringComparer.OrdinalIgnoreCase);
            foreach (var added in current.Where(a => !previous.Contains(a)))
            {
                changed = true;
                fire = true;
                AddFindingLocked(findings, histories, $"adminadd:{added}", TimeSpan.FromHours(NotifyTtlHours), true,
                    "A new administrator account was added",
                    $"{CleanLabel(added, 40)} can now make administrator changes on this PC. If you did not add it, open Settings > Accounts or ask for help. Vitals has not changed anything.",
                    $"New administrator account: {CleanLabel(added, 28)} — see Antivirus",
                    $"New administrator account: {CleanLabel(added, 40)}",
                    "Local administrators: " + string.Join(", ", current.Take(6)));
            }
            foreach (var removed in (_file.Admins ?? new()).Where(a => !current.Contains(a, StringComparer.OrdinalIgnoreCase)))
            {
                changed = true;
                histories.Add(($"Administrator account removed: {CleanLabel(removed, 40)}",
                    "It is no longer in the local Administrators group. Vitals only noticed the change."));
            }
            if (changed)
            {
                _file.Admins = current;
                _dirty = true;
            }
        }

        if (p.Ports != null)
        {
            var currentPorts = p.Ports.Distinct().OrderBy(x => x).ToList();
            var previousPorts = new HashSet<int>(_file.Ports ?? new());
            bool portsChanged = currentPorts.Count != previousPorts.Count ||
                                currentPorts.Any(x => !previousPorts.Contains(x));
            if (portsChanged)
            {
                foreach (var port in currentPorts.Where(x => !previousPorts.Contains(x)))
                {
                    fire = true;
                    AddFindingLocked(findings, histories, $"port:{port}", TimeSpan.FromHours(NotifyTtlHours), false,
                        "A remote-access port is now listening",
                        $"Port {port} ({PortLabel(port)}) was not open when Intrusion watch started. If you did not install or start a remote-control tool, review your programs or ask for help. Vitals has not changed anything.",
                        $"Port {port} ({PortLabel(port)}) opened — see Antivirus",
                        $"Remote-access port opened: {port} ({PortLabel(port)})",
                        "This port was not listening when Intrusion watch set its starting point.");
                }
                _file.Ports = currentPorts;
                _dirty = true;
            }
        }

        if (p.RdpKnown)
        {
            if (!_file.RdpEnabled && p.RdpEnabled)
            {
                fire = true;
                AddFindingLocked(findings, histories, "rdp:on", TimeSpan.FromHours(NotifyTtlHours), false,
                    "Remote Desktop was turned on",
                    "Windows is now set to accept Remote Desktop connections. If you did not turn it on, open Settings > System > Remote Desktop and switch it off. Vitals has not changed anything.",
                    "Remote Desktop was turned on — see Antivirus",
                    "Remote Desktop turned on",
                    $"Port {p.RdpPort} · Network Level Authentication {(p.NlaRequired ? "on" : "off")}");
            }
            else if (_file.RdpEnabled && !p.RdpEnabled)
            {
                histories.Add(("Remote Desktop turned off", "Windows is no longer set to accept Remote Desktop connections."));
                fire = true;
            }
            if (_file.RdpEnabled != p.RdpEnabled)
            {
                _file.RdpEnabled = p.RdpEnabled;
                if (p.RdpEnabled) _file.LastRemoteWhileOff = false;
                _dirty = true;
            }
        }

        if (p.RdpKnown && p.RdpEnabled && p.NlaKnown)
        {
            if (_file.NlaRequired && !p.NlaRequired)
            {
                fire = true;
                AddFindingLocked(findings, histories, "rdp:nlaoff", TimeSpan.FromHours(NotifyTtlHours), true,
                    "Remote Desktop can connect without Network Level Authentication",
                    "Network Level Authentication was turned off for Remote Desktop. It helps block connections from devices that cannot prove who they are. If you did not change it, review it in Windows settings or ask for help. Vitals has not changed anything.",
                    "Remote Desktop authentication was weakened — see Antivirus",
                    "Remote Desktop Network Level Authentication turned off",
                    "Remote Desktop is on without Network Level Authentication.");
            }
            else if (!_file.NlaRequired && p.NlaRequired)
            {
                histories.Add(("Remote Desktop Network Level Authentication turned on",
                    "Remote Desktop asks connecting devices to prove who they are again."));
                fire = true;
            }
            if (_file.NlaRequired != p.NlaRequired)
            {
                _file.NlaRequired = p.NlaRequired;
                _dirty = true;
            }
        }

        if (p.AutoLogonKnown)
        {
            if (!_file.AutoLogon && p.AutoLogon)
            {
                fire = true;
                AddFindingLocked(findings, histories, "autologon:on", TimeSpan.FromHours(NotifyTtlHours), false,
                    "Windows automatic sign-in was turned on",
                    "Windows is set to sign in automatically. If you did not turn this on, open Settings > Accounts > Sign-in options and switch it off. Vitals has not changed anything.",
                    "Automatic sign-in was turned on — see Antivirus",
                    "Automatic sign-in turned on",
                    "Windows is set to sign in without asking for the password at startup.");
            }
            else if (_file.AutoLogon && !p.AutoLogon)
            {
                histories.Add(("Automatic sign-in turned off", "Windows asks for the password at startup again."));
                fire = true;
            }
            if (_file.AutoLogon != p.AutoLogon)
            {
                _file.AutoLogon = p.AutoLogon;
                _dirty = true;
            }
        }

        if (p.GuestKnown)
        {
            if (!_file.GuestEnabled && p.GuestEnabled)
            {
                fire = true;
                AddFindingLocked(findings, histories, "guest:on", TimeSpan.FromHours(NotifyTtlHours), true,
                    "The Guest account was turned on",
                    "Windows can let someone use this PC as Guest without a personal account. If you did not turn it on, open Settings > Accounts > Other users and switch it off, or ask for help. Vitals has not changed anything.",
                    "The Guest account was turned on — see Antivirus",
                    "Guest account turned on",
                    "The built-in Guest account is enabled on this PC.");
            }
            else if (_file.GuestEnabled && !p.GuestEnabled)
            {
                histories.Add(("Guest account turned off", "The built-in Guest account is disabled again."));
                fire = true;
            }
            if (_file.GuestEnabled != p.GuestEnabled)
            {
                _file.GuestEnabled = p.GuestEnabled;
                _dirty = true;
            }
        }

        if (p.AppsKnown)
        {
            var currentApps = (p.RemoteApps ?? new()).Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
            var previousApps = new HashSet<string>(_file.RemoteApps ?? new(), StringComparer.OrdinalIgnoreCase);
            var added = currentApps.Where(a => !previousApps.Contains(a)).ToList();
            bool appsChanged = added.Count > 0 ||
                               currentApps.Count != (_file.RemoteApps?.Count ?? 0);
            if (added.Count > 0)
            {
                foreach (var app in added)
                {
                    fire = true;
                    AddFindingLocked(findings, histories, $"app:{app}", TimeSpan.FromHours(NotifyTtlHours), false,
                        "A remote-control app is running",
                        $"{app} is running and can be used to control this PC remotely. If you use it, no action is needed. If not, open it and disconnect or close it. Vitals has not changed anything.",
                        $"{CleanLabel(app, 28)} is running — see Antivirus",
                        $"Remote-control app running: {app}",
                        "It was not running when Intrusion watch set its starting point.");
                }
            }
            if (appsChanged)
            {
                _file.RemoteApps = currentApps;
                _dirty = true;
            }
        }

        if (p.ServicesKnown)
        {
            if (!_file.WinRmRunning && p.WinRmRunning)
            {
                fire = true;
                AddFindingLocked(findings, histories, "svc:winrm", TimeSpan.FromHours(NotifyTtlHours), false,
                    "Windows Remote Management (WinRM) is running",
                    "WinRM lets other computers send management commands to this PC. If you do not use it for work or remote management, open Services and stop it, or ask for help. Vitals has not changed anything.",
                    "Windows Remote Management is running — see Antivirus",
                    "Windows Remote Management (WinRM) started",
                    "The WinRM service was not running when Intrusion watch set its starting point.");
            }
            else if (_file.WinRmRunning && !p.WinRmRunning)
            {
                histories.Add(("Windows Remote Management (WinRM) stopped", "The WinRM service is no longer running."));
                fire = true;
            }
            if (_file.WinRmRunning != p.WinRmRunning)
            {
                _file.WinRmRunning = p.WinRmRunning;
                _dirty = true;
            }

            if (!_file.RemoteRegistryRunning && p.RemoteRegistryRunning)
            {
                fire = true;
                AddFindingLocked(findings, histories, "svc:remoteregistry", TimeSpan.FromHours(NotifyTtlHours), false,
                    "Remote Registry is running",
                    "Remote Registry lets other computers read settings on this PC. It is normally off. If you did not start it on purpose, open Services and stop it, or ask for help. Vitals has not changed anything.",
                    "Remote Registry is running — see Antivirus",
                    "Remote Registry started",
                    "The RemoteRegistry service was not running when Intrusion watch set its starting point.");
            }
            else if (_file.RemoteRegistryRunning && !p.RemoteRegistryRunning)
            {
                histories.Add(("Remote Registry stopped", "The RemoteRegistry service is no longer running."));
                fire = true;
            }
            if (_file.RemoteRegistryRunning != p.RemoteRegistryRunning)
            {
                _file.RemoteRegistryRunning = p.RemoteRegistryRunning;
                _dirty = true;
            }
        }

        if (changed || _dirty) fire = true;
    }

    static void AddFindingLocked(List<IntrusionFinding> findings, List<(string title, string detail)> histories,
        string signature, TimeSpan ttl, bool review, string title, string message, string toast,
        string historyTitle, string historyDetail)
    {
        var nowUtc = DateTime.UtcNow;
        _file.Notified ??= new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        PruneNotifiedLocked(nowUtc);

        if (!string.IsNullOrWhiteSpace(signature) &&
            _file.Notified.TryGetValue(signature, out var last) &&
            nowUtc - last < ttl)
            return;

        if (!string.IsNullOrWhiteSpace(signature))
        {
            _file.Notified[signature] = nowUtc;
            _dirty = true;
        }

        findings.Add(new IntrusionFinding
        {
            Title = title,
            Message = message,
            Toast = toast,
            Review = review
        });

        if (!string.IsNullOrWhiteSpace(historyTitle))
            histories.Add((historyTitle, historyDetail));
    }

    static void PruneNotifiedLocked(DateTime nowUtc)
    {
        if (_file.Notified == null || _file.Notified.Count == 0) return;
        var cutoff = nowUtc.AddHours(-NotifyTtlHours);
        foreach (var key in _file.Notified.Where(p => p.Value < cutoff).Select(p => p.Key).ToList())
            _file.Notified.Remove(key);
        if (_file.Notified.Count > MaxNotified)
        {
            foreach (var key in _file.Notified.OrderBy(p => p.Value).Take(_file.Notified.Count - MaxNotified)
                         .Select(p => p.Key).ToList())
                _file.Notified.Remove(key);
        }
    }

    // ------------------------------------------------------------------ event polling

    static bool PollServices(DateTime cursorUtc, EventBatch batch)
    {
        try
        {
            string stamp = cursorUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = $"*[System[(EventID=7045) and TimeCreated[@SystemTime > '{stamp}']]]";
            return ReadEvents("System", query, 16, rec =>
            {
                var data = EventData(rec);
                string name = First(data, "ServiceName");
                if (string.IsNullOrWhiteSpace(name)) return;
                DateTime at = (rec.TimeCreated ?? DateTime.Now).ToLocalTime();
                string rid = Convert.ToString(rec.RecordId, CultureInfo.InvariantCulture);
                batch.Services.Add(new ServiceEvent
                {
                    Key = "7045:" + (string.IsNullOrWhiteSpace(rid) ? at.Ticks.ToString(CultureInfo.InvariantCulture) : rid),
                    Name = CleanLabel(name, 80),
                    ImagePath = First(data, "ImagePath"),
                    ServiceType = First(data, "ServiceType"),
                    StartType = First(data, "StartType"),
                    Account = First(data, "AccountName"),
                    At = at
                });
            });
        }
        catch { return false; }
    }

    static bool PollSessions(DateTime cursorUtc, EventBatch batch)
    {
        try
        {
            string stamp = cursorUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = $"*[System[(EventID=21 or EventID=25) and TimeCreated[@SystemTime > '{stamp}']]]";
            return ReadEvents("Microsoft-Windows-TerminalServices-LocalSessionManager/Operational", query, 16, rec =>
            {
                var data = EventData(rec);
                string user = First(data, "User");
                string address = First(data, "Address");
                if (!IsRemoteAddress(address)) return;
                DateTime at = (rec.TimeCreated ?? DateTime.Now).ToLocalTime();
                string rid = Convert.ToString(rec.RecordId, CultureInfo.InvariantCulture);
                batch.Remotes.Add(new RemoteEvent
                {
                    Key = "rdp:" + (string.IsNullOrWhiteSpace(rid) ? at.Ticks.ToString(CultureInfo.InvariantCulture) : rid),
                    User = CleanLabel(user ?? "an account", 60),
                    Address = CleanLabel(address, 60),
                    At = at
                });
            });
        }
        catch { return false; }
    }

    static bool PollRemoteConnections(DateTime cursorUtc, EventBatch batch)
    {
        try
        {
            string stamp = cursorUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = $"*[System[(EventID=1149) and TimeCreated[@SystemTime > '{stamp}']]]";
            return ReadEvents("Microsoft-Windows-TerminalServices-RemoteConnectionManager/Operational", query, 16, rec =>
            {
                var data = EventData(rec);
                string address = First(data, "Source Network Address", "Address", "IpAddress");
                if (!IsRemoteAddress(address)) return;
                string user = First(data, "User", "UserName");
                string domain = First(data, "Domain");
                string full = string.IsNullOrWhiteSpace(domain)
                    ? user
                    : string.IsNullOrWhiteSpace(user) ? domain : $"{domain}\\{user}";
                DateTime at = (rec.TimeCreated ?? DateTime.Now).ToLocalTime();
                string rid = Convert.ToString(rec.RecordId, CultureInfo.InvariantCulture);
                batch.Remotes.Add(new RemoteEvent
                {
                    Key = "rcm:" + (string.IsNullOrWhiteSpace(rid) ? at.Ticks.ToString(CultureInfo.InvariantCulture) : rid),
                    User = CleanLabel(full ?? "an account", 60),
                    Address = CleanLabel(address, 60),
                    At = at
                });
            });
        }
        catch { return false; }
    }

    static bool PollSecurity(DateTime cursorUtc, EventBatch batch)
    {
        if (!Admin.IsElevated)
        {
            lock (Gate)
            {
                _securityChecked = true;
                _securityReadable = false;
            }
            return false;
        }

        try
        {
            string stamp = cursorUtc.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
            string query = $"*[System[((EventID=4625) or (EventID=4720)) and TimeCreated[@SystemTime > '{stamp}']]]";
            bool ok = ReadEvents("Security", query, 24, rec =>
            {
                var data = EventData(rec);
                int id = rec.Id;
                DateTime at = (rec.TimeCreated ?? DateTime.Now).ToLocalTime();
                string rid = Convert.ToString(rec.RecordId, CultureInfo.InvariantCulture);
                string key = $"{id}:" + (string.IsNullOrWhiteSpace(rid) ? at.Ticks.ToString(CultureInfo.InvariantCulture) : rid);
                if (id == 4625)
                {
                    string user = First(data, "TargetUserName");
                    if (string.IsNullOrWhiteSpace(user)) user = "an account";
                    if (user.Equals("-", StringComparison.Ordinal)) user = "an account";
                    string address = First(data, "IpAddress");
                    if (string.IsNullOrWhiteSpace(address) || address == "-") address = "this PC";
                    batch.Accounts.Add(new AccountEvent
                    {
                        Key = key, Kind = "failed", User = CleanLabel(user, 50),
                        Address = CleanLabel(address, 50), At = at
                    });
                }
                else if (id == 4720)
                {
                    string user = First(data, "TargetUserName");
                    if (string.IsNullOrWhiteSpace(user)) return;
                    batch.Accounts.Add(new AccountEvent
                    {
                        Key = key, Kind = "created", User = CleanLabel(user, 50), At = at
                    });
                }
            });
            lock (Gate)
            {
                _securityChecked = true;
                _securityReadable = ok;
            }
            return ok;
        }
        catch
        {
            lock (Gate)
            {
                _securityChecked = true;
                _securityReadable = false;
            }
            return false;
        }
    }

    static void ProcessEventsLocked(Posture p, EventBatch events, List<IntrusionFinding> findings,
        List<(string title, string detail)> histories)
    {
        foreach (var ev in events.Services)
        {
            if (!MarkSeenLocked(ev.Key)) continue;

            _file.LastServiceAt = ev.At;
            _file.LastServiceName = ev.Name;
            _file.ServicesSeen++;
            _dirty = true;

            string detail = string.Join(" · ", new[]
            {
                string.IsNullOrWhiteSpace(ev.ServiceType) ? null : ev.ServiceType,
                string.IsNullOrWhiteSpace(ev.StartType) ? null : "starts " + ev.StartType,
                string.IsNullOrWhiteSpace(ev.ImagePath) ? "(no path listed)" : DisplayPath(ev.ImagePath)
            }.Where(x => !string.IsNullOrWhiteSpace(x)));

            histories.Add(($"New service installed: {ev.Name}", detail + ". Vitals only read Windows' service record."));

            if (IsRiskyServicePath(ev.ImagePath))
            {
                _file.RiskyServices ??= new List<IntrusionRiskyService>();
                _file.RiskyServices.Add(new IntrusionRiskyService
                {
                    Name = ev.Name,
                    Path = DisplayPath(ev.ImagePath),
                    At = ev.At
                });
                if (_file.RiskyServices.Count > 12)
                    _file.RiskyServices.RemoveRange(0, _file.RiskyServices.Count - 12);

                AddFindingLocked(findings, histories,
                    $"service:{ev.At.Ticks}:{ev.Name}", TimeSpan.FromHours(NotifyTtlHours), true,
                    "A new background service was installed",
                    $"{ev.Name} was added as a service from {DisplayPath(ev.ImagePath)}. That folder is outside the usual program folders. If you did not install it, review it in Windows settings or ask for help. Vitals has not changed anything.",
                    "New service from an unusual location — see Antivirus",
                    null, null);
            }
        }

        foreach (var ev in events.Remotes)
        {
            if (!MarkSeenLocked(ev.Key)) continue;

            _file.LastRemoteAt = ev.At;
            _file.LastRemoteUser = ev.User;
            _file.LastRemoteAddress = ev.Address;
            _dirty = true;

            bool rdpOff = p.RdpKnown && !p.RdpEnabled;
            if (rdpOff)
            {
                _file.LastRemoteWhileOff = true;
                AddFindingLocked(findings, histories,
                    $"remote:{ev.Key}", TimeSpan.FromHours(NotifyTtlHours), true,
                    "A remote sign-in was recorded while Remote Desktop is off",
                    $"Windows recorded a remote session for {ev.User} from {ev.Address} at {ev.At:HH:mm}. Remote Desktop is off, so this is unusual. If you did not expect it, review it in Windows settings or ask for help. Vitals has not changed anything.",
                    "Unexpected remote sign-in — see Antivirus",
                    $"Remote sign-in while Remote Desktop is off: {ev.User}",
                    $"From {ev.Address} at {ev.At:d MMM HH:mm}.");
            }
            else
            {
                _file.LastRemoteWhileOff = false;
                histories.Add(($"Remote sign-in: {ev.User}",
                    $"From {ev.Address} at {ev.At:d MMM HH:mm}. " +
                    (p.RdpKnown && p.RdpEnabled ? "Remote Desktop is on." : "Remote Desktop state was not read.")));
            }
        }

        foreach (var ev in events.Accounts)
        {
            if (!MarkSeenLocked(ev.Key)) continue;

            if (ev.Kind == "failed")
            {
                RecentFailures.Add(new FailedAttempt { At = ev.At, User = ev.User, Address = ev.Address });
                TrimFailuresLocked();
                int count = RecentFailures.Count(f => (DateTime.Now - f.At).TotalMinutes <= 10);
                if (count >= FailedBurst)
                {
                    var latest = ev;
                    AddFindingLocked(findings, histories,
                        "failed-burst", TimeSpan.FromMinutes(10), true,
                        "Several sign-in attempts failed",
                        $"{count} sign-in attempts failed in the last 10 minutes. The latest was for {latest.User} from {latest.Address}. It may be a forgotten password, but if you do not recognise it, change your password or ask for help. Vitals has not changed anything.",
                        "Several sign-in attempts failed — see Antivirus",
                        $"Several sign-in attempts failed ({count} in 10 minutes)",
                        $"Latest: {latest.User} from {latest.Address} at {latest.At:HH:mm}.");
                }
            }
            else if (ev.Kind == "created")
            {
                AddFindingLocked(findings, histories,
                    $"acctadd:{ev.User}", TimeSpan.FromHours(NotifyTtlHours), false,
                    "A new local account was created",
                    $"Windows recorded a new local account, {ev.User}, at {ev.At:HH:mm}. If you did not create it, open Settings > Accounts or ask for help. Vitals has not changed anything.",
                    $"New local account: {CleanLabel(ev.User, 28)} — see Antivirus",
                    $"New local account created: {ev.User}",
                    $"Windows recorded the account at {ev.At:d MMM HH:mm}.");
            }
        }

        TrimFailuresLocked();
    }

    static void TrimFailuresLocked()
    {
        var cutoff = DateTime.Now.AddMinutes(-10);
        RecentFailures.RemoveAll(f => f.At < cutoff);
        if (RecentFailures.Count > 60)
            RecentFailures.RemoveRange(0, RecentFailures.Count - 60);
    }

    static bool MarkSeenLocked(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        _file.SeenEvents ??= new List<string>();
        if (_file.SeenEvents.Contains(key, StringComparer.OrdinalIgnoreCase)) return false;
        _file.SeenEvents.Add(key);
        if (_file.SeenEvents.Count > MaxSeenEvents)
            _file.SeenEvents.RemoveRange(0, _file.SeenEvents.Count - MaxSeenEvents);
        _dirty = true;
        return true;
    }

    static bool ReadEvents(string log, string query, int max, Action<EventRecord> handle)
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
            return true;
        }
        catch { return false; }
    }

    static Dictionary<string, string> EventData(EventRecord rec)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var doc = XDocument.Parse(rec.ToXml());
            foreach (var el in doc.Descendants().Where(e => e.Name.LocalName == "Data"))
            {
                string name = (string)el.Attribute("Name");
                string value = el.Value?.Trim();
                if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(value)) continue;
                if (!map.ContainsKey(name)) map[name] = value;
            }

            var userData = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "UserData");
            if (userData != null)
            {
                foreach (var child in userData.Descendants())
                {
                    if (child.HasElements) continue;
                    string value = child.Value?.Trim();
                    if (string.IsNullOrWhiteSpace(value)) continue;
                    string name = child.Name.LocalName;
                    if (!map.ContainsKey(name)) map[name] = value;
                }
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

    static bool IsRemoteAddress(string address)
    {
        if (string.IsNullOrWhiteSpace(address)) return false;
        string text = address.Trim();
        if (text.Equals("LOCAL", StringComparison.OrdinalIgnoreCase)) return false;
        if (text.Equals("127.0.0.1", StringComparison.Ordinal) ||
            text.Equals("::1", StringComparison.Ordinal) ||
            text.Equals("localhost", StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    // ------------------------------------------------------------------ posture reads

    static Posture ReadPosture()
    {
        var p = new Posture();

        try
        {
            using var ts = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Terminal Server");
            using var rdp = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\Terminal Server\WinStations\RDP-Tcp");
            object deny = ts?.GetValue("fDenyTSConnections");
            if (deny != null)
            {
                try
                {
                    p.RdpKnown = true;
                    p.RdpEnabled = Convert.ToInt32(deny, CultureInfo.InvariantCulture) == 0;
                }
                catch { p.RdpKnown = false; }
            }
            object ua = rdp?.GetValue("UserAuthentication");
            if (ua != null)
            {
                try
                {
                    p.NlaKnown = true;
                    p.NlaRequired = Convert.ToInt32(ua, CultureInfo.InvariantCulture) != 0;
                }
                catch { p.NlaKnown = false; }
            }
            object port = rdp?.GetValue("PortNumber");
            if (port != null)
            {
                try
                {
                    int number = Convert.ToInt32(port, CultureInfo.InvariantCulture);
                    if (number > 0 && number <= 65535) p.RdpPort = number;
                }
                catch { }
            }
        }
        catch { }

        try
        {
            var seen = new HashSet<int>();
            foreach (var endpoint in IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners())
            {
                if (RemotePortLabels.ContainsKey(endpoint.Port) || endpoint.Port == p.RdpPort)
                    seen.Add(endpoint.Port);
            }
            p.Ports = seen.OrderBy(x => x).ToList();
        }
        catch { p.Ports = new List<int>(); }

        try
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var proc in Process.GetProcesses())
            {
                string name = null;
                try { name = proc.ProcessName; } catch { }
                try { proc.Dispose(); } catch { }
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (RemoteAppNames.TryGetValue(name, out string label)) names.Add(label);
            }
            p.RemoteApps = names.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            p.AppsKnown = true;
        }
        catch { p.AppsKnown = false; }

        try
        {
            p.WinRmRunning = ServiceScanner.GetStatus("WinRM").state == 4;
            p.RemoteRegistryRunning = ServiceScanner.GetStatus("RemoteRegistry").state == 4;
            p.ServicesKnown = true;
        }
        catch { p.ServicesKnown = false; }

        try
        {
            using var wl = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
            object auto = wl?.GetValue("AutoAdminLogon");
            if (auto != null)
            {
                p.AutoLogonKnown = true;
                p.AutoLogon = string.Equals(auto.ToString()?.Trim(), "1", StringComparison.Ordinal);
            }
        }
        catch { }

        ReadAccountsCached(p);
        return p;
    }

    static void ReadAccountsCached(Posture p)
    {
        lock (PostureGate)
        {
            if (_lastAccountsAt != DateTime.MinValue && DateTime.UtcNow - _lastAccountsAt < TimeSpan.FromSeconds(40))
            {
                p.AccountsKnown = _cachedAccountsKnown;
                p.GuestKnown = _cachedAccountsKnown;
                p.Admins = new List<string>(_cachedAdmins ?? new());
                p.GuestEnabled = _cachedGuestEnabled;
                return;
            }
        }

        bool accountsKnown = false;
        bool guestKnown = false;
        bool guestEnabled = false;
        var admins = new List<string>();
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (type != null)
            {
                dynamic locator = Activator.CreateInstance(type);
                dynamic service = locator.ConnectServer(".", "root\\cimv2");
                var groups = QueryWmi(service, "SELECT Domain, Name, SID FROM Win32_Group WHERE LocalAccount=True AND SID='S-1-5-32-544'");
                if (groups.Count > 0)
                {
                    accountsKnown = true;
                    foreach (var row in groups)
                    {
                        string domain = WmiString(row, "Domain") ?? "";
                        string name = WmiString(row, "Name") ?? "";
                        if (string.IsNullOrWhiteSpace(name)) continue;
                        string assoc =
                            $"ASSOCIATORS OF {{Win32_Group.Domain='{EscapeWql(domain)}',Name='{EscapeWql(name)}'}} " +
                            "WHERE AssocClass=Win32_GroupUser Role=GroupComponent ResultRole=PartComponent";
                        foreach (var member in QueryWmi(service, assoc))
                        {
                            string memberName = WmiString(member, "Name");
                            if (string.IsNullOrWhiteSpace(memberName)) continue;
                            if (!admins.Contains(memberName, StringComparer.OrdinalIgnoreCase))
                                admins.Add(memberName);
                        }
                    }
                }

                var users = QueryWmi(service, "SELECT Name, Disabled, SID FROM Win32_UserAccount WHERE LocalAccount=True");
                guestKnown = true;
                foreach (var row in users)
                {
                    string sid = WmiString(row, "SID") ?? "";
                    string uname = WmiString(row, "Name") ?? "";
                    if (!sid.EndsWith("-501", StringComparison.Ordinal) &&
                        !uname.Equals("Guest", StringComparison.OrdinalIgnoreCase))
                        continue;
                    var disabled = WmiValue(row, "Disabled");
                    guestEnabled = !(disabled is bool b && b);
                }
            }
        }
        catch
        {
            accountsKnown = false;
            guestKnown = false;
        }

        admins.Sort(StringComparer.OrdinalIgnoreCase);
        lock (PostureGate)
        {
            _lastAccountsAt = DateTime.UtcNow;
            _cachedAccountsKnown = accountsKnown;
            _cachedAdmins = admins;
            _cachedGuestEnabled = guestEnabled;
        }

        p.AccountsKnown = accountsKnown;
        p.GuestKnown = guestKnown;
        p.Admins = new List<string>(admins);
        p.GuestEnabled = guestEnabled;
    }

    static List<object> QueryWmi(object service, string wql)
    {
        var list = new List<object>();
        try
        {
            dynamic svc = service;
            dynamic results = svc.ExecQuery(wql);
            if (results == null) return list;
            foreach (dynamic row in results) list.Add((object)row);
        }
        catch { }
        return list;
    }

    static object WmiValue(object row, string name)
    {
        if (row == null) return null;
        try
        {
            var direct = row.GetType().InvokeMember(name, BindingFlags.GetProperty, null, row, null);
            if (direct != null) return direct;
        }
        catch { }

        try
        {
            var props = row.GetType().InvokeMember("Properties_", BindingFlags.GetProperty, null, row, null);
            if (props == null) return null;
            var item = props.GetType().InvokeMember("Item", BindingFlags.InvokeMethod, null, props, new object[] { name });
            if (item == null) return null;
            return item.GetType().InvokeMember("Value", BindingFlags.GetProperty, null, item, null);
        }
        catch { return null; }
    }

    static string WmiString(object row, string name)
    {
        var value = WmiValue(row, name);
        if (value == null) return null;
        try { return Convert.ToString(value, CultureInfo.InvariantCulture)?.Trim(); }
        catch { return null; }
    }

    static string EscapeWql(string text) => (text ?? "").Replace("\\", "\\\\").Replace("'", "\\'");

    // ------------------------------------------------------------------ snapshot

    static IntrusionSnapshot BuildSnapshotLocked(Posture p)
    {
        EnsureLoadedLocked();
        bool enabled = Enabled;
        bool running = _started;
        bool paused = _pauseReason != null;

        var snap = new IntrusionSnapshot
        {
            At = _lastCheck == default ? DateTime.Now : _lastCheck,
            Enabled = enabled,
            Running = running,
            Paused = paused,
            PauseReason = _pauseReason,
            BaselineAt = _file.BaselineReady ? _file.BaselineAt : null
        };

        if (p == null)
        {
            if (!enabled)
            {
                snap.Headline = "Intrusion watch is off";
                snap.Summary = "Turn it on in Settings to watch for break-in signs while Vitals runs.";
                snap.StatusText = "OFF";
                snap.Tone = "info";
            }
            else if (paused)
            {
                snap.Headline = $"Intrusion watch is paused — {_pauseReason}";
                snap.Summary = "Checks resume when the pause ends.";
                snap.StatusText = "PAUSED";
                snap.Tone = "info";
            }
            else if (!running)
            {
                snap.Headline = "Intrusion watch is on";
                snap.Summary = "While Vitals is running, checks read remote access, sign-ins, administrators and new services.";
                snap.StatusText = "ON";
                snap.Tone = "safe";
            }
            else
            {
                snap.Headline = "Checking break-in signs...";
                snap.Summary = "Reading remote-access, sign-in and account signals.";
                snap.StatusText = "CHECK";
                snap.Tone = "info";
            }
            snap.MetaText = BuildMeta(snap);
            return snap;
        }

        var items = new List<IntrusionItem>();

        // ---- remote access
        var remote = new IntrusionItem
        {
            Key = "remote",
            Glyph = "\uE774",
            Title = "Remote access"
        };
        bool rdpOn = p.RdpKnown && p.RdpEnabled;
        var ports = p.Ports ?? new List<int>();
        var apps = p.RemoteApps ?? new List<string>();
        string signInLine = BuildLastRemoteLineLocked();
        string extras = BuildRemoteExtras(p, ports, apps);
        bool rdpReview = rdpOn && p.NlaKnown && !p.NlaRequired;
        if (!p.RdpKnown)
        {
            remote.State = "unknown";
            remote.Badge = "UNKNOWN";
            remote.Value = "Unknown";
            remote.Detail = "Windows did not return the Remote Desktop setting. Vitals won't guess." +
                            (extras.Length > 0 ? " " + extras : "");
        }
        else if (rdpReview)
        {
            remote.State = "review";
            remote.Badge = "REVIEW";
            remote.Value = "On · NLA off";
            remote.Detail = $"Remote Desktop is on (port {p.RdpPort}) without Network Level Authentication. " +
                            signInLine + (extras.Length > 0 ? " " + extras : "");
        }
        else if (rdpOn)
        {
            remote.State = "notice";
            remote.Badge = "ON";
            remote.Value = $"On · port {p.RdpPort}";
            remote.Detail = $"Remote Desktop is on{(p.NlaKnown && p.NlaRequired ? " with Network Level Authentication" : "")}. " +
                            signInLine + (extras.Length > 0 ? " " + extras : "");
        }
        else if (_file.LastRemoteWhileOff &&
                 (_file.LastRemoteAt == null || (DateTime.Now - _file.LastRemoteAt.Value).TotalHours <= 48))
        {
            remote.State = "review";
            remote.Badge = "REVIEW";
            remote.Value = "Remote sign-in";
            remote.Detail = signInLine + " Remote Desktop is off, so this is unusual.";
        }
        else if (apps.Count > 0 || ports.Count > 0)
        {
            remote.State = "notice";
            remote.Badge = "NOTE";
            remote.Value = ports.Count > 0
                ? $"{ports.Count} port{(ports.Count == 1 ? "" : "s")} open"
                : "App running";
            remote.Detail = $"Remote Desktop is off. {extras} {signInLine}".Trim();
        }
        else
        {
            remote.State = "good";
            remote.Badge = "OFF";
            remote.Value = "Off";
            remote.Detail = "Remote Desktop is off and no remote-control tools or ports are active. " + signInLine;
        }
        items.Add(remote);

        // ---- sign-in attempts
        var signIn = new IntrusionItem
        {
            Key = "signin",
            Glyph = "\uE72E",
            Title = "Sign-in attempts"
        };
        if (!Admin.IsElevated)
        {
            signIn.State = "limited";
            signIn.Badge = "ADMIN";
            signIn.Value = "Needs administrator";
            signIn.Detail = "Windows only lets administrator sessions read failed sign-in records. Vitals won't guess.";
        }
        else if (_securityChecked && !_securityReadable)
        {
            signIn.State = "limited";
            signIn.Badge = "LIMITED";
            signIn.Value = "Not available";
            signIn.Detail = "Windows did not return the Security log. Open Event Viewer or ask for help. Vitals won't guess.";
        }
        else if (!_securityChecked)
        {
            if (!_started)
            {
                signIn.State = "limited";
                signIn.Badge = "ADMIN";
                signIn.Value = "Needs administrator";
                signIn.Detail = "Windows only lets administrator sessions read failed sign-in records. Vitals won't guess.";
            }
            else
            {
                signIn.State = "unknown";
                signIn.Badge = "WAITING";
                signIn.Value = "Not checked yet";
                signIn.Detail = "The first sign-in check runs shortly after Intrusion watch starts.";
            }
        }
        else
        {
            int recent = RecentFailures.Count(f => (DateTime.Now - f.At).TotalMinutes <= 10);
            var latest = RecentFailures.OrderByDescending(f => f.At).FirstOrDefault();
            if (recent >= FailedBurst && latest != null)
            {
                signIn.State = "review";
                signIn.Badge = "REVIEW";
                signIn.Value = $"{recent} in 10 min";
                signIn.Detail = $"Latest was for {latest.User} from {latest.Address}. If you don't recognise it, change your password or ask for help.";
            }
            else if (recent > 0 && latest != null)
            {
                signIn.State = "notice";
                signIn.Badge = "NOTE";
                signIn.Value = $"{recent} recent";
                signIn.Detail = $"Latest failed attempt was for {latest.User} from {latest.Address}.";
            }
            else
            {
                signIn.State = "good";
                signIn.Badge = "CLEAR";
                signIn.Value = "None recent";
                signIn.Detail = "No failed sign-in in the last 10 minutes.";
            }
        }
        items.Add(signIn);

        // ---- local administrators / accounts
        var accounts = new IntrusionItem
        {
            Key = "accounts",
            Glyph = "\uE7E8",
            Title = "Accounts"
        };
        if (!p.AccountsKnown)
        {
            accounts.State = "limited";
            accounts.Badge = "ADMIN";
            accounts.Value = "Needs administrator";
            accounts.Detail = "Windows did not return the local account list. Run Vitals as administrator or open Settings > Accounts to review.";
        }
        else
        {
            bool guestOn = p.GuestKnown && p.GuestEnabled;
            bool autoOn = p.AutoLogonKnown && p.AutoLogon;
            var admins = p.Admins ?? new List<string>();
            accounts.State = guestOn ? "review" : autoOn ? "notice" : "good";
            accounts.Badge = guestOn ? "REVIEW" : autoOn ? "NOTE" : "CLEAR";
            accounts.Value = $"{admins.Count} admin{(admins.Count == 1 ? "" : "s")}";
            string names = admins.Count == 0 ? "No administrators listed" : JoinNames(admins, 4);
            accounts.Detail = names +
                              (p.GuestKnown ? $" · Guest is {(guestOn ? "on" : "off")}" : "") +
                              (autoOn ? " · Automatic sign-in is on" : "");
        }
        items.Add(accounts);

        // ---- new background services
        var services = new IntrusionItem
        {
            Key = "services",
            Glyph = "\uE9F5",
            Title = "New services"
        };
        var recentRisky = (_file.RiskyServices ?? new List<IntrusionRiskyService>())
            .Where(s => (DateTime.Now - s.At).TotalDays <= 7)
            .OrderByDescending(s => s.At).ToList();
        if (recentRisky.Count > 0)
        {
            var last = recentRisky[0];
            services.State = "review";
            services.Badge = "REVIEW";
            services.Value = recentRisky.Count == 1 ? "1 to review" : $"{recentRisky.Count} to review";
            services.Detail = $"Latest: {Shorten(last.Name, 40)} from {Shorten(last.Path, 70)} ({last.At:d MMM HH:mm}).";
        }
        else if (_file.LastServiceAt != null && !string.IsNullOrWhiteSpace(_file.LastServiceName))
        {
            services.State = "good";
            services.Badge = "CLEAR";
            services.Value = $"{_file.ServicesSeen} new";
            services.Detail = $"Last: {Shorten(_file.LastServiceName, 40)} at {_file.LastServiceAt:d MMM HH:mm}, in a usual program folder.";
        }
        else
        {
            services.State = "good";
            services.Badge = "CLEAR";
            services.Value = "None seen";
            services.Detail = _file.BaselineReady
                ? $"No new background service recorded since {_file.BaselineAt:d MMM HH:mm}."
                : "No new background service recorded yet.";
        }
        items.Add(services);

        snap.Items = items;
        int review = items.Count(i => i.State == "review");
        int limited = items.Count(i => i.State == "limited");

        if (!enabled)
        {
            snap.Headline = "Intrusion watch is off";
            snap.Summary = "Turn it on in Settings to watch for break-in signs while Vitals runs.";
            snap.StatusText = "OFF";
            snap.Tone = "info";
        }
        else if (paused)
        {
            snap.Headline = $"Intrusion watch is paused — {_pauseReason}";
            snap.Summary = "Checks resume when the pause ends.";
            snap.StatusText = "PAUSED";
            snap.Tone = "info";
        }
        else
        {
            snap.Headline = review > 0
                ? "Intrusion watch wants a look"
                : running ? "Watching for break-in attempts" : "Intrusion watch is on";
            snap.StatusText = review > 0 ? "REVIEW" : "ON";
            snap.Tone = review > 0 ? "warn" : "safe";

            if (review > 0)
            {
                snap.Summary = "One check needs a look below. Vitals only reads Windows' signals and has not changed anything.";
            }
            else
            {
                var facts = new List<string>();
                if (p.RdpKnown && !p.RdpEnabled) facts.Add("Remote Desktop is off");
                else if (rdpOn) facts.Add("Remote Desktop is on");
                else facts.Add("Remote access is unknown");
                facts.Add(p.AccountsKnown
                    ? $"{p.Admins?.Count ?? 0} administrator{(p.Admins?.Count == 1 ? "" : "s")}"
                    : "accounts need administrator");
                if (limited > 0 && Admin.IsElevated == false) facts.Add("sign-in attempts need administrator");
                snap.Summary = string.Join(" · ", facts) + ".";
            }
        }

        snap.MetaText = BuildMeta(snap);
        return snap;
    }

    static string BuildLastRemoteLineLocked()
    {
        if (_file.LastRemoteAt == null)
        {
            return _file.BaselineReady
                ? $"No remote sign-in recorded since {_file.BaselineAt:d MMM HH:mm}."
                : "No remote sign-in recorded yet.";
        }
        string who = string.IsNullOrWhiteSpace(_file.LastRemoteUser) ? "" : $" ({Shorten(_file.LastRemoteUser, 40)})";
        string from = string.IsNullOrWhiteSpace(_file.LastRemoteAddress) ? "" : $" from {Shorten(_file.LastRemoteAddress, 50)}";
        return $"Last remote sign-in: {_file.LastRemoteAt:d MMM HH:mm}{from}{who}.";
    }

    static string BuildRemoteExtras(Posture p, List<int> ports, List<string> apps)
    {
        var bits = new List<string>();
        var otherPorts = ports.Where(port => !(p.RdpKnown && p.RdpEnabled && port == p.RdpPort)).ToList();
        if (otherPorts.Count > 0)
            bits.Add("Listening: " + string.Join(", ", otherPorts.Select(port => $"{port} ({PortLabel(port)})")) + ".");
        if (apps.Count > 0)
            bits.Add("Running: " + string.Join(", ", apps) + ".");
        return string.Join(" ", bits);
    }

    static string BuildMeta(IntrusionSnapshot snap)
    {
        if (snap.BaselineAt != null)
            return $"Watching since {snap.BaselineAt:d MMM HH:mm} · read-only";
        return "Read-only · starting point not set yet";
    }

    static string PortLabel(int port) =>
        RemotePortLabels.TryGetValue(port, out string label) ? label : "remote access";

    static string JoinNames(IReadOnlyList<string> names, int max)
    {
        if (names == null || names.Count == 0) return "";
        string head = string.Join(", ", names.Take(max));
        return names.Count > max ? $"{head} and {names.Count - max} more" : head;
    }

    static bool IsRiskyServicePath(string raw)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string path = NormalizeImagePath(raw);
            if (string.IsNullOrWhiteSpace(path)) return false;

            bool underTrusted = false;
            foreach (string root in TrustedRoots())
            {
                if (string.IsNullOrWhiteSpace(root)) continue;
                if (IsUnder(path, root)) { underTrusted = true; break; }
            }
            return !underTrusted;
        }
        catch { return false; }
    }

    static IEnumerable<string> TrustedRoots()
    {
        var roots = new List<string>();
        void Add(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return;
            try
            {
                dir = Path.GetFullPath(dir).TrimEnd('\\', '/');
                if (!roots.Contains(dir, StringComparer.OrdinalIgnoreCase)) roots.Add(dir);
            }
            catch { }
        }
        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); } catch { }
        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)); } catch { }
        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)); } catch { }
        try { Add(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)); } catch { }
        return roots;
    }

    static string NormalizeImagePath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string text = raw.Trim();
        if (text.Length >= 4 && text[0] == '\\' && text[1] == '?' && text[2] == '?' && text[3] == '\\')
            text = text.Substring(4);

        // Service paths may be quoted and may carry command-line arguments.
        // Keep only the executable or driver path, never the arguments.
        if (text.StartsWith("\"", StringComparison.Ordinal))
        {
            int end = text.IndexOf('"', 1);
            if (end > 1) text = text.Substring(1, end - 1);
        }
        else
        {
            foreach (string ext in new[] { ".exe", ".sys", ".dll", ".com", ".bat", ".cmd", ".ps1" })
            {
                int idx = text.IndexOf(ext, StringComparison.OrdinalIgnoreCase);
                if (idx <= 0) continue;
                int end = idx + ext.Length;
                if (end >= text.Length || char.IsWhiteSpace(text[end]) || text[end] == '"' || text[end] == ',')
                {
                    text = text.Substring(0, end);
                    break;
                }
            }
        }
        text = text.Trim().Trim('"');

        if (text.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase))
            text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                text.Substring(@"\SystemRoot\".Length));
        else if (text.StartsWith(@"\??\", StringComparison.Ordinal))
            text = text.Substring(4);
        text = Environment.ExpandEnvironmentVariables(text);
        try
        {
            if (File.Exists(text)) text = Path.GetDirectoryName(text) ?? text;
        }
        catch { }
        return text;
    }

    static string DisplayPath(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "(no path listed)";
        string text = raw.Trim();
        try
        {
            string normalized = NormalizeImagePath(text);
            if (!string.IsNullOrWhiteSpace(normalized)) text = normalized;
        }
        catch { }
        return Shorten(text, 100);
    }

    static bool IsUnder(string path, string root)
    {
        if (string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(root)) return false;
        string r = root.TrimEnd('\\', '/');
        if (path.Equals(r, StringComparison.OrdinalIgnoreCase)) return true;
        return path.Length > r.Length &&
               path.StartsWith(r, StringComparison.OrdinalIgnoreCase) &&
               (path[r.Length] == '\\' || path[r.Length] == '/');
    }

    static string Shorten(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        text = Regex.Replace(text.Trim(), @"\s+", " ");
        return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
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
        _file.Admins ??= new List<string>();
        _file.Ports ??= new List<int>();
        _file.RemoteApps ??= new List<string>();
        _file.SeenEvents ??= new List<string>();
        _file.RiskyServices ??= new List<IntrusionRiskyService>();
        var notified = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (_file.Notified != null)
        {
            foreach (var pair in _file.Notified) notified[pair.Key] = pair.Value;
        }
        _file.Notified = notified;
    }

    static void SaveIfDirtyLocked()
    {
        if (_dirty) SaveLocked();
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

    static void FireChanged()
    {
        try { Changed?.Invoke(); } catch { }
    }

    static void FireFinding(IntrusionFinding finding)
    {
        try { Finding?.Invoke(finding); } catch { }
    }
}
