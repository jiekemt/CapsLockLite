using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal sealed class KeyboardEventArgs : EventArgs
    {
        public Keys Key { get; private set; }
        public bool IsDown { get; private set; }
        public bool IsUp { get; private set; }
        public bool IsInjected { get; private set; }
        public uint ScanCode { get; private set; }

        public KeyboardEventArgs(Keys key, bool isDown, bool isUp, bool injected, uint scanCode)
        {
            Key = key;
            IsDown = isDown;
            IsUp = isUp;
            IsInjected = injected;
            ScanCode = scanCode;
        }
    }

    internal sealed class KeyboardHook : IDisposable
    {
        private Native.LowLevelKeyboardProc _proc;
        private IntPtr _hook = IntPtr.Zero;

        public event Func<KeyboardEventArgs, bool> KeyEvent;
        public bool ProcessInjected { get; set; }
        public int LastError { get; private set; }

        public bool IsInstalled
        {
            get { return _hook != IntPtr.Zero; }
        }

        public bool Install()
        {
            if (_hook != IntPtr.Zero) return true;
            _proc = HookCallback;
            IntPtr module = Native.GetModuleHandle(null);
            _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, module, 0);
            if (_hook == IntPtr.Zero)
            {
                LastError = Marshal.GetLastWin32Error();
                ConfigStore.Log("安装键盘钩子失败，Win32 错误码：" + LastError);
                return false;
            }
            return true;
        }

        public void Uninstall()
        {
            if (_hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && KeyEvent != null)
                {
                    Native.KBDLLHOOKSTRUCT data = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    bool injected = (data.flags & Native.LLKHF_INJECTED) != 0;
                    bool ourOwn = injected && data.dwExtraInfo == Native.SyntheticMarker;
                    if (!ourOwn && (!injected || ProcessInjected))
                    {
                        int msg = wParam.ToInt32();
                        bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
                        bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
                        Keys key = (Keys)data.vkCode;
                        // Numpad Enter arrives as VK_RETURN too; only the E0 flag
                        // separates it from the main Enter. Give it LineFeed (10) so
                        // the two physical keys can carry different shortcuts.
                        if (data.vkCode == 0x0D && (data.flags & Native.LLKHF_EXTENDED) != 0)
                            key = Keys.LineFeed;
                        KeyboardEventArgs args = new KeyboardEventArgs(key, down, up, injected, data.scanCode);
                        if (KeyEvent(args))
                            return new IntPtr(1);
                    }
                }
            }
            catch (Exception ex)
            {
                ConfigStore.Log("键盘钩子回调异常：" + ex);
            }
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            Uninstall();
            _proc = null;
        }
    }

    internal sealed class HotkeyManager : IDisposable
    {
        private readonly KeyboardHook _hook = new KeyboardHook();
        private readonly MouseHook _mouseHook = new MouseHook();
        private readonly HashSet<Keys> _physicalModifiers = new HashSet<Keys>();
        private readonly HashSet<Keys> _swallowedModifiers = new HashSet<Keys>();
        private readonly HashSet<Keys> _downKeys = new HashSet<Keys>();
        private readonly HashSet<Keys> _swallowedKeys = new HashSet<Keys>();
        // A key whose down was handed to the target while a high-order Hold was
        // active owns its repeats and up until that physical press ends, even if Hold
        // ends first. Re-swallowing them would leave the target's key held down.
        private readonly HashSet<Keys> _passedThroughKeys = new HashSet<Keys>();
        private readonly HashSet<Keys> _heldBeforeCaps = new HashSet<Keys>();
        private readonly HashSet<Keys> _suppressedModifiers = new HashSet<Keys>();
        // Mouse buttons the Caps layer already consumed. Their up event must be
        // swallowed too, otherwise the target sees an unmatched button release.
        private readonly HashSet<Keys> _swallowedMouseButtons = new HashSet<Keys>();
        private readonly HashSet<Keys> _passedThroughMouseButtons = new HashSet<Keys>();
        // Wheel messages arrive in arbitrary deltas (a precision touchpad sends
        // many small ones); accumulate until a whole 120 notch is reached so one
        // gesture fires one action instead of dozens.
        private int _wheelAccum;
        private int _wheelSign;
        /// <summary>Sanity bound for a stuck device, not a speed limit.</summary>
        private const int MaxNotchesPerMessage = 50;
        private DateTime _wheelAt;
        // Chord keys that are physically down. Every one of them keeps its key
        // down on the target's behalf (a real keyboard never releases a key just
        // because another one was pressed), while only the newest one owns the
        // auto-repeat. This is what lets a game keep "forward" held while the
        // player taps "left" and "right".
        private sealed class ChordEntry
        {
            public Keys Key;
            public KeyMapping Mapping;
            public bool HeldOnTarget;
        }

        private readonly List<ChordEntry> _chordEntries = new List<ChordEntry>();
        private Timer _repeatTimer;
        private KeyMapping _repeatMapping;
        private Keys _repeatKey;
        private bool _repeatGlobal;
        private readonly System.Diagnostics.Stopwatch _repeatClock = new System.Diagnostics.Stopwatch();
        private long _repeatNextMs;
        private bool _repeatPrecise;
        private bool _repeatPhysical;
        private const int RepeatDelayMs = 450;
        private const int RepeatIntervalMs = 33;
        // Win+Space needs a visible hold so the Windows input switcher shows up
        // as confirmation that the double-tap action fired.
        private const int ImeSwitchHoldMs = 300;
        private AppSettings _settings;
        private IntPtr _owner;
        private bool _capsDown;
        private bool _capsChordUsed;
        private long _highOrderSequence;
        private long _highOrderToken;
        private Keys _highOrderKey = Keys.None;
        // Set after the runner is built. True only during a live high-order Hold;
        // read directly on the hook thread (no UI post or timer-shaped window).
        private volatile Func<bool> _highOrderHoldProbe;
        // The first clean Caps tap waits for a second tap within LongPressMs
        // (now the double-tap window) before it performs TapAction.
        private DateTime _lastCapsTapAt = DateTime.MinValue;
        private bool _running;
        private bool _pausedForDialog;
        private string _lastIssueReport = "";
        private bool _mouseHookReported;
        private volatile bool _processInjected;
        // Snapshot of _physicalModifiers for ModifierGuard: that class runs on another
        // thread, and a HashSet must not be read while the hook thread writes it.
        private volatile int _physicalModifierMask;
        private DispatcherThread _thread;
        private bool _disposed;

        // The active shortcut list and its lookup table are rebuilt only when the
        // foreground program or the settings change, not on every key event.
        private sealed class CapsCacheState
        {
            public readonly AppSettings Settings;
            public readonly int Version;
            public CapsCacheState(AppSettings settings, int version)
            {
                Settings = settings;
                Version = version;
            }
        }
        private volatile CapsCacheState _capsState;
        private int _capsNextVersion;
        private int _capsCacheVersion = -1;
        private string _capsCacheProcess = "";
        private Dictionary<int, KeyMapping> _capsLookup;

        /// <summary>
        /// Marschal to the UI thread for the few things a hook callback cannot do
        /// itself (the coordinate picker opens/closes windows). Set by the form.
        /// </summary>
        internal Action<Action> UiPost;

        private DispatcherThread Thread
        {
            get
            {
                if (_thread == null) _thread = new DispatcherThread("CapsLockLite.Hooks");
                return _thread;
            }
        }

        /// <summary>
        /// The timer needs a message loop, so it is created on the hook thread the
        /// first time a repeat starts rather than in the constructor.
        /// </summary>
        private Timer RepeatTimer
        {
            get
            {
                if (_repeatTimer == null)
                {
                    _repeatTimer = new Timer();
                    _repeatTimer.Interval = RepeatDelayMs;
                    _repeatTimer.Tick += RepeatTick;
                }
                return _repeatTimer;
            }
        }

        private void PostToUi(Action work)
        {
            Action<Action> post = UiPost;
            if (post != null)
            {
                post(work);
                return;
            }
            work();
        }

        public event Action<KeyMapping> ActionTriggered;
        public event Action<string, MInfoSeverity> StatusChanged;

        /// <summary>
        /// input.keys in hold mode: one key-down at press, repeated key-downs for
        /// auto-repeat, one key-up at release. Other repeatable actions keep firing
        /// discrete executions through ActionTriggered.
        /// </summary>
        public event Action<KeyMapping> HoldStarted;
        public event Action<KeyMapping> HoldRepeated;
        public event Action<KeyMapping> HoldEnded;

        /// <summary>
        /// A high-order binding is driven by its own press/release token. It does not
        /// use auto-repeat: the runner schedules its 450/33 ms hold beats. The release
        /// must still arrive after Caps was let go or the mapping was removed.
        /// </summary>
        public event Action<KeyMapping, long> HighOrderPressed;
        public event Action<long> HighOrderReleased;
        public event Action HighOrderCanceled;

        internal Func<bool> HighOrderHoldProbe
        {
            get { return _highOrderHoldProbe; }
            set { _highOrderHoldProbe = value; }
        }

        public bool IsRunning { get { return _running; } }
        public bool ProcessInjected
        {
            get { return _processInjected; }
            set
            {
                _processInjected = value;
                if (_thread == null) return;
                _thread.Post(delegate { _hook.ProcessInjected = value; });
            }
        }

        public HotkeyManager(AppSettings settings, IntPtr owner)
        {
            _settings = settings;
            _capsState = new CapsCacheState(settings, 0);
            _owner = owner;
            _hook.KeyEvent += OnHookKey;
            _mouseHook.MouseEvent += OnHookMouse;
            // The guard needs to know whether a modifier is physically held before it
            // releases one, otherwise it would fight a hand that is really pressing it.
            ModifierGuard.RegisterPhysicalHeldProvider(IsPhysicallyHeldForGuard);
        }

        private const int MaskLeftCtrl = 1;
        private const int MaskRightCtrl = 2;
        private const int MaskLeftShift = 4;
        private const int MaskRightShift = 8;
        private const int MaskLeftAlt = 16;
        private const int MaskRightAlt = 32;
        private const int MaskLeftWin = 64;
        private const int MaskRightWin = 128;

        /// <summary>Called from the hook thread whenever a modifier goes down or up.</summary>
        private void UpdatePhysicalModifierMask()
        {
            int mask = 0;
            if (_physicalModifiers.Contains(Keys.LControlKey)) mask |= MaskLeftCtrl;
            if (_physicalModifiers.Contains(Keys.RControlKey)) mask |= MaskRightCtrl;
            if (_physicalModifiers.Contains(Keys.LShiftKey)) mask |= MaskLeftShift;
            if (_physicalModifiers.Contains(Keys.RShiftKey)) mask |= MaskRightShift;
            if (_physicalModifiers.Contains(Keys.LMenu)) mask |= MaskLeftAlt;
            if (_physicalModifiers.Contains(Keys.RMenu)) mask |= MaskRightAlt;
            if (_physicalModifiers.Contains(Keys.LWin)) mask |= MaskLeftWin;
            if (_physicalModifiers.Contains(Keys.RWin)) mask |= MaskRightWin;
            _physicalModifierMask = mask;
        }

        private bool IsPhysicallyHeldForGuard(Keys key)
        {
            int mask = _physicalModifierMask;
            switch (key)
            {
                case Keys.LControlKey: return (mask & MaskLeftCtrl) != 0;
                case Keys.RControlKey: return (mask & MaskRightCtrl) != 0;
                case Keys.ControlKey: return (mask & (MaskLeftCtrl | MaskRightCtrl)) != 0;
                case Keys.LShiftKey: return (mask & MaskLeftShift) != 0;
                case Keys.RShiftKey: return (mask & MaskRightShift) != 0;
                case Keys.ShiftKey: return (mask & (MaskLeftShift | MaskRightShift)) != 0;
                case Keys.LMenu: return (mask & MaskLeftAlt) != 0;
                case Keys.RMenu: return (mask & MaskRightAlt) != 0;
                case Keys.Menu: return (mask & (MaskLeftAlt | MaskRightAlt)) != 0;
                case Keys.LWin: return (mask & MaskLeftWin) != 0;
                case Keys.RWin: return (mask & MaskRightWin) != 0;
                default: return false;
            }
        }

        /// <summary>
        /// Sends one key transition to the system. Replaced in self-tests so a
        /// simulated sequence never types into the real desktop.
        /// </summary>
        internal Action<Keys, bool> SendKeyState = delegate(Keys key, bool up) { InputPipeline.SendKeyState(key, up); };

        /// <summary>
        /// Modifiers pressed before CapsLock were already delivered to the target
        /// window. Once the Caps layer owns the keyboard they must stop acting on
        /// it: a Caps+Alt+Q binding that sends F4 would otherwise reach the target
        /// as Alt+F4 and close it. Synthesize an up for each such modifier and
        /// remember it so the matching physical key-up is swallowed instead of
        /// sending a second up.
        /// </summary>
        private void SuppressHeldModifiers()
        {
            foreach (Keys key in _physicalModifiers)
            {
                // Modifiers pressed while Caps was already down were never passed
                // on to the target, so they have nothing to release.
                if (_swallowedModifiers.Contains(key)) continue;
                if (!_suppressedModifiers.Add(key)) continue;
                SendKeyState(key, true);
            }
        }

        /// <summary>
        /// Puts a modifier that is still physically held back into the target now
        /// that the Caps layer is done with it. Modifiers released during the
        /// chord were already dropped from the set by HandleModifier, so their
        /// key-up is the only thing the target has to see.
        /// </summary>
        private void RestoreSuppressedModifiers()
        {
            foreach (Keys key in _suppressedModifiers)
            {
                // The physical key-up is what removes the entry, so a key still in
                // the set is still held by the user even though GetAsyncKeyState
                // reports the up we synthesized for the target. Restoring its down
                // also hands ownership of its later repeats and up back to the target.
                if (!_physicalModifiers.Contains(key)) continue;
                _swallowedModifiers.Remove(key);
                SendKeyState(key, false);
            }
            _suppressedModifiers.Clear();
        }

        public void UpdateSettings(AppSettings settings)
        {
            // The hook thread reads the newest settings and cache state on its next
            // event. Replacing the state also bumps the cache version, so an edited
            // list is picked up even when the AppSettings object is reused in place.
            _settings = settings;
            _capsNextVersion++;
            _capsState = new CapsCacheState(settings, _capsNextVersion);
        }

        public void UpdateOwner(IntPtr owner)
        {
            _owner = owner;
        }

        /// <summary>
        /// Installs the hooks on the hook thread and waits until they are in place.
        /// Everything below this line runs on that thread.
        /// </summary>
        public bool Start()
        {
            if (_settings == null || !_settings.Enabled) return false;
            bool started = false;
            Thread.Send(delegate { started = StartCore(); });
            return started;
        }

        private bool StartCore()
        {
            if (_running) return true;
            if (_settings == null || !_settings.Enabled) return false;
            _hook.ProcessInjected = _processInjected;
            ResetState();

            if (!_hook.Install())
            {
                RaiseStatus("键盘钩子安装失败。请尝试以管理员身份运行，或检查安全软件。",
                    MInfoSeverity.Error);
                return false;
            }

            // The mouse hook stays installed for as long as the layer runs. It used to
            // follow Caps because nothing else needed it, but it is also the only way
            // to see that this app's own click has really been handed on: with the hook
            // only present while Caps was held, a macro's Ctr+click had no delivery
            // signal and had to rely on a timer, which is what let the modifier come up
            // before the click occasionally. A refused mouse hook only costs the mouse
            // triggers and that signal, so it must not stop the app.
            EnsureMouseHook();
            _running = true;
            ReportConflicts();
            return true;
        }

        public void Stop()
        {
            if (_thread == null)
            {
                _running = false;
                return;
            }
            _thread.Send(delegate { StopCore(); });
        }

        private void StopCore()
        {
            if (!_running && !_hook.IsInstalled && !_mouseHook.IsInstalled)
            {
                ResetState();
                ModifierGuard.ReleaseAll("引擎停止");
                return;
            }
            _hook.Uninstall();
            _mouseHook.Uninstall();
            _running = false;
            ResetState();
            // No bookkeeping happens after this point, so this is the last chance to
            // let go of a modifier this app pressed.
            ModifierGuard.ReleaseAll("引擎停止");
        }

        public void PauseForDialog()
        {
            if (_pausedForDialog) return;
            _pausedForDialog = true;
            Stop();
        }

        public void ResumeAfterDialog()
        {
            if (!_pausedForDialog) return;
            _pausedForDialog = false;
            if (_settings != null && _settings.Enabled) Start();
        }

        /// <summary>
        /// Global hotkeys are no longer registered: only the Caps layer is
        /// supported, so a WM_HOTKEY never belongs to this app. The entry point
        /// stays so WndProc keeps one uniform message path.
        /// </summary>
        public bool HandleHotkeyMessage(int id)
        {
            return false;
        }

        private static bool IsHoldMode(KeyMapping mapping)
        {
            return mapping != null && mapping.TriggerMode == "hold" && ActionCatalog.IsRepeatable(mapping.Action);
        }

        /// <summary>
        /// input.keys can be held like a physical key. Cursor moves and other
        /// repeatable actions stay "repeat the action" because there is no key to
        /// hold in the target application.
        /// </summary>
        private static bool IsPhysicalHold(KeyMapping mapping)
        {
            return IsHoldMode(mapping) && mapping.Action == "input.keys";
        }

        private void StartRepeat(KeyMapping mapping, Keys key, bool global)
        {
            if (mapping == null || key == Keys.None || !IsHoldMode(mapping)) return;
            // Only the repeat moves to the new key; a key that is still physically
            // down keeps its hold on the target.
            StopRepeatOnly();
            _repeatMapping = mapping;
            _repeatKey = key;
            _repeatGlobal = global;
            _repeatPhysical = IsPhysicalHold(mapping);
            RepeatTimer.Interval = RepeatDelayMs;
            RepeatTimer.Start();
        }

        private void RepeatTick(object sender, EventArgs e)
        {
            if (_repeatMapping == null)
            {
                StopRepeat();
                return;
            }
            if (_repeatGlobal)
            {
                if ((Native.GetAsyncKeyState((int)_repeatKey) & 0x8000) == 0)
                {
                    StopRepeat();
                    return;
                }
            }
            else if (!_capsDown || !_downKeys.Contains(_repeatKey))
            {
                StopRepeat();
                return;
            }

            if (_repeatPrecise)
            {
                long now = _repeatClock.ElapsedMilliseconds;
                if (now + 1 < _repeatNextMs) return;
                _repeatNextMs += RepeatIntervalMs;
                if (_repeatNextMs <= now) _repeatNextMs = now + RepeatIntervalMs;
            }

            KeyMapping mapping = _repeatMapping;
            if (!mapping.Enabled)
            {
                // The user disabled the binding while holding it: release the key
                // so it cannot stay stuck down in the target application.
                StopRepeat();
                return;
            }

            if (_repeatPhysical)
            {
                if (HoldRepeated != null) HoldRepeated(mapping);
            }
            else if (ActionTriggered != null)
            {
                ActionTriggered(mapping);
            }

            if (!_repeatPrecise)
            {
                // A WinForms timer cannot resolve 33 ms: the system tick is about
                // 15.6 ms, so Interval=33 effectively becomes 46.8 ms (21 repeats
                // per second). Ask for a 1 ms clock and drive the cadence from a
                // stopwatch instead; the timer just wakes us often enough.
                EnterPreciseRepeat();
            }
        }

        private void EnterPreciseRepeat()
        {
            _repeatPrecise = true;
            Native.TimeBeginPeriod(1);
            _repeatClock.Restart();
            _repeatNextMs = RepeatIntervalMs;
            if (_repeatTimer != null) _repeatTimer.Interval = 1;
        }

        private void LeavePreciseRepeat()
        {
            if (!_repeatPrecise) return;
            _repeatPrecise = false;
            _repeatClock.Stop();
            Native.TimeEndPeriod(1);
            if (_repeatTimer != null) _repeatTimer.Interval = RepeatDelayMs;
        }

        private void StopRepeat()
        {
            KeyMapping held = _repeatMapping;
            bool physical = _repeatPhysical;
            StopRepeatOnly();

            // Release a physically held key exactly once, no matter which path
            // stopped the repeat (focus loss, disable, dispose).
            if (physical && held != null && HoldEnded != null) HoldEnded(held);
        }

        /// <summary>
        /// Stops the auto-repeat but deliberately keeps the held key down: the
        /// newest chord key takes over the repeat while older keys stay pressed.
        /// </summary>
        private void StopRepeatOnly()
        {
            if (_repeatTimer != null) _repeatTimer.Stop();
            LeavePreciseRepeat();
            _repeatPhysical = false;
            _repeatMapping = null;
            _repeatKey = Keys.None;
            _repeatGlobal = false;
        }

        private ChordEntry FindChord(Keys key)
        {
            for (int i = 0; i < _chordEntries.Count; i++)
            {
                if (_chordEntries[i].Key == key) return _chordEntries[i];
            }
            return null;
        }

        /// <summary>
        /// Releases the key that one chord entry holds down in the target. Called
        /// when the user lifts that physical key, or when Caps/the app lets go.
        /// </summary>
        private void ReleaseChordHold(ChordEntry entry)
        {
            if (entry == null || !entry.HeldOnTarget) return;
            entry.HeldOnTarget = false;
            if (HoldEnded != null) HoldEnded(entry.Mapping);
        }

        /// <summary>Ends the whole Caps layer: repeat stops, every held key goes up.</summary>
        private void ReleaseAllChords()
        {
            // The repeat is just a view of a chord entry; the entry owns the hold,
            // so releasing through both would send the key-up twice.
            StopRepeatOnly();
            for (int i = _chordEntries.Count - 1; i >= 0; i--)
            {
                ReleaseChordHold(_chordEntries[i]);
            }
            _chordEntries.Clear();
        }

        /// <summary>
        /// Starts the output for one chord key. The previous key is NOT released:
        /// it stays down in the target (games rely on that for simultaneous
        /// movement) and only gives up the auto-repeat.
        /// </summary>
        private void DeliverChord(Keys key, KeyMapping mapping)
        {
            if (mapping == null) return;
            StopRepeatOnly();
            if (IsHighOrderMapping(mapping))
            {
                if (_highOrderToken != 0) return;
                _highOrderToken = ++_highOrderSequence;
                _highOrderKey = key;
                if (HighOrderPressed != null) HighOrderPressed(mapping, _highOrderToken);
                return;
            }

            ChordEntry entry = FindChord(key);
            if (entry == null)
            {
                entry = new ChordEntry();
                entry.Key = key;
                _chordEntries.Add(entry);
            }
            entry.Mapping = mapping;

            if (IsPhysicalHold(mapping))
            {
                if (!entry.HeldOnTarget)
                {
                    entry.HeldOnTarget = true;
                    if (HoldStarted != null) HoldStarted(mapping);
                }
                StartRepeat(mapping, key, false);
            }
            else
            {
                if (ActionTriggered != null) ActionTriggered(mapping);
                if (IsHoldMode(mapping)) StartRepeat(mapping, key, false);
            }
        }

        /// <summary>
        /// The newest key was released: hand the auto-repeat back to the newest
        /// key that is still physically down. Its hold is untouched, so nothing
        /// is pressed a second time.
        /// </summary>
        private void ResumeHeldChord()
        {
            for (int i = _chordEntries.Count - 1; i >= 0; i--)
            {
                ChordEntry entry = _chordEntries[i];
                if (!_downKeys.Contains(entry.Key)) continue;
                if (entry.Mapping != null && IsHoldMode(entry.Mapping))
                    StartRepeat(entry.Mapping, entry.Key, false);
                return;
            }
        }

        private static bool IsHighOrderMapping(KeyMapping mapping)
        {
            if (mapping == null || string.IsNullOrEmpty(mapping.Action)) return false;
            ActionDef def = ActionCatalog.Get(mapping.Action);
            return def != null && def.IsHighOrderMacro;
        }

        /// <summary>
        /// During a high-order Hold the trigger primary still belongs to the Caps layer.
        /// Every other keyboard/mouse primary key and the wheel must be left to the
        /// target so it cannot start a shortcut that interferes with the held macro.
        /// </summary>
        private bool IsOtherPrimaryPassThrough(Keys key)
        {
            if (_highOrderToken == 0 || key == _highOrderKey) return false;
            Func<bool> probe = _highOrderHoldProbe;
            return probe != null && probe();
        }

        private void ReleaseHighOrderForKey(Keys key)
        {
            if (_highOrderToken == 0 || _highOrderKey != key) return;
            long token = _highOrderToken;
            _highOrderToken = 0;
            _highOrderKey = Keys.None;
            if (HighOrderReleased != null) HighOrderReleased(token);
        }

        private void CancelHighOrder()
        {
            if (_highOrderToken == 0) return;
            _highOrderToken = 0;
            _highOrderKey = Keys.None;
            if (HighOrderCanceled != null) HighOrderCanceled();
        }

        private void ResetState()
        {
            // Booked injections belong to a run of the layer; a stale claim could
            // otherwise swallow the first physical key after a restart.
            SyntheticLedger.Clear();
            CancelHighOrder();
            ReleaseAllChords();
            RestoreSuppressedModifiers();
            _mouseHook.Uninstall();
            SyntheticLedger.MouseClaimsActive = false;
            _capsDown = false;
            _capsChordUsed = false;
            _lastCapsTapAt = DateTime.MinValue;
            _physicalModifiers.Clear();
            _physicalModifierMask = 0;
            _swallowedModifiers.Clear();
            _downKeys.Clear();
            _swallowedKeys.Clear();
            _passedThroughKeys.Clear();
            _heldBeforeCaps.Clear();
            _suppressedModifiers.Clear();
            _swallowedMouseButtons.Clear();
            _passedThroughMouseButtons.Clear();
            _wheelAccum = 0;
            _wheelSign = 0;
        }

        /// <summary>
        /// Installs the mouse hook if it is not there yet. It stays installed for the
        /// whole run (see StartCore): the Caps layer uses it not only for mouse
        /// triggers but also to see when its own clicks have been handed on.
        /// </summary>
        private void EnsureMouseHook()
        {
            if (_mouseHook.IsInstalled || _mouseHook.Install())
            {
                SyntheticLedger.MouseClaimsActive = true;
                return;
            }
            // Report once per session: a security tool that blocks the mouse hook
            // must not fill the log on every Caps press.
            if (_mouseHookReported) return;
            _mouseHookReported = true;
            ConfigStore.Log("鼠标钩子不可用：鼠标触发方式将不生效。");
        }

        /// <summary>
        /// Tells the user which shortcuts cannot fire: a duplicate Caps trigger
        /// loses to the first match. Staying silent used to leave a green toggle
        /// on a dead row.
        /// </summary>
        private void ReportConflicts()
        {
            if (_settings == null) return;
            // Presets carry their own lists; a duplicate only matters inside the
            // list that is active for a given program, so count per list and sum.
            List<List<KeyMapping>> lists = ShortcutSets.All(_settings);
            int duplicates = 0;
            for (int i = 0; i < lists.Count; i++)
            {
                duplicates += MappingConflicts.FindShadowed(lists[i]).Count;
            }
            if (duplicates == 0)
            {
                _lastIssueReport = "";
                return;
            }

            string message = duplicates + " 个快捷键组合重复，只有列表中的第一个会生效";
            // Start() also runs when a dialog closes; repeating an unchanged
            // warning there would be noise, so only report real changes.
            if (message == _lastIssueReport) return;
            _lastIssueReport = message;

            RaiseStatus(message, MInfoSeverity.Warning);
            ConfigStore.Log("快捷键启动检查：" + message);
        }


        private void RaiseStatus(string text, MInfoSeverity severity)
        {
            Action<string, MInfoSeverity> handler = StatusChanged;
            if (handler != null) handler(text, severity);
        }

        private bool OnHookKey(KeyboardEventArgs e)
        {
            // A driver backend injects below dwExtraInfo, so its strokes come back
            // looking like hardware. SyntheticLedger claims exactly the ones this app
            // sent (downs only: an unbooked key-up is always the user letting go) and
            // they are passed to the target instead of becoming input here.
            if (SyntheticLedger.Consume(e.Key, e.IsDown)) return false;

            Keys pressed = e.Key & Keys.KeyCode;
            if (MousePointCapture.IsActive)
            {
                // While the coordinate picker is open the app hides its windows and
                // this hook is the only thing still receiving input; CapsLock confirms,
                // Esc cancels, and both are swallowed so the lock never toggles.
                if (pressed == Keys.CapsLock || pressed == Keys.Escape)
                {
                    if (e.IsDown)
                    {
                        if (pressed == Keys.CapsLock)
                        {
                            PostToUi(delegate { MousePointCapture.ConfirmAtCursor(); });
                        }
                        else
                        {
                            PostToUi(delegate { MousePointCapture.Cancel(); });
                        }
                    }
                    return true;
                }
            }

            if (_settings == null) return false;
            Keys key = e.Key & Keys.KeyCode;

            if (key == Keys.CapsLock)
            {
                if (e.IsDown)
                {
                    if (!_capsDown)
                    {
                        ReleaseAllChords();
                        _capsDown = true;
                        _capsChordUsed = false;
                        _heldBeforeCaps.Clear();
                        foreach (Keys held in _downKeys) _heldBeforeCaps.Add(held);
                        SuppressHeldModifiers();
                        EnsureMouseHook();
                    }
                    return true;
                }
                if (e.IsUp)
                {
                    if (!_capsDown) return false;
                    bool doubleTap = false;
                    if (!_capsChordUsed)
                    {
                        DateTime now = DateTime.UtcNow;
                        if (_lastCapsTapAt != DateTime.MinValue
                            && (now - _lastCapsTapAt).TotalMilliseconds <= _settings.LongPressMs)
                        {
                            doubleTap = true;
                            _lastCapsTapAt = DateTime.MinValue;
                        }
                        else
                        {
                            _lastCapsTapAt = now;
                        }
                    }
                    else
                    {
                        // A chord ended the gesture; it cannot be half of a
                        // double tap with a later press.
                        _lastCapsTapAt = DateTime.MinValue;
                    }
                    ReleaseAllChords();
                    _capsDown = false;
                    // The mouse hook stays installed: it is not only for Caps triggers,
                    // it is also how this app learns that its own click was delivered.
                    _heldBeforeCaps.Clear();
                    RestoreSuppressedModifiers();
                    // Anything we pressed during the chord (or re-pressed on the
                    // target's behalf) must not outlive it.
                    ModifierGuard.ReconcileDeferred("Caps 松开");
                    if (doubleTap) PerformTapAction();
                    return true;
                }
            }

            if (KeyText.IsModifier(key))
            {
                return HandleModifier(key, e);
            }

            bool repeat;
            if (e.IsDown)
            {
                // A key this app holds at the target repeats through the OS, and those
                // downs are not a new chord (see SyntheticLedger). Checked before
                // _downKeys so a swallowed repeat leaves no trace: the next real press
                // must still count as a first press. A key the user is still holding
                // skips this and keeps its normal auto-repeat handling below.
                if (!_downKeys.Contains(key) && SyntheticLedger.IsHeldRepeat(key))
                {
                    // OS autorepeat of a key this app injected is not a physical press.
                    // Remembering it in _swallowedKeys would swallow the user's NEXT real press.
                    return true;
                }

                repeat = !_downKeys.Add(key);
                if (_swallowedKeys.Contains(key))
                {
                    // Already swallowed before Hold began: keep owning it until its
                    // physical release so target never gets a half-owned key stream.
                    // Swallowed wins over passThrough on repeats too.
                    return true;
                }

                if (_passedThroughKeys.Contains(key)) return false;

                if (_capsDown)
                {
                    if (_heldBeforeCaps.Contains(key))
                    {
                        _capsChordUsed = true;
                        return false;
                    }
                    if (IsOtherPrimaryPassThrough(key))
                    {
                        // Keep the physical down in _downKeys for repeats/release, but do
                        // not look up or deliver a chord and do not add a swallow mark.
                        _passedThroughKeys.Add(key);
                        return false;
                    }
                    _capsChordUsed = true;
                    KeyMapping mapping = FindCapsMapping(key);
                    if (mapping != null)
                    {
                        _swallowedKeys.Add(key);
                        if (!repeat)
                        {
                            // Rollover: the previous key keeps its hold down, the
                            // newest one takes over the auto-repeat.
                            DeliverChord(key, mapping);
                        }
                        return true;
                    }
                    _swallowedKeys.Add(key);
                    // No mapping means no output of its own, so the auto-repeat
                    // stops; keys that are already held stay down.
                    if (!repeat)
                    {
                        StopRepeatOnly();
                    }
                    return true;
                }
                return false;
            }

            if (e.IsUp)
            {
                bool passThrough = _passedThroughKeys.Remove(key) || IsOtherPrimaryPassThrough(key);
                ReleaseHighOrderForKey(key);
                ChordEntry entry = FindChord(key);
                bool wasRepeating = !_repeatGlobal && _repeatKey == key;
                _downKeys.Remove(key);
                // A key that was already held before Caps was pressed belongs to
                // the target for this press. Once it is lifted, a fresh press
                // while Caps stays down must be treated as a Caps chord again.
                _heldBeforeCaps.Remove(key);
                if (entry != null)
                {
                    _chordEntries.Remove(entry);
                    if (wasRepeating) StopRepeatOnly();
                    // Lifting the physical key is the only thing that releases the
                    // key the layer was holding for it.
                    ReleaseChordHold(entry);
                    if (wasRepeating) ResumeHeldChord();
                }
                else if (wasRepeating)
                {
                    StopRepeatOnly();
                }
                bool swallowed = _swallowedKeys.Remove(key);
                // A release belonging to a key swallowed before Hold is also handed
                // back instead of leaving the target with an unmatched key-up.
                if (swallowed) return true;
                if (passThrough) return false;
                return false;
            }

            return false;
        }

        /// <summary>
        /// Mouse triggers only exist inside the Caps layer: apart from Caps the
        /// mouse behaves exactly as before. Inside the layer every main mouse
        /// trigger is consumed, bound or not, just like an unbound keyboard key:
        /// an unset shortcut must not leak a click or a scroll to the target.
        /// </summary>
        private bool OnHookMouse(MouseButtonEventArgs e)
        {
            // See OnHookKey: a driver-injected click carries no marker, so the ledger
            // is the only thing that tells it apart from a real press.
            if (SyntheticLedger.Consume(e.Key, e.IsDown))
            {
                // An own release also ends the "a physical press of this button is
                // being swallowed" state. Without this, a physical up that arrived
                // before our booked one consumed the claim, the state stayed set,
                // and our real release was then swallowed -- the target kept the
                // button down, which shows up as clicks that silently do nothing.
                if (!e.IsDown) _swallowedMouseButtons.Remove(e.Key & Keys.KeyCode);
                return false;
            }

            if (_settings == null) return false;
            if (e.IsInjected && !ProcessInjected) return false;

            Keys key = e.Key & Keys.KeyCode;
            bool passThrough = IsOtherPrimaryPassThrough(key);
            if (e.IsUp)
            {
                ReleaseHighOrderForKey(key);
                if (_passedThroughMouseButtons.Remove(key)) passThrough = true;
            }
            if (MousePointCapture.IsActive) return false;
            if (e.IsWheel)
            {
                if (passThrough)
                {
                    // Let the wheel reach the target and discard any partial Caps-layer
                    // notch so it cannot complete a shortcut after Hold ends.
                    _wheelAccum = 0;
                    _wheelSign = 0;
                    return false;
                }
                if (!_capsDown) return false;
                return HandleWheel(key, e.Delta);
            }
            if (e.IsDown && _swallowedMouseButtons.Contains(key))
            {
                // Swallowed down stays owned until its release, even during Hold.
                return true;
            }
            if (e.IsDown && (_passedThroughMouseButtons.Contains(key) || passThrough))
            {
                _downKeys.Add(key);
                _passedThroughMouseButtons.Add(key);
                _swallowedMouseButtons.Remove(key);
                return false;
            }
            if (!_capsDown)
            {
                if (!e.IsDown)
                {
                    // A press swallowed by the layer owns its release even if Caps
                    // was lifted first; releasing it into the target without the
                    // matching press would be a stray click.
                    _downKeys.Remove(key);
                    bool swallowed = _swallowedMouseButtons.Remove(key);
                    return swallowed;
                }
                // A stale swallow mark cannot outlive a new physical press.
                _swallowedMouseButtons.Remove(key);
                return false;
            }

            if (e.IsDown)
            {
                KeyMapping mapping = FindCapsMapping(key);
                _capsChordUsed = true;
                if (mapping == null)
                {
                    _downKeys.Add(key);
                    _swallowedMouseButtons.Add(key);
                    // Like an unbound keyboard key: no output, and any auto-repeat
                    // owned by the previous chord stops.
                    StopRepeatOnly();
                    return true;
                }
                if (SyntheticLedger.MouseClickRecent(400))
                {
                    // The click was ours but its ledger entry was gone (claimed by
                    // another event, or the layer restarted between send and hook).
                    // Report it: the target loses the click and the shortcut fires.
                    ConfigStore.Log("Caps 层吞下了自己发出的鼠标按键：" + KeyText.FormatKey(key)
                        + "（账本未认领），这次点击不会到达目标窗口。");
                }
                _downKeys.Add(key);
                _swallowedMouseButtons.Add(key);
                DeliverChord(key, mapping);
                return true;
            }

            if (e.IsUp)
            {
                _downKeys.Remove(key);
                ChordEntry entry = FindChord(key);
                bool wasRepeating = !_repeatGlobal && _repeatKey == key;
                if (entry != null)
                {
                    _chordEntries.Remove(entry);
                    if (wasRepeating) StopRepeatOnly();
                    ReleaseChordHold(entry);
                    if (wasRepeating) ResumeHeldChord();
                }
                else if (wasRepeating)
                {
                    StopRepeatOnly();
                }
                bool swallow = _swallowedMouseButtons.Remove(key);
                if (swallow && SyntheticLedger.MouseClickRecent(400))
                {
                    // Our own click's release was eaten by the Caps layer: the
                    // target now holds a button-down it will never see released.
                    ConfigStore.Log("Caps 层吞下了自己发出的鼠标抬起：" + KeyText.FormatKey(key)
                        + "，目标窗口的该按钮会保持按下。");
                }
                return swallow;
            }

            return false;
        }

        /// <summary>
        /// Fires the wheel shortcut once per accumulated WheelStep units (minimum
        /// 40, default 120). A notch has no key-up, so it is always a single shot
        /// and never owns the auto-repeat.
        /// </summary>
        private bool HandleWheel(Keys key, int delta)
        {
            int sign = key == (Keys)MouseKeys.WheelUp ? 1 : -1;
            KeyMapping mapping = FindCapsMapping(sign > 0
                ? (Keys)MouseKeys.WheelUp : (Keys)MouseKeys.WheelDown);
            // The other direction is not bound: consume the notch inside the Caps
            // layer, exactly like an unbound keyboard key, so it cannot leak a
            // scroll to the target while the layer is held.
            if (mapping == null)
            {
                _capsChordUsed = true;
                return true;
            }

            DateTime now = DateTime.UtcNow;
            // A pause or a direction change starts a fresh accumulation, so an old
            // partial notch cannot complete a later gesture.
            if (sign != _wheelSign || (now - _wheelAt).TotalMilliseconds > 800)
            {
                _wheelAccum = 0;
                _wheelSign = sign;
            }
            _wheelAt = now;
            if (delta < 0) delta = -delta;
            int step = _settings == null ? 120 : _settings.WheelStep;
            if (step < 40) step = 40;
            _wheelAccum += delta == 0 ? step : delta;

            int notches = _wheelAccum / step;
            _wheelAccum -= notches * step;
            if (notches <= 0) return true;

            // Only a runaway device is bounded: one OS message can carry several
            // notches when the wheel is flicked, and every one of them is a real user
            // action. Truncating those (it used to stop at 3) is what made "I scrolled
            // eight notches and only three fired".
            if (notches > MaxNotchesPerMessage) notches = MaxNotchesPerMessage;
            _capsChordUsed = true;
            if (IsHighOrderMapping(mapping))
            {
                RaiseStatus("高阶宏需要按下和抬起，不能绑定到滚轮。", MInfoSeverity.Warning);
                return true;
            }
            for (int i = 0; i < notches; i++)
            {
                if (ActionTriggered != null) ActionTriggered(mapping);
            }
            return true;
        }

        private bool HandleModifier(Keys key, KeyboardEventArgs e)
        {
            if (e.IsDown)
            {
                _physicalModifiers.Add(key);
                UpdatePhysicalModifierMask();
                // Swallowing belongs to the whole physical press, not just the initial
                // down. Windows keeps sending auto-repeat downs after Caps is released;
                // letting one through would give the target a down whose matching up is
                // still swallowed by the mark, leaving the modifier stuck down.
                if (_swallowedModifiers.Contains(key)) return true;
                if (_capsDown)
                {
                    _capsChordUsed = true;
                    // A modifier held before Caps was passed to the target, then
                    // suppressed. Its repeats belong to that same physical press and
                    // must not be added to the swallowed set: Caps-up restores its down,
                    // so its later real up has to pass through as well.
                    if (_suppressedModifiers.Contains(key)) return true;
                    _swallowedModifiers.Add(key);
                    return true;
                }
                return false;
            }

            if (e.IsUp)
            {
                _physicalModifiers.Remove(key);
                UpdatePhysicalModifierMask();
                // A modifier the Caps layer already released on the target's
                // behalf must not send a second up when the user lets go.
                if (_suppressedModifiers.Remove(key))
                {
                    // Keep the two ownership sets disjoint even if an older build left
                    // a swallowed mark behind for this same physical press.
                    _swallowedModifiers.Remove(key);
                    // Our own synthetic release may have been lost on the way out; the
                    // guard puts the system state back if that happened.
                    ModifierGuard.ReconcileDeferred("修饰键松开");
                    return true;
                }
                if (_swallowedModifiers.Remove(key))
                {
                    ModifierGuard.ReconcileDeferred("修饰键松开");
                    return true;
                }
                return false;
            }

            return false;
        }

        private bool CtrlDown
        {
            get
            {
                return _physicalModifiers.Contains(Keys.LControlKey)
                    || _physicalModifiers.Contains(Keys.RControlKey)
                    || _physicalModifiers.Contains(Keys.ControlKey);
            }
        }

        private bool AltDown
        {
            get
            {
                return _physicalModifiers.Contains(Keys.LMenu)
                    || _physicalModifiers.Contains(Keys.RMenu)
                    || _physicalModifiers.Contains(Keys.Menu);
            }
        }

        private bool ShiftDown
        {
            get
            {
                return _physicalModifiers.Contains(Keys.LShiftKey)
                    || _physicalModifiers.Contains(Keys.RShiftKey)
                    || _physicalModifiers.Contains(Keys.ShiftKey);
            }
        }

        private bool WinDown
        {
            get
            {
                return _physicalModifiers.Contains(Keys.LWin)
                    || _physicalModifiers.Contains(Keys.RWin);
            }
        }

        private KeyMapping FindCapsMapping(Keys key)
        {
            bool ctrl = CtrlDown;
            bool alt = AltDown;
            bool shift = ShiftDown;
            bool win = WinDown;
            // The active list follows the foreground program, so the same chord can
            // do different things in different apps. Rebuilding the lookup is the
            // expensive part, so it is cached per program and settings version.
            CapsCacheState state = _capsState;
            AppSettings settings = state != null ? state.Settings : _settings;
            int version = state != null ? state.Version : 0;
            string process = ForegroundApp.CurrentProcessName();
            if (_capsLookup == null || version != _capsCacheVersion
                || !string.Equals(process, _capsCacheProcess, StringComparison.OrdinalIgnoreCase))
            {
                _capsLookup = BuildCapsLookup(settings, process);
                _capsCacheVersion = version;
                _capsCacheProcess = process ?? "";
            }
            int wanted = ((int)key & (int)Keys.KeyCode)
                | (ctrl ? 1 << 16 : 0) | (alt ? 1 << 17 : 0)
                | (shift ? 1 << 18 : 0) | (win ? 1 << 19 : 0);
            KeyMapping mapping;
            if (_capsLookup.TryGetValue(wanted, out mapping)) return mapping;
            return null;
        }

        private static Dictionary<int, KeyMapping> BuildCapsLookup(AppSettings settings, string process)
        {
            Dictionary<int, KeyMapping> lookup = new Dictionary<int, KeyMapping>();
            if (settings == null) return lookup;
            List<KeyMapping> active = ShortcutSets.ForProcess(settings, process);
            if (active == null) return lookup;
            for (int i = 0; i < active.Count; i++)
            {
                KeyMapping m = active[i];
                if (m == null || !m.Enabled || !m.Caps) continue;
                int id = ((int)m.Key & (int)Keys.KeyCode)
                    | (m.Ctrl ? 1 << 16 : 0) | (m.Alt ? 1 << 17 : 0)
                    | (m.Shift ? 1 << 18 : 0) | (m.Win ? 1 << 19 : 0);
                if (!lookup.ContainsKey(id)) lookup.Add(id, m);
            }
            return lookup;
        }

        private void PerformTapAction()
        {
            string tap = _settings.TapAction;
            if (tap == "none") return;
            if (tap == "esc")
            {
                InputPipeline.Tap(Keys.Escape);
                return;
            }
            if (tap == "ime")
            {
                // Win + Space is the Windows "next input method" chord; hold it
                // briefly instead of sending an instantaneous tap, otherwise the
                // Windows input switcher never appears. Release is scheduled off
                // the hook thread, so the hook callback stays non-blocking.
                InputPipeline.SendComboHold(Keys.Space, false, false, false, true, ImeSwitchHoldMs);
                return;
            }
            InputPipeline.Tap(Keys.CapsLock);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DispatcherThread thread = _thread;
            _thread = null;
            if (thread != null)
            {
                thread.Send(delegate { DisposeCore(); });
                thread.Dispose();
            }
            else
            {
                DisposeCore();
            }
        }

        private void DisposeCore()
        {
            StopCore();
            if (_repeatTimer != null)
            {
                _repeatTimer.Dispose();
                _repeatTimer = null;
            }
            _hook.Dispose();
            _mouseHook.Dispose();
        }
    }
}
