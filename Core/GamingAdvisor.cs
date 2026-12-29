using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Vitals.Core;

public enum CheckState
{
    Pass,
    Info,
    Warn,
    Fail
}

public sealed class GamingCheck
{
    public string Key { get; set; }
    public string Title { get; set; }
    public string Detail { get; set; }
    public CheckState State { get; set; }
    public string FixLabel { get; set; }
}

/// <summary>
/// Builds the pre-flight checklist for the gaming page. Everything here is a
/// read-only check except for the safe, explicit fixes exposed through
/// <see cref="GamingCheck.FixLabel"/> (elevate, free memory, open cleanup).
/// </summary>
public static class GamingAdvisor
{
    public static List<GamingCheck> Build(GameInfo game, int? pingMs)
    {
        var list = new List<GamingCheck>();

        // Access -----------------------------------------------------------
        bool elevated = Admin.IsElevated;
        list.Add(new GamingCheck
        {
            Key = "elevate",
            Title = elevated ? "Full access" : "Limited mode",
            Detail = elevated
                ? "Vitals can change every setting a boost needs."
                : "Run as administrator so the power plan and system tweaks apply fully.",
            State = elevated ? CheckState.Pass : CheckState.Warn,
            FixLabel = elevated ? null : "Elevate"
        });

        // Power source -----------------------------------------------------
        var power = ReadPower();
        if (power == null)
        {
            list.Add(new GamingCheck
            {
                Key = "power",
                Title = "Power source unknown",
                Detail = "Could not read the battery state on this PC.",
                State = CheckState.Info
            });
        }
        else if (power.Value)
        {
            list.Add(new GamingCheck
            {
                Key = "power",
                Title = "Plugged in",
                Detail = "Laptops give the GPU full power on AC.",
                State = CheckState.Pass
            });
        }
        else
        {
            list.Add(new GamingCheck
            {
                Key = "power",
                Title = "Running on battery",
                Detail = "Windows caps the GPU on battery. Plug in before you play.",
                State = CheckState.Warn
            });
        }

        // Power plan -------------------------------------------------------
        bool high = Tweaks.GetActivePowerPlan() == Tweaks.HighPerformance;
        list.Add(new GamingCheck
        {
            Key = "plan",
            Title = high ? "High performance plan" : "Balanced power plan",
            Detail = high
                ? "The CPU is already allowed to run at full clocks."
                : "Boost switches to High performance for the session.",
            State = high ? CheckState.Pass : CheckState.Info
        });

        // Windows Game Mode ------------------------------------------------
        bool gameMode = GamingMode.IsGameModeOn;
        list.Add(new GamingCheck
        {
            Key = "gamemode",
            Title = gameMode ? "Windows Game Mode on" : "Windows Game Mode off",
            Detail = gameMode
                ? "Windows is prioritising the game's threads."
                : "Boost turns Game Mode on and restores it afterwards.",
            State = gameMode ? CheckState.Pass : CheckState.Info
        });

        // Background recording --------------------------------------------
        bool captureOff = GamingMode.IsCaptureOff;
        list.Add(new GamingCheck
        {
            Key = "capture",
            Title = captureOff ? "Background recording off" : "Background recording may be on",
            Detail = captureOff
                ? "Game DVR is not grabbing frames in the background."
                : "Boost disables Game DVR and background capture for the session.",
            State = captureOff ? CheckState.Pass : CheckState.Info
        });

        // Hardware GPU scheduling -----------------------------------------
        string hags = ReadHags();
        list.Add(new GamingCheck
        {
            Key = "hags",
            Title = hags switch
            {
                "On" => "GPU scheduling on",
                "Off" => "GPU scheduling off",
                _ => "GPU scheduling: default"
            },
            Detail = hags switch
            {
                "Off" => "Turn on Hardware-accelerated GPU scheduling in Settings > System > Display > Graphics, then restart.",
                "On" => "Hardware-accelerated GPU scheduling is enabled.",
                _ => "Windows is using its default scheduling mode."
            },
            State = hags == "Off" ? CheckState.Warn : CheckState.Pass
        });

        // Right-GPU routing -----------------------------------------------
        if (game != null)
        {
            var route = GpuRouting.Detect(game);

            if (route.Kind == GpuRouteKind.Integrated)
            {
                list.Add(new GamingCheck
                {
                    Key = "gpu",
                    Title = "Game is on " + route.Name,
                    Detail = "It should render on the NVIDIA GPU. Set Windows graphics preference to High performance.",
                    State = CheckState.Warn,
                    FixLabel = "Graphics settings"
                });
            }
            else if (route.Kind == GpuRouteKind.Nvidia)
            {
                list.Add(new GamingCheck
                {
                    Key = "gpu",
                    Title = "Game on " + route.Name,
                    Detail = route.Detail,
                    State = CheckState.Pass
                });
            }
            else if (route.Kind == GpuRouteKind.Waiting)
            {
                list.Add(new GamingCheck
                {
                    Key = "gpu",
                    Title = "GPU routing not seen yet",
                    Detail = route.Detail,
                    State = CheckState.Info
                });
            }
        }

        // Disk -------------------------------------------------------------
        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory);
            var drive = new DriveInfo(root);
            long free = drive.AvailableFreeSpace;
            double percent = drive.TotalSize > 0 ? 100.0 * free / drive.TotalSize : 100;

