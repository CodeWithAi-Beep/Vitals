using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Vitals.Core;

/// <summary>One read-only deep-check rule result shown in the scan report.</summary>
public sealed class AntivirusAuditItem
{
    public string Key { get; set; }
    public string Glyph { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public string State { get; set; } = "good"; // good / notice / review / limited / unknown
    public string Badge { get; set; } = "CLEAR";

    public bool IsGood => State == "good";
}

/// <summary>
/// Vitals deep checks: fast, read-only audit rules that look for common signs
/// of unwanted software or tampering around Windows Defender. Nothing here
/// edits the registry, deletes files or changes a setting. A rule that cannot
/// read what it needs says so instead of guessing.
/// </summary>
public static class AntivirusAudit
{
    static readonly Regex EncodedPowerShell = new(
        @"(?:^|\s)-(?:e|ec|enc|encodedcommand)\s+[A-Za-z0-9+/=]{16,}",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex HiddenWindow = new(
        @"\s-(?:w|win|windowstyle)\s+hidden\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex DisguisedDownload = new(
        @"\.(?:pdf|docx?|xlsx?|pptx?|jpe?g|png|gif|bmp|txt|csv|rtf|zip|rar|7z|mp3|mp4|mov|avi|mkv)" +
        @"\.(?:exe|scr|com|pif|bat|cmd|js|jse|vbs|vbe|wsf|wsh|hta|ps1|lnk)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly string[] ScriptExtensions =
        { ".vbs", ".vbe", ".js", ".jse", ".wsf", ".wsh", ".hta", ".ps1", ".bat", ".cmd", ".scr" };

    // Directories where dropped programs are unusual enough to mention. Normal
    // per-user install folders such as %LOCALAPPDATA%\Programs are not listed.
    static readonly (string Fragment, string Label)[] RiskyPlaces =
    {
        (@"\appdata\local\temp\", "a temporary folder"),
        (@"\windows\temp\", "a temporary folder"),
        (@"\users\public\", "the Public folder"),
        (@"\downloads\", "Downloads"),
        (@"\inetcache\", "the browser cache")
    };

    public static List<AntivirusAuditItem> Run(Action<int, string> progress = null)
    {
        void Step(int percent, string message) => progress?.Invoke(percent, message);
        var items = new List<AntivirusAuditItem>();

        Step(8, "Checking startup commands...");
        items.Add(Safe("autoruns", "\uE768", "Startup commands", CheckAutoruns));
        Step(26, "Checking scheduled tasks...");
        items.Add(Safe("tasks", "\uE823", "Scheduled tasks", CheckTasks));
        Step(46, "Checking sign-in shell and debugger settings...");
        items.Add(Safe("winlogon", "\uE72E", "Windows sign-in shell", CheckWinlogon));
        items.Add(Safe("ifeo", "\uE9F5", "Debugger launch rules", CheckIfeo));
        Step(62, "Checking WMI event scripts...");
        items.Add(Safe("wmi", "\uE9F5", "WMI event scripts", CheckWmi));
        Step(76, "Checking hosts file and proxy settings...");
        items.Add(Safe("hosts", "\uE774", "Hosts file", CheckHosts));
        items.Add(Safe("proxy", "\uE774", "Proxy settings", CheckProxy));
        Step(90, "Looking for disguised downloads...");
        items.Add(Safe("downloads", "\uE895", "Disguised downloads", CheckDownloads));
        Step(100, "Deep checks finished");
        return items;
    }

    static AntivirusAuditItem Safe(string key, string glyph, string label, Func<AntivirusAuditItem> rule)
    {
        try
        {
            return rule();
        }
        catch
        {
            return Item(key, glyph, "unknown", "UNKNOWN", $"{label} could not be checked",
                "Windows did not return this detail just now. Vitals won't guess — try again or run Vitals as administrator.");
        }
    }

    static AntivirusAuditItem Item(string key, string glyph, string state, string badge, string title, string detail)
        => new()
        {
            Key = key, Glyph = glyph, State = state, Badge = badge, Title = title, Detail = detail
        };

    static string JoinNames(IReadOnlyList<string> names, int max = 3)
    {
        if (names.Count == 0) return "";
        string head = string.Join(", ", names.Take(max));
        return names.Count > max ? $"{head} and {names.Count - max} more" : head;
    }

    static string Shorten(string text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        text = text.Replace('\r', ' ').Replace('\n', ' ').Trim();
        return text.Length <= max ? text : text.Substring(0, max - 1) + "…";
    }

    // ------------------------------------------------------------------ startup

    static AntivirusAuditItem CheckAutoruns()
    {
        var entries = new List<(string name, string command, string source, bool folder)>();
        bool anyRead = false;

        var keys = new (RegistryKey root, string path, string label)[]
        {
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", "Current user"),
            (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "Current user (once)"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", "All users"),
            (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\RunOnce", "All users (once)"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", "All users (32-bit)"),
            (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce", "All users (32-bit, once)")
        };

        foreach (var entry in keys)
        {
            try
            {
                using var key = entry.root.OpenSubKey(entry.path);
                anyRead = true;
                if (key == null) continue;
                foreach (var name in key.GetValueNames())
                {
                    string command = key.GetValue(name)?.ToString();
                    if (string.IsNullOrWhiteSpace(command)) continue;
                    entries.Add((string.IsNullOrWhiteSpace(name) ? "(unnamed)" : name, command, entry.label, false));
                }
            }
            catch { }
        }

        var startupDirs = new[]
        {
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                @"Microsoft\Windows\Start Menu\Programs\Startup"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Microsoft\Windows\Start Menu\Programs\Startup")
        };

        foreach (var folder in startupDirs)
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                anyRead = true;
                foreach (var file in Directory.GetFiles(folder))
                {
                    string fileName = Path.GetFileName(file);
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    string ext = Path.GetExtension(file).ToLowerInvariant();
                    string command = ext == ".lnk" ? ResolveShortcut(file) ?? file : file;
                    entries.Add((Path.GetFileNameWithoutExtension(file), command, "Startup folder", true));
                }
            }
            catch { }
        }

        var flagged = new List<string>();
        foreach (var entry in entries)
        {
            string reason = null;
            if (entry.folder)
            {
                string ext = Path.GetExtension(entry.command ?? "").ToLowerInvariant();
                if (ScriptExtensions.Contains(ext))
                    reason = "runs a script straight from the Startup folder";
            }
            reason ??= CommandRisk(entry.command);
            if (reason != null) flagged.Add($"{entry.name} ({reason})");
        }

        if (flagged.Count > 0)
        {
            return Item("autoruns", "\uE768", "review", "REVIEW",
                flagged.Count == 1 ? "A startup app uses an unusual command" : $"{flagged.Count} startup apps use unusual commands",
                $"{JoinNames(flagged, 2)}. Review or turn them off on the Startup apps page — Vitals has not changed anything.");
        }

        if (!anyRead)
        {
            return Item("autoruns", "\uE768", "unknown", "UNKNOWN", "Startup commands could not be checked",
                "Windows did not return the startup entries. Vitals won't guess.");
        }

        return Item("autoruns", "\uE768", "good", "CLEAR", "Startup commands look ordinary",
            entries.Count == 0
                ? "Nothing is registered to start with Windows."
                : $"{entries.Count} startup {(entries.Count == 1 ? "entry uses" : "entries use")} a familiar command or a shortcut.");
    }

    static string ResolveShortcut(string path)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return null;
            dynamic shell = Activator.CreateInstance(type);
            dynamic shortcut = shell.CreateShortcut(path);
            string target = shortcut.TargetPath as string;
            string args = shortcut.Arguments as string;
            if (string.IsNullOrWhiteSpace(target)) return null;
            return string.IsNullOrWhiteSpace(args) ? target : $"{target} {args}";
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ commands

    static string CommandRisk(string command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        string c = command.Trim();
        string lower = c.ToLowerInvariant();

        bool ps = lower.Contains("powershell") || lower.Contains("pwsh");
        if (ps && (EncodedPowerShell.IsMatch(c) || lower.Contains("-encodedcommand")))
            return "runs an encoded PowerShell command";
        if (ps && HiddenWindow.IsMatch(c))
            return "starts PowerShell in a hidden window";

        if (lower.Contains("mshta") &&
            (lower.Contains("http://") || lower.Contains("https://") || lower.Contains("javascript:") || lower.Contains("vbscript:")))
            return "opens a web or script address with mshta";
        if (lower.Contains("regsvr32") &&
            (lower.Contains("scrobj.dll") || lower.Contains("/i:http") || lower.Contains("http://") || lower.Contains("https://")))
            return "uses regsvr32 with a script or web address";
        if (lower.Contains("rundll32") && lower.Contains("javascript:"))
            return "runs a script through rundll32";
        if (lower.Contains("certutil") && (lower.Contains("-urlcache") || lower.Contains("-decode")))
            return "uses certutil to fetch or decode a file";
        if (lower.Contains("bitsadmin") && lower.Contains("/transfer"))
            return "uses bitsadmin to fetch a file";

        string place = RiskyLocation(lower);
        if (place != null) return $"runs from {place}";
        return null;
    }

    static string RiskyLocation(string lowerCommand)
    {
        foreach (var (fragment, label) in RiskyPlaces)
            if (lowerCommand.Contains(fragment)) return label;
        return null;
    }

    // ------------------------------------------------------------------ tasks

    static AntivirusAuditItem CheckTasks()
    {
        var flagged = new List<string>();
        int watched = 0;
        bool readable = false;

        try
        {
            var type = Type.GetTypeFromProgID("Schedule.Service");
            if (type != null)
            {
                dynamic service = Activator.CreateInstance(type);
                service.Connect();
                dynamic root = service.GetFolder("\\");
                readable = true;
                WalkTaskFolder(root, flagged, ref watched);
            }
        }
        catch
        {
            readable = false;
        }

        if (!readable)
        {
            return Item("tasks", "\uE823", "limited", "ADMIN", "Scheduled tasks could not be checked",
                "Task Scheduler did not answer. Run Vitals as administrator or open Task Scheduler to review tasks.");
        }

        if (flagged.Count > 0)
        {
            return Item("tasks", "\uE823", "review", "REVIEW",
                flagged.Count == 1 ? "A scheduled task uses an unusual command" : $"{flagged.Count} scheduled tasks use unusual commands",
                $"{JoinNames(flagged, 2)}. Review them in Task Scheduler — Vitals has not changed or disabled anything.");
        }

        return Item("tasks", "\uE823", "good", "CLEAR", "Scheduled tasks look ordinary",
            watched == 0
                ? "No third-party scheduled tasks are enabled."
                : $"{watched} enabled third-party scheduled {(watched == 1 ? "task uses" : "tasks use")} a familiar command.");
    }

    static void WalkTaskFolder(dynamic folder, List<string> flagged, ref int watched)
    {
        try
        {
            foreach (dynamic task in folder.GetTasks(1))
            {
                try
                {
                    string path = task.Path as string ?? "";
                    if (!(task.Enabled is bool enabled) || !enabled) continue;
                    if (path.StartsWith(@"\Microsoft\", StringComparison.OrdinalIgnoreCase)) continue;
                    if (path.StartsWith(@"\SoftLanding\", StringComparison.OrdinalIgnoreCase)) continue;

                    watched++;
                    dynamic actions = task.Definition.Actions;
                    int count = Convert.ToInt32(actions.Count);
                    for (int i = 1; i <= count; i++)
                    {
                        dynamic action = actions[i];
                        int actionType = Convert.ToInt32(action.Type);
                        if (actionType != 0) continue; // 0 = start a program

                        string exe = action.Path as string ?? "";
                        string args = action.Arguments as string ?? "";
                        string command = string.IsNullOrWhiteSpace(args) ? exe : $"{exe} {args}";
                        string reason = CommandRisk(command);
                        if (reason != null)
                        {
                            flagged.Add($"{path.TrimStart('\\')} ({reason})");
                            break;
                        }
                    }
                }
                catch { }
            }
        }
        catch { }

        try
        {
            foreach (dynamic child in folder.GetFolders(0))
                WalkTaskFolder(child, flagged, ref watched);
        }
        catch { }
    }

    // ------------------------------------------------------------------ winlogon / IFEO

    static AntivirusAuditItem CheckWinlogon()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon");
        if (key == null)
        {
            return Item("winlogon", "\uE72E", "unknown", "UNKNOWN", "Windows sign-in shell could not be checked",
                "Windows did not return the Winlogon settings. Vitals won't guess.");
        }

        string shell = (key.GetValue("Shell") as string ?? "").Trim();
        string userinit = (key.GetValue("Userinit") as string ?? "").Trim();
        var issues = new List<string>();

        if (!string.IsNullOrEmpty(shell) && !shell.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase))
            issues.Add($"starts \"{Shorten(shell, 70)}\" at sign-in");

        string expectedUserinit = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "userinit.exe");
        string userinitPath = userinit.Trim().TrimEnd(',').Trim();
        if (!string.IsNullOrEmpty(userinitPath) &&
            !userinitPath.Equals(expectedUserinit, StringComparison.OrdinalIgnoreCase) &&
            !userinitPath.Equals(@"C:\Windows\system32\userinit.exe", StringComparison.OrdinalIgnoreCase) &&
            !userinitPath.Equals(@"C:\Windows\SysWOW64\userinit.exe", StringComparison.OrdinalIgnoreCase))
            issues.Add($"runs \"{Shorten(userinit, 70)}\" at sign-in");

        if (issues.Count > 0)
        {
            return Item("winlogon", "\uE72E", "review", "REVIEW", "The Windows sign-in shell was changed",
                $"Windows is set to {string.Join(" and ", issues)} instead of the usual explorer.exe. Some malware uses this to keep running. If you did not set it on purpose, open Windows Security or ask for help restoring the default.");
        }

        return Item("winlogon", "\uE72E", "good", "CLEAR", "The Windows sign-in shell is standard",
            "Windows starts explorer.exe and userinit.exe as usual at sign-in.");
    }

    static AntivirusAuditItem CheckIfeo()
    {
        var entries = new List<string>();
        bool readable = false;

        var roots = new[]
        {
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows NT\CurrentVersion\Image File Execution Options"
        };

        foreach (var root in roots)
        {
            try
            {
                using var baseKey = Registry.LocalMachine.OpenSubKey(root);
                if (baseKey == null) continue;
                readable = true;
                foreach (var name in baseKey.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = baseKey.OpenSubKey(name);
                        string debugger = sub?.GetValue("Debugger") as string;
                        if (string.IsNullOrWhiteSpace(debugger)) continue;
                        entries.Add($"{name} → {Shorten(debugger, 60)}");
                    }
                    catch { }
                }
            }
            catch { }
        }

        if (!readable)
        {
            return Item("ifeo", "\uE9F5", "unknown", "UNKNOWN", "Debugger launch rules could not be checked",
                "Windows did not return the Image File Execution Options key. Vitals won't guess.");
        }

        if (entries.Count > 0)
        {
            return Item("ifeo", "\uE9F5", "notice", "NOTE",
                entries.Count == 1 ? "A program is set to launch under a debugger" : $"{entries.Count} programs are set to launch under a debugger",
                $"{JoinNames(entries, 2)}. Developer tools set this on purpose; if you don't recognise it, check with the app that set it. Vitals has not changed it.");
        }

        return Item("ifeo", "\uE9F5", "good", "CLEAR", "No debugger launch rules are set",
            "Windows is not redirecting any program to start a different debugger.");
    }

    // ------------------------------------------------------------------ WMI

    static AntivirusAuditItem CheckWmi()
    {
        string[] queries =
        {
            "SELECT Name FROM CommandLineEventConsumer",
            "SELECT Name FROM ActiveScriptEventConsumer"
        };

        try
        {
            var type = Type.GetTypeFromProgID("WbemScripting.SWbemLocator");
            if (type == null)
            {
                return Item("wmi", "\uE9F5", "unknown", "UNKNOWN", "WMI event scripts could not be checked",
                    "Windows Management Instrumentation did not answer. Vitals won't guess.");
            }

            dynamic locator = Activator.CreateInstance(type);
            dynamic service = locator.ConnectServer(".", "root/Subscription");
            var names = new List<string>();
            foreach (var wql in queries)
            {
                dynamic results = service.ExecQuery(wql);
                if (results == null) continue;
                foreach (dynamic row in results)
                {
                    string name = row.Name as string;
                    if (!string.IsNullOrWhiteSpace(name)) names.Add(name);
                }
            }

            if (names.Count > 0)
            {
                return Item("wmi", "\uE9F5", "review", "REVIEW",
                    names.Count == 1 ? "A WMI event script is registered" : $"{names.Count} WMI event scripts are registered",
                    $"{JoinNames(names, 3)}. WMI event consumers can run commands or scripts in the background. Windows apps rarely register them — open Windows Security or ask for help if you don't recognise them.");
            }

            return Item("wmi", "\uE9F5", "good", "CLEAR", "No WMI event scripts are registered",
                "Windows has no WMI event consumers that run commands or scripts.");
        }
        catch
        {
            return Item("wmi", "\uE9F5", "limited", "ADMIN", "WMI event scripts need administrator access",
                "Windows did not allow Vitals to read WMI event consumers. Run Vitals as administrator to include them — Vitals won't guess.");
        }
    }

    // ------------------------------------------------------------------ hosts / proxy

    static AntivirusAuditItem CheckHosts()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
            @"drivers\etc\hosts");
        if (!File.Exists(path))
        {
            return Item("hosts", "\uE774", "unknown", "UNKNOWN", "The hosts file could not be found",
                "Vitals could not open Windows' hosts file. Vitals won't guess.");
        }

        var entries = new List<string>();
        foreach (var line in File.ReadLines(path))
        {
            string text = line;
            int hash = text.IndexOf('#');
            if (hash >= 0) text = text.Substring(0, hash);
            text = text.Trim();
            if (text.Length == 0) continue;

            var parts = text.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            string ip = parts[0];
            foreach (var host in parts.Skip(1))
            {
                if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                    host.Equals("localhost.localdomain", StringComparison.OrdinalIgnoreCase) ||
                    host.Equals("broadcasthost", StringComparison.OrdinalIgnoreCase)) continue;
                entries.Add($"{host} → {ip}");
            }
        }

        if (entries.Count > 0)
        {
            return Item("hosts", "\uE774", "notice", "NOTE",
                entries.Count == 1 ? "The hosts file has 1 custom entry" : $"The hosts file has {entries.Count} custom entries",
                $"{JoinNames(entries, 2)}. The hosts file can redirect web addresses on this PC. Some tools add entries on purpose (to block ads, for example); if you don't recognise them, review the file or ask for help.");
        }

        return Item("hosts", "\uE774", "good", "CLEAR", "The hosts file has no custom entries",
            "Windows resolves web addresses normally.");
    }

    static AntivirusAuditItem CheckProxy()
    {
        var notes = new List<string>();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
            if (key == null)
            {
                return Item("proxy", "\uE774", "unknown", "UNKNOWN", "Proxy settings could not be read",
                    "Vitals could not open your Internet Settings. Vitals won't guess.");
            }

            string autoConfig = (key.GetValue("AutoConfigURL") as string ?? "").Trim();
            int proxyEnable = 0;
            try { proxyEnable = Convert.ToInt32(key.GetValue("ProxyEnable") ?? 0); } catch { }
            string proxyServer = (key.GetValue("ProxyServer") as string ?? "").Trim();

            if (!string.IsNullOrWhiteSpace(autoConfig))
                notes.Add($"A setup script ({Shorten(autoConfig, 70)}) tells Windows where to send web traffic.");
            if (proxyEnable != 0 && !string.IsNullOrWhiteSpace(proxyServer))
                notes.Add($"Web traffic goes through the proxy {Shorten(proxyServer, 60)}.");
        }
        catch
        {
            return Item("proxy", "\uE774", "unknown", "UNKNOWN", "Proxy settings could not be read",
                "Vitals could not open your Internet Settings. Vitals won't guess.");
        }

        if (notes.Count > 0)
        {
            return Item("proxy", "\uE774", "notice", "NOTE",
                string.IsNullOrWhiteSpace(notes.FirstOrDefault(n => n.Contains("setup script")))
                    ? "A proxy is configured"
                    : "A proxy setup script is configured",
                $"{string.Join(" ", notes)} VPNs, work networks and some tools set this. If you don't recognise it, review your proxy settings in Windows.");
        }

        return Item("proxy", "\uE774", "good", "CLEAR", "No proxy or setup script is configured",
            "Windows connects to the web directly, unless an app sets its own proxy.");
    }

    // ------------------------------------------------------------------ downloads

    static AntivirusAuditItem CheckDownloads()
    {
        string folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (!Directory.Exists(folder))
        {
            return Item("downloads", "\uE895", "good", "CLEAR", "No disguised downloads found",
                "There is no Downloads folder to check.");
        }

        var flagged = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder))
            {
                string name = Path.GetFileName(file);
                if (DisguisedDownload.IsMatch(name)) flagged.Add(Shorten(name, 60));
            }
        }
        catch
        {
            return Item("downloads", "\uE895", "unknown", "UNKNOWN", "Downloads could not be checked",
                "Vitals could not open the Downloads folder. Vitals won't guess.");
        }

        if (flagged.Count > 0)
        {
            return Item("downloads", "\uE895", "review", "REVIEW",
                flagged.Count == 1 ? "A download is disguised as another file type" : $"{flagged.Count} downloads are disguised as other file types",
                $"{JoinNames(flagged, 2)}. Names like this make a program look like a document or picture. Don't open {(flagged.Count == 1 ? "it" : "them")} — you can delete {(flagged.Count == 1 ? "it" : "them")} from Downloads, or ask for help first.");
        }

        return Item("downloads", "\uE895", "good", "CLEAR", "No disguised downloads found",
            "Nothing in Downloads has a double file extension such as .pdf.exe.");
    }
}
