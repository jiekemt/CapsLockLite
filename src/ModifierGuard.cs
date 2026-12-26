using System;
using System.Collections.Generic;
using System.Threading;
using Keys = System.Windows.Forms.Keys;

namespace CapsLockLite
{
    /// <summary>
    /// Keeps track of the modifier keys this app pressed and makes sure none of them
    /// can stay down after we are done with it.
    ///
    /// The failure this exists for: a SendInput/driver key-up is lost (the sink refused
    /// it, the queued release never ran, the claim expired), so the target keeps Shift
    /// down. Nothing in this app used to notice -- restarting the app does not help
    /// (the state lives in the system, not in our process), pressing other keys does not
    /// help, and only a later injected key-up cleared it. A guard that compares "what we
    /// believe" with the real key state and repairs the difference turns that into a
    /// self-healing situation.
    /// </summary>
    internal static class ModifierGuard
    {
        private const int ReconcileIntervalMs = 1000;

        /// <summary>
        /// A stroke that SendStrokes has already returned from can still be in flight:
        /// the driver queues it, the hook chain passes it, and only then does the
        /// system key state change. Comparing the two inside that window turns ordinary
        /// latency into a phantom repair -- which is exactly what filled the log with
        /// 强制松开 lines at nearly every macro end. A real lost release is repaired a
        /// few dozen milliseconds later instead, which nobody can feel.
        /// </summary>
        private const int SettleMsDefault = 60;

        /// <summary>How long a stroke of ours needs to settle before it is believed.</summary>
        internal static int SettleMs = SettleMsDefault;

        private static readonly object _gate = new object();
        // key -> true when this app sent a down for it and has not sent an up since
        private static readonly Dictionary<Keys, bool> _tracked = new Dictionary<Keys, bool>();
        // key -> TickCount of the last stroke of it this app sent
        private static readonly Dictionary<Keys, int> _lastStrokeAt = new Dictionary<Keys, int>();
        private static int _repairing;
        private static int _deferredQueued;
        private static Timer _timer;
        // Short one-shot check for a key that looked wrong while still settling.
        private static Timer _verifyTimer;
        private static int _deferLogged;
        private static int _nextRepairRetryAt;
        private static int _repairRetryDelayMs = 1000;

        /// <summary>Real key state; swappable so a self-test can fake it.</summary>
        internal static Func<Keys, bool> KeyIsDown = delegate(Keys key)
        {
            return (Native.GetAsyncKeyState((int)key) & 0x8000) != 0;
        };

        /// <summary>How to send a repair; returns true when injected. Swappable for tests.</summary>
        internal static Func<Keys, bool> SendUp = delegate(Keys key)
        {
            return InputPipeline.SendKeyState(key, true);
        };

        /// <summary>
        /// Asks the hook layer whether the user is physically holding a modifier, so a
        /// repair never fights a hand that is really pressing the key.
        /// </summary>
        private static Func<Keys, bool> _physicalHeld = delegate(Keys key) { return false; };

        internal static void RegisterPhysicalHeldProvider(Func<Keys, bool> provider)
        {
            lock (_gate) _physicalHeld = provider;
        }

        /// <summary>Called for every keyboard stroke this app is about to send.</summary>
        internal static void NoteStroke(Keys key, bool down)
        {
            if (!KeyText.IsModifier(key)) return;
            lock (_gate)
            {
                _tracked[key] = down;
                _lastStrokeAt[key] = Environment.TickCount;
                if (down)
                {
                    EnsureTimerLocked();
                }
                else if (CountDown() == 0)
                {
                    StopTimerLocked();
                }
            }
        }

