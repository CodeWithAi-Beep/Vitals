using System.Globalization;
using System.Reflection;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>One tile in the Antivirus status strip.</summary>
public sealed class AntivirusTile
{
    public string Key { get; set; }
    public string Glyph { get; set; }
    public string Label { get; set; }
    public string Value { get; set; }
    public string Detail { get; set; }
    public string Badge { get; set; }
    public string State { get; set; } = "unknown"; // good / warn / info / unknown
}

/// <summary>One read-only protection check shown on the Antivirus page.</summary>
public sealed class AntivirusCheck
{
    public string Key { get; set; }
    public string Glyph { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public string Badge { get; set; } = "OK";
    public string State { get; set; } = "unknown"; // good / warn / info / limited / unknown
}

/// <summary>A Defender detection record, shown in the activity card.</summary>
public sealed class AntivirusActivity
{
    public string Title { get; set; }
    public string Detail { get; set; }
    public bool HasItems => !string.IsNullOrWhiteSpace(Title);
}

/// <summary>
/// A Defender detection row returned for a scan report. Badge and state are
/// derived from Defender's own status and cleaning action, never invented.
/// </summary>
public sealed class AntivirusDetection
{
    public long ThreatID { get; set; }
    public string ThreatName { get; set; }
    public string File { get; set; }
    public DateTime? At { get; set; }
    public string Badge { get; set; } = "REPORTED";
    public string State { get; set; } = "unknown"; // handled / review / unknown

    [JsonIgnore] public string Title => string.IsNullOrWhiteSpace(ThreatName) ? $"Threat #{ThreatID}" : ThreatName;

    [JsonIgnore]
    public string WhenText => At.HasValue ? At.Value.ToString("d MMM yyyy · HH:mm") : "Time not recorded";

    [JsonIgnore]
    public string Detail => string.IsNullOrWhiteSpace(File) ? WhenText : $"{WhenText} · {File}";

    [JsonIgnore] public bool IsReview => State == "review";
}

public sealed class AntivirusSnapshot
{
    public DateTime At { get; set; }
    public bool Elevated { get; set; }

    public bool DefenderAvailable { get; set; }
    public string DefenderError { get; set; }

    public string Headline { get; set; }
    public string Summary { get; set; }
    public string StatusText { get; set; }
    public string StatusTone { get; set; } = "safe"; // safe / warn / info
    public string EngineText { get; set; }

    public int GoodCount { get; set; }
    public int CheckCount { get; set; }
    public int WarnCount { get; set; }
    public int NoteCount { get; set; }
    public int LimitedCount { get; set; }

    public bool ActiveThreats { get; set; }
    public bool ActivityKnown { get; set; }
    public string ActivitySummary { get; set; }
    public List<AntivirusActivity> Activity { get; set; } = new();
    public List<AntivirusTile> Tiles { get; set; } = new();
    public List<AntivirusCheck> Checks { get; set; } = new();
}

/// <summary>
/// Read-only audit of Windows Defender, Windows Firewall and basic protection
/// posture. Everything here uses documented read paths (Defender WMI provider,
/// firewall COM automation, registry) and never changes a setting. Anything
/// Windows hides from standard accounts is reported as needing administrator
/// rather than guessed.
/// </summary>
public static class AntivirusProbe
{
    sealed class DefenderStatus
    {
        public bool Available;
        public bool AntivirusEnabled;
        public bool Realtime;
        public bool Behavior;
        public bool Ioav;
        public bool OnAccess;
        public bool Tamper;
        public bool SignaturesOutOfDate;
        public bool QuickOverdue;
        public bool FullOverdue;
        public string RunningMode;
        public string EngineVersion;
        public string ProductVersion;
        public string SignatureVersion;
        public DateTime? SignatureUpdated;
        public int? SignatureAge;
        public int? QuickScanAge;
        public DateTime? QuickScanEnd;
        public int? FullScanAge;
        public DateTime? FullScanEnd;
    }

    sealed class DefenderPrefs
    {
        public bool Available;
        public bool DisableScriptScanning;
        public bool DisableArchiveScanning;
        public bool DisableRemovableDriveScanning;
        public int MapsReporting = -1;
        public int PuaProtection = -1;
        public int ControlledFolderAccess = -1;
        public bool ExclusionsHidden;
        public bool ExclusionsKnown;
        public int ExclusionCount;
        public int PathCount;
        public int ExtensionCount;
        public int ProcessCount;
    }

    public static AntivirusSnapshot Read()
    {
        var snap = new AntivirusSnapshot { At = DateTime.Now, Elevated = Admin.IsElevated };
        var status = ReadDefenderStatus(out string statusError);
        var prefs = ReadDefenderPrefs();

        snap.DefenderAvailable = status.Available;
        snap.DefenderError = statusError;
        snap.EngineText = status.Available
            ? $"Engine {ShortVersion(status.EngineVersion)} · {ModeText(status.RunningMode)}"
            : "Windows Defender status could not be read";

        BuildTiles(snap, status, prefs);
        BuildChecks(snap, status, prefs);
        ReadActivity(snap);
        BuildSummary(snap, status);
        return snap;
    }

    // ------------------------------------------------------------------ Defender WMI

