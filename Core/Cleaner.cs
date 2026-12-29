using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class CleanupTarget : ObservableObject
{
    public string Id { get; set; }
    public string Name { get; set; }

    string _description = "";
    public string Description
    {
        get => _description;
        set
        {
            if (Set(ref _description, value)) Raise(nameof(ToolTipText));
        }
    }

    public bool IsSafe { get; set; }
    public bool RecycleBin { get; set; }
    public bool IsLeftovers { get; set; }
    public List<string> Dirs { get; set; } = new();
    public List<(string Dir, string Pattern)> FileTargets { get; set; } = new();

    public const string EverydayGroup = "EVERYDAY CLEAN";
    public const string DeepGroup = "DEEP CLEAN";

    public string Group { get; set; } = EverydayGroup;
    public bool IsDeep => Group == DeepGroup;

    // A deep category can be expanded into per-app / per-source rows. Each
    // child is itself a cleanable target, so the user decides exactly which
    // application data is removed.
    public CleanupTarget Parent { get; set; }
    public ObservableCollection<CleanupTarget> Children { get; } = new();
    public bool HasChildren => Children.Count > 0;

    public string ShowText { get; set; } = "Show items";
    public string HideText { get; set; } = "Hide items";
    public string ExpandText => IsExpanded ? HideText : ShowText;

    bool _expanded;
    public bool IsExpanded
    {
        get => _expanded;
        set
        {
            if (Set(ref _expanded, value)) Raise(nameof(ExpandText));
        }
    }

    public string ConfirmName => Parent == null ? Name : $"{Parent.Name} › {Name}";

    public string ToolTipText
    {
        get
        {
            if (Dirs.Count == 0 && FileTargets.Count == 0) return Description;
            var sb = new StringBuilder(Description);
            foreach (var dir in Dirs) sb.Append('\n').Append("• ").Append(dir);
            foreach (var (dir, pattern) in FileTargets) sb.Append('\n').Append("• ").Append(Path.Combine(dir, pattern));
            return sb.ToString();
        }
    }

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

    bool? _checked = true;

    /// <summary>
    /// Checkbox state. A parent with children is checked when every child is
    /// checked, indeterminate when only some are, and unchecked otherwise.
    /// </summary>
    public bool? IsChecked
    {
        get
        {
            if (Children.Count == 0) return _checked;

            bool any = false;
            bool all = true;
            foreach (var child in Children)
            {
                if (child.IsChecked == true) any = true;
                else all = false;
            }
            return all ? true : any ? (bool?)null : false;
        }
        set
        {
            if (Children.Count == 0)
            {
                var next = value == true;
                if (_checked == next) return;
                _checked = next;
                RaiseSelectionChanged();
                return;
            }

            var select = value == true;
            foreach (var child in Children) child.IsChecked = select;
            RaiseSelectionChanged();
        }
    }

    public bool IsSelected
    {
        get => IsChecked == true;
        set => IsChecked = value;
    }

    public void AddChild(CleanupTarget child)
    {
        child.Parent = this;
        Children.Add(child);
        Raise(nameof(HasChildren));
        RaiseSelectionChanged();
    }

    public void ClearChildren()
    {
        foreach (var child in Children) child.Parent = null;
        Children.Clear();
        Raise(nameof(HasChildren));
        RaiseSelectionChanged();
        RecalculateSize();
    }

    public void RemoveChild(CleanupTarget child)
    {
        if (child == null || !Children.Remove(child)) return;
        child.Parent = null;
        Raise(nameof(HasChildren));
        RaiseSelectionChanged();
        RecalculateSize();
    }

    public void RecalculateSize()
    {
        if (Children.Count == 0) return;
        long sum = 0;
        foreach (var child in Children) sum += child.Size;
        Size = sum;
    }

    void RaiseSelectionChanged()
    {
        Raise(nameof(IsChecked));
        Raise(nameof(IsSelected));
        Parent?.RaiseSelectionChanged();
    }

    public string SizeText => Scanned ? Fmt.Bytes(Size) : "...";
    public bool HasSize => Size > 0;
    public string RiskText => IsSafe ? "SAFE" : "CAREFUL";
    public VerdictStyle RiskStyle => IsSafe ? Theme.SafeStyle : Theme.CautionStyle;
}

