namespace Vitals.Core;

public static class ServiceAdvisor
{
    // Curated knowledge: what is safe to stop, what is only safe for some people, and what must stay.
    // Anything not listed is treated as "keep" - we never guess about unknown system services.
    static readonly Dictionary<string, (Verdict verdict, string note)> Known =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Clearly non-essential Windows extras
            ["diagtrack"] = (Verdict.Safe, "Telemetry uploader - not needed for normal use"),
            ["dmwappushservice"] = (Verdict.Safe, "WAP push messaging - not needed on a laptop"),
            ["wmpnetworksvc"] = (Verdict.Safe, "Media Player network sharing - rarely used"),
            ["remoteregistry"] = (Verdict.Safe, "Remote registry access - unsafe to expose anyway"),
            ["fax"] = (Verdict.Safe, "Fax support - almost never used"),
            ["retaildemo"] = (Verdict.Safe, "Retail demo mode - not needed"),
            ["mapsbroker"] = (Verdict.Safe, "Maps downloads - only needed by the Maps app"),
            ["walletservice"] = (Verdict.Safe, "Wallet service - unused by most apps"),
            ["xblauthmanager"] = (Verdict.Safe, "Xbox Live auth - not needed without Xbox games"),
            ["xblgamesave"] = (Verdict.Safe, "Xbox cloud saves - not needed without Xbox games"),
            ["xboxnetapisvc"] = (Verdict.Safe, "Xbox networking - not needed without Xbox games"),
            ["xboxgipsvc"] = (Verdict.Safe, "Xbox controller helper - skip if you don't use a pad"),
            ["wersvc"] = (Verdict.Safe, "Windows Error Reporting - stops crash uploads"),
            ["pcasvc"] = (Verdict.Safe, "Program Compatibility Assistant - stops old-app popups"),
            ["trkwks"] = (Verdict.Safe, "Link tracking for shortcuts - low value"),
            ["smpHost".ToLowerInvariant()] = (Verdict.Safe, "Storage management provider - rarely needed"),
            ["sdrsvc"] = (Verdict.Safe, "Windows Backup helper - only needed if you use Backup"),
            ["wpc"] = (Verdict.Safe, "Parental controls - not needed without child accounts"),
            ["wiaRpc".ToLowerInvariant()] = (Verdict.Safe, "Camera/scanner helper - not needed without one"),
            ["sensordataservice"] = (Verdict.Safe, "Sensor data - mostly tablets"),
            ["diagnosticshub.standardcollector.service"] = (Verdict.Safe, "Diagnostics collector - safe to stop"),

            // Third-party updaters (they restart apps and check for updates in the background)
            ["edgeupdate"] = (Verdict.Safe, "Edge updater - stop, updates run on demand"),
            ["edgeupdatem"] = (Verdict.Safe, "Edge updater - stop, updates run on demand"),
            ["gupdate"] = (Verdict.Safe, "Google updater - stop, updates run on demand"),
            ["gupdatem"] = (Verdict.Safe, "Google updater - stop, updates run on demand"),
            ["googleupdaterservice"] = (Verdict.Safe, "Google updater - stop, updates run on demand"),
            ["googleupdaterinternalservice"] = (Verdict.Safe, "Google updater - stop, updates run on demand"),
            ["mozillamaintenance"] = (Verdict.Safe, "Firefox maintenance task - safe to stop"),
            ["adobearmservice"] = (Verdict.Safe, "Adobe updater - safe to stop"),
            ["adobeupdateservice"] = (Verdict.Safe, "Adobe updater - safe to stop"),
            ["agsservice"] = (Verdict.Safe, "Adobe Genuine check - safe to stop"),
            ["bonjour"] = (Verdict.Caution, "Bonjour/mDNS - only needed by a few printer apps"),
            ["ipod service"] = (Verdict.Safe, "iPod support - only needed with an iPod"),