    static DefenderStatus ReadDefenderStatus(out string error)
    {
        error = null;
        var status = new DefenderStatus();

        try
        {
            object svc = Connect(out bool connected);
            if (!connected)
            {
                error = "Defender WMI provider unavailable";
                return status;
            }

            var rows = Query(svc, "SELECT * FROM MSFT_MpComputerStatus");
            if (rows.Count == 0)
            {
                error = "Defender returned no status";
                return status;
            }

            object row = rows[0];
            status.Available = true;
            status.AntivirusEnabled = GetBool(row, "AntivirusEnabled");
            status.Realtime = GetBool(row, "RealTimeProtectionEnabled");
            status.Behavior = GetBool(row, "BehaviorMonitorEnabled");
            status.Ioav = GetBool(row, "IoavProtectionEnabled");
            status.OnAccess = GetBool(row, "OnAccessProtectionEnabled");
            status.Tamper = GetBool(row, "IsTamperProtected");
            status.SignaturesOutOfDate = GetBool(row, "DefenderSignaturesOutOfDate");
            status.QuickOverdue = GetBool(row, "QuickScanOverdue");
            status.FullOverdue = GetBool(row, "FullScanOverdue");
            status.RunningMode = GetString(row, "AMRunningMode");
            status.EngineVersion = GetString(row, "AMProductVersion") ?? GetString(row, "AMEngineVersion");
            status.ProductVersion = GetString(row, "AMProductVersion");
            status.SignatureVersion = GetString(row, "AntivirusSignatureVersion");
            status.SignatureUpdated = GetDate(row, "AntivirusSignatureLastUpdated");
            status.SignatureAge = GetInt(row, "AntivirusSignatureAge");
            status.QuickScanAge = GetInt(row, "QuickScanAge");
            status.QuickScanEnd = GetDate(row, "QuickScanEndTime");
            status.FullScanAge = GetInt(row, "FullScanAge");
            status.FullScanEnd = GetDate(row, "FullScanEndTime");
        }
        catch (Exception ex)
        {
            status.Available = false;
            error = ex.GetType().Name;
        }

        return status;
    }

    static DefenderPrefs ReadDefenderPrefs()
    {
        var prefs = new DefenderPrefs();
        try
        {
            object svc = Connect(out bool connected);
            if (!connected) return prefs;

            var rows = Query(svc, "SELECT * FROM MSFT_MpPreference");
            if (rows.Count == 0) return prefs;

            object row = rows[0];
            prefs.Available = true;
            prefs.DisableScriptScanning = GetBool(row, "DisableScriptScanning");
            prefs.DisableArchiveScanning = GetBool(row, "DisableArchiveScanning");
            prefs.DisableRemovableDriveScanning = GetBool(row, "DisableRemovableDriveScanning");
            prefs.MapsReporting = GetInt(row, "MAPSReporting") ?? -1;
            prefs.PuaProtection = GetInt(row, "PUAProtection") ?? -1;
            prefs.ControlledFolderAccess = GetInt(row, "EnableControlledFolderAccess") ?? -1;

            var paths = GetStrings(row, "ExclusionPath");
            var exts = GetStrings(row, "ExclusionExtension");
            var procs = GetStrings(row, "ExclusionProcess");

            prefs.ExclusionsHidden = IsHiddenExclusions(paths) || IsHiddenExclusions(exts) || IsHiddenExclusions(procs);
            if (!prefs.ExclusionsHidden)
            {
                prefs.ExclusionsKnown = paths != null || exts != null || procs != null;
                prefs.PathCount = paths?.Length ?? 0;
                prefs.ExtensionCount = exts?.Length ?? 0;
                prefs.ProcessCount = procs?.Length ?? 0;
                prefs.ExclusionCount = prefs.PathCount + prefs.ExtensionCount + prefs.ProcessCount;
            }
        }
        catch { }

        return prefs;
    }

