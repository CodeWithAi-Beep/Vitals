using System.IO;
using System.Runtime.InteropServices;

namespace Vitals.Core;

public sealed class CleanupTarget : ObservableObject
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Description { get; set; }
    public bool IsSafe { get; set; }
    public bool RecycleBin { get; set; }
    public List<string> Dirs { get; set; } = new();
    public List<(string Dir, string Pattern)> FileTargets { get; set; } = new();

    long _size;
    public long Size
    {
        get => _size;
        set
        {
            if (Set(ref _size, value))
            {
                Raise(nameof(SizeText));
                Raise(nameof(HasSize));
            }
        }
    }

    bool _scanned;
    public bool Scanned
    {
        get => _scanned;
        set
        {
            if (Set(ref _scanned, value)) Raise(nameof(SizeText));
        }
    }

    bool _selected = true;
    public bool IsSelected
    {
        get => _selected;
        set => Set(ref _selected, value);
    }

    public string SizeText => Scanned ? Fmt.Bytes(Size) : "...";
    public bool HasSize => Size > 0;
    public string RiskText => IsSafe ? "SAFE" : "CAREFUL";
    public VerdictStyle RiskStyle => IsSafe ? Theme.SafeStyle : Theme.CautionStyle;
}

public static class Cleaner
{
    public static List<CleanupTarget> CreateDefault()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var targets = new List<CleanupTarget>
        {
            new()
            {
                Id = "usertemp",
                Name = "User temporary files",
                Description = "Leftovers from installers, browsers and apps you have used.",
                IsSafe = true,
                Dirs = { Path.GetTempPath() }
            },
            new()
            {
                Id = "wintemp",
                Name = "Windows temporary files",
                Description = "System-level temp data. Locked files are skipped automatically.",
                IsSafe = true,
                Dirs = { @"C:\Windows\Temp" }
            },
            new()
            {
                Id = "crash",
                Name = "Crash dumps",
                Description = "Memory dumps saved after application crashes.",
                IsSafe = true,
                Dirs = { Path.Combine(local, "CrashDumps") }
            },
            new()
            {
                Id = "d3d",
                Name = "DirectX shader cache",
                Description = "Rebuilt automatically by games and graphics apps.",
                IsSafe = true,
                Dirs = { Path.Combine(local, "D3DSCache") }
            },
            new()
            {
                Id = "thumb",
                Name = "Thumbnail & icon cache",
                Description = "Rebuilt by Explorer. Some files stay locked while Explorer runs.",
                IsSafe = true,
                FileTargets =
                {
                    (Path.Combine(local, @"Microsoft\Windows\Explorer"), "thumbcache_*.db"),
                    (Path.Combine(local, @"Microsoft\Windows\Explorer"), "iconcache_*.db")
                }
            },
            new()
            {
                Id = "wu",
                Name = "Windows Update cache",
                Description = "Downloaded update packages that Windows has already installed.",
                IsSafe = true,
                Dirs = { @"C:\Windows\SoftwareDistribution\Download" }
            },
            new()
            {
                Id = "browser",
                Name = "Browser caches",
                Description = "Web page cache for Edge, Chrome and Firefox. Tabs and logins are kept.",
                IsSafe = true,
                Dirs = BrowserCaches(local, roaming)
            },
            new()
            {
                Id = "prefetch",
                Name = "Prefetch data",
                Description = "Boot traces. Windows rebuilds them over the next few starts.",
                IsSafe = true,
                Dirs = { @"C:\Windows\Prefetch" }
            },
            new()
            {
                Id = "bin",
                Name = "Recycle Bin",
                Description = "Permanently deletes everything currently in the Recycle Bin.",
                IsSafe = false,
                RecycleBin = true,
                IsSelected = false
            },
            new()
            {
                Id = "rustcargo",
                Name = "Rust cargo cache",
                Description = "Crates and git checkouts downloaded by cargo. Re-downloaded on next build.",
                IsSafe = true,
                Dirs = RustCargoDirs(userProfile)
            },
            new()
            {
                Id = "rustup",
                Name = "Rustup downloads",
                Description = "Old Rust toolchain installers kept by rustup.",
                IsSafe = true,
                Dirs = { Path.Combine(userProfile, ".rustup", "downloads") }
            },
            new()
            {
                Id = "wer",
                Name = "Windows error reports",
                Description = "Crash and problem reports sent (or queued) to Microsoft.",
                IsSafe = true,
                Dirs = { @"C:\ProgramData\Microsoft\Windows\WER", Path.Combine(local, @"Microsoft\Windows\WER") }
            },
            new()
            {
                Id = "setuplogs",
                Name = "Windows setup logs",
                Description = "Old Windows installation and upgrade log files.",
                IsSafe = true,
                Dirs = { @"C:\Windows\Logs" }
            },
            new()
            {
                Id = "adobecache",
                Name = "Adobe cache",
                Description = "Media and plugin cache left by Adobe Creative Cloud apps.",
                IsSafe = true,
                Dirs = { Path.Combine(local, "Adobe") }
            },
            new()
            {
                Id = "spotifycache",
                Name = "Spotify cache",
                Description = "Offline tracks and temporary data Spotify keeps on disk.",
                IsSafe = true,
                Dirs = SpotifyDirs(local)
            },
            new()
            {
                Id = "discordcache",
                Name = "Discord cache",
                Description = "Images, code and GPU cache from the Discord desktop app.",
                IsSafe = true,
                Dirs = DiscordDirs(local)
            },
            new()
            {
                Id = "steamshader",
                Name = "Steam shader cache",
                Description = "Pre-compiled shaders Steam rebuilds when you launch games.",
                IsSafe = true,
                Dirs = SteamShaderDirs()
            },
            new()
            {
                Id = "npmcache",
                Name = "npm cache",
                Description = "Node.js package cache kept by npm.",
                IsSafe = true,
                Dirs = NpmDirs(userProfile, local)
            }
        };