            // Useful but memory-hungry - user choice
            ["sysmain"] = (Verdict.Caution, "Superfetch - can free 100-300 MB on an SSD"),
            ["wsearch"] = (Verdict.Caution, "Windows Search indexing - breaks Start menu file search"),
            ["spooler"] = (Verdict.Caution, "Print Spooler - stop only if you never print"),
            ["bthserv"] = (Verdict.Caution, "Bluetooth support - turn off if unused"),
            ["tabletinputservice"] = (Verdict.Caution, "Touch / pen input - turn off on a non-touch PC"),
            ["sensorservice"] = (Verdict.Caution, "Sensor service - turn off if unused"),
            ["sensorsvc"] = (Verdict.Caution, "Sensor service - turn off if unused"),
            ["sensorvices"] = (Verdict.Caution, "Sensor service - turn off if unused"),
            ["wbiosrvc"] = (Verdict.Caution, "Fingerprint / face sign-in - keep if you use biometrics"),
            ["shellhwdetection"] = (Verdict.Caution, "AutoPlay for USB devices - keep if you plug things in"),
            ["stisvc"] = (Verdict.Caution, "Scanner / camera support - keep if you use one"),
            ["lfsvc"] = (Verdict.Caution, "Location service - turn off if unused"),
            ["sharedaccess"] = (Verdict.Caution, "Internet sharing / hotspot - keep if you tether"),
            ["winrm"] = (Verdict.Caution, "Remote management - not needed at home"),
            ["seclogon"] = (Verdict.Caution, "Run-as-other-user support - keep if you use it"),
            ["framesserver"] = (Verdict.Caution, "Camera frame server - keep if you use a webcam"),
            ["frameserver"] = (Verdict.Caution, "Camera frame server - keep if you use a webcam"),
            ["nahimicservice"] = (Verdict.Caution, "Nahimic audio effects - audio may change if stopped"),
            ["easyanticheat"] = (Verdict.Caution, "Game anti-cheat - keep if you play those games"),
            ["easyanticheat_eos"] = (Verdict.Caution, "Game anti-cheat - keep if you play those games"),
            ["beservice"] = (Verdict.Caution, "BattlEye anti-cheat - keep if you play those games"),
            ["vgc"] = (Verdict.Caution, "Riot Vanguard - keep if you play Valorant"),
            ["vgk"] = (Verdict.Caution, "Riot Vanguard driver - keep if you play Valorant"),
            ["steamclientservice"] = (Verdict.Caution, "Steam helper - safe to stop when Steam is closed"),
            ["acrsch2svc"] = (Verdict.Caution, "Acronis backup - keep if backups are scheduled"),
            ["acersvc"] = (Verdict.Caution, "Acer utility service - stop if you don't use its features"),
            ["predatorsenseservice"] = (Verdict.Caution, "Fan / performance control - keep for cooling"),
            ["nitrosenseservice"] = (Verdict.Caution, "Fan / performance control - keep for cooling"),
            ["razercentralservice"] = (Verdict.Caution, "Razer peripheral service - stop if unused"),
            ["razer synapse service"] = (Verdict.Caution, "Razer peripheral service - stop if unused"),