    static bool IsHiddenExclusions(string[] values)
    {
        if (values == null) return false;
        foreach (var value in values)
            if (!string.IsNullOrEmpty(value) &&
                value.IndexOf("administrator", StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        return false;
    }

    static object Connect(out bool connected)
    {
        connected = false;
        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (type == null) return null;
            dynamic locator = Activator.CreateInstance(type);
            dynamic svc = locator.ConnectServer(".", "root/Microsoft/Windows/Defender");
            if (svc == null) return null;
            connected = true;
            return svc;
        }
        catch { return null; }
    }

    static List<object> Query(object svc, string wql)
    {
        var list = new List<object>();
        try
        {
            dynamic service = svc;
            dynamic results = service.ExecQuery(wql);
            if (results == null) return list;
            foreach (dynamic row in results)
                list.Add((object)row);
        }
        catch { }
        return list;
    }

    static object Prop(object row, string name)
    {
        if (row == null) return null;
        try
        {
            return row.GetType().InvokeMember(name, BindingFlags.GetProperty, null, row, null);
        }
        catch { return null; }
    }

    static bool GetBool(object row, string name)
    {
        var value = Prop(row, name);
        return value is bool b && b;
    }

    static string GetString(object row, string name) => Prop(row, name) as string;

    static int? GetInt(object row, string name)
    {
        var value = Prop(row, name);
        if (value == null) return null;
        try { return Convert.ToInt32(value); }
        catch { return null; }
    }

    static DateTime? GetDate(object row, string name)
    {
        var value = Prop(row, name);
        if (value is DateTime date)
            return date.Year > 1900 ? date : null;
        if (value is string text)
        {
            // WMI COM hands back DMTF timestamps such as 20261219010520.000000+000 (UTC).
            if (text.Length >= 14 && DateTime.TryParseExact(text.Substring(0, 14), "yyyyMMddHHmmss",
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var dmtf))
                return DateTime.SpecifyKind(dmtf, DateTimeKind.Utc).ToLocalTime();
            if (DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return parsed;
        }
        return null;
    }

    static string[] GetStrings(object row, string name)
    {
        var value = Prop(row, name);
        if (value == null) return null;
        if (value is string single) return new[] { single };
        if (value is string[] array) return array;
        if (value is System.Collections.IEnumerable sequence)
        {
            var items = new List<string>();
            foreach (var item in sequence)
                if (item is string s && !string.IsNullOrWhiteSpace(s)) items.Add(s);
            return items.ToArray();
        }
        return null;
    }

    // ------------------------------------------------------------------ Firewall

    static (bool known, bool domain, bool priv, bool pub, string source) ReadFirewall()
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type != null)
            {
                object fw = Activator.CreateInstance(type);
                bool On(int profile)
                {
                    if (fw == null) return false;
                    try
                    {
                        var value = type.InvokeMember("FirewallEnabled", BindingFlags.GetProperty, null, fw,
                            new object[] { profile });
                        return value is bool b && b;
                    }
                    catch { return false; }
                }

                try
                {
                    bool domain = On(1);
                    bool priv = On(2);
                    bool pub = On(4);
                    return (true, domain, priv, pub, "firewall");
                }
                catch { }
            }
        }
        catch { }

        try
        {
            const string root = @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy";
            int? Read(string key)
            {
                using var k = Registry.LocalMachine.OpenSubKey(root + "\\" + key);
                return k?.GetValue("EnableFirewall") as int?;
            }

            int? domain = Read("DomainProfile");
            int? standard = Read("StandardProfile");
            int? pub = Read("PublicProfile");
            if (domain.HasValue || standard.HasValue || pub.HasValue)
                return (true, domain == 1, standard == 1, pub == 1, "registry");
        }
        catch { }

        return (false, false, false, false, null);
    }

    // ------------------------------------------------------------------ tiles

    static void BuildTiles(AntivirusSnapshot snap, DefenderStatus status, DefenderPrefs prefs)
    {
        snap.Tiles.Add(RealtimeTile(status));
        snap.Tiles.Add(DefinitionsTile(status));
        snap.Tiles.Add(FirewallTile());
        snap.Tiles.Add(TamperTile(status));
        snap.Tiles.Add(ScanTile(status));
    }

    static AntivirusTile RealtimeTile(DefenderStatus status)
    {
        if (!status.Available)
            return new AntivirusTile
            {
                Key = "realtime", Glyph = "\uEA18", Label = "REAL-TIME PROTECTION",
                Value = "Unknown", Badge = "UNKNOWN",
                Detail = "Could not read Defender status on this PC.",
                State = "unknown"
            };

        if (status.Realtime)
            return new AntivirusTile
            {
                Key = "realtime", Glyph = "\uEA18", Label = "REAL-TIME PROTECTION",
                Value = "On", Badge = "ON",
                Detail = status.Behavior && status.Ioav
                    ? "Watching files, downloads and app behavior."
                    : "Watching this PC, with some checks reduced.",
                State = status.Behavior && status.Ioav ? "good" : "info"
            };

        bool passive = IsPassive(status.RunningMode);
        return new AntivirusTile
        {
            Key = "realtime", Glyph = "\uEA18", Label = "REAL-TIME PROTECTION",
            Value = passive ? "Passive" : "Off",
            Badge = passive ? "PASSIVE" : "OFF",
            Detail = passive
                ? "Defender is sharing the job with another antivirus."
                : "Windows Security can turn real-time protection back on.",
            State = passive ? "info" : "warn"
        };
    }

    static AntivirusTile DefinitionsTile(DefenderStatus status)
    {
        if (!status.Available || (string.IsNullOrWhiteSpace(status.SignatureVersion) && !status.SignatureAge.HasValue))
            return new AntivirusTile
            {
                Key = "definitions", Glyph = "\uE895", Label = "VIRUS DEFINITIONS",
                Value = "Unknown", Badge = "UNKNOWN",
                Detail = "Defender did not report its definition version.",
                State = "unknown"
            };

        string version = string.IsNullOrWhiteSpace(status.SignatureVersion) ? "installed" : "v" + status.SignatureVersion;
        int? age = EffectiveSignatureAge(status);
        string updated = status.SignatureUpdated.HasValue ? TimeText(status.SignatureUpdated.Value) : null;
        string detail = updated == null ? version : $"{version} · updated {updated}";

        if (status.SignaturesOutOfDate || (age.HasValue && age.Value > 3))
        {
            string value = age.HasValue && age.Value > 1 ? $"{age.Value} days old" : "Out of date";
            return new AntivirusTile
            {
                Key = "definitions", Glyph = "\uE895", Label = "VIRUS DEFINITIONS",
                Value = value, Badge = "UPDATE", Detail = $"{detail}. Windows Update can refresh them.",
                State = "warn"
            };
        }

        if (status.SignaturesOutOfDate == false && age.HasValue && age.Value <= 3)
            return new AntivirusTile
            {
                Key = "definitions", Glyph = "\uE895", Label = "VIRUS DEFINITIONS",
                Value = "Up to date", Badge = "CURRENT", Detail = detail, State = "good"
            };

        return new AntivirusTile
        {
            Key = "definitions", Glyph = "\uE895", Label = "VIRUS DEFINITIONS",
            Value = "Installed", Badge = "CURRENT", Detail = detail, State = "good"
        };
    }

