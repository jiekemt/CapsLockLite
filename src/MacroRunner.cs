using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text;
using System.Windows.Forms;
using Thread = System.Threading.Thread;

namespace CapsLockLite
{
    /// <summary>
    /// Runs a macro chain on the UI thread. Each step is handed to the existing
    /// ActionExecutor so a macro behaves exactly like a single bound shortcut,
    /// and nested macros are pushed on a small frame stack instead of being
    /// expanded up front. That keeps the runtime cost predictable no matter how
    /// many times a nested macro repeats.
    /// </summary>
    internal sealed class MacroRunner : IDisposable
    {
        private const int MaxExecutedSteps = 10000;
        // Runtime stack cap (16) leaves headroom over the validation depth cap (8).
        private const int MaxFrames = 16;

        private sealed class Frame
        {
            public Macro Macro;
            /// <summary>Step list for this frame. A phase root uses one phase of a high-order macro.</summary>
            public IList<MacroStep> Steps;
            public int Index;
            public int Remaining;
            public long ReadyAt;
            public int DelayAfterChild;
            public bool AwaitingChild;
            /// <summary>Set while a step's deferred work (a click) is still running.</summary>
            public bool WaitingStep;
            /// <summary>Delay to apply once that work has finished.</summary>
            public int PendingDelay;
        }

        private readonly ActionExecutor _executor;
        private readonly IAppHost _host;
        private readonly Func<IList<Macro>> _macros;
        private readonly Func<bool> _macroLogEnabled;
        private readonly Timer _timer;
        private readonly List<Frame> _frames = new List<Frame>();
        private long _executed;
        private bool _disposed;
        private HighOrderMacroSession _highOrder;
        private HighOrderPhase _highOrderNotifiedStage;
        private long _highOrderToken;
        private HoldInterrupt _holdInterrupt;
        // Per-run cancellation shared by Press, Release and standard steps; Hold also
        // has its own signal cancelled by physical key release. Both are cancelled on Stop.
        private HoldInterrupt _runInterrupt;
        private bool _ticking;
        private bool _pinScopeActive;
        // The hook thread may deliver a release before the queued press has started
        // the activation. Remember that token briefly so StartHighOrder can consume
        // it under the same gate instead of losing the key-up.
        private readonly object _highOrderGate = new object();
        private readonly List<long> _earlyHighOrderReleases = new List<long>();
        private const int MaxEarlyReleaseTokens = 32;
        // Set on the hook thread the moment an idle high-order trigger is accepted and
        // posted to the input thread. Any further trigger arriving before that posted
        // start runs (or while a macro is running) is rejected immediately, never queued.
        private bool _highOrderStartPending;
        private long _highOrderPendingToken;
        // Per-step timing, written to the log so a slow macro can be read instead of
        // guessed at. One line per step, at millisecond resolution.
        private long _stepStartedAt;
        private string _stepLabel;
        private long _runStartedAt;
        private int _steps;
        private long _slowestMs;
        private string _slowestLabel;

        /// <summary>A step this slow is worth its own line; anything else is summarised.</summary>
        private const int SlowStepMs = 150;
        private bool _wakePosted;
        // A WinForms timer cannot go below the system timer resolution (~15.6 ms), and
        // the executor's pending queue is drained by one too. Asking for a 1 ms
        // resolution while a macro runs turns every "re-check in a millisecond" into an
        // actual millisecond: measured, a key step drops from 15 ms to ~5 ms.

        private bool _restorePending;
        private Point _restorePoint;

        public event EventHandler StateChanged;

        public MacroRunner(ActionExecutor executor, IAppHost host, Func<IList<Macro>> macros,
            Func<bool> macroLogEnabled)
        {
            _executor = executor;
            _host = host;
            _macros = macros;
            _macroLogEnabled = macroLogEnabled;
            _timer = new Timer();
            _timer.Interval = 15;
            _timer.Tick += OnTick;
        }

