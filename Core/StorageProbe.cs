using System.IO;
using Microsoft.Win32;

namespace Vitals.Core;

public sealed class DriveUsage
{
    public string Letter { get; init; }
    public string Label { get; init; }
    public string Format { get; init; }
    public long Total { get; init; }
    public long Used { get; init; }
    public long Free { get; init; }

    public double UsedPercent => Total > 0 ? Math.Clamp(100.0 * Used / Total, 0, 100) : 0;

    public string Title => string.IsNullOrWhiteSpace(Label) ? Letter : $"{Letter}  {Label}";
    public string SubText => string.IsNullOrWhiteSpace(Format)
        ? $"{UsedPercent:0}% used"
        : $"{Format} \u00B7 {UsedPercent:0}% used";
    public string UsedText => $"{Fmt.Bytes(Used)} used of {Fmt.Bytes(Total)}";
    public string FreeText => $"{Fmt.Bytes(Free)} free";
    public string LowText => StorageProbe.IsLow(this) ? "LOW SPACE" : "";
    public bool IsLow => StorageProbe.IsLow(this);
}

public sealed class StorageRoot
{
    public string Name { get; init; }
    public string Path { get; init; }
}

public sealed class FolderUsage : ObservableObject
{
    long _bytes;
    double _sharePercent;

    public string Name { get; init; }
    public string Path { get; init; }

    public long Bytes
    {
        get => _bytes;
        set
        {
            if (Set(ref _bytes, value)) Raise(nameof(SizeText));
        }
    }

    public double SharePercent
    {
        get => _sharePercent;
        set => Set(ref _sharePercent, value);
    }

    public string SizeText => Fmt.Bytes(Bytes);
}

/// <summary>
/// Read-only storage measurements for the Storage page. Everything is measured
/// locally; nothing is uploaded, and no files are changed or removed here.
/// </summary>
public static class StorageProbe
{
    // Matches the Pulse "system drive is almost full" rule.
    public static bool IsLow(DriveUsage drive)
        => drive.Total > 0 &&
           (drive.UsedPercent >= 92 || (drive.Free > 0 && drive.Free < 10L * 1024 * 1024 * 1024));

    public static List<DriveUsage> Drives()
    {
        var list = new List<DriveUsage>();

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                try
                {
                    if (!drive.IsReady || drive.DriveType != DriveType.Fixed) continue;

                    long total = drive.TotalSize;
                    long free = drive.AvailableFreeSpace;
                    if (total <= 0) continue;

                    list.Add(new DriveUsage
                    {
                        Letter = drive.Name.TrimEnd('\\'),
                        Label = CleanLabel(drive.VolumeLabel, drive.Name),
                        Format = drive.DriveFormat ?? "",
                        Total = total,
                        Free = Math.Clamp(free, 0, total),
                        Used = Math.Clamp(total - free, 0, total)
                    });
                }
                catch { }
            }
        }
        catch { }

        return list.OrderBy(d => d.Letter, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static string CleanLabel(string label, string name)
    {
        if (string.IsNullOrWhiteSpace(label)) return "";
        string trimmed = label.Trim();
        // Explorer calls an unnamed fixed volume "Local Disk" in the UI; the
        // volume label itself can simply be empty, so do not repeat it.
        return trimmed.Equals("Local Disk", StringComparison.OrdinalIgnoreCase) ? "" : trimmed;
    }

    public static List<StorageRoot> FolderRoots()
    {
        var roots = new List<StorageRoot>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string name, string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                string full = System.IO.Path.GetFullPath(path).TrimEnd('\\');
                if (full.Length == 0 || !Directory.Exists(full)) return;
                if (!seen.Add(full)) return;

                // Never list a folder that is already inside another measured
                // root, otherwise its bytes would be counted twice.
                foreach (var existing in roots)
                {
                    if (full.StartsWith(existing.Path + "\\", StringComparison.OrdinalIgnoreCase))
                        return;
                }

                roots.Add(new StorageRoot { Name = name, Path = full });
            }
            catch { }
        }

        Add("Downloads", DownloadsPath());
        Add("Desktop", Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Add("Documents", Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
        Add("Pictures", Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
        Add("Videos", Environment.GetFolderPath(Environment.SpecialFolder.MyVideos));
        Add("Music", Environment.GetFolderPath(Environment.SpecialFolder.MyMusic));
        Add("App data (Roaming)", Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        Add("App data (Local)", Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

        return roots;
    }

    static string DownloadsPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders");
            if (key?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") is string raw &&
                !string.IsNullOrWhiteSpace(raw))
            {
                string expanded = Environment.ExpandEnvironmentVariables(raw);
                if (Directory.Exists(expanded)) return expanded;
            }
        }
        catch { }

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return string.IsNullOrWhiteSpace(profile) ? null : System.IO.Path.Combine(profile, "Downloads");
    }

    /// <summary>
    /// Measures one folder tree, skipping reparse points so junctions cannot
    /// loop or double count. Inaccessible files and folders are ignored.
    /// </summary>
    public static long MeasureFolder(string path, CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(path)) return 0;

        long sum = 0;
        var stack = new Stack<string>();
        stack.Push(path);

        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        while (stack.Count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            string dir = stack.Pop();

            try
            {
                foreach (var entry in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", options))
                {
                    cancel.ThrowIfCancellationRequested();

                    if (entry is FileInfo file)
                    {
                        try { sum += file.Length; } catch { }
                    }
                    else if (entry is DirectoryInfo sub)
                    {
                        stack.Push(sub.FullName);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        return sum;
    }

    public static Task<long> MeasureFolderAsync(string path, CancellationToken cancel = default)
        => Task.Run(() => MeasureFolder(path, cancel), cancel);
}
