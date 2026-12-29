using System.Threading;

namespace Vitals.Core;

/// <summary>
/// The quiet background helper behind the gaming page's Automatic help row.
/// Every three seconds it checks whether a game started (auto-boost, using the
/// game's saved setup) or whether the game a session was tuned for has closed
/// (auto-end, putting every setting back). It also runs the Keep game first and
/// heat/battery check every third pass. Nothing here runs while Vitals is
/// closed, and every change it makes goes through GamingMode so End session
/// still restores everything.
/// </summary>
public static class GamingWatch
{
    static readonly object Gate = new();
    static Timer _timer;
    static int _busy;
    static int _guardTick;
    static bool _wasActive;
    static int _misses;
    static string _suppressProcess;

    public static void Start()
    {
        lock (Gate)
        {
            if (_timer != null) return;
            _wasActive = GamingMode.IsActive;
            _timer = new Timer(Tick, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(3));
        }
    }

    public static void Stop()
    {
        lock (Gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }

    static void Tick(object state)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1) return;

        try
        {
            TickCore();
            _guardTick = (_guardTick + 1) % 3;
            if (_guardTick == 0) GamingGuard.Tick();
        }
        catch { }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    static void TickCore()
    {
        var state = StateStore.State;
        bool active = GamingMode.IsActive;

        // A session that ends while its game is still running was ended on
        // purpose. Do not auto-boost that same game again until it exits.
        if (_wasActive && !active)
        {
            var still = GameDetector.Detect();
            _suppressProcess = still?.ProcessName;
            _misses = 0;
        }
        _wasActive = active;

        if (active)
        {
            var session = state.Gaming;
            if (session == null || !session.Active) return;

            // A manual boost made before launching a game: tune the game once
            // it appears and remember it for auto-end.
            if (string.IsNullOrWhiteSpace(session.GameProcess))
            {
                var game = GameDetector.Detect();
                if (game != null && GamingMode.AttachGame(game))
                    Vitals.App.ToastSafe($"{game.Name} started · game priority raised");
                return;
            }

            if (!state.GamingAutoEnd)
            {
                _misses = 0;
                return;
            }

            bool trackedAlive = GameBoost.IsProcessAlive(session.GamePid,
                session.GameStartedAtTicks, session.GameProcess);
            if (trackedAlive)
            {
                _misses = 0;
                return;
            }

            var current = GameDetector.Detect();
            if (current != null)
            {
                _misses = 0;

                // The tracked process exited but a game is still running: often
                // a launcher stub handing over to the real game. Follow it.
                if (!string.Equals(current.ProcessName, session.GameProcess,
                        StringComparison.OrdinalIgnoreCase) &&
                    GamingMode.AttachGame(current, retarget: true))
                    Vitals.App.ToastSafe($"Game priority raised · {current.Name}");
                return;
            }

            // Wait for a second look before ending, so a game restart or a
            // quick hand-over never cuts the session short.
            if (++_misses < 2) return;
            _misses = 0;
            AutoEnd(session);
            return;
        }

        _misses = 0;

        if (!state.GamingAutoBoost) return;

        var running = GameDetector.Detect();
        if (running == null)
        {
            _suppressProcess = null;
            return;
        }

        if (_suppressProcess != null &&
            string.Equals(running.ProcessName, _suppressProcess, StringComparison.OrdinalIgnoreCase))
            return;

        _suppressProcess = null;
        AutoBoost(running);
    }

    static void AutoBoost(GameInfo game)
    {
        lock (GamingMode.SyncRoot)
        {
            var state = StateStore.State;
            if (GamingMode.IsActive || !state.GamingAutoBoost) return;

            var profile = GameProfiles.Find(game);
            bool park = profile?.Park ?? !string.Equals(state.BoostMode, "close", StringComparison.OrdinalIgnoreCase);

            if (profile != null && GamingAutoTrim.Intervals.Contains(profile.AutoCleanMinutes))
            {
                state.GamingAutoCleanMinutes = profile.AutoCleanMinutes;
                StateStore.Save();
            }

            // Automatic help never closes apps. A saved Park setup re-parks the
            // same apps; a saved Close setup only applies the system tweaks.
            var targets = new List<ProcessGroup>();
            var profileApps = profile?.Apps;
            if (profile != null && profile.Park && profileApps != null && profileApps.Count > 0)
            {
                try
                {
                    var wanted = new HashSet<string>(profileApps, StringComparer.OrdinalIgnoreCase);
                    targets = ProcessScanner.Scan(300, 150L * 1024 * 1024)
                        .Where(p => p.CanEnd && wanted.Contains(p.Name) &&
                                    !p.Name.Equals("vitals", StringComparison.OrdinalIgnoreCase))
                        .Take(10)
                        .ToList();
                }
                catch { }
            }

            var result = GamingMode.Apply(targets, park, game.Name, game, autoStarted: true);

            if (profile != null) GameProfiles.MarkBoosted(game);

            HistoryStore.Record("game", $"Auto boost for {game.Name}",
                string.Join(" · ", new[]
                {
                    result.ParkedApps > 0 ? $"{result.ParkedApps} app{(result.ParkedApps == 1 ? "" : "s")} parked" : null,
                    result.FreedRam > 0 ? $"{Fmt.Bytes(result.FreedRam)} RAM released" : null,
                    result.PlanChanged ? "high performance plan" : null,
                    result.GamePriorityRaised ? "game priority high" : null,
                    result.GpuPreferenceSet ? "high-performance GPU set" : null,
                    state.GamingAutoCleanMinutes > 0 ? $"auto memory clean every {state.GamingAutoCleanMinutes} min" : null
                }.Where(x => x != null)), "Gaming mode");

            string message = $"Gaming mode on · {game.Name}";
            if (result.ParkedApps > 0)
                message += $" · {result.ParkedApps} app{(result.ParkedApps == 1 ? "" : "s")} parked";
            message += " · restores when you exit";

            Vitals.App.ToastSafe(message);
        }
    }

    static void AutoEnd(GamingSession session)
    {
        GamingRevertResult result;
        string name = session.Game;

        lock (GamingMode.SyncRoot)
        {
            if (!session.Active || !ReferenceEquals(StateStore.State.Gaming, session)) return;
            result = GamingMode.Revert();
        }

        if (result == null) return;

        HistoryStore.Record("game", $"Gaming session ended when {name ?? "the game"} closed",
            string.Join(" · ", new[]
            {
                result.ParkedRestored > 0 ? $"{result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} restored" : null,
                result.GuardRestored > 0 ? $"{result.GuardRestored} background app{(result.GuardRestored == 1 ? "" : "s")} back to normal" : null,
                result.SettingsRestored > 0 ? $"{result.SettingsRestored} setting{(result.SettingsRestored == 1 ? "" : "s")} restored" : null,
                result.GpuPreferenceRestored ? "GPU preference restored" : null
            }.Where(x => x != null)), "Gaming mode");

        string message = string.IsNullOrWhiteSpace(name)
            ? "Game closed · session ended"
            : $"{name} closed · session ended";

        if (result.ParkedRestored > 0)
            message += $" · {result.ParkedRestored} app{(result.ParkedRestored == 1 ? "" : "s")} restored";
        else if (result.SettingsRestored > 0 || result.PlanRestored)
            message += " · settings restored";

        Vitals.App.ToastSafe(message);
    }
}