            list.Add(new GamingCheck
            {
                Key = "disk",
                Title = percent < 10 ? "Low disk space" : $"Disk: {Fmt.Bytes(free)} free",
                Detail = percent < 10
                    ? "Shader caches and game updates need free space to stay smooth."
                    : "Enough room for shader caches and saves.",
                State = percent < 10 ? CheckState.Warn : CheckState.Pass,
                FixLabel = percent < 10 ? "Clean up" : null
            });
        }
        catch { }

        // Memory -----------------------------------------------------------
        var memory = ReadMemory();
        if (memory != null)
        {
            var (percent, used, total) = memory.Value;
            list.Add(new GamingCheck
            {
                Key = "ram",
                Title = percent >= 80 ? "Memory under pressure" : $"Memory: {percent:0}% used",
                Detail = percent >= 80
                    ? $"{Fmt.Bytes(used)} of {Fmt.Bytes(total)} in use - free some before playing."
                    : $"{Fmt.Bytes(total - used)} free for the game.",
                State = percent >= 80 ? CheckState.Warn : CheckState.Pass,
                FixLabel = percent >= 75 ? "Free memory" : null
            });
        }

        // Graphics memory ---------------------------------------------------
        var vram = VramProbe.Read();
        if (vram != null && vram.Total > 0)
        {
            double percent = vram.Percent;
            list.Add(new GamingCheck
            {
                Key = "vram",
                Title = percent >= 88
                    ? "VRAM almost full"
                    : $"VRAM: {Fmt.Bytes(vram.Used)} of {Fmt.Bytes(vram.Total)}",
                Detail = percent >= 88
                    ? "Lower texture quality or close a background app to avoid stutter."
                    : "Plenty of graphics memory is free for textures.",
                State = percent >= 88 ? CheckState.Warn : CheckState.Pass
            });
        }

        // Top CPU consumer -------------------------------------------------
        try
        {
            var sample = ProcessUsageProbe.Sample(800);
            var hog = sample.ByCpu.FirstOrDefault(r =>
                !ProcessScanner.IsProtectedName(r.Name) &&
                !r.Name.Equals("vitals", StringComparison.OrdinalIgnoreCase) &&
                (game == null || string.IsNullOrWhiteSpace(game.ProcessName) ||
                 !r.Name.Equals(game.ProcessName, StringComparison.OrdinalIgnoreCase)));

            if (hog != null && hog.Cpu >= 18)
            {
                list.Add(new GamingCheck
                {
                    Key = "cpu",
                    Title = $"{hog.Name} is using {hog.Cpu:0}% CPU",
                    Detail = "It is competing with your game for processor time. Calm or close it before you play.",
                    State = CheckState.Warn,
                    FixLabel = "CPU usage"
                });
            }
            else
            {
                list.Add(new GamingCheck
                {
                    Key = "cpu",
                    Title = "CPU is mostly free",
                    Detail = hog != null && hog.Cpu >= 1
                        ? $"Busiest background app: {hog.Name} at {hog.Cpu:0.#}%."
                        : "No background app is competing for the processor.",
                    State = CheckState.Pass
                });
            }
        }
        catch { }

        // Game-specific tuning ----------------------------------------------
        if (game != null)
        {
            bool highGpu = GameBoost.HasHighPerformancePreference(game.Path);
            list.Add(new GamingCheck
            {
                Key = "gpupref",
                Title = highGpu ? "High performance GPU set for this game" : "Game uses the default GPU",
                Detail = highGpu
                    ? "Windows is already told to run this game on the fast GPU."
                    : "Boost sets Windows graphics preference to High performance for the session.",
                State = highGpu ? CheckState.Pass : CheckState.Info
            });

            string priority = ReadPriority(game.Pid);
            bool boosted = priority == "High" || priority == "RealTime";
            list.Add(new GamingCheck
            {
                Key = "priority",
                Title = boosted ? "Game at high priority" : $"Game priority: {priority ?? "normal"}",
                Detail = boosted
                    ? "Windows gives the game a larger share of CPU time."
                    : "Boost raises the game to High priority while you play, then restores it.",
                State = boosted ? CheckState.Pass : CheckState.Info
            });
        }

        // Network ----------------------------------------------------------
        if (pingMs.HasValue)
        {
            int ms = pingMs.Value;
            list.Add(new GamingCheck
            {
                Key = "latency",
                Title = ms < 90 ? $"Latency {ms} ms" : $"High latency {ms} ms",
                Detail = ms < 40
                    ? "Great for online play."
                    : ms < 90
                        ? "Playable - a wired connection or closer server helps."
                        : "Close downloads and use Ethernet for online games.",
                State = ms < 40 ? CheckState.Pass : ms < 90 ? CheckState.Info : CheckState.Warn,
                FixLabel = "Test"
            });
        }
        else
        {
            list.Add(new GamingCheck
            {
                Key = "latency",
                Title = "Latency not measured",
                Detail = "Run a ping test before an online match.",
                State = CheckState.Info,
                FixLabel = "Test"
            });
        }

        // Detected game ----------------------------------------------------
        if (game != null)
        {
            list.Add(new GamingCheck
            {
                Key = "game",
                Title = "Game detected: " + game.Name,
                Detail = "Boost is tuned for the process that is running now.",
                State = CheckState.Pass
            });
        }

        return list
            .OrderBy(c => c.State == CheckState.Fail ? 0
                : c.State == CheckState.Warn ? 1
                : c.State == CheckState.Info ? 2 : 3)
            .ToList();
    }

    static string ReadPriority(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.PriorityClass switch
            {
                ProcessPriorityClass.High => "High",
                ProcessPriorityClass.RealTime => "RealTime",
                ProcessPriorityClass.AboveNormal => "Above normal",
                ProcessPriorityClass.BelowNormal => "Below normal",
                ProcessPriorityClass.Idle => "Low",
                _ => "Normal"
            };
        }
        catch { return null; }
    }

    static bool? ReadPower()
    {
        try
        {
            if (!Native.GetSystemPowerStatus(out var status)) return null;
            if (status.ACLineStatus == 255) return null;
            return status.ACLineStatus == 1;
        }
        catch { return null; }
    }

    static string ReadHags()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");

            var value = key?.GetValue("HwSchMode");
            if (value == null) return "Default";
            return Convert.ToInt32(value) == 2 ? "On" : "Off";
        }
        catch { return "Unknown"; }
    }

    static (double Percent, long Used, long Total)? ReadMemory()
    {
        try
        {
            var mem = new Native.MEMORYSTATUSEX
            {
                dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>()
            };

            if (!Native.GlobalMemoryStatusEx(ref mem)) return null;

            long total = (long)mem.ullTotalPhys;
            long used = total - (long)mem.ullAvailPhys;
            return (total > 0 ? 100.0 * used / total : 0, used, total);
        }
        catch { return null; }
    }
}