            // Protect the things that break the machine or security
            ["rpcss"] = (Verdict.Keep, "Core Windows RPC - required"),
            ["dcomlaunch"] = (Verdict.Keep, "Core Windows process launcher - required"),
            ["rpcEptMapper".ToLowerInvariant()] = (Verdict.Keep, "Core Windows RPC - required"),
            ["plugplay"] = (Verdict.Keep, "Device plug-and-play - required"),
            ["power"] = (Verdict.Keep, "Power management - required"),
            ["eventlog"] = (Verdict.Keep, "Event logging - required"),
            ["winmgmt"] = (Verdict.Keep, "Management instrumentation - required"),
            ["schedule"] = (Verdict.Keep, "Task Scheduler - required"),
            ["themes"] = (Verdict.Keep, "Visual themes - required for the UI"),
            ["audiosrv"] = (Verdict.Keep, "Audio - required for sound"),
            ["audioendpointbuilder"] = (Verdict.Keep, "Audio devices - required for sound"),
            ["wlanSvc".ToLowerInvariant()] = (Verdict.Keep, "Wi-Fi - required for wireless"),
            ["dhcp"] = (Verdict.Keep, "DHCP addressing - required for networking"),
            ["dnscache"] = (Verdict.Keep, "DNS cache - required for networking"),
            ["nlasvc"] = (Verdict.Keep, "Network location awareness - required"),
            ["netprofm"] = (Verdict.Keep, "Network profiles - required"),
            ["mpsSvc".ToLowerInvariant()] = (Verdict.Keep, "Windows Firewall - required for security"),
            ["bfe"] = (Verdict.Keep, "Base filtering engine - required for firewall"),
            ["windefend"] = (Verdict.Keep, "Windows protection service - required for security"),
            ["wdiservicehost"] = (Verdict.Keep, "Diagnostics - keep"),
            ["securityhealthservice"] = (Verdict.Keep, "Security Center - required"),
            ["wuauserv"] = (Verdict.Keep, "Windows Update - keep"),
            ["bits"] = (Verdict.Keep, "Background transfer - used by Store and Update"),
            ["dosvc"] = (Verdict.Keep, "Delivery Optimization - keep"),
            ["usosvc"] = (Verdict.Keep, "Update orchestrator - keep"),
            ["waasmedicsvc"] = (Verdict.Keep, "Update medic - keep"),
            ["cryptsvc"] = (Verdict.Keep, "Cryptography - required"),
            ["trustedinstaller"] = (Verdict.Keep, "Component servicing - required"),
            ["gpsvc"] = (Verdict.Keep, "Group Policy - required"),
            ["profsvc"] = (Verdict.Keep, "User profiles - required"),
            ["usermanager"] = (Verdict.Keep, "User sessions - required"),
            ["samss"] = (Verdict.Keep, "Security accounts - required"),
            ["lsm"] = (Verdict.Keep, "Session manager - required"),
            ["stateRepository"] = (Verdict.Keep, "App state repository - required"),
            ["cdpsvc"] = (Verdict.Keep, "Connected devices - required"),
            ["wpnservice"] = (Verdict.Keep, "Notifications - keep"),
            ["dusmsvc"] = (Verdict.Keep, "Data usage tracking - keep"),
            ["storsvc"] = (Verdict.Keep, "Storage service - keep"),
            ["installservice"] = (Verdict.Keep, "Store installs - keep"),
            ["clipsvc"] = (Verdict.Keep, "Store licenses - keep"),
            ["appxsvc"] = (Verdict.Keep, "Store apps - keep"),
            ["vss"] = (Verdict.Keep, "Shadow copies / restore points - keep"),
            ["deviceinstall"] = (Verdict.Keep, "Device driver installs - keep"),
            ["dssvc"] = (Verdict.Keep, "Delivery Optimization - keep"),
            ["dmsvc"] = (Verdict.Keep, "Device management - keep"),
        };

    static readonly string[] VendorHints =
    {
        "acer", "predator", "nitro", "razer", "synapse", "armoury", "asus", "msi",
        "dragon", "vantage", "lenovo", "dell", "alienware", "omen", "victus",
        "nahimic", "waves", "dolby", "thx", "sonic", "killer", "intel"
    };

    public static (Verdict verdict, string note) Lookup(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return (Verdict.Keep, "No recommendation - leave as is");

        if (Known.TryGetValue(key, out var hit))
            return hit;

        foreach (var hint in VendorHints)
        {
            if (key.Contains(hint, StringComparison.OrdinalIgnoreCase))
                return (Verdict.Caution, "Vendor app service - stop only if you don't use its features");
        }

        return (Verdict.Keep, "No recommendation - leave as is");
    }
}
