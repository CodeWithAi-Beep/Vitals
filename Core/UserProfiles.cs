using System.IO;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class OtherProfile
{
    public string Name { get; init; } = "";
    public string Root { get; init; } = "";
    public List<string> Dirs { get; init; } = new();
    public List<(string Dir, string Pattern)> FileTargets { get; init; } = new();
    public long Size { get; set; }
}

/// <summary>
/// Finds disposable caches in other Windows user profiles. Only temp, cache,
/// crash-report and shader-cache folders are targeted. Default, Public and
/// system-managed accounts are protected, and inaccessible profiles are
/// skipped quietly.
/// </summary>
public static class OtherProfiles
{
    const long MinSize = 1024 * 1024;

    static readonly HashSet<string> ProtectedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Default", "Default User", "Public", "All Users",
        "WsiAccount", "WDAGUtilityAccount",
        "CodexSandboxOffline", "CodexSandboxOnline"
    };

    public static List<OtherProfile> Find()
    {
        var found = new List<OtherProfile>();
        var current = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(current)) return found;
        current = Path.GetFullPath(current).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        windows = string.IsNullOrWhiteSpace(windows)
            ? @"C:\Windows"
            : Path.GetFullPath(windows).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        try
        {
            using var list = Registry.LocalMachine.OpenSubKey(
                @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList");
            if (list == null) return found;

            foreach (var sid in list.GetSubKeyNames())
            {
                // Real local/domain user profiles only. Service and system
                // profiles use other SID prefixes and are never touched.
                if (!sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase)) continue;

                string path;
                try
                {
                    using var key = list.OpenSubKey(sid);
                    path = key?.GetValue("ProfileImagePath") as string ?? "";
                }
                catch { continue; }

                if (string.IsNullOrWhiteSpace(path)) continue;

                string full;
                try { full = Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
                catch { continue; }

                if (full.Equals(current, StringComparison.OrdinalIgnoreCase)) continue;
                if (full.StartsWith(windows + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                if (!Directory.Exists(full)) continue;

                var name = Path.GetFileName(full);
                if (string.IsNullOrWhiteSpace(name) || ProtectedNames.Contains(name)) continue;

                try
                {
                    var attrs = File.GetAttributes(full);
                    if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                }
                catch { continue; }

                var dirs = new List<string>();
                var files = new List<(string Dir, string Pattern)>();

                AddDir(dirs, Path.Combine(full, @"AppData\Local\Temp"));
                AddDir(dirs, Path.Combine(full, @"AppData\Local\CrashDumps"));
                AddDir(dirs, Path.Combine(full, @"AppData\Local\Microsoft\Windows\INetCache"));

                var local = Path.Combine(full, "AppData", "Local");
                foreach (var cache in Cleaner.BrowserCaches(local)) AddDir(dirs, cache);

                AddExisting(dirs, Path.Combine(local, @"Microsoft\EdgeWebView\Default"),
                    "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage");

                AddDir(dirs, Path.Combine(local, "D3DSCache"));
                AddExisting(dirs, Path.Combine(local, "NVIDIA"),
                    "DXCache", "GLCache", "OptiXCache", "ComputeCache", "NV_Cache");
                AddExisting(dirs, Path.Combine(local, "AMD"),
                    "DxCache", "DxcCache", "GLCache", "VkCache");
                AddExisting(dirs, Path.Combine(local, "Intel"), "ShaderCache");

                var explorer = Path.Combine(local, @"Microsoft\Windows\Explorer");
                if (Directory.Exists(explorer))
                {
                    files.Add((explorer, "thumbcache_*.db"));
                    files.Add((explorer, "iconcache_*.db"));
                }

                if (dirs.Count == 0 && files.Count == 0) continue;

                long size = 0;
                foreach (var dir in dirs) size += Cleaner.DirSize(dir);
                foreach (var (dir, pattern) in files) size += Cleaner.PatternSize(dir, pattern);
                if (size < MinSize) continue;

                found.Add(new OtherProfile
                {
                    Name = name,
                    Root = full,
                    Dirs = dirs,
                    FileTargets = files,
                    Size = size
                });
            }
        }
        catch { }

        return found
            .OrderByDescending(p => p.Size)
            .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static void AddDir(List<string> dirs, string path)
    {
        try
        {
            if (!Directory.Exists(path)) return;
            var attrs = File.GetAttributes(path);
            if ((attrs & FileAttributes.ReparsePoint) != 0) return;
            dirs.Add(path);
        }
        catch { }
    }

    static void AddExisting(List<string> dirs, string root, params string[] subs)
    {
        foreach (var sub in subs) AddDir(dirs, Path.Combine(root, sub));
    }
}
