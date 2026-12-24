using System.Threading;

namespace CapsLockLite
{
    /// <summary>
    /// A thread-safe, one-shot cancellation signal for one high-order macro
    /// activation. The low-level hook thread cancels it while a macro Hold step is
    /// sleeping; the wait wakes immediately instead of waiting for the input thread
    /// to pump a queued release message. It owns no kernel handle, so retirement
    /// never races a delayed click that still carries the signal.
    /// </summary>
    internal sealed class HoldInterrupt
    {
        private readonly object _gate = new object();
        private volatile bool _cancelled;

        public bool IsCancellationRequested
        {
            get { return _cancelled; }
        }

        public void Cancel()
        {
            lock (_gate)
            {
                _cancelled = true;
                Monitor.PulseAll(_gate);
            }
        }

        /// <summary>Waits until cancelled or the timeout elapses. Returns true when cancelled.</summary>
        public bool Wait(int millisecondsTimeout)
        {
            if (_cancelled) return true;
            if (millisecondsTimeout <= 0) return _cancelled;
            lock (_gate)
            {
                if (_cancelled) return true;
                Monitor.Wait(_gate, millisecondsTimeout);
                return _cancelled;
            }
        }
    }
}