    static AntivirusTile FirewallTile()
    {
        var fw = ReadFirewall();
        if (!fw.known)
            return new AntivirusTile
            {
                Key = "firewall", Glyph = "\uE83D", Label = "WINDOWS FIREWALL",
                Value = "Unknown", Badge = "UNKNOWN",
                Detail = "Could not read the Windows Firewall state.",
                State = "unknown"
            };

        int on = (fw.domain ? 1 : 0) + (fw.priv ? 1 : 0) + (fw.pub ? 1 : 0);
        if (on == 3)
            return new AntivirusTile
            {
                Key = "firewall", Glyph = "\uE83D", Label = "WINDOWS FIREWALL",
                Value = "All on", Badge = "3 OF 3",
                Detail = "Domain, private and public networks are guarded.",
                State = "good"
            };

        var off = new List<string>();
        if (!fw.domain) off.Add("domain");
        if (!fw.priv) off.Add("private");
        if (!fw.pub) off.Add("public");
        return new AntivirusTile
        {
            Key = "firewall", Glyph = "\uE83D", Label = "WINDOWS FIREWALL",
            Value = $"{on} of 3 on", Badge = "CHECK",
            Detail = $"Off for {string.Join(" and ", off)} networks. Windows Security can turn it on.",
            State = "warn"
        };
    }

    static AntivirusTile TamperTile(DefenderStatus status)
    {
        if (!status.Available)
            return new AntivirusTile
            {
                Key = "tamper", Glyph = "\uE72E", Label = "TAMPER PROTECTION",
                Value = "Unknown", Badge = "UNKNOWN",
                Detail = "Could not read Defender's tamper protection state.",
                State = "unknown"
            };

        return status.Tamper
            ? new AntivirusTile
            {
                Key = "tamper", Glyph = "\uE72E", Label = "TAMPER PROTECTION",
                Value = "On", Badge = "ON",
                Detail = "Stops apps from quietly switching protection off.",
                State = "good"
            }
            : new AntivirusTile
            {
                Key = "tamper", Glyph = "\uE72E", Label = "TAMPER PROTECTION",
                Value = "Off", Badge = "OFF",
                Detail = "Windows Security can switch tamper protection back on.",
                State = "warn"
            };
    }

    static AntivirusTile ScanTile(DefenderStatus status)
    {
        if (!status.Available)
            return new AntivirusTile
            {
                Key = "scan", Glyph = "\uE721", Label = "LAST QUICK SCAN",
                Value = "Unknown", Badge = "UNKNOWN",
                Detail = "Defender did not report its scan history.",
                State = "unknown"
            };

        string full = status.FullScanEnd.HasValue
            ? $"Full scan: {status.FullScanEnd.Value:d MMM yyyy}"
            : "Full scan: not recorded";

        if (!status.QuickScanEnd.HasValue && !status.QuickScanAge.HasValue)
            return new AntivirusTile
            {
                Key = "scan", Glyph = "\uE721", Label = "LAST QUICK SCAN",
                Value = "Not recorded", Badge = "NOTE",
                Detail = full + ". You can run a scan from Windows Security.",
                State = "info"
            };

        string value = status.QuickScanAge.HasValue
            ? UpperFirst(AgeWords(status.QuickScanAge.Value))
            : status.QuickScanEnd.HasValue ? UpperFirst(RelativeTime(status.QuickScanEnd.Value)) : "Recorded";

        if (status.QuickOverdue || (status.QuickScanAge ?? 0) > 14)
            return new AntivirusTile
            {
                Key = "scan", Glyph = "\uE721", Label = "LAST QUICK SCAN",
                Value = value, Badge = "DUE",
                Detail = $"{full}. A quick scan from Windows Security takes a few minutes.",
                State = "warn"
            };

        return new AntivirusTile
        {
            Key = "scan", Glyph = "\uE721", Label = "LAST QUICK SCAN",
            Value = value, Badge = "RECENT", Detail = full,
            State = "good"
        };
    }

    // ------------------------------------------------------------------ checks

