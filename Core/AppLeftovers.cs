using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class LeftoverApp
{
    public string Name { get; init; } = "";
    public string Root { get; init; } = "";
    public List<string> Dirs { get; init; } = new();
    public long Size { get; set; }
}

/// <summary>
/// Finds cache and log folders left in AppData by apps that Windows no longer
/// lists as installed. Only disposable cache/log directories are targeted -
/// settings, saves, documents, browser history and other personal data are
/// never part of a leftover target.
/// </summary>
public static class AppLeftovers
{
    // Folders that must never be treated as an uninstalled app. Some are
    // Windows-owned; some hold personal data; others already have their own
    // cleanup category and would otherwise be counted twice.
    static readonly HashSet<string> Protected = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Programs", "Temp", "Tmp",
        "ConnectedDevicesPlatform", "Comms", "D3DSCache", "NVIDIA", "NVIDIA Corporation",
        "AMD", "Intel", "Google", "Mozilla", "BraveSoftware", "Chromium", "Vivaldi", "Opera Software",
        "Vitals", "CrashDumps", "PlaceholderTileLogoFolder", "PublishDropTarget", "VirtualStore",
        "Application Data", "History", "Temporary Internet Files", "ElevationService",
        "Publishers", "PeerDistRepub", "ToastNotificationManagerCompat", "IsolatedStorage",
        "Windows", "GroupPolicy", "TileDataLayer", "Speech", "FontCache", "DBG",
        "Adobe", "Spotify", "Discord", "Slack", "Code", "Steam", "OneDrive", "Microsoft Office",
        "npm-cache", "pip", "NuGet", "Yarn", "go-build", "ms-playwright",
        "SquirrelTemp", "electron", "electron-builder", "Package Cache",
        "CrashReports", "WER", "EBWebView",
        // Components of still-installed apps and shared runtimes:
        "EA", "EA Games", "Electronic Arts", "Origin", "Link2EA",
        "CEF", "CrashReportClient"
    };

    // Small folders are not worth the risk of touching a portable or
    // actively developed app for a few hundred kilobytes.
    const long MinAppSize = 1024 * 1024;

    static readonly HashSet<string> GenericTokens = new(StringComparer.OrdinalIgnoreCase)
    {
        "app", "apps", "application", "applications", "desktop", "update", "updater",
        "updates", "software", "studio", "client", "launcher", "version", "x64", "x86",
        "user", "users", "system", "program", "programs", "data", "local", "roaming",
        "common", "files", "file", "service", "services", "driver", "drivers", "driverstore",
        "utility", "utilities", "tool", "tools", "setup", "installer", "uninstall",
        "uninstaller", "game", "games", "microsoft", "windows", "corporation", "limited",
        "technologies", "technology", "labs", "inc", "llc", "ltd", "gmbh", "private",
        "helper", "runtime", "redistributable", "framework", "pack", "provider",
        "cache", "caches", "logs", "log", "temp", "tmp", "crash", "crashpad",
        "native", "stable", "beta", "canary", "preview", "release", "production"
    };

    static readonly HashSet<string> DisposableDirNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cache", "Caches", "CachedData", "Code Cache", "GPUCache", "GPU Cache",
        "ShaderCache", "GrShaderCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
        "Media Cache", "CacheStorage", "CachedExtensionVSIXs",
        "logs", "log", "Crashpad", "Crash Reports", "CrashReports", "CrashDumps", "Crashes",
        "temp", "tmp", "Update", "Updates"
    };

    public static List<LeftoverApp> Find()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectInstalledTokens(installed);
        CollectRunningTokens(installed);

        var found = new List<LeftoverApp>();
        var seenRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var root in new[] { local, roaming })
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

            IEnumerable<string> dirs;
            try { dirs = Directory.EnumerateDirectories(root); }
            catch { continue; }

            foreach (var dir in dirs)
            {
                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (!seenRoots.Add(dir)) continue;
                if (ShouldSkip(name, dir)) continue;

                var norm = Normalize(name);
                if (norm.Length < 3 || GenericTokens.Contains(norm)) continue;
                if (IsListed(norm, installed)) continue;

                var caches = FindDisposableDirs(dir);
                if (caches.Count == 0) continue;

                long size = 0;
                foreach (var cache in caches) size += Cleaner.DirSize(cache);
                if (size < MinAppSize) continue;

                found.Add(new LeftoverApp
                {
                    Name = CleanupName(name),
                    Root = dir,
                    Dirs = caches,
                    Size = size
                });
            }
        }

        return found
            .OrderByDescending(a => a.Size)
            .ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    internal static bool ShouldSkip(string name, string dir, ISet<string> allowedShared = null)
    {
        if (name.StartsWith('.') || name.StartsWith('{') || name.StartsWith('}')) return true;
        if (Protected.Contains(name) && (allowedShared == null || !allowedShared.Contains(name))) return true;

        try
        {
            var attrs = File.GetAttributes(dir);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return true;
        }
        catch { return true; }

        return false;
    }

    internal static string CleanupName(string name)
    {
        var trimmed = name.Trim();
        if (trimmed.StartsWith('@')) trimmed = trimmed.TrimStart('@');
        return trimmed;
    }

    static void CollectInstalledTokens(HashSet<string> tokens)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var prefix in new[]
                     {
                         @"Software\Microsoft\Windows\CurrentVersion\Uninstall",
                         @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
                     })
            {
                try
                {
                    using var root = hive.OpenSubKey(prefix);
                    if (root == null) continue;
                    foreach (var subName in root.GetSubKeyNames())
                    {
                        try
                        {
                            using var sub = root.OpenSubKey(subName);
                            if (sub == null) continue;
                            var displayName = AsString(sub.GetValue("DisplayName"));
                            if (string.IsNullOrWhiteSpace(displayName)) continue;

                            AddTextTokens(tokens, displayName);
                            AddTextTokens(tokens, AsString(sub.GetValue("Publisher")));
                            AddPathTokens(tokens, AsString(sub.GetValue("InstallLocation")));
                            AddPathTokens(tokens, AsString(sub.GetValue("DisplayIcon")));
                            AddPathTokens(tokens, AsString(sub.GetValue("UninstallString")));
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }

        // Store / MSIX packages installed for this user. The package name
        // often differs from the folder name (Gegucha.FennFloatingNotchTaskbar
        // vs. "Fenn"), so add the full name as well as its parts.
        try
        {
            using var packages = Registry.CurrentUser.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (packages != null)
            {
                foreach (var key in packages.GetSubKeyNames())
                {
                    var cut = key.IndexOf('_');
                    var packageName = cut > 0 ? key[..cut] : key;
                    AddTextTokens(tokens, packageName);
                    foreach (var part in packageName.Split(new[] { '.', '-', '_' }, StringSplitOptions.RemoveEmptyEntries))
                        AddTextTokens(tokens, part);
                }
            }
        }
        catch { }

        CollectShortcutTokens(tokens);
        CollectProgramFolderTokens(tokens);
        CollectAppPathTokens(tokens);
    }

    // Start Menu shortcuts catch per-user and portable installs whose
    // uninstall entry is missing or named differently from the data folder.
    static void CollectShortcutTokens(HashSet<string> tokens)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = 6
        };

        foreach (var folder in new[] { Environment.SpecialFolder.StartMenu, Environment.SpecialFolder.CommonStartMenu })
        {
            var root = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

            try
            {
                foreach (var file in Directory.EnumerateFiles(root, "*", options))
                {
                    var ext = Path.GetExtension(file);
                    if (!ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".url", StringComparison.OrdinalIgnoreCase) &&
                        !ext.Equals(".appref-ms", StringComparison.OrdinalIgnoreCase)) continue;
                    AddTextTokens(tokens, Path.GetFileNameWithoutExtension(file));
                }
            }
            catch { }
        }
    }

    static void CollectProgramFolderTokens(HashSet<string> tokens)
    {
        var roots = new (Environment.SpecialFolder Folder, string Sub)[]
        {
            (Environment.SpecialFolder.ProgramFiles, ""),
            (Environment.SpecialFolder.ProgramFilesX86, ""),
            (Environment.SpecialFolder.LocalApplicationData, "Programs")
        };

        foreach (var (folder, sub) in roots)
        {
            var root = Environment.GetFolderPath(folder);
            if (string.IsNullOrWhiteSpace(root)) continue;
            if (sub.Length > 0) root = Path.Combine(root, sub);
            if (!Directory.Exists(root)) continue;

            try
            {
                foreach (var dir in Directory.EnumerateDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    if (!string.IsNullOrWhiteSpace(name)) AddWholeToken(tokens, name);
                }
            }
            catch { }
        }
    }

    static void CollectAppPathTokens(HashSet<string> tokens)
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            foreach (var prefix in new[]
                     {
                         @"Software\Microsoft\Windows\CurrentVersion\App Paths",
                         @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\App Paths"
                     })
            {
                try
                {
                    using var root = hive.OpenSubKey(prefix);
                    if (root == null) continue;
                    foreach (var subName in root.GetSubKeyNames())
                    {
                        try
                        {
                            AddWholeToken(tokens, Path.GetFileNameWithoutExtension(subName));
                            using var sub = root.OpenSubKey(subName);
                            AddPathTokens(tokens, AsString(sub?.GetValue("")));
                        }
                        catch { }
                    }
                }
                catch { }
            }
        }
    }

    static void CollectRunningTokens(HashSet<string> tokens)
    {
        try
        {
            foreach (var process in Process.GetProcesses())
            {
                try
                {
                    var norm = Normalize(process.ProcessName);
                    if (norm.Length >= 3) tokens.Add(norm);
                }
                catch { }
                finally { process.Dispose(); }
            }
        }
        catch { }
    }

    static string AsString(object value) => value as string ?? value?.ToString() ?? "";

    static void AddPathTokens(HashSet<string> tokens, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;

        var text = raw.Trim().Trim('"');
        var exe = text.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exe > 0) text = text[..(exe + 4)];
        else
        {
            var comma = text.LastIndexOf(',');
            if (comma > 0 && int.TryParse(text[(comma + 1)..].Trim(), out _))
                text = text[..comma];
        }

        text = text.Trim().Trim('"');
        try
        {
            var leaf = Path.GetFileNameWithoutExtension(text);
            if (!string.IsNullOrWhiteSpace(leaf)) AddTextTokens(tokens, leaf);

            var parent = Path.GetDirectoryName(text);
            if (!string.IsNullOrWhiteSpace(parent))
            {
                var parentName = Path.GetFileName(parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrWhiteSpace(parentName)) AddTextTokens(tokens, parentName);
            }
        }
        catch { }
    }

    static void AddWholeToken(HashSet<string> tokens, string text)
    {
        var whole = Normalize(text);
        if (whole.Length >= 4 && !GenericTokens.Contains(whole)) tokens.Add(whole);
    }

    static void AddTextTokens(HashSet<string> tokens, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;

        AddWholeToken(tokens, text);

        var word = new StringBuilder();
        foreach (var ch in text)
        {
            if (char.IsLetterOrDigit(ch))
            {
                word.Append(char.ToLowerInvariant(ch));
            }
            else if (word.Length > 0)
            {
                AddWord(tokens, word.ToString());
                word.Clear();
            }
        }
        AddWord(tokens, word.ToString());
    }

    static void AddWord(HashSet<string> tokens, string word)
    {
        if (word.Length >= 4 && !GenericTokens.Contains(word)) tokens.Add(word);
    }

    static string Normalize(string text)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(text.Length);
        foreach (var ch in text)
        {
            if (ch is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9')
                sb.Append(char.ToLowerInvariant(ch));
        }
        return sb.ToString();
    }

    static bool IsListed(string folderNorm, HashSet<string> tokens)
    {
        foreach (var token in tokens)
        {
            if (token.Length < 4) continue;
            if (token.Equals(folderNorm, StringComparison.OrdinalIgnoreCase)) return true;
            if (folderNorm.Length >= 4 && token.Contains(folderNorm, StringComparison.OrdinalIgnoreCase)) return true;
            if (token.Length >= 4 && folderNorm.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    internal static List<string> FindDisposableDirs(string root)
    {
        var found = new List<string>();
        var queue = new Queue<(string Path, int Depth)>();
        queue.Enqueue((root, 0));
        int visited = 0;

        while (queue.Count > 0 && visited < 4000)
        {
            var (dir, depth) = queue.Dequeue();
            if (depth >= 3) continue;

            IEnumerable<string> children;
            try { children = Directory.EnumerateDirectories(dir); }
            catch { continue; }

            foreach (var child in children)
            {
                if (++visited > 4000) break;
                try
                {
                    var attrs = File.GetAttributes(child);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }

                var name = Path.GetFileName(child);
                if (name.Equals("Service Worker", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        foreach (var sub in Directory.EnumerateDirectories(child))
                            if (Path.GetFileName(sub).Equals("CacheStorage", StringComparison.OrdinalIgnoreCase))
                                found.Add(sub);
                    }
                    catch { }
                    continue;
                }

                if (DisposableDirNames.Contains(name))
                {
                    found.Add(child);
                    continue;
                }

                if (depth + 1 < 3) queue.Enqueue((child, depth + 1));
            }
        }

        return found;
    }
}
