using System.Diagnostics;

namespace Vitals.Core;

public sealed class GameInfo
{
    public string Name { get; set; }
    public string ProcessName { get; set; }
    public string Path { get; set; }
    public long Memory { get; set; }
    public int Pid { get; set; }
}

/// <summary>
/// Finds a running game by process name or by its install folder under a known
/// launcher library (Steam, Epic, GOG, Xbox, Riot, Ubisoft, EA).
/// </summary>
public static class GameDetector
{
    static readonly HashSet<string> Known = new(StringComparer.OrdinalIgnoreCase)
    {
        "cs2", "csgo", "valorant", "valorant-win64-shipping",
        "r5apex", "r5apex_dx12", "fortniteclient-win64-shipping",
        "gta5", "gta5_enhanced", "rdr2", "eldenring", "cyberpunk2077", "witcher3",
        "dota2", "league of legends", "destiny2", "cod", "modernwarfare",
        "modernwarfare2", "modernwarfare3", "warzone", "overwatch", "rocketleague",
        "pubg", "tslgame", "bf2042", "battlefield2042", "farcry6", "acvalhalla",
        "horizonzerodawn", "godofwar", "spiderman", "stray", "hogwartslegacy",
        "starfield", "bg3", "bg3_dx11", "diablo iv", "diablo4", "pathofexile",
        "pathofexile_x64", "escapefromtarkov", "eft", "rustclient", "ark", "dayz",
        "squad", "arma3", "haloinfinite", "forzahorizon5", "forzahorizon4", "nfs",
        "beamng.drive", "assettocorsa", "acs", "iracing", "rfactor2", "f1_24", "f1_23",
        "nba2k", "nba2k24", "fc24", "fc25", "efootball", "stellaris", "civ6",
        "cities2", "factorio", "satisfactory", "valheim", "terraria", "stardew valley",
        "robloxplayerbeta", "gmod", "tf2", "portal2", "l4d2"
    };

    static readonly Dictionary<string, string> Nice = new(StringComparer.OrdinalIgnoreCase)
    {
        ["cs2"] = "Counter-Strike 2",
        ["csgo"] = "Counter-Strike",
        ["valorant"] = "VALORANT",
        ["r5apex"] = "Apex Legends",
        ["r5apex_dx12"] = "Apex Legends",
        ["fortniteclient-win64-shipping"] = "Fortnite",
        ["gta5"] = "Grand Theft Auto V",
        ["gta5_enhanced"] = "Grand Theft Auto V",
        ["rdr2"] = "Red Dead Redemption 2",
        ["eldenring"] = "Elden Ring",
        ["cyberpunk2077"] = "Cyberpunk 2077",
        ["witcher3"] = "The Witcher 3",
        ["dota2"] = "Dota 2",
        ["destiny2"] = "Destiny 2",
        ["rocketleague"] = "Rocket League",
        ["tslgame"] = "PUBG",
        ["bf2042"] = "Battlefield 2042",
        ["bg3"] = "Baldur's Gate 3",
        ["bg3_dx11"] = "Baldur's Gate 3",
        ["diablo4"] = "Diablo IV",
        ["escapefromtarkov"] = "Escape from Tarkov",
        ["eft"] = "Escape from Tarkov",
        ["haloinfinite"] = "Halo Infinite",
        ["forzahorizon5"] = "Forza Horizon 5",
        ["robloxplayerbeta"] = "Roblox",
        ["gmod"] = "Garry's Mod",
        ["tf2"] = "Team Fortress 2",
        ["l4d2"] = "Left 4 Dead 2"
    };

    static readonly HashSet<string> NotGames = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam", "steamwebhelper", "epicgameslauncher", "riotclientservices",
        "riotclientux", "leagueclient", "battle.net", "goggalaxy", "galaxyclient",
        "origin", "eadesktop", "ubisoftconnect", "uplay", "upsc",
        "explorer", "chrome", "msedge", "firefox", "brave", "opera", "vivaldi",
        "discord", "slack", "teams", "msteams", "spotify", "obs64", "obs32",
        "streamlabs", "code", "devenv", "vitals", "taskmgr", "applicationframehost",
        "searchhost"
    };

    static readonly string[] LibraryHints =
    {
        "\\steamapps\\common\\", "\\epic games\\", "\\gog games\\",
        "\\gog galaxy\\games\\", "\\xboxgames\\", "\\riot games\\",
        "\\ubisoft\\", "\\ea games\\", "\\origin games\\", "\\battle.net\\games\\"
    };

    public static GameInfo Detect()
    {
        GameInfo best = null;

        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.Id == Environment.ProcessId) continue;

                string name = p.ProcessName;
                if (string.IsNullOrWhiteSpace(name) || NotGames.Contains(name)) continue;

                long memory = 0;
                try { memory = p.WorkingSet64; } catch { }

                // Games are heavy; avoid touching MainModule for tiny processes.
                if (memory < 120L * 1024 * 1024 && !Known.Contains(name)) continue;

                string path = null;
                try { path = p.MainModule?.FileName; } catch { }

                bool known = Known.Contains(name);
                bool library = path != null && LibraryHints.Any(h =>
                    path.Contains(h, StringComparison.OrdinalIgnoreCase));

                if (!known && !library) continue;

                if (best == null || memory > best.Memory)
                {
                    best = new GameInfo
                    {
                        Name = Friendly(name, path),
                        ProcessName = name,
                        Path = path,
                        Memory = memory,
                        Pid = p.Id
                    };
                }
            }
            catch { }
            finally
            {
                try { p.Dispose(); } catch { }
            }
        }

        return best;
    }

    static string Friendly(string process, string path)
    {
        if (!string.IsNullOrEmpty(path))
        {
            foreach (var marker in LibraryHints)
            {
                int index = path.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;

                var rest = path.Substring(index + marker.Length);
                int slash = rest.IndexOf('\\');
                var folder = slash > 0 ? rest.Substring(0, slash) : rest;
                if (!string.IsNullOrWhiteSpace(folder)) return folder.Trim();
            }
        }

        return Nice.TryGetValue(process, out var nice) ? nice : process;
    }
}