    static void BuildChecks(AntivirusSnapshot snap, DefenderStatus status, DefenderPrefs prefs)
    {
        var checks = snap.Checks;

        // 1. Real-time protection
        if (!status.Available)
        {
            checks.Add(Check("realtime", "\uEA18",
                "Real-time protection status unavailable",
                "Vitals could not read Windows Defender on this PC. Open Windows Security to see protection, or try Refresh.",
                "unknown", "UNKNOWN"));
        }
        else if (status.Realtime)
        {
            checks.Add(Check("realtime", "\uEA18",
                "Real-time protection is on",
                "Defender is watching files, downloads and app behavior as they happen.",
                "good", "ON"));
        }
        else if (IsPassive(status.RunningMode))
        {
            checks.Add(Check("realtime", "\uEA18",
                "Defender is in passive mode",
                "Another antivirus has registered with Windows Security and Defender is sharing the job. This is normal when you choose a second security product.",
                "info", "PASSIVE"));
        }
        else
        {
            checks.Add(Check("realtime", "\uEA18",
                "Real-time protection is off",
                "Defender reports it is not watching this PC. Turn it on in Windows Security unless another antivirus is protecting the PC.",
                "warn", "CHECK"));
        }

        // 2. Scanning engines
        if (!status.Available)
        {
            checks.Add(Check("engines", "\uE721",
                "Scanning engines could not be checked",
                "This needs Defender's status, which Windows did not return just now.",
                "unknown", "UNKNOWN"));
        }
        else
        {
            var reduced = new List<string>();
            if (!status.Behavior) reduced.Add("behavior monitoring");
            if (!status.Ioav) reduced.Add("download scanning");
            if (!status.OnAccess) reduced.Add("on-access checking");
            if (prefs.Available && prefs.DisableScriptScanning) reduced.Add("script scanning");
            if (prefs.Available && prefs.DisableArchiveScanning) reduced.Add("archive scanning");

            if (reduced.Count == 0)
            {
                checks.Add(Check("engines", "\uE721",
                    "Scanning engines are fully on",
                    "Behavior monitoring, download scanning, script scanning and archive scanning are all enabled.",
                    "good", "ON"));
            }
            else
            {
                checks.Add(Check("engines", "\uE721",
                    "Some Defender checks are switched off",
                    $"Off: {string.Join(", ", reduced)}. Windows Security can turn them back on whenever you want.",
                    "warn", "CHECK"));
            }
        }

        // 3. Tamper protection
        if (!status.Available)
        {
            checks.Add(Check("tamper", "\uE72E",
                "Tamper protection could not be checked",
                "Windows did not return Defender's tamper state just now.",
                "unknown", "UNKNOWN"));
        }
        else if (status.Tamper)
        {
            checks.Add(Check("tamper", "\uE72E",
                "Tamper protection is on",
                "Apps and scripts cannot quietly switch off Defender's protection.",
                "good", "ON"));
        }
        else
        {
            checks.Add(Check("tamper", "\uE72E",
                "Tamper protection is off",
                "Without it, an app could try to change Defender settings. Windows Security can switch it back on.",
                "warn", "CHECK"));
        }

        // 4. Definitions
        if (!status.Available)
        {
            checks.Add(Check("definitions", "\uE895",
                "Virus definitions could not be checked",
                "Windows did not return Defender's definition details just now.",
                "unknown", "UNKNOWN"));
        }
        else
        {
            int? age = EffectiveSignatureAge(status);
            string version = string.IsNullOrWhiteSpace(status.SignatureVersion) ? "unknown version" : "v" + status.SignatureVersion;
            string updated = status.SignatureUpdated.HasValue ? TimeText(status.SignatureUpdated.Value) : "unknown time";
            if (status.SignaturesOutOfDate || (age.HasValue && age.Value > 3))
            {
                checks.Add(Check("definitions", "\uE895",
                    "Virus definitions are out of date",
                    $"{version}, last updated {updated}{(age.HasValue ? $" ({age.Value} days ago)" : "")}. Windows Update can refresh them.",
                    "warn", "UPDATE"));
            }
            else
            {
                checks.Add(Check("definitions", "\uE895",
                    "Virus definitions are current",
                    $"{version}, last updated {updated}{(age.HasValue && age.Value > 0 ? $" ({AgeWords(age.Value)})" : "")}.",
                    "good", "CURRENT"));
            }
        }

        // 5. Firewall
        var fw = ReadFirewall();
        if (!fw.known)
        {
            checks.Add(Check("firewall", "\uE83D",
                "Firewall status unavailable",
                "Vitals could not read the Windows Firewall state on this PC.",
                "unknown", "UNKNOWN"));
        }
        else if (fw.domain && fw.priv && fw.pub)
        {
            checks.Add(Check("firewall", "\uE83D",
                "Windows Firewall is on for every network",
                "Domain, private and public profiles are all enabled.",
                "good", "ON"));
        }
        else
        {
            var off = new List<string>();
            if (!fw.domain) off.Add("domain");
            if (!fw.priv) off.Add("private");
            if (!fw.pub) off.Add("public");
            checks.Add(Check("firewall", "\uE83D",
                "A Windows Firewall profile is off",
                $"Off for {string.Join(" and ", off)} networks. Turn it on in Windows Security unless another firewall handles those networks.",
                "warn", "CHECK"));
        }

        // 6. Scan history
        if (!status.Available)
        {
            checks.Add(Check("scans", "\uE721",
                "Scan history could not be checked",
                "Windows did not return Defender's scan history just now.",
                "unknown", "UNKNOWN"));
        }
        else
        {
            string quick = status.QuickScanAge.HasValue
                ? $"{AgeWords(status.QuickScanAge.Value)} ({status.QuickScanEnd?.ToString("d MMM yyyy") ?? "date not recorded"})"
                : "not recorded";
            string full = status.FullScanAge.HasValue || status.FullScanEnd.HasValue
                ? $"{(status.FullScanAge.HasValue ? AgeWords(status.FullScanAge.Value) : "recorded")} ({status.FullScanEnd?.ToString("d MMM yyyy") ?? "date not recorded"})"
                : "not recorded";
            bool quickOld = status.QuickOverdue || (status.QuickScanAge ?? 0) > 14;
            bool fullOld = (status.FullScanAge ?? 0) > 60;

            if (quickOld)
            {
                checks.Add(Check("scans", "\uE721",
                    "A quick scan is due",
                    $"Last quick scan: {quick}. Last full scan: {full}. A quick scan in Windows Security takes a few minutes.",
                    "warn", "CHECK"));
            }
            else if (fullOld || !status.FullScanEnd.HasValue)
            {
                checks.Add(Check("scans", "\uE721",
                    "A full scan has not run recently",
                    $"Last quick scan: {quick}. Last full scan: {full}. A full scan is optional and can run whenever it suits you, from Windows Security.",
                    "info", "NOTE"));
            }
            else
            {
                checks.Add(Check("scans", "\uE721",
                    "Recent scans are recorded",
                    $"Last quick scan: {quick}. Last full scan: {full}.",
                    "good", "RECENT"));
            }
        }

        // 7. Exclusions
        if (prefs.ExclusionsHidden || (!snap.Elevated && !prefs.ExclusionsKnown))
        {
            checks.Add(Check("exclusions", "\uE72E",
                "Defender exclusions need administrator access",
                "Windows hides the Defender exclusion list from standard accounts. Run Vitals as administrator to include it — Vitals won't guess.",
                "limited", "ADMIN"));
        }
        else if (prefs.ExclusionsKnown)
        {
            if (prefs.ExclusionCount == 0)
            {
                checks.Add(Check("exclusions", "\uE72E",
                    "No Defender exclusions are set",
                    "Nothing on this PC is exempt from Defender scanning.",
                    "good", "CLEAR"));
            }
            else
            {
                var parts = new List<string>();
                if (prefs.PathCount > 0) parts.Add($"{prefs.PathCount} path{(prefs.PathCount == 1 ? "" : "s")}");
                if (prefs.ExtensionCount > 0) parts.Add($"{prefs.ExtensionCount} extension{(prefs.ExtensionCount == 1 ? "" : "s")}");
                if (prefs.ProcessCount > 0) parts.Add($"{prefs.ProcessCount} process{(prefs.ProcessCount == 1 ? "" : "es")}");
                checks.Add(Check("exclusions", "\uE72E",
                    "Defender exclusions are set",
                    $"{string.Join(", ", parts)} left out of scanning. Review them in Windows Security to make sure they are intentional.",
                    "info", "NOTE"));
            }
        }
        else
        {
            checks.Add(Check("exclusions", "\uE72E",
                "Defender exclusions could not be read",
                "Windows did not return the exclusion list. Vitals won't guess whether any are set.",
                "unknown", "UNKNOWN"));
        }

        // 8. Broader Windows protections (read-only posture shared with Pulse)
        try
        {
            foreach (var item in Posture.Read())
            {
                if (item.Key is "defender" or "firewall") continue;
                string state = item.State == "good" ? "good" : item.State == "warn" ? "warn" : "unknown";
                string badge = state == "good" ? "ON" : state == "warn" ? "CHECK" : "UNKNOWN";
                checks.Add(Check(item.Key, item.Glyph, item.Title, item.Detail, state, badge));
            }
        }
        catch { }

        snap.CheckCount = checks.Count(c => c.State != "limited");
        snap.GoodCount = checks.Count(c => c.State == "good");
        snap.WarnCount = checks.Count(c => c.State == "warn");
        snap.NoteCount = checks.Count(c => c.State == "info");
        snap.LimitedCount = checks.Count(c => c.State == "limited" || c.State == "unknown");
    }