        /// <summary>
        /// Compares the tracked state with the real one and repairs the dangerous
        /// difference: we released it, the system still sees it down, and the user is not
        /// holding it. Returns how many keys were forced up.
        /// </summary>
        internal static int Reconcile(string reason)
        {
            List<Keys> captured;
            Func<Keys, bool> physical;
            lock (_gate)
            {
                captured = new List<Keys>(_tracked.Keys);
                physical = _physicalHeld;
            }

            int repaired = 0;
            foreach (Keys key in captured)
            {
                bool believed;
                lock (_gate)
                {
                    if (!_tracked.TryGetValue(key, out believed)) continue;
                }

                bool real = false;
                bool held = false;
                try { real = KeyIsDown(key); } catch { real = false; }
                try { held = physical(key); } catch { held = false; }

                if (believed)
                {
                    // We think we still hold it. The system may simply not have applied
                    // our just-sent down yet; forgetting it here would make the later
                    // down look like a stuck key and trigger a false forced release that
                    // interrupts the next chord. Only forget it once the stroke has had
                    // time to settle.
                    if (!real)
                    {
                        int ageDown = AgeOf(key);
                        if (ageDown < SettleMs)
                        {
                            ScheduleVerify(SettleMs - ageDown + 5);
                            continue;
                        }
                        lock (_gate) _tracked[key] = false;
                    }
                    continue;
                }
                if (!real || held)
                {
                    // Either the release did land, or the user is holding the key right
                    // now -- a repair would fight that hand.
                    if (!real && !held) lock (_gate) _tracked[key] = false;
                    continue;
                }

                int age = AgeOf(key);
                if (age < SettleMs)
                {
                    // Our own stroke may simply not be through the input stack yet.
                    // Look again once it has had time to settle.
                    ScheduleVerify(SettleMs - age + 5);
                    NoteDeferred(key, age);
                    continue;
                }

                int retryWait = RepairWaitMs();
                if (retryWait > 0)
                {
                    // A short verify timer may already have been armed for the settle window.
                    // Keep a wake-up scheduled past the shared backoff so a failed repair is retried.
                    ScheduleVerify(retryWait);
                    continue;
                }
                if (Interlocked.Exchange(ref _repairing, 1) == 1) continue;
                bool sentOk = false;
                try
                {
                    sentOk = SendUp(key);
                    if (sentOk)
                    {
                        ConfigStore.Log("修饰键对账：强制松开 " + KeyText.FormatKey(key)
                            + "（" + reason + "）。");
                        repaired++;
                        NoteRepairSuccess();
                    }
                    else
                    {
                        NoteRepairFailure();
                        ConfigStore.Log("修饰键对账：松开 " + KeyText.FormatKey(key)
                            + " 暂未送达，稍后重试。");
                    }
                }
                catch
                {
                    sentOk = false;
                    NoteRepairFailure();
                }
                finally
                {
                    Interlocked.Exchange(ref _repairing, 0);
                }
                if (sentOk) lock (_gate) _tracked[key] = false;
            }

            lock (_gate)
            {
                if (CountDown() == 0) StopTimerLocked();
            }
            return repaired;
        }

