using System.Runtime.InteropServices;

namespace Vitals.Core;

public enum GpuRouteKind
{
    Unavailable,
    Idle,
    Waiting,
    Nvidia,
    Integrated
}

public sealed class GpuRoute
{
    public GpuRouteKind Kind { get; set; }
    public string Name { get; set; }
    public string FullName { get; set; }
    public string Detail { get; set; }
    public double? Usage { get; set; }

    public bool Warn => Kind == GpuRouteKind.Integrated;

    /// <summary>Short label for the hero chip and the GPU tile.</summary>
    public string Chip
    {
        get
        {
            if (Kind == GpuRouteKind.Unavailable) return "";
            if (Kind == GpuRouteKind.Integrated)
                return (Name ?? "Integrated GPU") + " - wrong GPU";
            if (Kind == GpuRouteKind.Idle || Kind == GpuRouteKind.Waiting || Kind == GpuRouteKind.Nvidia)
                return Name ?? "NVIDIA GPU";
            return Name ?? "GPU";
        }
    }
}

/// <summary>
/// Answers the laptop question most tools never ask: is the game really
/// rendering on the discrete NVIDIA GPU, or did Windows quietly put it on the
/// integrated chip? Membership in NVML's graphics-process list is the decisive
/// signal; the GPU Engine counters fill in live 3D load and catch the case
/// where the process is rendering on a non-NVIDIA adapter.
/// </summary>
public static class GpuRouting
{
    static string _secondaryName;
    static bool _secondaryTried;

    public static GpuRoute Detect(GameInfo game)
    {
        string nvidia = ThermalProbe.NvidiaName;
        if (string.IsNullOrWhiteSpace(nvidia))
        {
            return new GpuRoute
            {
                Kind = GpuRouteKind.Unavailable,
                Detail = "No NVIDIA GPU was found, so routing cannot be checked."
            };
        }

        string shortName = ShortenNvidia(nvidia);

        if (game == null || game.Pid <= 0)
        {
            return new GpuRoute
            {
                Kind = GpuRouteKind.Idle,
                Name = shortName,
                FullName = nvidia,
                Detail = $"Launch a game and Vitals will verify it runs on the {shortName}."
            };
        }

        bool nvmlOk = ThermalProbe.TryNvidiaProcessIds(out var nvidiaPids);
        double usage = GpuProbe.ReadPid3D(new[] { game.Pid });

        if (nvmlOk && nvidiaPids.Contains(game.Pid))
        {
            return new GpuRoute
            {
                Kind = GpuRouteKind.Nvidia,
                Name = shortName,
                FullName = nvidia,
                Usage = usage,
                Detail = usage > 0.5
                    ? $"Rendering on the {nvidia} at {usage:0}% 3D."
                    : $"The game holds a context on the {nvidia}."
            };
        }

        if (!nvmlOk)
        {
            return new GpuRoute
            {
                Kind = GpuRouteKind.Waiting,
                Name = shortName,
                FullName = nvidia,
                Detail = $"Could not read the {shortName} process list, so routing is unknown."
            };
        }

        if (usage > 0.5)
        {
            string secondary = SecondaryName();
            return new GpuRoute
            {
                Kind = GpuRouteKind.Integrated,
                Name = secondary,
                FullName = secondary,
                Usage = usage,
                Detail = $"Rendering on {secondary} at {usage:0}% - set the game to High performance in Windows graphics settings."
            };
        }

        return new GpuRoute
        {
            Kind = GpuRouteKind.Waiting,
            Name = shortName,
            FullName = nvidia,
            Detail = $"The game is running but has not drawn a frame on the {shortName} yet."
        };
    }

    static string ShortenNvidia(string full)
    {
        string name = full;
        if (name.StartsWith("NVIDIA ", StringComparison.OrdinalIgnoreCase))
            name = name.Substring(7);
        name = name.Replace("GeForce ", "", StringComparison.OrdinalIgnoreCase);
        name = name.Replace(" Laptop GPU", "", StringComparison.OrdinalIgnoreCase);
        name = name.Replace(" GPU", "", StringComparison.OrdinalIgnoreCase);
        return name.Trim();
    }

    /// <summary>
    /// Name of the non-NVIDIA display adapter. Enumerating display devices is
    /// cheaper than WMI and works without packages.
    /// </summary>
    static string SecondaryName()
    {
        if (_secondaryTried) return _secondaryName ?? "Integrated graphics";
        _secondaryTried = true;

        try
        {
            var device = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };

            for (uint i = 0; EnumDisplayDevices(null, i, ref device, 0); i++)
            {
                device.cb = Marshal.SizeOf<DISPLAY_DEVICE>();

                if ((device.StateFlags & 0x1) == 0) continue;
                if (string.IsNullOrWhiteSpace(device.DeviceString)) continue;
                if (device.DeviceString.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase)) continue;
                if (device.DeviceString.Contains("Microsoft Basic", StringComparison.OrdinalIgnoreCase)) continue;

                _secondaryName = Clean(device.DeviceString);
                break;
            }
        }
        catch { }

        return _secondaryName ?? "Integrated graphics";
    }

    static string Clean(string name)
    {
        string clean = name
            .Replace("(R)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("(TM)", "", StringComparison.OrdinalIgnoreCase)
            .Replace("  ", " ")
            .Trim();

        if (!clean.Contains("Intel", StringComparison.OrdinalIgnoreCase) &&
            !clean.Contains("AMD", StringComparison.OrdinalIgnoreCase) &&
            !clean.Contains("Radeon", StringComparison.OrdinalIgnoreCase))
            return clean;

        return clean;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string DeviceName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceString;

        public int StateFlags;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceID;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool EnumDisplayDevices(string device, uint deviceNumber,
        ref DISPLAY_DEVICE displayDevice, uint flags);
}