    static AntivirusCheck Check(string key, string glyph, string title, string detail, string state, string badge)
        => new()
        {
            Key = key, Glyph = glyph, Title = title, Detail = detail, State = state, Badge = badge
        };

    // ------------------------------------------------------------------ activity

    static void ReadActivity(AntivirusSnapshot snap)
    {
        try
        {
            object svc = Connect(out bool connected);
            if (!connected) return;

            var threats = Query(svc,
                "SELECT ThreatID, ThreatName, IsActive, SeverityID, RollupStatus FROM MSFT_MpThreat");
            var names = new Dictionary<long, string>();
            int active = 0;
            foreach (var row in threats)
            {
                long id = GetLong(row, "ThreatID") ?? 0;
                string name = GetString(row, "ThreatName");
                if (!string.IsNullOrWhiteSpace(name)) names[id] = name;
                if (GetBool(row, "IsActive")) active++;
            }

            var detections = Query(svc,
                "SELECT ThreatID, InitialDetectionTime, ActionSuccess, Resources FROM MSFT_MpThreatDetection");
            var items = new List<(DateTime at, AntivirusActivity activity)>();
            foreach (var row in detections)
            {
                long id = GetLong(row, "ThreatID") ?? 0;
                DateTime at = GetDate(row, "InitialDetectionTime") ?? DateTime.MinValue;
                string name = names.TryGetValue(id, out var found) ? found : $"Threat #{id}";
                string file = FirstResourceName(GetStrings(row, "Resources"));
                string when = at == DateTime.MinValue ? "Time not recorded" : at.ToString("d MMM yyyy · HH:mm");
                string detail = string.IsNullOrWhiteSpace(file) ? when : $"{when} · {file}";
                items.Add((at, new AntivirusActivity { Title = name, Detail = detail }));
            }

            snap.ActivityKnown = true;
            snap.ActiveThreats = active > 0;
            snap.Activity = items.OrderByDescending(i => i.at).Take(5).Select(i => i.activity).ToList();

            if (items.Count == 0)
                snap.ActivitySummary = "Defender history is quiet right now.";
            else if (active > 0)
                snap.ActivitySummary = $"{active} active item{(active == 1 ? "" : "s")} reported by Defender. Open Windows Security to review.";
            else
                snap.ActivitySummary = $"{items.Count} earlier detection{(items.Count == 1 ? "" : "s")} in Defender history. Nothing is active now.";
        }
        catch
        {
            snap.ActivityKnown = false;
            snap.ActivitySummary = "Defender detection history could not be read.";
        }
    }

