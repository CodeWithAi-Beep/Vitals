using Microsoft.Win32;

namespace Vitals.Core;

public sealed class PostureCheck
{
    public string Key { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public string State { get; set; } = "info"; // good / warn / info / unknown
    public string Badge => State switch
    {
        "good" => "ON",
        "warn" => "CHECK",
        _ => "UNKNOWN"
    };
    public string Glyph => Key switch
    {
        "defender" => "\uEA18",
        "firewall" => "\uE83D",
        "uac" => "\uE72E",
        "smartscreen" => "\uE7BA",
        "updates" => "\uE895",
        _ => "\uE946"
    };
}

/// <summary>
/// Read-only security and update posture. No setting is changed here: the
/// point is to give people clear facts and a next step, not a scare score.
/// </summary>
public static class Posture
{
    public static bool PendingReboot
    {
        get
        {
            try
            {
                if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) return true;
                if (KeyExists(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) return true;

                using var session = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Control\Session Manager");
                var pending = session?.GetValue("PendingFileRenameOperations") as string[];
                return pending != null && pending.Length > 0;
            }
            catch { return false; }
        }
    }

    public static List<PostureCheck> Read()
    {
        var list = new List<PostureCheck>();

        // Defender / real-time protection -----------------------------------
        try
        {
            var (state, _) = ServiceScanner.GetStatus("WinDefend");
            int? disabled = IntValue(Registry.LocalMachine,
                @"SOFTWARE\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring");
            int? policy = IntValue(Registry.LocalMachine,
                @"SOFTWARE\Policies\Microsoft\Windows Defender\Real-Time Protection", "DisableRealtimeMonitoring");

            if (disabled == 1 || policy == 1)
            {
                list.Add(Check("defender", "Real-time protection is off",
                    "Windows Defender reports that real-time protection is disabled. If another security product is active, this may be intentional.",
                    "warn"));
            }
            else if (state == 4)
            {
                list.Add(Check("defender", "Real-time protection is on",
                    "Windows Defender is running and monitoring this PC.", "good"));
            }
            else if (state == 0)
            {
                list.Add(Check("defender", "Security status unavailable",
                    "Vitals could not confirm the antivirus state on this PC.", "unknown"));
            }
            else
            {
                list.Add(Check("defender", "Real-time protection may be off",
                    "The Windows Defender service is not running.", "warn"));
            }
        }
        catch
        {
            list.Add(Check("defender", "Security status unavailable",
                "Vitals could not read the antivirus state.", "unknown"));
        }

        // Firewall ----------------------------------------------------------
        try
        {
            int? standard = IntValue(Registry.LocalMachine,
                @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\StandardProfile", "EnableFirewall");
            int? domain = IntValue(Registry.LocalMachine,
                @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\DomainProfile", "EnableFirewall");
            int? publicProfile = IntValue(Registry.LocalMachine,
                @"SYSTEM\CurrentControlSet\Services\SharedAccess\Parameters\FirewallPolicy\PublicProfile", "EnableFirewall");

            if (standard == 0 || domain == 0 || publicProfile == 0)
            {
                list.Add(Check("firewall", "A firewall profile is off",
                    "At least one Windows Firewall profile is disabled. Turn it back on in Windows Security unless your network is protected another way.",
                    "warn"));
            }
            else if (standard == 1 || domain == 1 || publicProfile == 1)
            {
                list.Add(Check("firewall", "Windows Firewall is on",
                    "The standard Windows Firewall profiles are enabled.", "good"));
            }
            else
            {
                list.Add(Check("firewall", "Firewall status unavailable",
                    "Vitals could not read the Windows Firewall state.", "unknown"));
            }
        }
        catch
        {
            list.Add(Check("firewall", "Firewall status unavailable",
                "Vitals could not read the Windows Firewall state.", "unknown"));
        }

        // UAC ---------------------------------------------------------------
        try
        {
            int? uac = IntValue(Registry.LocalMachine,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA");
            if (uac == 0)
            {
                list.Add(Check("uac", "Administrator approval is off",
                    "User Account Control is disabled. Turning it back on reduces the chance that an app can change the PC silently.",
                    "warn"));
            }
            else if (uac == 1)
            {
                list.Add(Check("uac", "Administrator approval is on",
                    "Windows asks before an app makes a system-wide change.", "good"));
            }
            else
            {
                list.Add(Check("uac", "Administrator approval unknown",
                    "Vitals could not read the UAC setting.", "unknown"));
            }
        }
        catch
        {
            list.Add(Check("uac", "Administrator approval unknown",
                "Vitals could not read the UAC setting.", "unknown"));
        }

        // SmartScreen -------------------------------------------------------
        try
        {
            string value = StringValue(Registry.CurrentUser,
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer", "SmartScreenEnabled");
            if (string.IsNullOrWhiteSpace(value))
            {
                list.Add(Check("smartscreen", "SmartScreen state unavailable",
                    "Newer Windows builds keep this setting elsewhere; Vitals will not guess.", "unknown"));
            }
            else if (value.Equals("Off", StringComparison.OrdinalIgnoreCase))
            {
                list.Add(Check("smartscreen", "SmartScreen is off",
                    "Windows will not warn about unrecognised downloads and apps.", "warn"));
            }
            else
            {
                list.Add(Check("smartscreen", "SmartScreen is on",
                    "Windows checks unfamiliar downloads and apps.", "good"));
            }
        }
        catch
        {
            list.Add(Check("smartscreen", "SmartScreen state unavailable",
                "Vitals could not read the SmartScreen setting.", "unknown"));
        }

        // Updates / restart -------------------------------------------------
        try
        {
            bool reboot = PendingReboot;
            string last = LastUpdateText();
            if (reboot)
            {
                list.Add(Check("updates", "A restart is pending",
                    "Windows has finished installing changes but needs a restart to complete them.",
                    "warn"));
            }
            else if (!string.IsNullOrWhiteSpace(last))
            {
                list.Add(Check("updates", "Windows is up to date",
                    $"Last successful update: {last}.", "good"));
            }
            else
            {
                list.Add(Check("updates", "Update history unavailable",
                    "Windows did not expose a recent update record. Check Windows Update for the authoritative status.",
                    "unknown"));
            }
        }
        catch
        {
            list.Add(Check("updates", "Update status unavailable",
                "Vitals could not read the Windows Update state.", "unknown"));
        }

        return list;
    }

    static PostureCheck Check(string key, string title, string detail, string state)
        => new() { Key = key, Title = title, Detail = detail, State = state };

    static bool KeyExists(string path)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(path);
            return key != null;
        }
        catch { return false; }
    }

    static int? IntValue(RegistryKey root, string path, string name)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name) as int?;
        }
        catch { return null; }
    }

    static string StringValue(RegistryKey root, string path, string name)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            return key?.GetValue(name) as string;
        }
        catch { return null; }
    }

    static string LastUpdateText()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\Results\Install");
            var raw = key?.GetValue("LastSuccessTime") as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;
            return DateTime.TryParse(raw, out var date) ? date.ToString("d MMM yyyy") : raw;
        }
        catch { return null; }
    }
}
