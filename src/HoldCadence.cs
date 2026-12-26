using System;

namespace CapsLockLite
{
    /// <summary>
    /// Macro-step keyboard press timing: after the first key down, send another down
    /// every 33 ms while the configured hold lasts. Mouse buttons do not use this
    /// repeat (they wait once then send a single up). This is deliberately separate
    /// from shortcut auto-repeat, whose 450 ms first delay and high-order phases
    /// keep their existing cadences.
    /// </summary>
    internal static class HoldCadence
    {
        internal const int IntervalMs = 33;

        /// <summary>
        /// Finishes a timed press. The caller has already sent the first down;
        /// this waits out the duration and sends the following downs. Clock and wait
        /// are supplied so the schedule is deterministic in tests. A late wake never
        /// catches up with a burst: the next due point moves to now + 33 ms.
        /// </summary>
        internal static void Finish(int holdMs, bool firstDownSent, Func<long> elapsedMs,
            Action<int> waitMs, Action repeatDown)
        {
            Finish(holdMs, firstDownSent, elapsedMs, waitMs, repeatDown, null);
        }

        /// <summary>
        /// Same cadence with an optional cancellation check. A cancelled hold stops
        /// before the next repeat and never catches up with a burst. The caller still
        /// owns sending the single release (it runs from its finally block).
        /// </summary>
        internal static void Finish(int holdMs, bool firstDownSent, Func<long> elapsedMs,
            Action<int> waitMs, Action repeatDown, Func<bool> isCancelled)
        {
            if (holdMs <= 0) return;
            if (elapsedMs == null || waitMs == null) throw new ArgumentNullException();
            if (firstDownSent && repeatDown == null) throw new ArgumentNullException("repeatDown");

            long nextDueMs = IntervalMs;
            while (true)
            {
                if (isCancelled != null && isCancelled()) return;
                long nowMs = elapsedMs();
                if (nowMs >= holdMs) return;
                if (!firstDownSent || nextDueMs >= holdMs)
                {
                    waitMs((int)(holdMs - nowMs));
                    continue;
                }
                if (nowMs < nextDueMs)
                {
                    waitMs((int)(nextDueMs - nowMs));
                    continue;
                }
                if (isCancelled != null && isCancelled()) return;
                repeatDown();
                nowMs = elapsedMs();
                nextDueMs += IntervalMs;
                if (nextDueMs <= nowMs) nextDueMs = nowMs + IntervalMs;
            }
        }
    }
}