    /// <summary>
    /// Reads Defender detection rows recorded at or after the given local time.
    /// Returns null when Defender's history could not be read, so a scan report
    /// can say the details are unavailable instead of assuming nothing was found.
    /// </summary>
    public static List<AntivirusDetection> ReadDetectionsSince(DateTime sinceLocal)
    {
        try
        {
            object svc = Connect(out bool connected);
            if (!connected) return null;

            var names = new Dictionary<long, string>();
            foreach (var row in Query(svc, "SELECT ThreatID, ThreatName FROM MSFT_MpThreat"))
            {
                long id = GetLong(row, "ThreatID") ?? 0;
                string name = GetString(row, "ThreatName");
                if (id != 0 && !string.IsNullOrWhiteSpace(name)) names[id] = name;
            }

            var list = new List<AntivirusDetection>();
            var detections = Query(svc,
                "SELECT ThreatID, InitialDetectionTime, ThreatStatusID, CleaningActionID, ActionSuccess, Resources " +
                "FROM MSFT_MpThreatDetection");

            foreach (var row in detections)
            {
                long id = GetLong(row, "ThreatID") ?? 0;
                DateTime? at = GetDate(row, "InitialDetectionTime");
                // Rows without a timestamp cannot be attributed to this scan.
                if (!at.HasValue || at.Value < sinceLocal) continue;

                int status = GetInt(row, "ThreatStatusID") ?? 0;
                int cleaning = GetInt(row, "CleaningActionID") ?? -1;
                bool success = GetBool(row, "ActionSuccess");
                var (badge, state) = DetectionOutcome(status, cleaning, success);

                list.Add(new AntivirusDetection
                {
                    ThreatID = id,
                    ThreatName = names.TryGetValue(id, out var name) ? name : null,
                    File = FirstResourcePath(GetStrings(row, "Resources")),
                    At = at,
                    Badge = badge,
                    State = state
                });
            }

            return list.OrderByDescending(d => d.At ?? DateTime.MinValue).ToList();
        }
        catch
        {
            return null;
        }
    }

    static (string badge, string state) DetectionOutcome(int status, int cleaning, bool success)
    {
        // ThreatStatusID: 1 detected, 2 cleaned, 3 quarantined, 4 removed, 5 allowed, 6 blocked.
        switch (status)
        {
            case 2: return ("CLEANED", success ? "handled" : "review");
            case 3: return ("QUARANTINED", success ? "handled" : "review");
            case 4: return ("REMOVED", success ? "handled" : "review");
            case 5: return ("ALLOWED", "review");
            case 6: return ("BLOCKED", success ? "handled" : "review");
        }

        // Status may still read "detected" while Defender finishes the action,
        // so when the action reports success, trust what it actually did.
        // CleaningActionID: 0 clean, 1 quarantine, 2 remove, 3 allow, 5 no action, 6 block.
        if (!success) return ("DETECTED", "review");
        return cleaning switch
        {
            0 => ("CLEANED", "handled"),
            1 => ("QUARANTINED", "handled"),
            2 => ("REMOVED", "handled"),
            3 => ("ALLOWED", "review"),
            6 => ("BLOCKED", "handled"),
            _ => ("REPORTED", "unknown")
        };
    }

    static string FirstResourcePath(string[] resources)
    {
        if (resources == null) return null;
        foreach (var resource in resources)
        {
            if (string.IsNullOrWhiteSpace(resource)) continue;
            string trimmed = resource.Trim();
            return trimmed.Length > 180 ? trimmed.Substring(0, 179) + "…" : trimmed;
        }
        return null;
    }

    static long? GetLong(object row, string name)
    {
        var value = Prop(row, name);
        if (value == null) return null;
        try { return Convert.ToInt64(value); }
        catch { return null; }
    }