public static class Cleaner
{
    static int _running;

    /// <summary>True while a manual or automatic clean is removing files.</summary>
    public static bool IsRunning => Volatile.Read(ref _running) != 0;

    /// <summary>Keeps a manual clean and an automatic clean from overlapping.</summary>
    public static bool TryBeginRun() => Interlocked.Exchange(ref _running, 1) == 0;

    public static void EndRun() => Interlocked.Exchange(ref _running, 0);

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
                Dirs = BrowserCaches(local)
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
                Dirs = DiscordDirs(local, roaming)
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
            },

        };

        // Deeper caches are opt-in. They are safe to rebuild, but the
        // first launch of a game or app may be a little slower afterwards.
        // Each multi-app category is broken into per-app rows so the user can
        // see and choose exactly which application data is cleaned.
        var gpu = new CleanupTarget
        {
            Id = "gpu",
            Name = "GPU shader caches",
            Description = "Shader caches DirectX, NVIDIA, AMD and Intel rebuild. Games may stutter briefly on first launch.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show vendors",
            HideText = "Hide vendors"
        };
        AddDeepChildren(gpu, GpuVendorGroups(local, roaming));

        var browserDeep = new CleanupTarget
        {
            Id = "browserdeep",
            Name = "Browser deep cache",
            Description = "Media, service worker and shader caches grouped by browser. Logins, bookmarks and history stay.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show browsers",
            HideText = "Hide browsers"
        };
        AddDeepChildren(browserDeep, DeepBrowserGroups(local));

        var appDeep = new CleanupTarget
        {
            Id = "appdeep",
            Name = "App run caches & logs",
            Description = "Caches and logs grouped by app. Settings, sign-ins and documents stay.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show apps",
            HideText = "Hide apps"
        };
        AddDeepChildren(appDeep, AppDeepGroups(local, roaming, userProfile));

        var leftoversTarget = new CleanupTarget
        {
            Id = "leftovers",
            Name = "Uninstalled app leftovers",
            Description = "Checking for leftover caches and logs from uninstalled apps...",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            IsLeftovers = true,
            ShowText = "Show apps",
            HideText = "Hide apps"
        };

        var devDeep = new CleanupTarget
        {
            Id = "devdeep",
            Name = "Developer package caches",
            Description = "Package caches grouped by tool. Packages download again when a project needs them.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show caches",
            HideText = "Hide caches"
        };
        AddDeepChildren(devDeep, DevDeepGroups(local));

        var winLogs = new CleanupTarget
        {
            Id = "winlogs",
            Name = "Windows log files",
            Description = "Service, update and setup logs grouped by source. Event Viewer history and Windows settings stay.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show folders",
            HideText = "Hide folders"
        };
        AddDeepChildren(winLogs, SystemLogGroups());

        var otherProfiles = new CleanupTarget
        {
            Id = "profiles",
            Name = "Other user profiles",
            Description = "Caches and temp files in other Windows profiles. Default, Public and system accounts are protected.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            ShowText = "Show profiles",
            HideText = "Hide profiles"
        };

        targets.Add(gpu);
        targets.Add(browserDeep);
        targets.Add(appDeep);
        targets.Add(leftoversTarget);
        targets.Add(otherProfiles);
        targets.Add(devDeep);
        targets.Add(winLogs);
        targets.Add(new CleanupTarget
        {
            Id = "deliveryopt",
            Name = "Delivery Optimization cache",
            Description = "Windows update download cache. Windows downloads needed updates again.",
            IsSafe = true,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            Dirs = DeliveryOptimizationDirs()
        });
        targets.Add(new CleanupTarget
        {
            Id = "systemdumps",
            Name = "Windows crash dumps",
            Description = "Blue-screen memory dumps. Keep them if you are troubleshooting a fault.",
            IsSafe = false,
            Group = CleanupTarget.DeepGroup,
            IsSelected = false,
            Dirs = { @"C:\Windows\Minidump" },
            FileTargets = { (@"C:\Windows", "MEMORY.DMP") }
        });

        return targets;
    }

    static void AddDeepChildren(CleanupTarget parent, IEnumerable<(string Id, string Name, string Description, List<string> Dirs)> children)
    {
        foreach (var (id, name, description, dirs) in children)
        {
            if (dirs.Count == 0) continue;
            parent.AddChild(new CleanupTarget
            {
                Id = id,
                Name = name,
                Description = description,
                IsSafe = parent.IsSafe,
                Group = CleanupTarget.DeepGroup,
                IsSelected = false,
                Dirs = dirs
            });
        }
    }

    /// <summary>
    /// Applies the latest leftover-app scan to its deep-clean category. Called
    /// on the UI thread so each uninstalled app becomes its own selectable row
    /// and the category description names the apps that were found.
    /// </summary>
    public static void ApplyLeftovers(CleanupTarget target, List<LeftoverApp> leftovers)
    {
        if (target == null) return;

        target.ClearChildren();
        target.Dirs = new List<string>();

        foreach (var app in leftovers)
        {
            target.AddChild(new CleanupTarget
            {
                Id = "leftover:" + app.Root,
                Name = app.Name,
                Description = LeftoverDescription(app),
                IsSafe = true,
                Group = CleanupTarget.DeepGroup,
                IsSelected = false,
                Dirs = app.Dirs.ToList()
            });
        }

        if (leftovers.Count == 0)
        {
            target.Description = "No leftover caches or logs from uninstalled apps were found.";
            target.IsExpanded = false;
            return;
        }

        var names = string.Join(", ", leftovers.Take(8).Select(a => a.Name));
        var more = leftovers.Count > 8 ? $", +{leftovers.Count - 8} more" : "";
        target.Description =
            $"Not listed as installed: {names}{more}. Only leftover caches, logs and crash reports are removed; settings and documents stay.";
    }

    /// <summary>
    /// Adds the latest installed-app cache scan to the app category. Existing
    /// fixed app rows stay; only rows from the previous scan are replaced.
    /// </summary>
    public static void ApplyAppCaches(CleanupTarget target, List<AppCache> caches)
    {
        if (target == null) return;

        foreach (var old in target.Children
                     .Where(c => c.Id.StartsWith("appcache:", StringComparison.Ordinal))
                     .ToList())
        {
            target.RemoveChild(old);
        }

        foreach (var app in caches)
        {
            target.AddChild(new CleanupTarget
            {
                Id = "appcache:" + app.Root,
                Name = app.Name,
                Description = "Cache, log and crash-report folders only. Settings, sign-ins and personal data stay.",
                IsSafe = true,
                Group = CleanupTarget.DeepGroup,
                IsSelected = false,
                Dirs = app.Dirs.ToList()
            });
        }

        target.RecalculateSize();
    }

    /// <summary>
    /// Adds one selectable row per other Windows profile that has disposable
    /// caches. Default, Public and system-managed profiles are never included.
    /// </summary>
    public static void ApplyProfiles(CleanupTarget target, List<OtherProfile> profiles)
    {
        if (target == null) return;

        target.ClearChildren();

        foreach (var profile in profiles)
        {
            target.AddChild(new CleanupTarget
            {
                Id = "profile:" + profile.Root,
                Name = profile.Name,
                Description = "Temporary files, browser and GPU caches, and crash reports in this profile. Documents, desktop, downloads and settings stay.",
                IsSafe = true,
                Group = CleanupTarget.DeepGroup,
                IsSelected = false,
                Dirs = profile.Dirs.ToList(),
                FileTargets = profile.FileTargets.ToList()
            });
        }

        if (profiles.Count == 0)
        {
            target.Description = "No other user profiles with disposable caches were found. Default, Public and system accounts are protected.";
            target.IsExpanded = false;
            return;
        }

        var names = string.Join(", ", profiles.Take(8).Select(p => p.Name));
        var more = profiles.Count > 8 ? $", +{profiles.Count - 8} more" : "";
        target.Description =
            $"Caches and temp files in other profiles: {names}{more}. Documents, desktop and downloads stay.";
    }

    static string LeftoverDescription(LeftoverApp app)
    {
        var kinds = new List<string>();
        foreach (var dir in app.Dirs)
        {
            var leaf = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            var kind = ClassifyDisposableDir(leaf);
            if (!kinds.Contains(kind, StringComparer.OrdinalIgnoreCase)) kinds.Add(kind);
        }

        var ordered = new[] { "caches", "shader caches", "logs", "crash reports", "temporary files", "update files" }
            .Where(kinds.Contains).ToList();
        var what = ordered.Count == 0 ? "caches and logs" : JoinWords(ordered);
        return $"Leftover {what} only. Settings, saves and documents stay.";
    }

    static string ClassifyDisposableDir(string leaf)
    {
        if (leaf.Contains("crash", StringComparison.OrdinalIgnoreCase)) return "crash reports";
        if (leaf.Contains("shader", StringComparison.OrdinalIgnoreCase) ||
            leaf.StartsWith("Dawn", StringComparison.OrdinalIgnoreCase) ||
            leaf.Equals("GPUPersistentCache", StringComparison.OrdinalIgnoreCase)) return "shader caches";
        if (leaf.Equals("logs", StringComparison.OrdinalIgnoreCase) || leaf.Equals("log", StringComparison.OrdinalIgnoreCase)) return "logs";
        if (leaf.Equals("temp", StringComparison.OrdinalIgnoreCase) || leaf.Equals("tmp", StringComparison.OrdinalIgnoreCase)) return "temporary files";
        if (leaf.StartsWith("Update", StringComparison.OrdinalIgnoreCase)) return "update files";
        return "caches";
    }

    static string JoinWords(List<string> words)
    {
        if (words.Count == 1) return words[0];
        if (words.Count == 2) return $"{words[0]} and {words[1]}";
        return $"{string.Join(", ", words.Take(words.Count - 1))} and {words[^1]}";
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

    static List<string> DiscordDirs(string local, string roaming)
    {
        var dirs = new List<string>();
        foreach (var root in new[] { Path.Combine(local, "Discord"), Path.Combine(roaming, "discord") })
            AddExisting(dirs, root, "Cache", "Code Cache", "GPUCache", "Media Cache", @"Service Worker\CacheStorage");
        return dirs;
    }

    static string SteamRoot()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (key?.GetValue("SteamPath") is string steamPath && Directory.Exists(steamPath))
                return steamPath.Replace('/', '\\');
        }
        catch { }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"Software\WOW6432Node\Valve\Steam");
            if (key?.GetValue("InstallPath") is string installPath && Directory.Exists(installPath))
                return installPath;
        }
        catch { }

        var steamRoot = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        if (string.IsNullOrEmpty(steamRoot)) steamRoot = @"C:\Program Files (x86)";
        var fallback = Path.Combine(steamRoot, "Steam");
        if (Directory.Exists(fallback)) return fallback;

        var publicRoot = Environment.GetEnvironmentVariable("PUBLIC");
        if (string.IsNullOrWhiteSpace(publicRoot)) publicRoot = @"C:\Users\Public";
        var publicSteam = Path.Combine(publicRoot, "Application");
        return Directory.Exists(Path.Combine(publicSteam, "steamapps")) ? publicSteam : fallback;
    }

    static List<string> SteamShaderDirs()
    {
        var dirs = new List<string>();
        AddExisting(dirs, SteamRoot(), "steamapps\\shadercache", "appcache\\shadercache");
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

    static void AddExisting(List<string> dirs, string root, params string[] subs)
    {
        foreach (var sub in subs)
        {
            var path = Path.Combine(root, sub);
            if (Directory.Exists(path)) dirs.Add(path);
        }
    }

    static IEnumerable<string> ChromiumRoots(string local)
    {
        yield return Path.Combine(local, @"Microsoft\Edge\User Data");
        yield return Path.Combine(local, @"Google\Chrome\User Data");
        yield return Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data");
    }

    static List<string> ChromiumProfiles(string root)
    {
        var profiles = new List<string>();
        try
        {
            if (!Directory.Exists(root)) return profiles;
            foreach (var dir in Directory.GetDirectories(root))
            {
                var name = Path.GetFileName(dir);
                if (name.Equals("Default", StringComparison.OrdinalIgnoreCase) ||
                    name.StartsWith("Profile ", StringComparison.OrdinalIgnoreCase))
                    profiles.Add(dir);
            }
        }
        catch { }
        return profiles;
    }

    static List<string> FirefoxProfiles(string local)
    {
        var profiles = new List<string>();
        try
        {
            var root = Path.Combine(local, @"Mozilla\Firefox\Profiles");
            if (Directory.Exists(root)) profiles.AddRange(Directory.GetDirectories(root));
        }
        catch { }
        return profiles;
    }

    internal static List<string> BrowserCaches(string local)
    {
        var dirs = new List<string>();
        foreach (var root in ChromiumRoots(local))
            foreach (var profile in ChromiumProfiles(root))
                AddExisting(dirs, profile, "Cache", "Code Cache", "GPUCache");

        foreach (var profile in FirefoxProfiles(local))
            AddExisting(dirs, profile, "cache2", "startupCache");
        return dirs;
    }

    static List<(string Id, string Name, string Description, List<string> Dirs)> DeepBrowserGroups(string local)
    {
        var groups = new List<(string, string, string, List<string>)>();
        var browsers = new (string Id, string Name, string UserData)[]
        {
            ("edge", "Microsoft Edge", Path.Combine(local, @"Microsoft\Edge\User Data")),
            ("chrome", "Google Chrome", Path.Combine(local, @"Google\Chrome\User Data")),
            ("brave", "Brave", Path.Combine(local, @"BraveSoftware\Brave-Browser\User Data"))
        };

        foreach (var (id, name, root) in browsers)
        {
            var dirs = new List<string>();
            AddExisting(dirs, root, "ShaderCache", "GrShaderCache", "GraphiteDawnCache");
            foreach (var profile in ChromiumProfiles(root))
                AddExisting(dirs, profile,
                    "Media Cache", @"Service Worker\CacheStorage",
                    "ShaderCache", "GrShaderCache", "DawnCache",
                    "DawnGraphiteCache", "DawnWebGPUCache");
            groups.Add(($"browserdeep:{id}", name,
                "Media, service worker, GPU and shader caches. Logins, bookmarks and history stay.", dirs));
        }

        var firefox = new List<string>();
        foreach (var profile in FirefoxProfiles(local))
            AddExisting(firefox, profile, "shader-cache", "thumbnails");
        groups.Add(("browserdeep:firefox", "Mozilla Firefox",
            "Shader and thumbnail caches. Logins, bookmarks and history stay.", firefox));

        return groups;
    }

    static List<(string Id, string Name, string Description, List<string> Dirs)> GpuVendorGroups(string local, string roaming)
    {
        var groups = new List<(string, string, string, List<string>)>();

        var dx = new List<string>();
        AddExisting(dx, local, "D3DSCache");
        groups.Add(("gpu:d3d", "DirectX shader cache",
            "DirectX shader cache (D3DSCache). Games rebuild it on first launch.", dx));

        var nvidia = new List<string>();
        AddExisting(nvidia, Path.Combine(local, "NVIDIA"), "DXCache", "GLCache", "OptixCache", "ComputeCache", "NV_Cache");
        AddExisting(nvidia, Path.Combine(roaming, "NVIDIA"), "ComputeCache");
        AddExisting(nvidia, Path.Combine(local, "NVIDIA Corporation"), "NV_Cache");
        groups.Add(("gpu:nvidia", "NVIDIA shader caches",
            "NVIDIA DirectX, OpenGL, OptiX, compute and NV shader caches. Rebuilt as games run.", nvidia));

        var amd = new List<string>();
        AddExisting(amd, Path.Combine(local, "AMD"), "DxCache", "DxcCache", "GLCache", "VkCache");
        AddExisting(amd, Path.Combine(roaming, "AMD"), "DxCache", "DxcCache", "GLCache", "VkCache", "ComputeCache");
        groups.Add(("gpu:amd", "AMD shader caches",
            "AMD DirectX, OpenGL, Vulkan and compute shader caches. Rebuilt as games run.", amd));

        var intel = new List<string>();
        AddExisting(intel, Path.Combine(local, "Intel"), "ShaderCache");
        AddExisting(intel, Path.Combine(roaming, "Intel"), "ShaderCache");
        groups.Add(("gpu:intel", "Intel shader cache",
            "Intel shader cache. Rebuilt as games and apps run.", intel));

        return groups;
    }

    static List<(string Id, string Name, string Description, List<string> Dirs)> AppDeepGroups(string local, string roaming, string userProfile)
    {
        var groups = new List<(string, string, string, List<string>)>();

        var code = new List<string>();
        AddExisting(code, Path.Combine(roaming, "Code"),
            "Cache", "CachedData", "Code Cache", "GPUCache",
            "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache",
            "Crashpad", "logs", "CachedExtensionVSIXs", @"Service Worker\CacheStorage");
        groups.Add(("appdeep:vscode", "Visual Studio Code",
            "Cache, code cache, GPU cache, crash reports and logs. Settings and extensions stay.", code));

        var slack = new List<string>();
        AddExisting(slack, Path.Combine(roaming, "Slack"),
            "Cache", "Code Cache", "GPUCache", "Crashpad", "logs", @"Service Worker\CacheStorage");
        groups.Add(("appdeep:slack", "Slack",
            "Cache, code cache, GPU cache, crash reports and logs. Sign-in stays.", slack));

        var teams = new List<string>();
        AddExisting(teams, Path.Combine(roaming, @"Microsoft\Teams"),
            "Cache", "Code Cache", "GPUCache", "Crashpad", "logs", @"Service Worker\CacheStorage");
        groups.Add(("appdeep:teams", "Microsoft Teams",
            "Cache, code cache, GPU cache, crash reports and logs. Sign-in stays.", teams));

        var discord = new List<string>();
        AddExisting(discord, Path.Combine(local, "Discord"), "logs", "Crashpad");
        AddExisting(discord, Path.Combine(roaming, "discord"), "logs", "Crashpad");
        groups.Add(("appdeep:discord", "Discord",
            "Logs and crash reports only. Settings and sign-in stay.", discord));

        var steam = new List<string>();
        AddExisting(steam, SteamRoot(), "logs", "dumps", @"appcache\httpcache",
            @"htmlcache\Default\Cache", @"htmlcache\Default\Code Cache", @"htmlcache\Default\GPUCache");
        AddExisting(steam, Path.Combine(local, "Steam"),
            @"htmlcache\Default\Cache", @"htmlcache\Default\Code Cache", @"htmlcache\Default\GPUCache", "logs");
        groups.Add(("appdeep:steam", "Steam",
            "Client logs, crash dumps, HTTP and web cache. Games and settings stay.", steam));

        var onedrive = new List<string>();
        AddExisting(onedrive, Path.Combine(local, @"Microsoft\OneDrive"), "logs");
        groups.Add(("appdeep:onedrive", "OneDrive",
            "Sync logs only. Files and settings stay.", onedrive));

        var office = new List<string>();
        AddExisting(office, Path.Combine(local, @"Microsoft\Office\16.0"), "OfficeFileCache");
        groups.Add(("appdeep:office", "Microsoft Office",
            "Office document cache only. Documents and settings stay.", office));

        var webview = new List<string>();
        AddExisting(webview, Path.Combine(local, @"Microsoft\EdgeWebView\Default"),
            "Cache", "Code Cache", "GPUCache", @"Service Worker\CacheStorage");
        groups.Add(("appdeep:webview2", "Microsoft Edge WebView2",
            "WebView2 runtime caches. App data and sign-ins stay.", webview));

        var ollama = new List<string>();
        AddExisting(ollama, Path.Combine(local, "Ollama"), "updates_v2");
        groups.Add(("appdeep:ollama", "Ollama updates",
            "Downloaded Ollama update packages. Ollama downloads them again when needed.", ollama));

        var home = new List<string>();
        AddExisting(home, userProfile, ".cache");
        AddExisting(home, userProfile, @".nuget\packages");
        AddExisting(home, userProfile, @".gradle\caches");
        AddExisting(home, userProfile, @".m2\repository");
        groups.Add(("appdeep:home", "Home folder caches",
            "Tool and package caches in your user folder. Downloaded again when a project or tool needs them.", home));

        return groups;
    }

    static List<(string Id, string Name, string Description, List<string> Dirs)> DevDeepGroups(string local)
    {
        var groups = new List<(string, string, string, List<string>)>();

        var pip = new List<string>();
        AddExisting(pip, Path.Combine(local, "pip"), "Cache");
        groups.Add(("devdeep:pip", "pip cache",
            "Downloaded Python packages. pip downloads them again when a project needs them.", pip));

        var nuget = new List<string>();
        AddExisting(nuget, Path.Combine(local, "NuGet"), "v3-cache", "plugins-cache");
        groups.Add(("devdeep:nuget", "NuGet cache",
            "Downloaded NuGet packages and plugins. Restored on the next build.", nuget));

        var yarn = new List<string>();
        AddExisting(yarn, Path.Combine(local, "Yarn"), "Cache");
        groups.Add(("devdeep:yarn", "Yarn cache",
            "Downloaded Yarn packages. Yarn downloads them again when needed.", yarn));

        var go = new List<string>();
        AddExisting(go, local, "go-build");
        groups.Add(("devdeep:go", "Go build cache",
            "Compiled Go build artifacts. Go rebuilds them on the next build.", go));

        return groups;
    }

    static List<(string Id, string Name, string Description, List<string> Dirs)> SystemLogGroups()
    {
        var groups = new List<(string, string, string, List<string>)>();

        var service = new List<string>();
        AddIfExists(service, @"C:\Windows\System32\LogFiles");
        groups.Add(("winlogs:service", "Service & WMI logs",
            "Service and WMI log files in LogFiles. Event Viewer history stays.", service));

        var update = new List<string>();
        AddIfExists(update, @"C:\Windows\SoftwareDistribution\DataStore\Logs");
        groups.Add(("winlogs:update", "Windows Update logs",
            "Windows Update database logs. Update history stays.", update));

        var setup = new List<string>();
        AddIfExists(setup, @"C:\Windows\Panther");
        groups.Add(("winlogs:setup", "Setup & upgrade logs",
            "Windows setup and upgrade logs in Panther.", setup));

        return groups;
    }

    static void AddIfExists(List<string> dirs, string path)
    {
        if (Directory.Exists(path)) dirs.Add(path);
    }

    static List<string> DeliveryOptimizationDirs()
    {
        var dirs = new List<string>();
        foreach (var p in new[]
                 {
                     @"C:\Windows\SoftwareDistribution\DeliveryOptimization",
                     @"C:\Windows\ServiceProfiles\NetworkService\AppData\Local\Microsoft\Windows\DeliveryOptimization\Cache"
                 })
        {
            if (Directory.Exists(p)) dirs.Add(p);
        }
        return dirs;
    }

    public static long Measure(CleanupTarget target)
    {
        if (target.HasChildren)
        {
            long childTotal = 0;
            foreach (var child in target.Children) childTotal += Measure(child);
            return childTotal;
        }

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

    internal static long PatternSize(string dir, string pattern)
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
        if (target.HasChildren)
        {
            long childFreed = 0;
            foreach (var child in target.Children) childFreed += Clean(child);
            return childFreed;
        }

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
                        var attrs = File.GetAttributes(entry);
                        if ((attrs & FileAttributes.ReparsePoint) != 0) continue;
                        if ((attrs & FileAttributes.Directory) != 0) Directory.Delete(entry, true);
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
            var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (full.Length <= 3) return true; // drive root

            foreach (var folder in new[]
                     {
                         Environment.SpecialFolder.UserProfile,
                         Environment.SpecialFolder.LocalApplicationData,
                         Environment.SpecialFolder.ApplicationData,
                         Environment.SpecialFolder.CommonApplicationData,
                         Environment.SpecialFolder.Windows,
                         Environment.SpecialFolder.ProgramFiles,
                         Environment.SpecialFolder.ProgramFilesX86,
                         Environment.SpecialFolder.System
                     })
            {
                var root = Environment.GetFolderPath(folder);
                if (string.IsNullOrWhiteSpace(root)) continue;
                root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                if (full.Equals(root, StringComparison.OrdinalIgnoreCase)) return true;
            }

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
