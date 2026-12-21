using System.Threading;

namespace Vitals.Core;

/// <summary>
/// Keeps freeing idle memory while a Gaming mode session is running. The user
/// picks the interval on the gaming page (Off / 5 / 10 / 15 / 30 minutes);
/// the engine only ticks while <see cref="GamingMode.IsActive"/> is true and
/// stops itself as soon as the session ends, so nothing runs in the background
/// outside a session. Work happens on a worker thread and never touches the UI.
/// </summary>
public static class GamingAutoTrim
{
    /// <summary>Intervals offered on the gaming page, in minutes. 0 = off.</summary>
    public static readonly int[] Intervals = { 0, 5, 10, 15, 30 };

    static readonly object Gate = new();
    static Timer _timer;
    static int _busy;

    /// <summary>Raised on a worker thread after an automatic clean completes, with bytes freed.</summary>
    public static event Action<long> Trimmed;

    public static void EnsureStarted()
    {
        lock (Gate)
        {
            if (_timer != null) return;
            _timer = new Timer(Tick, null, TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(8));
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

    /// <summary>When the next automatic clean is due, or null when it is off.</summary>
    public static DateTime? NextDue(GamingSession session, int minutes, DateTime now)
    {
        if (session == null || !session.Active || minutes <= 0) return null;
        DateTime baseline = session.LastAutoTrimAt != default
            ? session.LastAutoTrimAt
            : (session.StartedAt != default ? session.StartedAt : now);
        return baseline.AddMinutes(minutes);
    }

    static void Tick(object state)
    {
        try
        {
            if (!GamingMode.IsActive)
            {
                Stop();
                return;
            }

            int minutes = StateStore.State.GamingAutoCleanMinutes;
            if (minutes <= 0) return;

            var session = StateStore.State.Gaming;
            var due = NextDue(session, minutes, DateTime.Now);
            if (due == null || DateTime.Now < due.Value) return;

            if (Interlocked.Exchange(ref _busy, 1) == 1) return;
            try
            {
                var (freed, _) = Tweaks.TrimMemory();
                long gained = Math.Max(0, freed);

                // Record only if the very same session is still active. A revert
                // replaces the session object, so a late tick can never leak
                // numbers into the next session.
                var current = StateStore.State.Gaming;
                if (current != null && current.Active && ReferenceEquals(current, session))
                {
                    current.AutoTrimCount++;
                    current.AutoTrimFreed += gained;
                    current.LastAutoTrimAt = DateTime.Now;
                    StateStore.Save();
                    try { Trimmed?.Invoke(gained); } catch { }
                }
            }
            finally
            {
                Interlocked.Exchange(ref _busy, 0);
            }
        }
        catch { }
    }
}