        return targets;
    }

    static List<string> RustCargoDirs(string userProfile)
    {
        var dirs = new List<string>();
        var cargoRoot = Path.Combine(userProfile, ".cargo");
        foreach (var sub in new[] { "registry", "git" })
        {
            var p = Path.Combine(cargoRoot, sub);
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    static List<string> SpotifyDirs(string local)
    {
        var dirs = new List<string>();
        var root = Path.Combine(local, "Spotify");
        foreach (var sub in new[] { "Storage", "Data", "Browser" })
        {
            var p = Path.Combine(root, sub);
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    static List<string> DiscordDirs(string local)
    {
        var dirs = new List<string>();
        var root = Path.Combine(local, "Discord");
        foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache", "Media Cache" })
        {
            var p = Path.Combine(root, sub);
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    static List<string> SteamShaderDirs()
    {
        var dirs = new List<string>();
        var steamRoot = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(steamRoot)) steamRoot = @"C:\Program Files (x86)";
        var steam = Path.Combine(steamRoot, "Steam");
        foreach (var sub in new[] { "steamapps\\shadercache", "appcache\\shadercache" })
        {
            var p = Path.Combine(steam, sub);
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    static List<string> NpmDirs(string userProfile, string local)
    {
        var dirs = new List<string>();
        foreach (var p in new[] { Path.Combine(userProfile, ".npm"), Path.Combine(local, "npm-cache") })
        {
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    static List<string> BrowserCaches(string local, string roaming)
    {
        var dirs = new List<string>();

        void Add(string root, params string[] subs)
        {
            foreach (var sub in subs)
            {
                var path = Path.Combine(root, sub);
                if (Directory.Exists(path)) dirs.Add(path);
            }
        }

        Add(Path.Combine(local, @"Microsoft\Edge\User Data\Default"), "Cache", "Code Cache", "GPUCache");
        Add(Path.Combine(local, @"Google\Chrome\User Data\Default"), "Cache", "Code Cache", "GPUCache");
        Add(Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data\Default"), "Cache", "Code Cache", "GPUCache");

        try
        {
            var ffRoot = Path.Combine(local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(ffRoot))
            {
                foreach (var profile in Directory.GetDirectories(ffRoot))
                {
                    foreach (var name in new[] { "cache2", "startupCache" })
                    {
                        var path = Path.Combine(profile, name);
                        if (Directory.Exists(path)) dirs.Add(path);
                    }
                }
            }
        }
        catch { }

        return dirs;
    }

    public static long Measure(CleanupTarget target)
    {
        long total = 0;

        if (target.RecycleBin) total += RecycleBinSize();

        foreach (var dir in target.Dirs)
            total += DirSize(dir);

        foreach (var (dir, pattern) in target.FileTargets)
            total += PatternSize(dir, pattern);

        return total;
    }

    public static long QuickMeasure()
    {
        long total = DirSize(Path.GetTempPath());
        total += DirSize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrashDumps"));
        return total;
    }

    public static long DirSize(string dir)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir)) return 0;

            long sum = 0;
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            };

            foreach (var file in new DirectoryInfo(dir).EnumerateFiles("*", options))
            {
                try { sum += file.Length; } catch { }
            }
            return sum;
        }
        catch
        {
            return 0;
        }
    }

    static long PatternSize(string dir, string pattern)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            long sum = 0;
            foreach (var file in Directory.EnumerateFiles(dir, pattern))
            {
                try { sum += new FileInfo(file).Length; } catch { }
            }
            return sum;
        }
        catch { return 0; }
    }

    public static long Clean(CleanupTarget target)
    {
        long before = Measure(target);

        if (target.RecycleBin)
        {
            try { Native.SHEmptyRecycleBin(IntPtr.Zero, null, 0x1 | 0x2 | 0x4); } catch { }
        }

        foreach (var dir in target.Dirs)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                if (IsDangerousPath(dir)) continue;

                foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
                {
                    try
                    {
                        if (Directory.Exists(entry)) Directory.Delete(entry, true);
                        else File.Delete(entry);
                    }
                    catch { }
                }
            }
            catch { }
        }

        foreach (var (dir, pattern) in target.FileTargets)
        {
            try
            {
                if (!Directory.Exists(dir)) continue;
                foreach (var file in Directory.EnumerateFiles(dir, pattern))
                {
                    try { File.Delete(file); } catch { }
                }
            }
            catch { }
        }

        long after = Measure(target);
        return Math.Max(0, before - after);
    }

    static bool IsDangerousPath(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar);
            if (full.Length <= 3) return true; // drive root
            if (full.Equals(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }
        catch
        {
            return true;
        }
    }

    public static long RecycleBinSize()
    {
        try
        {
            var info = new Native.SHQUERYRBINFO { cbSize = Marshal.SizeOf<Native.SHQUERYRBINFO>() };
            if (Native.SHQueryRecycleBin(null, ref info) == 0) return info.i64Size;
        }
        catch { }
        return 0;
    }
}
