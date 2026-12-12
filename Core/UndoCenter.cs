using Microsoft.Win32;

namespace Vitals.Core;

public sealed class UndoEntry
{
    public string Kind { get; set; } // Startup / Service
    public string Title { get; set; }
    public string Detail { get; set; }
    public string Name { get; set; }
    public string Hive { get; set; }
    public string KeyPath { get; set; }
    public string ValueName { get; set; }
    public string FilePath { get; set; }
    public string ServiceKey { get; set; }
    public uint OriginalStart { get; set; }
    public bool WasRunning { get; set; }

    public string Glyph => Kind == "Service" ? "\uE9F5" : "\uE768";
    public string KindText => Kind;
    public string ActionText => Kind == "Service" ? "Restore" : "Re-enable";
}

/// <summary>
/// Centralized, verified undo for the two system changes Vitals makes:
/// disabled startup entries and service startup configuration. Restores are
/// checked against live system state before the ledger entry is removed.
/// </summary>
public static class UndoCenter
{
    public static int Count
    {
        get
        {
            try { return StateStore.State.DisabledStartup.Count + StateStore.State.ServiceChanges.Count; }
            catch { return 0; }
        }
    }

    public static List<UndoEntry> Build()
    {
        var list = new List<UndoEntry>();

        try
        {
            foreach (var item in StateStore.State.DisabledStartup)
            {
                list.Add(new UndoEntry
                {
                    Kind = "Startup",
                    Title = item.Name,
                    Detail = item.Kind == "folder"
                        ? $"Startup folder · {item.FilePath}"
                        : $"{item.Source} · {item.Command}",
                    Name = item.Name,
                    Hive = item.Hive,
                    KeyPath = item.KeyPath,
                    ValueName = item.ValueName,
                    FilePath = item.FilePath
                });
            }
        }
        catch { }

        try
        {
            foreach (var change in StateStore.State.ServiceChanges)
            {
                list.Add(new UndoEntry
                {
                    Kind = "Service",
                    Title = change.Display,
                    Detail = $"{change.Key} · restore to {StartName(change.OriginalStart)}" +
                             (change.WasRunning ? " and start it" : ""),
                    ServiceKey = change.Key,
                    OriginalStart = change.OriginalStart,
                    WasRunning = change.WasRunning
                });
            }
        }
        catch { }

        return list
            .OrderBy(e => e.Kind == "Service" ? 1 : 0)
            .ThenBy(e => e.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool Restore(UndoEntry entry, out string message)
    {
        message = null;
        if (entry == null) return false;

        if (entry.Kind == "Service")
            return RestoreService(entry, out message);

        return RestoreStartup(entry, out message);
    }

    static bool RestoreStartup(UndoEntry entry, out string message)
    {
        message = null;

        try
        {
            var item = StartupManager.GetItems().FirstOrDefault(i =>
                !i.Enabled &&
                string.Equals(i.Name, entry.Name, StringComparison.OrdinalIgnoreCase) &&
                (string.IsNullOrWhiteSpace(entry.ValueName) ||
                 string.Equals(i.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase)));

            if (item == null)
            {
                // Already restored outside Vitals: clear the stale ledger entry.
                if (IsStartupPresent(entry))
                {
                    RemoveStartupState(entry);
                    message = "Already enabled";
                    return true;
                }

                message = "The startup entry could not be found.";
                return false;
            }

            if (!StartupManager.SetEnabled(item, true))
            {
                message = "Windows did not allow the startup entry to be restored.";
                return false;
            }

            if (!StartupManager.GetItems().Any(i => i.Enabled &&
                    (string.Equals(i.Id, item.Id, StringComparison.OrdinalIgnoreCase) ||
                     IsSameStartup(i, entry))))
            {
                message = "The startup entry was written but could not be verified.";
                return false;
            }

            HistoryStore.Record("startup", $"Restored startup app: {entry.Title}",
                entry.Detail, "Undo Center");
            message = "Startup app restored";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    static bool RestoreService(UndoEntry entry, out string message)
    {
        message = null;

        try
        {
            // If the service is missing entirely, the ledger entry is no longer
            // useful. Report it instead of silently pretending success.
            if (string.IsNullOrWhiteSpace(entry.ServiceKey))
            {
                message = "The service name is missing.";
                return false;
            }

            if (ReadStart(entry.ServiceKey) == null)
            {
                RemoveServiceState(entry.ServiceKey);
                message = "This service is no longer installed.";
                return false;
            }

            if (!ServiceScanner.SetStartType(entry.ServiceKey, entry.OriginalStart))
            {
                message = "Windows did not allow the service setting to change. Try running Vitals as administrator.";
                return false;
            }

            if (entry.WasRunning)
                ServiceScanner.Start(entry.ServiceKey);

            if (ReadStart(entry.ServiceKey) != entry.OriginalStart)
            {
                message = "The service setting could not be verified.";
                return false;
            }

            RemoveServiceState(entry.ServiceKey);
            HistoryStore.Record("service", $"Restored service: {entry.Title}",
                entry.Detail, "Undo Center");
            message = "Service settings restored";
            return true;
        }
        catch (Exception ex)
        {
            message = ex.Message;
            return false;
        }
    }

    public static (int restored, int failed) RestoreAll()
    {
        int restored = 0, failed = 0;
        foreach (var entry in Build())
        {
            if (Restore(entry, out _)) restored++;
            else failed++;
        }
        return (restored, failed);
    }

    static bool IsStartupPresent(UndoEntry entry)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(entry.FilePath) && System.IO.File.Exists(entry.FilePath))
                return true;

            if (string.IsNullOrWhiteSpace(entry.Hive) || string.IsNullOrWhiteSpace(entry.KeyPath) ||
                string.IsNullOrWhiteSpace(entry.ValueName))
                return false;

            var root = entry.Hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
            using var key = root.OpenSubKey(entry.KeyPath);
            return key?.GetValue(entry.ValueName) != null;
        }
        catch { return false; }
    }

    static bool IsSameStartup(StartupItem item, UndoEntry entry)
    {
        if (!string.IsNullOrWhiteSpace(entry.ValueName))
            return string.Equals(item.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(item.Hive, entry.Hive, StringComparison.OrdinalIgnoreCase) &&
                   string.Equals(item.KeyPath, entry.KeyPath, StringComparison.OrdinalIgnoreCase);

        return string.Equals(item.FilePath, entry.FilePath, StringComparison.OrdinalIgnoreCase);
    }

    static void RemoveStartupState(UndoEntry entry)
    {
        StateStore.State.DisabledStartup.RemoveAll(d =>
            string.Equals(d.Name, entry.Name, StringComparison.OrdinalIgnoreCase) &&
            (string.IsNullOrWhiteSpace(entry.ValueName) ||
             string.Equals(d.ValueName, entry.ValueName, StringComparison.OrdinalIgnoreCase)));
        StateStore.Save();
    }

    static void RemoveServiceState(string key)
    {
        StateStore.State.ServiceChanges.RemoveAll(c =>
            string.Equals(c.Key, key, StringComparison.OrdinalIgnoreCase));
        StateStore.Save();
    }

    static uint? ReadStart(string key)
    {
        try
        {
            using var sub = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + key);
            return sub?.GetValue("Start") as int? is int value ? (uint)value : null;
        }
        catch { return null; }
    }

    static string StartName(uint value) => value switch
    {
        Scm.START_AUTO => "Automatic",
        Scm.START_MANUAL => "Manual",
        Scm.START_DISABLED => "Disabled",
        _ => "Unknown"
    };
}
