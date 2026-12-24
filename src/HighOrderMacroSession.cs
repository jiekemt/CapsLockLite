using System;
using System.Collections.Generic;

namespace CapsLockLite
{
    internal enum HighOrderPhase { Press, Hold, Release, Done }
    internal enum HighOrderPoll { Start, Wait, Done }

    /// <summary>
    /// Timing and phase bookkeeping for one high-order macro activation. This type
    /// has no timers, input hooks or UI: the runner drives it with a monotonic
    /// millisecond clock and executes the returned step list itself. Keeping the
    /// rules here makes overruns and release-during-press deterministic and testable.
    /// </summary>
    internal sealed class HighOrderMacroSession
    {
        public const int FirstHoldDelayMs = 450;
        public const int HoldIntervalMs = 33;

        private readonly Macro _macro;
        private readonly long _startedAt;
        private long _nextHoldAt;
        private volatile bool _releaseRequested;
        private volatile bool _done;
        private volatile HighOrderPhase _stage;

        public HighOrderMacroSession(Macro macro, long startedAt)
        {
            if (macro == null) throw new ArgumentNullException("macro");
            if (!macro.IsHighOrder) throw new ArgumentException("宏不是高阶宏。", "macro");
            _macro = macro;
            _startedAt = startedAt;
            _nextHoldAt = startedAt + FirstHoldDelayMs;
            Stage = HighOrderPhase.Press;
        }

        public Macro Macro { get { return _macro; } }
        // Read directly by the hook-thread Hold gate; every transition is published
        // through this volatile backing field instead of a UI notification.
        public HighOrderPhase Stage
        {
            get { return _stage; }
            private set { _stage = value; }
        }
        public bool InFlight { get; private set; }
        public bool IsDone { get { return _done; } }
        public bool ReleaseRequested { get { return _releaseRequested; } }

        /// <summary>
        /// Records the physical key-up. Press keeps running to the end of its current
        /// phase (a release there only skips Hold); an in-flight Hold round is aborted
        /// immediately by the runner before it asks Poll again.
        /// </summary>
        public bool RequestRelease()
        {
            if (_done) return false;
            _releaseRequested = true;
            return true;
        }

        /// <summary>
        /// Ends the current Hold round early after a physical release. The stage stays
        /// Hold with the release flag set, so the next Poll moves straight to Release.
        /// A Press round is never cut short by this method.
        /// </summary>
        public bool AbortInFlightHold()
        {
            if (!InFlight || Stage != HighOrderPhase.Hold) return false;
            InFlight = false;
            return true;
        }

        /// <summary>
        /// Asks for the next phase. Call only while InFlight is false. Start returns a
        /// step list to complete before the next call; Wait returns the delay until the
        /// next look (negative means wait indefinitely for a release); Done ends the
        /// activation. Empty phases are skipped without losing the pending release.
        /// </summary>
        public HighOrderPoll Poll(long now, out IList<MacroStep> steps, out int waitMs)
        {
            if (InFlight) throw new InvalidOperationException("A phase is already in flight.");
            steps = null;
            waitMs = 0;
            while (true)
            {
                if (_done) return HighOrderPoll.Done;
                if (Stage == HighOrderPhase.Press)
                {
                    if (_macro.PressSteps.Count == 0)
                    {
                        Stage = HighOrderPhase.Hold;
                        continue;
                    }
                    InFlight = true;
                    steps = _macro.PressSteps;
                    return HighOrderPoll.Start;
                }
                if (Stage == HighOrderPhase.Hold)
                {
                    if (_releaseRequested)
                    {
                        Stage = HighOrderPhase.Release;
                        continue;
                    }
                    if (_macro.HoldSteps.Count == 0)
                    {
                        waitMs = -1;
                        return HighOrderPoll.Wait;
                    }
                    if (now < _nextHoldAt)
                    {
                        long remaining = _nextHoldAt - now;
                        waitMs = remaining > int.MaxValue ? int.MaxValue : (int)remaining;
                        return HighOrderPoll.Wait;
                    }
                    InFlight = true;
                    // A round that overran misses its beat and starts immediately when it
                    // finishes. Moving the following beat at least an interval ahead avoids
                    // accumulating a debt and then firing a burst of old beats.
                    _nextHoldAt = Math.Max(_nextHoldAt + HoldIntervalMs, now + HoldIntervalMs);
                    steps = _macro.HoldSteps;
                    return HighOrderPoll.Start;
                }
                if (Stage == HighOrderPhase.Release)
                {
                    if (_macro.ReleaseSteps.Count == 0)
                    {
                        _done = true;
                        Stage = HighOrderPhase.Done;
                        return HighOrderPoll.Done;
                    }
                    InFlight = true;
                    steps = _macro.ReleaseSteps;
                    return HighOrderPoll.Start;
                }
                return HighOrderPoll.Done;
            }
        }

        /// <summary>The runner calls this only after the last step and deferred work finished.</summary>
        public void CompletePhase()
        {
            if (!InFlight) throw new InvalidOperationException("No phase is in flight.");
            InFlight = false;
            if (Stage == HighOrderPhase.Press)
            {
                Stage = HighOrderPhase.Hold;
            }
            else if (Stage == HighOrderPhase.Release)
            {
                Stage = HighOrderPhase.Done;
                _done = true;
            }
        }

        public string StageName
        {
            get
            {
                switch (Stage)
                {
                    case HighOrderPhase.Press: return "按下";
                    case HighOrderPhase.Hold: return "按住";
                    case HighOrderPhase.Release: return "抬起";
                    default: return "完成";
                }
            }
        }
    }
}
