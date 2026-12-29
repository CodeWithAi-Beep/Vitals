namespace Vitals.Core;

/// <summary>What Vitals remembers for a game between sessions.</summary>
public sealed class GameProfile
{
    public string Key { get; set; }
    public string Name { get; set; }
    public bool Park { get; set; } = true;
    public List<string> Apps { get; set; } = new();
    public int AutoCleanMinutes { get; set; } = 10;
    public DateTime SavedAt { get; set; }
    public int BoostCount { get; set; }
}

/// <summary>
/// Per-game memory of the setup the user last used: park or close, which apps
/// to include, and the automatic memory-clean interval. Stored in state.json,
/// keyed by the game's process name so it survives updates and reinstalls.
/// </summary>
public static class GameProfiles
{
    static readonly object Gate = new();

    public static string Key(GameInfo game) => Key(game?.ProcessName);

    public static string Key(string processName) =>
        string.IsNullOrWhiteSpace(processName) ? "" : processName.Trim().ToLowerInvariant();

    public static GameProfile Find(GameInfo game)
    {
        string key = Key(game);
        if (key.Length == 0) return null;

        lock (Gate)
        {
            var all = StateStore.State.GameProfiles;
            return all != null && all.TryGetValue(key, out var profile) ? profile : null;
        }
    }

    public static GameProfile Save(GameInfo game, bool park, IEnumerable<string> appNames,
        int autoCleanMinutes, bool counted = true)
    {
        string key = Key(game);
        if (key.Length == 0) return null;

        lock (Gate)
        {
            var state = StateStore.State;
            var all = state.GameProfiles ??= new Dictionary<string, GameProfile>();
            if (!all.TryGetValue(key, out var profile) || profile == null)
            {
                profile = new GameProfile { Key = key, BoostCount = 0 };
                all[key] = profile;
            }

            profile.Name = game.Name;
            profile.Park = park;
            profile.Apps = (appNames ?? Enumerable.Empty<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Select(n => n.Trim().ToLowerInvariant())
                .Distinct()
                .ToList();
            profile.AutoCleanMinutes = autoCleanMinutes;
            profile.SavedAt = DateTime.Now;
            if (counted) profile.BoostCount++;
            StateStore.Save();
            return profile;
        }
    }

    /// <summary>Counts an automatic boost for a game that already has a saved setup.</summary>
    public static void MarkBoosted(GameInfo game)
    {
        string key = Key(game);
        if (key.Length == 0) return;

        lock (Gate)
        {
            var all = StateStore.State.GameProfiles;
            if (all == null || !all.TryGetValue(key, out var profile) || profile == null) return;
            profile.BoostCount++;
            profile.SavedAt = DateTime.Now;
            StateStore.Save();
        }
    }
}
