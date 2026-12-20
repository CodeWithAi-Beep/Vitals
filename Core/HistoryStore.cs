using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Vitals.Core;

/// <summary>
/// One entry in the local change timeline. Events are deliberately plain text:
/// they are human-readable, local-only and safe to include in a support report.
/// </summary>
public sealed class HistoryEvent
{
    public DateTime At { get; set; }
    public string Kind { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public string Source { get; set; }

    [JsonIgnore]
    public string WhenText => Relative(At);

    [JsonIgnore]
    public string Glyph => Kind switch
    {
        "startup" => "\uE768",
        "service" => "\uE9F5",
        "task" => "\uE823",
        "crash" => "\uE7BA",
        "boot" => "\uE945",
        "update" => "\uE895",
        "cleanup" => "\uE74D",
        "game" => "\uE7FC",
        "app" => "\uE71D",
        "power" => "\uE945",
        "scan" => "\uEA18",
        "install" => "\uE896",
        "intrusion" => "\uE72E",
        "note" => "\uE946",
        _ => "\uE946"
    };

    [JsonIgnore]
    public string KindText => Kind switch
    {
        "startup" => "Startup",
        "service" => "Service",
        "task" => "Task",
        "crash" => "Reliability",
        "boot" => "Boot",
        "update" => "Update",
        "cleanup" => "Cleanup",
        "game" => "Gaming",
        "app" => "App",
        "power" => "Power",
        "scan" => "Scan",
        "install" => "Install",
        "intrusion" => "Intrusion",
        "note" => "Note",
        _ => "Change"
    };

    public static string Relative(DateTime at)
    {
        var span = DateTime.Now - at;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 7) return $"{(int)span.TotalDays}d ago";
        return at.ToString("d MMM");
    }
}

public sealed class SnapshotEntry
{
    public string Key { get; set; }
    public string Label { get; set; }
    public string Value { get; set; }
}

public sealed class HistorySnapshot
{
    public DateTime At { get; set; }
    public List<SnapshotEntry> Startup { get; set; } = new();
    public List<SnapshotEntry> Services { get; set; } = new();
    public List<SnapshotEntry> Tasks { get; set; } = new();
}

public sealed class HistoryFile
{
    public List<HistoryEvent> Events { get; set; } = new();
    public HistorySnapshot LastSnapshot { get; set; }
}

/// <summary>
/// Keeps a compact, local record of what changed on the PC. Snapshots are
/// compared on launch and when the History page is opened; the state file used
/// by the rest of Vitals is never rewritten from here.
/// </summary>
public static class HistoryStore
{
    const int EventCap = 600;
    const int MaxDiffEvents = 28;

    static readonly object Gate = new();
    static HistoryFile _file;
    static DateTime _lastCapture = DateTime.MinValue;

    public static string FilePath => Path.Combine(StateStore.Root, "history.json");

    public static HistoryFile File
    {
        get
        {
            lock (Gate) return LoadLocked();
        }
    }

    public static IReadOnlyList<HistoryEvent> Recent(int days = 30)
    {
        var cutoff = DateTime.Now.AddDays(-Math.Max(1, days));
        lock (Gate)
        {
            return LoadLocked().Events
                .Where(e => e.At >= cutoff)
                .OrderByDescending(e => e.At)
                .ToList();
        }
    }

    public static int CountSince(DateTime at)
    {
        lock (Gate)
            return LoadLocked().Events.Count(e => e.At >= at);
    }

    public static void Record(string kind, string title, string detail = null, string source = "Vitals")
    {
        if (string.IsNullOrWhiteSpace(title)) return;

        lock (Gate)
        {
            var file = LoadLocked();
            if (file.Events.Any(e =>
                    string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(e.Title, title, StringComparison.OrdinalIgnoreCase) &&
                    (DateTime.Now - e.At).TotalMinutes < 2))
                return;

            file.Events.Add(new HistoryEvent
            {
                At = DateTime.Now,
                Kind = kind,
                Title = title,
                Detail = detail,
                Source = source
            });

            TrimLocked(file);
            SaveLocked();
        }
    }

    public static Task CaptureSnapshotAsync() => Task.Run(() => CaptureSnapshot(true));

    /// <summary>
    /// Reads the current startup/services/tasks and records meaningful changes
    /// against the previous snapshot. Safe to call repeatedly: the default
    /// interval keeps it from becoming an I/O loop.
    /// </summary>
    public static void CaptureSnapshot(bool force = false)
    {
        lock (Gate)
        {
            if (!force && DateTime.Now - _lastCapture < TimeSpan.FromMinutes(10)) return;

            HistorySnapshot current;
            try
            {
                current = ReadSnapshot();
            }
            catch
            {
                return;
            }

            var file = LoadLocked();
            var old = file.LastSnapshot;
            file.LastSnapshot = current;
            _lastCapture = DateTime.Now;

            if (old == null)
            {
                if (file.Events.Count == 0)
                {
                    AddEventLocked(file, "note", "Vitals starts watching this PC",
                        "New startup apps, services, scheduled tasks and crashes will appear here as they are discovered.",
                        "History");
                }

                TrimLocked(file);
                SaveLocked();
                return;
            }

            try
            {
                DiffStartup(file, old.Startup, current.Startup);
                DiffServices(file, old.Services, current.Services);
                DiffTasks(file, old.Tasks, current.Tasks);
            }
            catch { }

            TrimLocked(file);
            SaveLocked();
        }
    }

