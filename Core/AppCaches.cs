using System.IO;

namespace Vitals.Core;

public sealed class AppCache
{
    public string Name { get; init; } = "";
    public string Root { get; init; } = "";
    public List<string> Dirs { get; init; } = new();
    public long Size { get; set; }
}

/// <summary>
/// Finds disposable cache and log folders inside AppData for apps that are
/// still installed. Apps with a dedicated Cleanup category are skipped so the
/// same files are never counted twice, and only cache/log subfolders are ever
/// targeted - settings, sign-ins and personal data are left alone.
/// </summary>
public static class AppCaches
{
    const long MinSize = 1024 * 1024;

    // Shared caches that AppLeftovers protects because they do not identify a
    // single app. They are still safe to rebuild and can be large.
    static readonly HashSet<string> SharedCaches = new(StringComparer.OrdinalIgnoreCase)
    {
        "electron", "electron-builder"
    };

    public static List<AppCache> Find(IEnumerable<string> excludeRoots)
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var excluded = new HashSet<string>(excludeRoots ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

        var found = new List<AppCache>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                if (!seen.Add(dir)) continue;
                if (excluded.Contains(dir)) continue;
                if (AppLeftovers.ShouldSkip(name, dir, SharedCaches)) continue;

                var caches = AppLeftovers.FindDisposableDirs(dir);
                if (caches.Count == 0) continue;

                long size = 0;
                foreach (var cache in caches) size += Cleaner.DirSize(cache);
                if (size < MinSize) continue;

                found.Add(new AppCache
                {
                    Name = FriendlyName(name),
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

    static string FriendlyName(string name) => name switch
    {
        "com.epicgames.eglv2" => "Epic Games Launcher",
        "ai.opencode.desktop" => "OpenCode Desktop",
        "ollama app.exe" => "Ollama",
        "electron" => "Electron apps",
        "electron-builder" => "Electron Builder",
        "Riot Client" => "Riot Client",
        "VALORANT" => "VALORANT",
        "uv" => "uv (Python)",
        _ => AppLeftovers.CleanupName(name)
    };
}