        public bool IsRunning
        {
            get { return _frames.Count > 0 || _highOrder != null; }
        }

        public string RunningName { get; private set; }

        /// <summary>
        /// Checks the live run rather than an earlier event snapshot. UI callbacks
        /// may arrive after a short run has already completed (or another run started).
        /// </summary>
        public bool IsRunningNamed(string name)
        {
            return !string.IsNullOrEmpty(name) && IsRunning
                && string.Equals(RunningName, name, StringComparison.CurrentCulture);
        }

        public string RunningPhase
        {
            get
            {
                lock (_highOrderGate) return _highOrder == null ? null : _highOrder.StageName;
            }
        }

        /// <summary>
        /// True only while a high-order activation is in Hold and no release has been
        /// requested yet. HotkeyManager reads this on the hook thread, so there is no
        /// UI post, timer delay, or lock held while a step is running.
        /// </summary>
        public bool IsHighOrderHolding
        {
            get
            {
                lock (_highOrderGate)
                {
                    return _highOrder != null
                        && _highOrder.Stage == HighOrderPhase.Hold
                        && !_highOrder.ReleaseRequested;
                }
            }
        }

        /// <summary>Starts the macro behind "macro.&lt;id&gt;". Returns false + reason on error.</summary>
        public bool Start(string macroActionId, out string error)
        {
            error = null;
            // One macro at a time: a second trigger while a run is in flight is
            // ignored instead of stopping (or stacking on) the current one.
            if (IsRunning)
            {
                error = "宏“" + (RunningName ?? "当前宏") + "”正在运行，结束后才能触发下一个宏。";
                return false;
            }
            try
            {
                IList<Macro> list = SnapshotMacros();
                Macro macro = MacroLibrary.FindByActionId(list, macroActionId);
                if (macro == null)
                {
                    error = "宏不存在，可能已被删除。";
                    return false;
                }
                if (macro.IsHighOrder)
                {
                    error = "高阶宏只能由快捷键触发，不能手动运行。";
                    return false;
                }
                error = MacroLibrary.ValidateNesting(list, macro);
                if (error != null) return false;
                if (macro.Steps == null || macro.Steps.Count == 0)
                {
                    error = "这个宏还没有任何动作。";
                    return false;
                }

                Frame frame = new Frame();
                frame.Macro = macro;
                frame.Steps = macro.Steps;
                frame.ReadyAt = NowMs();
                _frames.Add(frame);
                BeginRun(macro);
                // Publish the running notice and state before executing the first
                // step. OnTick runs actions synchronously on this thread, so a slow
                // first action can keep Start from returning for a long time. The
                // controls, row badge and bottom notice must not wait for that return.
                if (_host != null)
                    _host.ShowStatus("正在运行宏“" + macro.Name + "”", MInfoSeverity.Info);
                RaiseState();
                OnTick(null, EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("宏启动异常：" + ex);
                error = "宏启动失败：" + ex.Message;
                try { Stop(null, false); } catch { }
                return false;
            }
        }

        /// <summary>
        /// Called on the trigger (hook) thread. Rejects a press immediately when a
        /// macro is already running or another high-order start is already queued;
        /// only an idle activation reserves the start slot and posts once to the
        /// input thread. Never queues a press behind a running macro.
        /// </summary>
        public bool TryScheduleHighOrder(string macroActionId, long token,
            Action<string> onStarted, Action<string> onFailed, out string error)
        {
            error = null;
            if (_disposed) return false;
            ActionExecutor executor = _executor;
            if (executor == null) return false;
            lock (_highOrderGate)
            {
                if (_highOrder != null || _frames.Count > 0 || _highOrderStartPending)
                {
                    TakeEarlyHighOrderReleaseLocked(token);
                    error = "宏“" + (RunningName ?? "当前宏") + "”正在运行，结束后才能触发下一个宏。";
                    return false;
                }
                _highOrderStartPending = true;
                _highOrderPendingToken = token;
            }
            bool posted = executor.Post(delegate
            {
                RunScheduledHighOrder(macroActionId, token, onStarted, onFailed);
            }, false);
            if (!posted)
            {
                lock (_highOrderGate)
                {
                    if (_highOrderStartPending && _highOrderPendingToken == token)
                        _highOrderStartPending = false;
                    TakeEarlyHighOrderReleaseLocked(token);
                }
                return false;
            }
            return true;
        }

        private void RunScheduledHighOrder(string macroActionId, long token,
            Action<string> onStarted, Action<string> onFailed)
        {
            lock (_highOrderGate)
            {
                // A Stop/RequestStop while queued clears the reservation so the macro
                // never starts after the user asked to stop. Also do not clear a newer
                // token's reservation when this older posted callback runs late.
                if (_disposed || !_highOrderStartPending || _highOrderPendingToken != token)
                {
                    TakeEarlyHighOrderReleaseLocked(token);
                    return;
                }
                _highOrderStartPending = false;
            }
            string error;
            if (!StartHighOrder(macroActionId, token, out error))
            {
                if (!string.IsNullOrEmpty(error) && onFailed != null) onFailed(error);
                return;
            }
            if (onStarted != null) onStarted(RunningName);
        }

        /// <summary>
        /// Starts a high-order activation owned by one physical press token. The
        /// regular Start entry refuses these macros: a manual launch has no key-up
        /// to deliver the release phase.
        /// </summary>
        public bool StartHighOrder(string macroActionId, long token, out string error)
        {
            error = null;
            if (IsRunning)
            {
                // This activation never started, so an early release already recorded
                // for its token must not linger in the pending-release queue.
                lock (_highOrderGate) TakeEarlyHighOrderReleaseLocked(token);
                error = "宏“" + (RunningName ?? "当前宏") + "”正在运行，结束后才能触发下一个宏。";
                return false;
            }
            try
            {
                IList<Macro> list = SnapshotMacros();
                Macro macro = MacroLibrary.FindByActionId(list, macroActionId);
                if (macro == null)
                {
                    error = "宏不存在，可能已被删除。";
                    return false;
                }
                if (!macro.IsHighOrder)
                {
                    error = "这个动作不是高阶宏。";
                    return false;
                }
                error = MacroLibrary.ValidateNesting(list, macro);
                if (error != null) return false;
                bool earlyRelease;
                lock (_highOrderGate) earlyRelease = TakeEarlyHighOrderReleaseLocked(token);
                long now = NowMs();
                BeginRun(macro);
                HighOrderMacroSession session = new HighOrderMacroSession(macro, now);
                HoldInterrupt signal = new HoldInterrupt();
                lock (_highOrderGate)
                {
                    // A release can arrive between the take above and publishing the session.
                    if (TakeEarlyHighOrderReleaseLocked(token)) earlyRelease = true;
                    if (earlyRelease) session.RequestRelease();
                    _highOrder = session;
                    _highOrderToken = token;
                    _holdInterrupt = signal;
                }
                _highOrderNotifiedStage = session.Stage;
                RaiseState();
                OnTick(null, EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                ConfigStore.Log("高阶宏启动异常：" + ex);
                error = "高阶宏启动失败：" + ex.Message;
                try { Stop(null, false); } catch { }
                return false;
            }
        }

        private void BeginRun(Macro macro)
        {
            DetachHighOrder();
            _executed = 0;
            RunningName = macro.Name;
            // Remember where the pointer was before the first step runs; the option is
            // per macro and off by default.
            _restorePending = macro.RestoreCursor;
            if (_restorePending) _restorePoint = Cursor.Position;
            // The whole run keeps the pointer where the last pointer action put it.
            EndMacroPinScope();
            PointerPin.BeginMacro();
            _pinScopeActive = true;
            lock (_highOrderGate) { _runInterrupt = new HoldInterrupt(); }
            if (_executor != null) _executor.MacroActive = true;
            // Fresh counters for this run: they end up in one summary line.
            _steps = 0;
            _slowestMs = 0;
            _slowestLabel = null;
            PointerPin.TakeBlocked();
            if (_executor != null) _executor.ResetClickStats();
            _timer.Start();
        }

        private void DetachHighOrder()
        {
            HoldInterrupt hold, run;
            lock (_highOrderGate)
            {
                hold = _holdInterrupt;
                run = _runInterrupt;
                _highOrder = null;
                _highOrderToken = 0;
                _holdInterrupt = null;
                _runInterrupt = null;
            }
            if (hold != null) hold.Cancel();
            if (run != null) run.Cancel();
        }

        private void EndMacroPinScope()
        {
            if (!_pinScopeActive) return;
            _pinScopeActive = false;
            PointerPin.EndMacroScope();
        }

        private static long NowMs()
        {
            return Native.NowMs();
        }

        private IList<Macro> SnapshotMacros()
        {
            IList<Macro> list = _macros == null ? null : _macros();
            return list == null ? null : new List<Macro>(list);
        }

        private bool TakeEarlyHighOrderReleaseLocked(long token)
        {
            int index = _earlyHighOrderReleases.IndexOf(token);
            if (index < 0) return false;
            _earlyHighOrderReleases.RemoveAt(index);
            return true;
        }

        private void RememberEarlyHighOrderReleaseLocked(long token)
        {
            if (token == 0 || _earlyHighOrderReleases.Contains(token)) return;
            if (_earlyHighOrderReleases.Count >= MaxEarlyReleaseTokens)
                _earlyHighOrderReleases.RemoveAt(0);
            _earlyHighOrderReleases.Add(token);
        }

        /// <summary>
        /// Delivers the physical release from the low-level hook thread. It is safe to
        /// call while the input thread is inside a long Hold step: the cancellation
        /// signal wakes that step immediately, and a posted tick moves the scheduler on
        /// to its Release phase. If this token's queued press has not started yet — even
        /// while a previous activation is still finishing — its token is remembered so
        /// StartHighOrder can apply it without a lost-release race.
        /// </summary>
        public bool RequestHighOrderRelease(long token)
        {
            if (token == 0 || _disposed) return false;
            bool accepted = false;
            lock (_highOrderGate)
            {
                if (_highOrder != null && _highOrderToken == token)
                {
                    TakeEarlyHighOrderReleaseLocked(token);
                    if (_highOrder.RequestRelease())
                    {
                        if (_holdInterrupt != null) _holdInterrupt.Cancel();
                        accepted = true;
                    }
                }
                else
                {
                    // Another token's session is active right now: this token's press is
                    // still queued on the input thread and may start as soon as the current
                    // session finishes. Keep its release until StartHighOrder consumes it.
                    // Never cancel the current session's interrupts here — its release
                    // belongs to a different physical press.
                    RememberEarlyHighOrderReleaseLocked(token);
                }
            }
            if (accepted)
            {
                ActionExecutor executor = _executor;
                if (executor != null)
                {
                    executor.Post(delegate
                    {
                        if (!_disposed) OnTick(null, EventArgs.Empty);
                    }, false);
                }
            }
            return accepted;
        }

        public void Stop()
        {
            Stop(null, true);
        }

        /// <summary>
        /// Callable from any thread (UI stop button, hotkey cancel, engine switch).
        /// Cancels active step waits synchronously to wake them, then runs Stop on the
        /// input thread so timer and frame state are never touched cross-thread.
        /// </summary>
        public void RequestStop(string reason = null, bool notify = false)
        {
            if (_disposed) return;
            lock (_highOrderGate)
            {
                _highOrderStartPending = false;
                if (_runInterrupt != null) _runInterrupt.Cancel();
                if (_holdInterrupt != null) _holdInterrupt.Cancel();
            }
            ActionExecutor executor = _executor;
            if (executor == null || executor.IsOwnThread)
            {
                Stop(reason, notify);
                return;
            }
            executor.Post(delegate
            {
                if (!_disposed) Stop(reason, notify);
            }, false);
        }

        private void Stop(string reason, bool notify)
        {
            lock (_highOrderGate)
            {
                _highOrderStartPending = false;
                if (_runInterrupt != null) _runInterrupt.Cancel();
                if (_holdInterrupt != null) _holdInterrupt.Cancel();
            }
            bool wasRunning = IsRunning || _pinScopeActive;
            _frames.Clear();
            _timer.Stop();
            DetachHighOrder();
            if (wasRunning && _runStartedAt != 0)
            {
                LogRunSummary(RunningName ?? "宏", "（手动停止）");
                _runStartedAt = 0;
            }
            _steps = 0;
            _slowestMs = 0;
            _slowestLabel = null;
            RunningName = null;
            if (wasRunning && _executor != null)
            {
                try { _executor.CancelPendingForRun(_runInterrupt, _holdInterrupt); } catch { }
            }
            // Drop the macro pointer pin before anything else moves the cursor back.
            EndMacroPinScope();
            ModifierGuard.Reconcile("宏停止");
            if (_executor != null) _executor.MacroActive = false;
            if (!wasRunning) return;
            RestorePointer();
            RaiseState();
            if (notify && reason != null && _host != null)
                _host.ShowStatus(reason, MInfoSeverity.Info);
        }

        /// <summary>
        /// Puts the cursor back once the run ends, however it ends (finished,
        /// stopped by the user, or aborted by the step cap).
        /// </summary>
        private void RestorePointer()
        {
            if (!_restorePending) return;
            _restorePending = false;
            Native.SetCursorPos(_restorePoint.X, _restorePoint.Y);
        }

        /// <summary>
        /// Runs the next step now instead of at the next 15 ms tick. The executor
        /// raises this as soon as a deferred mouse action has finished.
        /// </summary>
        internal void Wake()
        {
            if (_disposed) return;
            if (_executor != null && !_executor.IsOwnThread)
            {
                _executor.Post(delegate { Wake(); }, false);
                return;
            }
            OnTick(null, EventArgs.Empty);
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (_ticking || _disposed) return;
            if (_executor != null && !_executor.IsOwnThread)
            {
                _executor.Post(delegate { OnTick(null, EventArgs.Empty); }, false);
                return;
            }
            _ticking = true;
            try
            {
                OnTickCore();
            }
            catch (Exception ex)
            {
                ConfigStore.Log("宏调度异常，已安全停止：" + ex);
                try { Stop("宏运行出现异常，已停止：" + ex.Message, true); }
                catch (Exception stopEx) { ConfigStore.Log("宏异常收尾失败：" + stopEx); }
            }
            finally
            {
                _ticking = false;
            }
        }

        private void OnTickCore()
        {
            long now = NowMs();
            if (_highOrder != null && _frames.Count == 0 && !ContinueHighOrder(now)) return;
            if (_frames.Count == 0)
            {
                if (_highOrder == null) _timer.Stop();
                return;
            }
            int guard = 0;
            while (_frames.Count > 0 && guard++ < 8)
            {
                // A physical release no longer waits for the rest of this Hold round.
                // Waking the current step only stops the input that is in progress; the
                // check here also drops the remaining steps, their delays and repeats.
                if (_highOrder != null && _highOrder.Stage == HighOrderPhase.Hold)
                {
                    HoldInterrupt signal = _holdInterrupt;
                    if (signal != null && signal.IsCancellationRequested)
                    {
                        if (_executor != null && _executor.FinishCancelledHold())
                        {
                            RequestFastWake();
                            return;
                        }
                        _frames.Clear();
                        _executed = 0;
                        _stepLabel = null;
                        _highOrder.AbortInFlightHold();
                        now = NowMs();
                        if (!ContinueHighOrder(now)) return;
                        continue;
                    }
                }
                Frame frame = _frames[_frames.Count - 1];

                // A step that deferred part of its work (a click with modifiers) is not
                // done yet. Neither the next step nor the end of the macro may run
                // before it lands: restoring the pointer under a click that has not
                // happened yet was exactly the "last click applies at the very end"
                // bug, and the delay has to start counting from the real end of the
                // step, not from the moment it was handed over.
                if (frame.WaitingStep)
                {
                    if (_executor != null && _executor.Busy)
                    {
                        // The step's strokes are still in flight. A timer tick would
                        // cost 10-16 ms (WM_TIMER floor), so the re-check is posted.
                        RequestFastWake();
                        return;
                    }
                    frame.WaitingStep = false;
                    frame.ReadyAt = now + frame.PendingDelay;
                    if (_stepLabel != null)
                    {
                        long took = Elapsed(_stepStartedAt);
                        _steps++;
                        if (took > _slowestMs)
                        {
                            _slowestMs = took;
                            _slowestLabel = _stepLabel;
                        }
                        // A normal step is a millisecond or two; only the slow ones are
                        // worth a line of their own, the timings are summarised at the end.
                        if (took >= SlowStepMs)
                        {
                            if (MacroLogEnabled)
                                ConfigStore.Log("宏步骤 " + _stepLabel + " 用时 " + took + "ms（偏慢）");
                        }
                        _stepLabel = null;
                    }
                }

                // DelayMs is the wait AFTER the step that just ran. It also applies
                // when that was the last execution of this frame: a one-step macro
                // with a five-second delay must stay active for five seconds, and a
                // child macro's trailing wait must finish before its parent resumes.
                // Checking ReadyAt only after completion used to discard precisely
                // that trailing wait (and the parent's DelayAfterChild on removal).
                if (now < frame.ReadyAt)
                {
                    int remaining = (int)(frame.ReadyAt - now);
                    SetTick(remaining > 15 ? 15 : (remaining < 1 ? 1 : remaining));
                    return;
                }

                if (frame.Index >= frame.Steps.Count)
                {
                    _frames.RemoveAt(_frames.Count - 1);
                    if (_frames.Count > 0)
                    {
                        Frame parent = _frames[_frames.Count - 1];
                        parent.AwaitingChild = false;
                        parent.ReadyAt = now + parent.DelayAfterChild;
                    }
                    else
                    {
                        if (_highOrder != null)
                        {
                            _highOrder.CompletePhase();
                            if (!ContinueHighOrder(now)) return;
                            continue;
                        }
                        FinishRun(false);
                        return;
                    }
                    continue;
                }
                if (_executed >= MaxExecutedSteps)
                {
                    Stop("宏执行的步数过多，已自动停止。", true);
                    return;
                }
                MacroStep step = frame.Steps[frame.Index];
                if (step == null)
                {
                    frame.Index++;
                    continue;
                }
                if (frame.Remaining <= 0) frame.Remaining = Math.Max(1, step.Count);

                if (ActionCatalog.IsMacroActionId(step.Action))
                {
                    IList<Macro> list = SnapshotMacros();
                    Macro child = MacroLibrary.FindByActionId(list, step.Action);
                    if (child == null)
                    {
                        if (_host != null) _host.ShowStatus("宏动作不存在，已跳过这一步。", MInfoSeverity.Error);
                        frame.Index++;
                        frame.Remaining = 0;
                        frame.ReadyAt = now + Math.Max(0, step.DelayMs);
                        continue;
                    }
                    if (_frames.Count >= MaxFrames || IsInStack(child.Id))
                    {
                        Stop("宏的嵌套出现循环或层数过深，已停止。", true);
                        return;
                    }
                    if (child.IsHighOrder)
                    {
                        Stop("高阶宏不能嵌套在其他宏中，已停止。", true);
                        return;
                    }
                    if (child.StepCount == 0)
                    {
                        Stop("子宏“" + child.Name + "”没有任何步骤，已停止。", true);
                        return;
                    }
                    frame.Remaining--;
                    if (frame.Remaining <= 0)
                    {
                        frame.Index++;
                        frame.Remaining = 0;
                    }
                    frame.AwaitingChild = true;
                    frame.DelayAfterChild = Math.Max(0, step.DelayMs);
                    Frame nested = new Frame();
                    nested.Macro = child;
                    nested.Steps = child.Steps;
                    nested.ReadyAt = now;
                    // Pushing a child frame also spends budget so pure call frames
                    // cannot spin without ever executing a leaf step.
                    _executed++;
                    if (_executed > MaxExecutedSteps)
                    {
                        Stop("宏执行的步数过多，已自动停止。", true);
                        return;
                    }
                    _frames.Add(nested);
                    continue;
                }

                _executed++;
                if (_runStartedAt == 0) _runStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _stepStartedAt = System.Diagnostics.Stopwatch.GetTimestamp();
                _stepLabel = (frame.Index + 1) + "/" + frame.Steps.Count + " "
                    + step.Action + DescribeParam(step.Param);
                HoldInterrupt holdSignal = _highOrder != null && _highOrder.Stage == HighOrderPhase.Hold
                    ? _holdInterrupt : _runInterrupt;
                if (_executor != null)
                    _executor.ExecuteAction(step.Action, step.Param, step.HoldMs, holdSignal);
                frame.WaitingStep = true;
                frame.PendingDelay = Math.Max(0, step.DelayMs);
                frame.Remaining--;
                if (frame.Remaining <= 0)
                {
                    frame.Index++;
                    frame.Remaining = 0;
                }
            }
        }

        /// <summary>Polls the high-order scheduler and starts its next phase or arranges the wake-up.</summary>
        private bool ContinueHighOrder(long now)
        {
            HighOrderMacroSession session = _highOrder;
            if (session == null) return false;
            IList<MacroStep> steps;
            int waitMs;
            HighOrderPoll poll = session.Poll(now, out steps, out waitMs);
            if (poll == HighOrderPoll.Start)
            {
                Frame root = new Frame();
                root.Macro = session.Macro;
                root.Steps = steps;
                root.ReadyAt = now;
                _frames.Add(root);
                // Every press, hold round and release gets its own 10,000-step budget.
                _executed = 0;
                _timer.Start();
                _highOrderNotifiedStage = session.Stage;
                RaiseState();
                return true;
            }
            if (poll == HighOrderPoll.Wait)
            {
                // The end of the press phase changes the visible phase to hold even
                // while the 450 ms wait is still running. Notify that edge once, not
                // on every 15 ms timer tick or every completed hold round.
                if (_highOrderNotifiedStage != session.Stage)
                {
                    _highOrderNotifiedStage = session.Stage;
                    RaiseState();
                }
                if (waitMs < 0)
                {
                    // No hold phase: wait for the release event, with no polling timer.
                    _timer.Stop();
                    SetTick(15);
                }
                else
                {
                    SetTick(waitMs > 15 ? 15 : (waitMs < 1 ? 1 : waitMs));
                    _timer.Start();
                }
                return false;
            }
            FinishRun(true);
            return false;
        }

        /// <summary>Ends the whole activation after its final phase, standard or high-order.</summary>
        private void FinishRun(bool highOrder)
        {
            DetachHighOrder();
            _timer.Stop();
            SetTick(15);
            // Release the pin *before* the pointer goes back, otherwise the restore
            // move itself would be swallowed by our own pin.
            EndMacroPinScope();
            ModifierGuard.Reconcile("宏结束");
            if (_executor != null) _executor.MacroActive = false;
            string finishedName = RunningName;
            RunningName = null;
            RestorePointer();
            RaiseState();
            if (_runStartedAt != 0)
            {
                LogRunSummary(finishedName, "");
                _runStartedAt = 0;
                _steps = 0;
                _slowestMs = 0;
                _slowestLabel = null;
            }
            if (_host != null) _host.ShowStatus(highOrder ? "高阶宏执行完毕。" : "宏执行完毕。", MInfoSeverity.Success);
        }

        /// <summary>Milliseconds since a <see cref="System.Diagnostics.Stopwatch"/> tick.</summary>
        private static long Elapsed(long startedAt)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            return (now - startedAt) * 1000 / System.Diagnostics.Stopwatch.Frequency;
        }

        private bool MacroLogEnabled
        {
            get { return _macroLogEnabled != null && _macroLogEnabled(); }
        }

        private void LogRunSummary(string name, string suffix)
        {
            if (!MacroLogEnabled) return;
            ConfigStore.Log(RunSummary(name) + suffix);
        }

        /// <summary>Short param text for the log, never a whole coordinate list.</summary>
        private static string DescribeParam(string param)
        {
            if (string.IsNullOrEmpty(param)) return "";
            if (param.Length <= 24) return " " + param;
            return " " + param.Substring(0, 24) + "…";
        }

        /// <summary>
        /// One line for a whole run: how long it took, what it did, how fast the steps
        /// were, and the few numbers that matter when a macro misbehaves. Per-step and
        /// per-click lines were written for every run before; that is what made the log
        /// grow to megabytes, and a large log is slow to append to (antivirus re-reads
        /// it), which then disturbed the very macro it was recording.
        /// </summary>
        private string RunSummary(string name)
        {
            StringBuilder text = new StringBuilder();
            text.Append("宏完成 “").Append(name ?? "宏").Append("” 总用时 ")
                .Append(Elapsed(_runStartedAt)).Append("ms，步骤 ").Append(_steps);
            if (_slowestMs > 0)
            {
                text.Append("，最慢 ").Append(_slowestLabel ?? "?").Append(" ").Append(_slowestMs).Append("ms");
            }
            string clicks = _executor == null ? "" : _executor.ClickStatsText();
            if (clicks.Length > 0) text.Append("，").Append(clicks);
            int blocked = PointerPin.TakeBlocked();
            if (blocked > 0) text.Append("，指针拦截 ").Append(blocked).Append(" 次鼠标移动");
            return text.ToString();
        }

        /// <summary>Adjusts the tick so a busy wait costs ~1 ms, not a full timer period.</summary>
        /// <summary>Re-runs a tick on the next message turn, ~1 ms later, not 10-16 ms.</summary>
        private void RequestFastWake()
        {
            if (_wakePosted || _disposed) return;
            ActionExecutor executor = _executor;
            if (executor == null) return;
            _wakePosted = true;
            executor.Post(delegate
            {
                _wakePosted = false;
                if (_disposed || _frames.Count == 0) return;
                Native.SleepPrecise(1);
                OnTick(null, EventArgs.Empty);
            }, false);
        }

        private void SetTick(int milliseconds)
        {
            if (milliseconds < 1) milliseconds = 1;
            if (_timer.Interval == milliseconds) return;
            _timer.Interval = milliseconds;
        }

        private bool IsInStack(string macroId)
        {
            for (int i = 0; i < _frames.Count; i++)
            {
                Macro m = _frames[i].Macro;
                if (m != null && string.Equals(m.Id, macroId, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private void RaiseState()
        {
            EventHandler handler = StateChanged;
            if (handler != null) handler(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            if (_disposed) return;
            lock (_highOrderGate)
            {
                if (_runInterrupt != null) _runInterrupt.Cancel();
                if (_holdInterrupt != null) _holdInterrupt.Cancel();
            }
            if (_executor != null && !_executor.IsOwnThread)
            {
                _executor.Post(delegate { Dispose(); }, false);
                return;
            }
            _disposed = true;
            _frames.Clear();
            DetachHighOrder();
            EndMacroPinScope();
            if (_executor != null) _executor.MacroActive = false;
            _timer.Stop();
            _timer.Tick -= OnTick;
            _timer.Dispose();
        }
    }
}