    static string FirstResourceName(string[] resources)
    {
        if (resources == null) return null;
        foreach (var resource in resources)
        {
            if (string.IsNullOrWhiteSpace(resource)) continue;
            try
            {
                string trimmed = resource.Trim();
                int index = trimmed.LastIndexOfAny(new[] { '\\', '/' });
                string name = index >= 0 ? trimmed.Substring(index + 1) : trimmed;
                return name.Length > 60 ? name.Substring(0, 59) + "…" : name;
            }
            catch { }
        }
        return null;
    }

    // ------------------------------------------------------------------ summary

    static void BuildSummary(AntivirusSnapshot snap, DefenderStatus status)
    {
        if (snap.ActiveThreats)
        {
            snap.StatusTone = "warn";
            snap.StatusText = "Review suggested";
            snap.Headline = "Defender has something for you to review";
            snap.Summary = "Windows Defender reported an active item. Open Windows Security to see what it found and what it did. Vitals has not changed anything.";
            return;
        }

        if (!status.Available)
        {
            snap.StatusTone = "info";
            snap.StatusText = "Limited view";
            snap.Headline = "Could not read Windows Defender";
            snap.Summary = "Vitals couldn't read Defender's status on this PC. Open Windows Security to check protection, or try Refresh in a moment.";
            return;
        }

        var warnings = snap.Checks.Where(c => c.State == "warn").ToList();
        int notes = snap.Checks.Count(c => c.State == "info");
        int limited = snap.Checks.Count(c => c.State == "limited");
        int unknown = snap.Checks.Count(c => c.State == "unknown");

        if (warnings.Count > 0)
        {
            bool onlyUpdates = warnings.All(w => w.Key == "updates");
            bool hasUpdates = warnings.Any(w => w.Key == "updates");
            var titles = string.Join("; ", warnings.Take(2).Select(w => LowerFirst(w.Title)));

            if (onlyUpdates)
            {
                snap.StatusTone = "info";
                snap.StatusText = "Restart pending";
                snap.Headline = "Protection looks good";
                snap.Summary = "Real-time protection, firewall and definitions are healthy. Windows has updates waiting for a restart — restart when it suits you.";
                return;
            }

            snap.StatusTone = "warn";
            snap.StatusText = warnings.Count == 1 ? "1 thing to check" : $"{warnings.Count} things to check";
            snap.Headline = "Protection mostly looks good";
            string next = hasUpdates
                ? "Open Windows Security for protection items, and restart when it suits you to finish the update."
                : "Open Windows Security to adjust it — Vitals only reads the status.";
            snap.Summary = $"{snap.GoodCount} of {snap.GoodCount + warnings.Count} checks look good. To check: {titles}. {next}";
            return;
        }

        snap.StatusTone = "safe";
        snap.StatusText = "Protected";
        snap.Headline = "Windows Defender is watching this PC";

        if (unknown > 0 && snap.GoodCount == 0)
        {
            snap.Summary = "Defender's status could not be confirmed right now. Open Windows Security to see protection.";
            return;
        }

        string root;
        if (status.Realtime)
            root = "Real-time protection is on and virus definitions are current.";
        else if (IsPassive(status.RunningMode))
            root = "Defender is in passive mode alongside another antivirus.";
        else
            root = "Defender is installed, but real-time protection is off. Windows Security can turn it on.";

        if (notes > 0 && limited > 0)
            root += " Notes below are optional or need administrator access.";
        else if (notes > 0)
            root += " Notes below are optional.";
        else if (limited > 0 || unknown > 0)
            root += " One detail needs administrator access.";
        snap.Summary = root;
    }

    // ------------------------------------------------------------------ text helpers

    static bool IsPassive(string mode) =>
        !string.IsNullOrWhiteSpace(mode) &&
        mode.IndexOf("passive", StringComparison.OrdinalIgnoreCase) >= 0;

    static string ModeText(string mode) =>
        string.IsNullOrWhiteSpace(mode) ? "mode unknown" : mode;

    static string ShortVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version)) return "unknown";
        return version;
    }

    static int? EffectiveSignatureAge(DefenderStatus status)
    {
        if (status.SignatureAge.HasValue) return Math.Max(0, status.SignatureAge.Value);
        if (status.SignatureUpdated.HasValue)
            return Math.Max(0, (int)(DateTime.Now.Date - status.SignatureUpdated.Value.Date).TotalDays);
        return null;
    }

    static string TimeText(DateTime at)
    {
        var now = DateTime.Now;
        if (at.Date == now.Date) return "today " + at.ToString("HH:mm");
        if (at.Date == now.Date.AddDays(-1)) return "yesterday " + at.ToString("HH:mm");
        return at.ToString("d MMM yyyy");
    }

    static string AgeWords(int days)
    {
        if (days <= 0) return "today";
        if (days == 1) return "yesterday";
        return $"{days} days ago";
    }

    static string RelativeTime(DateTime at)
    {
        int days = Math.Max(0, (int)(DateTime.Now.Date - at.Date).TotalDays);
        return AgeWords(days);
    }

    static string LowerFirst(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return char.ToLowerInvariant(text[0]) + text.Substring(1);
    }

    static string UpperFirst(string text)
    {
        if (string.IsNullOrEmpty(text)) return text ?? "";
        return char.ToUpperInvariant(text[0]) + text.Substring(1);
    }
}
