using System.Threading;

namespace Vitals.Core;

/// <summary>What one automatic cleanup freed.</summary>
public sealed class AutoCleanResult
{
    public int Hours { get; set; }
    public long Freed { get; set; }
    public int Categories { get; set; }
    public DateTime At { get; set; }
}

/// <summary>
/// Optional auto clean for the Cleanup page. The PC owner picks Off (the
/// default), every 6, every 12 or every 24 hours, and the strip on the page
/// shows when the next clean is due. A quiet one-minute timer checks whether a
/// run is due while Vitals is running (including in the tray). Only safe
/// Everyday items are cleaned - the Recycle Bin, Deep clean categories and
/// anything marked CAREFUL are never touched automatically. Runs pause during
/// Gaming mode, skip if a manual clean is already running, write a Cleanup
/// entry to History and show a calm toast with what was freed.
/// </summary>
public static class AutoClean
{
    /// <summary>Intervals offered on the Cleanup page, in hours. 0 = off.</summary>
    public static readonly int[] Intervals = { 0, 6, 12, 24 };

    static readonly object Gate = new();
    static Timer _timer;

    /// <summary>Raised on a worker thread after an automatic clean completes.</summary>
    public static event Action<AutoCleanResult> Ran;

    public static int NormalizeHours(int hours) => Intervals.Contains(hours) ? hours : 0;

    /// <summary>Only safe Everyday categories; no Recycle Bin, no Deep clean, no CAREFUL items.</summary>
    public static List<CleanupTarget> SafeTargets() =>
        Cleaner.CreateDefault().Where(t => !t.IsDeep && t.IsSafe).ToList();

    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_timer != null) return;
            HealSchedule();
            _timer = new Timer(Tick, null, TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(60));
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

    /// <summary>
    /// Saves the chosen interval (0 turns auto clean off) and starts the next
    /// countdown from <paramref name="now"/>.
    /// </summary>
    public static void Configure(int hours, DateTime now)
    {
        hours = NormalizeHours(hours);
        var state = StateStore.State;
        state.CleanupAutoHours = hours;
        state.CleanupNextAutoAt = hours > 0 ? now.AddHours(hours) : default;
        StateStore.Save();
        if (hours > 0) EnsureStarted();
    }

    /// <summary>When the next automatic clean is due, or null when it is off.</summary>
    public static DateTime? NextDue(DateTime now)
    {
        var state = StateStore.State;
        int hours = NormalizeHours(state.CleanupAutoHours);
        if (hours <= 0) return null;
        return state.CleanupNextAutoAt == default
            ? now.AddHours(hours)
            : state.CleanupNextAutoAt;
    }

    /// <summary>Plain-language schedule line shown on the Cleanup page.</summary>
    public static string StatusText(DateTime now)
    {
        var state = StateStore.State;
        int hours = NormalizeHours(state.CleanupAutoHours);
        if (hours <= 0) return "Off - only runs when you click Clean selected";

        var due = NextDue(now);
        string schedule = $"Every {hours} hours";
        if (due.HasValue && due.Value <= now)
            return GamingMode.IsActive
                ? $"{schedule} · waiting for gaming to end"
                : $"{schedule} · next clean due now";

        return $"{schedule} · next clean {WaitText(due.Value - now)}";
    }

    /// <summary>Longer explanation for the strip's tooltip, including the last run.</summary>
    public static string StatusTooltip(DateTime now)
    {
        var state = StateStore.State;
        int hours = NormalizeHours(state.CleanupAutoHours);
        if (hours <= 0)
            return "Auto clean is off. Nothing is removed unless you select items and click Clean selected.";

        string last = state.CleanupLastAutoAt == default
            ? "No automatic clean has run yet."
            : $"Last automatic clean: {(state.CleanupLastAutoFreed > 0 ? Fmt.Bytes(state.CleanupLastAutoFreed) + " freed" : "nothing to remove")} " +
              $"at {state.CleanupLastAutoAt:MMM d, HH:mm}.";

        return $"{StatusText(now)}. {last} Safe Everyday items only - the Recycle Bin, Deep clean items and anything marked CAREFUL " +
               "are never cleaned automatically. Runs while Vitals is running and waits during Gaming mode.";
    }

    public static string WaitText(TimeSpan span)
    {
        if (span.TotalSeconds <= 0) return "due now";
        int minutes = (int)Math.Ceiling(span.TotalMinutes);
        if (minutes < 1) return "in <1m";
        if (minutes < 60) return $"in {minutes}m";
        int hours = minutes / 60;
        int rest = minutes % 60;
        return rest == 0 ? $"in {hours}h" : $"in {hours}h {rest}m";
    }

    static void HealSchedule()
    {
        try
        {
            var state = StateStore.State;
            int hours = NormalizeHours(state.CleanupAutoHours);
            bool changed = false;
            if (state.CleanupAutoHours != hours)
            {
                state.CleanupAutoHours = hours;
                changed = true;
            }
            if (hours > 0 && state.CleanupNextAutoAt == default)
            {
                state.CleanupNextAutoAt = DateTime.Now.AddHours(hours);
                changed = true;
            }
            if (changed) StateStore.Save();
        }
        catch { }
    }

    static void Tick(object state)
    {
        try
        {
            var cfg = StateStore.State;
            int hours = NormalizeHours(cfg.CleanupAutoHours);
            if (hours <= 0) return;

            var now = DateTime.Now;
            if (cfg.CleanupNextAutoAt == default)
            {
                cfg.CleanupNextAutoAt = now.AddHours(hours);
                StateStore.Save();
                return;
            }
            if (now < cfg.CleanupNextAutoAt) return;
            if (GamingMode.IsActive) return;
            if (!Cleaner.TryBeginRun()) return;

            var result = new AutoCleanResult { Hours = hours };
            try
            {
                long freed = 0;
                int categories = 0;
                foreach (var target in SafeTargets())
                {
                    long bytes = Cleaner.Clean(target);
                    if (bytes > 0)
                    {
                        freed += bytes;
                        categories++;
                    }
                }

                var doneAt = DateTime.Now;
                result.At = doneAt;
                result.Freed = freed;
                result.Categories = categories;

                var latest = StateStore.State;
                int currentHours = NormalizeHours(latest.CleanupAutoHours);
                latest.CleanupLastAutoAt = doneAt;
                latest.CleanupLastAutoFreed = freed;
                if (currentHours > 0)
                    latest.CleanupNextAutoAt = doneAt.AddHours(currentHours);
                StateStore.Save();

                HistoryStore.Record("cleanup",
                    freed > 0 ? $"Auto clean freed {Fmt.Bytes(freed)}" : "Auto clean found nothing to remove",
                    $"Everyday safe items only · {categories} categor{(categories == 1 ? "y" : "ies")} had files · Recycle Bin and Deep clean skipped",
                    "Auto clean");

                Vitals.App.ToastSafe(freed > 0
                    ? $"Auto clean · {Fmt.Bytes(freed)} freed from safe Everyday items"
                    : "Auto clean finished · nothing to remove");
            }
            finally
            {
                Cleaner.EndRun();
            }

            try { Ran?.Invoke(result); } catch { }
        }
        catch { }
    }
}
