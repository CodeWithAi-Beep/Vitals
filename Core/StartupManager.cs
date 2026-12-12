using System.IO;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class StartupItem : ObservableObject
{
    public string Id { get; set; }
    public string Name { get; set; }
    public string Command { get; set; }
    public string Source { get; set; }
    public string Kind { get; set; }
    public string Hive { get; set; }
    public string KeyPath { get; set; }
    public string ValueName { get; set; }
    public string FilePath { get; set; }
    public string BackupPath { get; set; }

    bool _enabled;
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (Set(ref _enabled, value))
            {
                Raise(nameof(StateText));
                Raise(nameof(StateBrush));
            }
        }
    }

    public string StateText => Enabled ? "Enabled" : "Off";
    public string StateBrush => Enabled ? "#34D399" : "#8A94A7";
    public string CommandText => string.IsNullOrWhiteSpace(Command) ? FilePath : Command;
}

public static class StartupManager
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string RunKey32 = @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Run";

    public static List<StartupItem> GetItems()
    {
        var list = new List<StartupItem>();

        ReadRun(Registry.CurrentUser, "HKCU", RunKey, "Current user", list);
        ReadRun(Registry.LocalMachine, "HKLM", RunKey, "All users", list);
        ReadRun(Registry.LocalMachine, "HKLM", RunKey32, "All users (32-bit)", list);

        foreach (var folder in StartupFolders())
        {
            try
            {
                if (!Directory.Exists(folder.path)) continue;
                foreach (var file in Directory.GetFiles(folder.path))
                {
                    var fileName = Path.GetFileName(file);
                    if (fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;

                    list.Add(new StartupItem
                    {
                        Id = $"folder|{file}",
                        Name = Path.GetFileNameWithoutExtension(file),
                        Command = file,
                        Source = folder.label,
                        Kind = "folder",
                        FilePath = file,
                        Enabled = true
                    });
                }
            }
            catch { }
        }

        foreach (var saved in StateStore.State.DisabledStartup)
        {
            list.Add(new StartupItem
            {
                Id = $"{(saved.Kind == "folder" ? "folder" : "reg")}|{saved.Name}|{saved.Hive}|{saved.KeyPath}|{saved.ValueName}|{saved.FilePath}",
                Name = saved.Name,
                Command = saved.Command,
                Source = saved.Source,
                Kind = saved.Kind,
                Hive = saved.Hive,
                KeyPath = saved.KeyPath,
                ValueName = saved.ValueName,
                FilePath = saved.FilePath,
                BackupPath = saved.BackupPath,
                Enabled = false
            });
        }

        return list
            .GroupBy(i => i.Id)
            .Select(g => g.First())
            .OrderByDescending(i => i.Enabled)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    static void ReadRun(RegistryKey root, string hive, string path, string label, List<StartupItem> list)
    {
        try
        {
            using var key = root.OpenSubKey(path);
            if (key == null) return;

            foreach (var valueName in key.GetValueNames())
            {
                var command = key.GetValue(valueName)?.ToString();
                list.Add(new StartupItem
                {
                    Id = $"reg|{hive}|{path}|{valueName}",
                    Name = string.IsNullOrWhiteSpace(valueName) ? "(unnamed)" : valueName,
                    Command = command,
                    Source = label,
                    Kind = "registry",
                    Hive = hive,
                    KeyPath = path,
                    ValueName = valueName,
                    Enabled = true
                });
            }
        }
        catch { }
    }

    static IEnumerable<(string path, string label)> StartupFolders()
    {
        yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Start Menu\Programs\Startup"), "Startup folder");

        yield return (Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            @"Microsoft\Windows\Start Menu\Programs\Startup"), "All users startup");
    }

    public static bool SetEnabled(StartupItem item, bool enabled)
    {
        try
        {
            if (item.Kind == "folder")
                return SetFolder(item, enabled);

            return SetRegistry(item, enabled);
        }
        catch
        {
            return false;
        }
    }

    static bool SetRegistry(StartupItem item, bool enabled)
    {
        var root = item.Hive == "HKLM" ? Registry.LocalMachine : Registry.CurrentUser;
        using var key = enabled ? root.CreateSubKey(item.KeyPath) : root.OpenSubKey(item.KeyPath, true);
        if (key == null) return false;

        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(item.Command)) return false;
            key.SetValue(item.ValueName, item.Command, RegistryValueKind.String);

            var state = StateStore.State;
            state.DisabledStartup.RemoveAll(d =>
                d.Kind == "registry" &&
                d.Hive == item.Hive &&
                d.KeyPath == item.KeyPath &&
                d.ValueName == item.ValueName);
            StateStore.Save();
        }
        else
        {
            key.DeleteValue(item.ValueName, false);

            var state = StateStore.State;
            if (!state.DisabledStartup.Any(d =>
                    d.Kind == "registry" && d.Hive == item.Hive && d.KeyPath == item.KeyPath && d.ValueName == item.ValueName))
            {
                state.DisabledStartup.Add(new DisabledStartup
                {
                    Name = item.Name,
                    Command = item.Command,
                    Source = item.Source,
                    Kind = "registry",
                    Hive = item.Hive,
                    KeyPath = item.KeyPath,
                    ValueName = item.ValueName
                });
            }
            StateStore.Save();
        }

        item.Enabled = enabled;
        return true;
    }

    static bool SetFolder(StartupItem item, bool enabled)
    {
        if (enabled)
        {
            if (string.IsNullOrWhiteSpace(item.BackupPath) || !File.Exists(item.BackupPath)) return false;
            var targetDir = Path.GetDirectoryName(item.FilePath);
            if (string.IsNullOrWhiteSpace(targetDir)) return false;
            Directory.CreateDirectory(targetDir);
            File.Move(item.BackupPath, item.FilePath, true);

            var state = StateStore.State;
            state.DisabledStartup.RemoveAll(d => d.Kind == "folder" && d.FilePath == item.FilePath);
            StateStore.Save();
        }
        else
        {
            if (!File.Exists(item.FilePath)) return false;
            Directory.CreateDirectory(StateStore.DisabledStartupDir);

            var ext = Path.GetExtension(item.FilePath);
            var backup = Path.Combine(StateStore.DisabledStartupDir, $"{Guid.NewGuid():N}{ext}");
            File.Move(item.FilePath, backup);
            item.BackupPath = backup;

            var state = StateStore.State;
            if (!state.DisabledStartup.Any(d => d.Kind == "folder" && d.FilePath == item.FilePath))
            {
                state.DisabledStartup.Add(new DisabledStartup
                {
                    Name = item.Name,
                    Command = item.Command,
                    Source = item.Source,
                    Kind = "folder",
                    FilePath = item.FilePath,
                    BackupPath = backup
                });
            }
            StateStore.Save();
        }

        item.Enabled = enabled;
        return true;
    }
}