        /// <summary>
        /// Queues a reconcile for the thread pool. The keyboard hook calls this instead
        /// of <see cref="Reconcile"/>: the hook callback is what the system waits on, and
        /// a repair sends input, which must never run inside the hook.
        /// </summary>
        internal static void ReconcileDeferred(string reason)
        {
            if (Interlocked.Exchange(ref _deferredQueued, 1) != 0) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { Reconcile(reason); }
                catch { }
                finally { Interlocked.Exchange(ref _deferredQueued, 0); }
            });
        }

        /// <summary>
        /// Releases every modifier this app pressed and that the user is not holding.
        /// Called when the layer stops or the app exits, i.e. when no more bookkeeping
        /// will happen afterwards.
        /// </summary>
        internal static int ReleaseAll(string reason)
        {
            List<Keys> captured;
            Func<Keys, bool> physical;
            lock (_gate)
            {
                captured = new List<Keys>(_tracked.Keys);
                physical = _physicalHeld;
            }

            int released = 0;
            foreach (Keys key in captured)
            {
                bool held = false;
                try { held = physical(key); } catch { held = false; }
                bool real = false;
                try { real = KeyIsDown(key); } catch { real = false; }
                if (!held && (real || BelievedDown(key)))
                {
                    bool sentOk = false;
                    try { sentOk = SendUp(key); }
                    catch { sentOk = false; }
                    if (sentOk)
                    {
                        released++;
                        ConfigStore.Log("修饰键对账：强制松开 " + KeyText.FormatKey(key)
                            + "（" + reason + "）。");
                        lock (_gate) _tracked[key] = false;
                    }
                }
                else
                {
                    lock (_gate) _tracked[key] = false;
                }
            }
            lock (_gate)
            {
                if (CountDown() == 0) StopTimerLocked();
            }
            return released;
        }

        /// <summary>Milliseconds since this app last sent a stroke of this key.</summary>
        private static int AgeOf(Keys key)
        {
            int at;
            lock (_gate)
            {
                if (!_lastStrokeAt.TryGetValue(key, out at)) return int.MaxValue;
            }
            return unchecked(Environment.TickCount - at);
        }

        /// <summary>
        /// Says once per run -- not once per occurrence -- that a key looked wrong
        /// while its stroke was still settling. Expected behaviour is not a fault and
        /// must not become the log noise this change removes.
        /// </summary>
        private static void NoteDeferred(Keys key, int age)
        {
            if (Interlocked.Exchange(ref _deferLogged, 1) != 0) return;
            ConfigStore.Log("修饰键对账：" + KeyText.FormatKey(key) + " 在发送后 " + age
                + "ms 仍显示按下，等 " + SettleMs + "ms 再复查。");
        }

        private static void ScheduleVerify(int delayMs)
        {
            if (delayMs < 1) delayMs = 1;
            lock (_gate)
            {
                if (_verifyTimer != null) return;
                _verifyTimer = new Timer(delegate
                {
                    try
                    {
                        ClearVerifyTimer();
                        Reconcile("复查");
                    }
                    catch (Exception ex)
                    {
                        try { ConfigStore.Log("修饰键复查异常：" + ex.Message); } catch { }
                    }
                }, null, delayMs, Timeout.Infinite);
            }
        }

        private static void ClearVerifyTimer()
        {
            Timer timer;
            lock (_gate)
            {
                timer = _verifyTimer;
                _verifyTimer = null;
            }
            if (timer != null)
            {
                try { timer.Dispose(); } catch { }
            }
        }

        private static bool BelievedDown(Keys key)
        {
            lock (_gate)
            {
                bool down;
                return _tracked.TryGetValue(key, out down) && down;
            }
        }

        /// <summary>Caller must hold the gate.</summary>
        private static int CountDown()
        {
            int count = 0;
            foreach (KeyValuePair<Keys, bool> pair in _tracked)
            {
                if (pair.Value) count++;
            }
            return count;
        }

        private static int RepairWaitMs()
        {
            lock (_gate)
            {
                int remaining = unchecked(_nextRepairRetryAt - Environment.TickCount);
                return remaining > 0 ? remaining : 0;
            }
        }

        private static void NoteRepairFailure()
        {
            int delay;
            lock (_gate)
            {
                delay = _repairRetryDelayMs;
                _nextRepairRetryAt = unchecked(Environment.TickCount + delay);
                _repairRetryDelayMs = Math.Min(5000, _repairRetryDelayMs * 2);
            }
            // failed sends keep the key tracked; the retry must not depend on another
            // physical stroke or macro end to happen.
            ScheduleVerify(delay);
        }

        private static void NoteRepairSuccess()
        {
            lock (_gate)
            {
                _nextRepairRetryAt = 0;
                _repairRetryDelayMs = 1000;
            }
        }

        /// <summary>Caller must hold the gate.</summary>
        private static void EnsureTimerLocked()
        {
            if (_timer != null) return;
            _timer = new Timer(delegate
            {
                try { Reconcile("定时核对"); }
                catch (Exception ex)
                {
                    try { ConfigStore.Log("修饰键定时核对异常：" + ex.Message); } catch { }
                }
            }, null, ReconcileIntervalMs, ReconcileIntervalMs);
        }

        /// <summary>Caller must hold the gate. Timer.Dispose does not wait for callbacks.</summary>
        private static void StopTimerLocked()
        {
            Timer timer = _timer;
            _timer = null;
            if (timer != null)
            {
                try { timer.Dispose(); } catch { }
            }
        }

        /// <summary>
        /// Tests only: forget everything, then restore the real providers so the guard
        /// behaves normally afterwards.
        /// </summary>
        internal static void ResetForTest()
        {
            lock (_gate)
            {
                _tracked.Clear();
                _lastStrokeAt.Clear();
                _deferLogged = 0;
                SettleMs = SettleMsDefault;
                StopTimerLocked();
                _physicalHeld = delegate(Keys key) { return false; };
            }
            ClearVerifyTimer();
            KeyIsDown = delegate(Keys key)
            {
                return (Native.GetAsyncKeyState((int)key) & 0x8000) != 0;
            };
            SendUp = delegate(Keys key) { return InputPipeline.SendKeyState(key, true); };
        }
    }
}