    static HistorySnapshot ReadSnapshot()
    {
        var snapshot = new HistorySnapshot { At = DateTime.Now };

        var startup = StartupManager.GetItems();
        foreach (var item in startup.Where(i => i.Enabled))
        {
            snapshot.Startup.Add(new SnapshotEntry
            {
                Key = item.Id,
                Label = string.IsNullOrWhiteSpace(item.Name) ? item.Command : item.Name,
                Value = item.CommandText
            });
        }

        var services = ServiceScanner.Scan();
        foreach (var item in services)
        {
            snapshot.Services.Add(new SnapshotEntry
            {
                Key = item.Key,
                Label = item.Display,
                Value = item.StartType.ToString()
            });
        }

        foreach (var task in ReadTasks())
            snapshot.Tasks.Add(task);

        return snapshot;
    }

    static IEnumerable<SnapshotEntry> ReadTasks()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
        if (!Directory.Exists(root)) yield break;

        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(root, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true,
                IgnoreInaccessible = true,
                ReturnSpecialDirectories = false
            });
        }
        catch { yield break; }

        foreach (var file in files)
        {
            string key;
            try { key = Path.GetRelativePath(root, file); }
            catch { continue; }

            // Windows updates add many maintenance tasks. Keep the timeline
            // focused on tasks people actually notice.
            if (key.StartsWith(@"Microsoft\Windows\", StringComparison.OrdinalIgnoreCase)) continue;

            yield return new SnapshotEntry
            {
                Key = key,
                Label = Path.GetFileNameWithoutExtension(file),
                Value = ""
            };
        }
    }

    static void DiffStartup(HistoryFile file, List<SnapshotEntry> oldList, List<SnapshotEntry> newList)
    {
        var oldMap = (oldList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        var newMap = (newList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        int count = 0;

        foreach (var item in newMap.Values)
        {
            if (oldMap.ContainsKey(item.Key)) continue;
            if (count++ >= MaxDiffEvents) { AddOverflow(file, "startup", newMap.Count - oldMap.Count); break; }
            if (HasRecentMentionLocked(file, "startup", item.Label)) continue;

            AddEventLocked(file, "startup", $"New startup app: {item.Label}",
                Trim(item.Value, 240), "Startup");
        }

        foreach (var item in oldMap.Values)
        {
            if (newMap.ContainsKey(item.Key)) continue;
            if (count++ >= MaxDiffEvents) { AddOverflow(file, "startup", oldMap.Count - newMap.Count); break; }
            if (HasRecentMentionLocked(file, "startup", item.Label)) continue;

            bool ours = IsDisabledByVitals(item.Key);
            AddEventLocked(file, "startup",
                $"{(ours ? "Startup app disabled by Vitals" : "Startup app removed")}: {item.Label}",
                Trim(item.Value, 240), "Startup");
        }

        foreach (var item in newMap.Values)
        {
            if (!oldMap.TryGetValue(item.Key, out var before)) continue;
            if (string.Equals(before.Value, item.Value, StringComparison.OrdinalIgnoreCase)) continue;
            if (HasRecentMentionLocked(file, "startup", item.Label)) continue;

            AddEventLocked(file, "startup", $"Startup command changed: {item.Label}",
                Trim(item.Value, 240), "Startup");
        }
    }

    static void DiffServices(HistoryFile file, List<SnapshotEntry> oldList, List<SnapshotEntry> newList)
    {
        var oldMap = (oldList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        var newMap = (newList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        int count = 0;

        foreach (var item in newMap.Values)
        {
            if (oldMap.ContainsKey(item.Key)) continue;
            if (count++ >= MaxDiffEvents) { AddOverflow(file, "service", newMap.Count - oldMap.Count); break; }
            if (HasRecentMentionLocked(file, "service", item.Label)) continue;

            AddEventLocked(file, "service", $"New background service: {item.Label}",
                $"{item.Key} · starts {StartName(item.Value)}", "Services");
        }

        foreach (var item in oldMap.Values)
        {
            if (newMap.ContainsKey(item.Key)) continue;
            if (count++ >= MaxDiffEvents) { AddOverflow(file, "service", oldMap.Count - newMap.Count); break; }
            if (HasRecentMentionLocked(file, "service", item.Label)) continue;

            AddEventLocked(file, "service", $"Service no longer installed: {item.Label}",
                item.Key, "Services");
        }

        foreach (var item in newMap.Values)
        {
            if (!oldMap.TryGetValue(item.Key, out var before)) continue;
            if (string.Equals(before.Value, item.Value, StringComparison.OrdinalIgnoreCase)) continue;
            if (HasRecentMentionLocked(file, "service", item.Label)) continue;

            bool ours = StateStore.State.ServiceChanges.Any(c =>
                string.Equals(c.Key, item.Key, StringComparison.OrdinalIgnoreCase));
            AddEventLocked(file, "service",
                $"{(ours ? "Vitals changed service" : "Service start changed")}: {item.Label}",
                $"{StartName(before.Value)} → {StartName(item.Value)}", "Services");
        }
    }

    static void DiffTasks(HistoryFile file, List<SnapshotEntry> oldList, List<SnapshotEntry> newList)
    {
        var oldMap = (oldList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        var newMap = (newList ?? new()).GroupBy(e => e.Key).ToDictionary(g => g.Key, g => g.First());
        int count = 0;

        foreach (var item in newMap.Values)
        {
            if (oldMap.ContainsKey(item.Key)) continue;
            if (count++ >= 12) break;
            AddEventLocked(file, "task", $"New scheduled task: {item.Label}",
                "A scheduled task was added to Windows.", "Task Scheduler");
        }

        foreach (var item in oldMap.Values)
        {
            if (newMap.ContainsKey(item.Key)) continue;
            if (count++ >= 18) break;
            AddEventLocked(file, "task", $"Scheduled task removed: {item.Label}",
                "A scheduled task was removed from Windows.", "Task Scheduler");
        }
    }

    static void AddOverflow(HistoryFile file, string kind, int count)
    {
        if (count <= 0) return;
        AddEventLocked(file, kind, $"{count} more {(kind == "startup" ? "startup changes" : "service changes")}",
            "Open the full list to review them.", "History");
    }

    static bool IsDisabledByVitals(string key)
    {
        try
        {
            if (key.StartsWith("folder|", StringComparison.OrdinalIgnoreCase))
            {
                var path = key.Substring("folder|".Length);
                return StateStore.State.DisabledStartup.Any(d =>
                    d.Kind == "folder" && string.Equals(d.FilePath, path, StringComparison.OrdinalIgnoreCase));
            }

            if (key.StartsWith("reg|", StringComparison.OrdinalIgnoreCase))
            {
                var parts = key.Split('|');
                if (parts.Length >= 4)
                {
                    var hive = parts[1];
                    var path = parts[2];
                    var value = parts[3];
                    return StateStore.State.DisabledStartup.Any(d =>
                        d.Kind == "registry" &&
                        string.Equals(d.Hive, hive, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(d.KeyPath, path, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(d.ValueName, value, StringComparison.OrdinalIgnoreCase));
                }
            }
        }
        catch { }
        return false;
    }

    static bool HasRecentMentionLocked(HistoryFile file, string kind, string fragment)
    {
        if (string.IsNullOrWhiteSpace(fragment)) return false;
        var cutoff = DateTime.Now.AddMinutes(-15);
        return file.Events.Any(e => e.At >= cutoff &&
            string.Equals(e.Kind, kind, StringComparison.OrdinalIgnoreCase) &&
            ((e.Title?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0 ||
             (e.Detail?.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) ?? -1) >= 0));
    }

    static void AddEventLocked(HistoryFile file, string kind, string title, string detail, string source)
    {
        file.Events.Add(new HistoryEvent
        {
            At = DateTime.Now,
            Kind = kind,
            Title = title,
            Detail = detail,
            Source = source
        });
    }

    static void TrimLocked(HistoryFile file)
    {
        if (file.Events.Count <= EventCap) return;
        file.Events = file.Events
            .OrderByDescending(e => e.At)
            .Take(EventCap)
            .OrderBy(e => e.At)
            .ToList();
    }

    static string StartName(string value) => value switch
    {
        "2" => "Automatically",
        "3" => "Manually",
        "4" => "Disabled",
        _ => "Unknown"
    };

    static string Trim(string value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return value;
        return value.Length <= max ? value : value.Substring(0, max - 1) + "…";
    }

    static HistoryFile LoadLocked()
    {
        if (_file != null) return _file;

        try
        {
            if (System.IO.File.Exists(FilePath))
            {
                var loaded = JsonSerializer.Deserialize<HistoryFile>(System.IO.File.ReadAllText(FilePath));
                if (loaded != null)
                {
                    loaded.Events ??= new List<HistoryEvent>();
                    _file = loaded;
                    return _file;
                }
            }
        }
        catch { }

        _file = new HistoryFile();
        return _file;
    }

    static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(StateStore.Root);
            var json = JsonSerializer.Serialize(_file, new JsonSerializerOptions { WriteIndented = true });
            var temp = FilePath + ".tmp";
            System.IO.File.WriteAllText(temp, json);
            System.IO.File.Move(temp, FilePath, true);
        }
        catch { }
    }
}
