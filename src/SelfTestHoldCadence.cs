using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static partial class SelfTest
    {
        private struct HoldTestEvent
        {
            public Keys Key;
            public bool Down;
            public bool Mouse;
            public long AtMs;
        }

        /// <summary>Records injected strokes without touching the real keyboard or mouse.</summary>
        private sealed class HoldTestSink : IInputSink
        {
            public readonly Stopwatch Clock = new Stopwatch();
            public readonly List<HoldTestEvent> Events = new List<HoldTestEvent>();
            public volatile int MouseDownCount;
            public volatile int F9DownCount;
            public string Name { get { return "selftest-hold-cadence"; } }
            public bool MarksOwnEvents { get { return true; } }

            public void Reset()
            {
                Clock.Restart();
                Events.Clear();
                MouseDownCount = 0;
                F9DownCount = 0;
            }

            private void Add(Keys key, bool down, bool mouse)
            {
                HoldTestEvent item = new HoldTestEvent();
                item.Key = key;
                item.Down = down;
                item.Mouse = mouse;
                item.AtMs = Clock.ElapsedMilliseconds;
                Events.Add(item);
                if (down && mouse) MouseDownCount++;
                if (down && !mouse && key == Keys.F9) F9DownCount++;
            }

            public bool SendStrokes(IList<InputStroke> strokes)
            {
                for (int i = 0; i < strokes.Count; i++) Add(strokes[i].Key, strokes[i].Down, false);
                return true;
            }
            public bool SendText(string text) { return true; }
            public bool SendMouseButton(Keys key, bool up) { Add(key, !up, true); return true; }
            public bool SendWheel(int delta)
            {
                Add((Keys)(delta > 0 ? MouseKeys.WheelUp : MouseKeys.WheelDown), true, true);
                return true;
            }
        }

        private static void RunCadence(int holdMs, bool firstDown, int lateOnceMs,
            List<long> repeats, List<int> waits)
        {
            long now = 0;
            bool lateUsed = false;
            HoldCadence.Finish(holdMs, firstDown, delegate { return now; },
                delegate(int ms)
                {
                    waits.Add(ms);
                    now += ms;
                    if (lateOnceMs > 0 && !lateUsed) { lateUsed = true; now += lateOnceMs; }
                },
                delegate { repeats.Add(now); });
        }

        private static int HeldCount(HoldTestSink sink, Keys key, bool down, bool mouse)
        {
            int count = 0;
            for (int i = 0; i < sink.Events.Count; i++)
                if (sink.Events[i].Key == key && sink.Events[i].Down == down && sink.Events[i].Mouse == mouse) count++;
            return count;
        }

        private static void WithHoldTestSink(Action<HoldTestSink> body)
        {
            FieldInfo backendField = typeof(InputPipeline).GetField("_backend", BindingFlags.Static | BindingFlags.NonPublic);
            if (backendField == null) throw new InvalidOperationException("InputPipeline backend field missing");
            object oldBackend = backendField.GetValue(null);
            Func<Keys, bool> oldIsDown = ModifierGuard.KeyIsDown;
            Func<Keys, bool> oldSendUp = ModifierGuard.SendUp;
            HoldTestSink sink = new HoldTestSink();
            backendField.SetValue(null, sink);
            // A fake sink can never change the real modifier state. Tell the guard
            // the modifiers landed so its timer does not try to repair through SendInput.
            ModifierGuard.KeyIsDown = delegate { return true; };
            ModifierGuard.SendUp = delegate { return true; };
            try
            {
                body(sink);
            }
            finally
            {
                ModifierGuard.NoteStroke(Keys.LControlKey, false);
                ModifierGuard.NoteStroke(Keys.LMenu, false);
                ModifierGuard.NoteStroke(Keys.LShiftKey, false);
                ModifierGuard.NoteStroke(Keys.LWin, false);
                ModifierGuard.KeyIsDown = oldIsDown;
                ModifierGuard.SendUp = oldSendUp;
                backendField.SetValue(null, oldBackend);
            }
        }

        private static void TestHoldCadence()
        {
            List<long> r0 = new List<long>(), r33 = new List<long>(), r34 = new List<long>();
            List<long> r100 = new List<long>(), r1500 = new List<long>(), rMax = new List<long>(), late = new List<long>(), failed = new List<long>();
            List<int> w0 = new List<int>(), w33 = new List<int>(), w34 = new List<int>();
            List<int> w100 = new List<int>(), w1500 = new List<int>(), wMax = new List<int>(), wLate = new List<int>(), wFailed = new List<int>();
            RunCadence(0, true, 0, r0, w0);
            RunCadence(33, true, 0, r33, w33);
            RunCadence(34, true, 0, r34, w34);
            RunCadence(100, true, 0, r100, w100);
            RunCadence(1500, true, 0, r1500, w1500);
            RunCadence(MacroStep.MaxHoldMs, true, 0, rMax, wMax);
            RunCadence(100, true, 50, late, wLate);
            RunCadence(100, false, 0, failed, wFailed);
            Check("hold cadence: 0 and 33 ms have no repeat; 34 ms repeats at 33",
                r0.Count == 0 && w0.Count == 0 && r33.Count == 0 && r34.Count == 1 && r34[0] == 33,
                "34ms repeats=" + r34.Count + " first=" + (r34.Count > 0 ? r34[0].ToString() : "-"));
            Check("hold cadence: 100 ms repeats at 33, 66 and 99 ms",
                r100.Count == 3 && r100[0] == 33 && r100[1] == 66 && r100[2] == 99, "count=" + r100.Count);
            Check("hold cadence: 1500 ms gives 45 repeats (46 downs incl. initial) through 1485 ms",
                r1500.Count == 45 && r1500[0] == 33 && r1500[44] == 1485,
                "count=" + r1500.Count + " last=" + (r1500.Count > 0 ? r1500[r1500.Count - 1].ToString() : "-"));
            Check("hold cadence: 600000 ms max lasts through 599973 ms without a boundary repeat",
                MacroStep.MaxHoldMs == 600000 && rMax.Count == 18181 && rMax[0] == 33 && rMax[rMax.Count - 1] == 599973,
                "count=" + rMax.Count + " last=" + (rMax.Count > 0 ? rMax[rMax.Count - 1].ToString() : "-"));

            AppSettings holdLimits = new AppSettings();
            Macro holdMacro = new Macro();
            holdMacro.Id = Guid.NewGuid().ToString("N");
            holdMacro.Name = "hold limit selftest";
            holdMacro.Steps = new List<MacroStep>();
            MacroStep maxStep = new MacroStep(); maxStep.Action = "input.keys"; maxStep.Param = "F9"; maxStep.HoldMs = MacroStep.MaxHoldMs;
            MacroStep overStep = new MacroStep(); overStep.Action = "mouse.click"; overStep.Param = "left"; overStep.HoldMs = MacroStep.MaxHoldMs + 1;
            holdMacro.Steps.Add(maxStep); holdMacro.Steps.Add(overStep);
            holdLimits.Macros = new List<Macro>(); holdLimits.Macros.Add(holdMacro);
            ConfigStore.Normalize(holdLimits);
            Check("hold limit: config keeps 600000 ms and clamps only values above it",
                holdMacro.Steps[0].HoldMs == 600000 && holdMacro.Steps[1].HoldMs == 600000,
                "max=" + holdMacro.Steps[0].HoldMs + " over=" + holdMacro.Steps[1].HoldMs);
            using (MNumberBox numberBox = new MNumberBox())
            {
                numberBox.Minimum = 0;
                numberBox.Maximum = MacroStep.MaxHoldMs;
                numberBox.Value = 0;
                MethodInfo focusBox = typeof(MNumberBox).GetMethod("OnGotFocus", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo typeDigit = typeof(MNumberBox).GetMethod("OnKeyDown", BindingFlags.Instance | BindingFlags.NonPublic);
                MethodInfo commitBox = typeof(MNumberBox).GetMethod("CommitEdit", BindingFlags.Instance | BindingFlags.NonPublic);
                FieldInfo editBuffer = typeof(MNumberBox).GetField("_edit", BindingFlags.Instance | BindingFlags.NonPublic);
                focusBox.Invoke(numberBox, new object[] { EventArgs.Empty });
                foreach (char digit in "600000")
                    typeDigit.Invoke(numberBox, new object[] { new KeyEventArgs(Keys.D0 + (digit - '0')) });
                string typedDigits = (string)editBuffer.GetValue(numberBox);
                commitBox.Invoke(numberBox, null);
                int typedValue = numberBox.Value;
                focusBox.Invoke(numberBox, new object[] { EventArgs.Empty });
                foreach (char digit in "6000007")
                    typeDigit.Invoke(numberBox, new object[] { new KeyEventArgs(Keys.D0 + (digit - '0')) });
                string cappedDigits = (string)editBuffer.GetValue(numberBox);
                Check("hold input: typing accepts six digits up to 600000 and ignores a seventh",
                    typedDigits == "600000" && typedValue == MacroStep.MaxHoldMs && cappedDigits == "600000",
                    "typed=" + typedDigits + " value=" + typedValue + " capped=" + cappedDigits);
            }
            Macro selectionMacro = new Macro();
            MacroStep selectionStep = new MacroStep(); selectionStep.Action = "input.keys"; selectionStep.Param = "F9";
            selectionMacro.Steps.Add(selectionStep);
            using (MacroEditorForm form = new MacroEditorForm(selectionMacro, new List<Macro>(), false))
            {
                FieldInfo rowsField = typeof(MacroEditorForm).GetField("_steps", BindingFlags.Instance | BindingFlags.NonPublic);
                MListView rows = (MListView)rowsField.GetValue(form);
                Check("editor selection: standard opens with no step selected", rows.SelectedCount == 0 && rows.SelectedIndex == -1,
                    "count=" + rows.SelectedCount + " lead=" + rows.SelectedIndex);
            }
            Macro highSelectionMacro = new Macro(); highSelectionMacro.Kind = MacroKinds.HighOrder;
            highSelectionMacro.PressSteps.Add(selectionStep.Clone());
            highSelectionMacro.HoldSteps.Add(selectionStep.Clone());
            using (MacroEditorForm form = new MacroEditorForm(highSelectionMacro, new List<Macro>(), false))
            {
                FieldInfo rowsField = typeof(MacroEditorForm).GetField("_steps", BindingFlags.Instance | BindingFlags.NonPublic);
                MListView rows = (MListView)rowsField.GetValue(form);
                Check("editor selection: high-order opens with no step selected", rows.SelectedCount == 0 && rows.SelectedIndex == -1,
                    "count=" + rows.SelectedCount + " lead=" + rows.SelectedIndex);
                MethodInfo switchPhase = typeof(MacroEditorForm).GetMethod("SelectPhase", BindingFlags.Instance | BindingFlags.NonPublic);
                rows.SelectedIndex = 0;
                switchPhase.Invoke(form, new object[] { 1 });
                Check("editor selection: Press to Hold clears the previous row selection", rows.SelectedCount == 0 && rows.SelectedIndex == -1,
                    "count=" + rows.SelectedCount + " lead=" + rows.SelectedIndex);
                rows.SelectedIndex = 0;
                switchPhase.Invoke(form, new object[] { 0 });
                Check("editor selection: Hold to Press clears the previous row selection", rows.SelectedCount == 0 && rows.SelectedIndex == -1,
                    "count=" + rows.SelectedCount + " lead=" + rows.SelectedIndex);
            }
            int lateWaits = 0; for (int i = 0; i < wLate.Count; i++) lateWaits += wLate[i];
            Check("hold cadence: a late wake defers the next repeat instead of catching up in a burst",
                late.Count == 1 && late[0] == 83 && wLate.Count == 2 && wLate[0] == 33 && wLate[1] == 17 && lateWaits == 50,
                "repeats=" + late.Count + " at=" + (late.Count > 0 ? late[0].ToString() : "-") + " waited=" + wLate.Count);
            int failedWaits = 0; for (int i = 0; i < wFailed.Count; i++) failedWaits += wFailed[i];
            Check("hold cadence: failed initial down has no repeats and still waits the full hold",
                failed.Count == 0 && failedWaits == 100, "waited=" + failedWaits);

            WithHoldTestSink(delegate(HoldTestSink sink)
            {
                using (ActionExecutor executor = new ActionExecutor(null))
                {
                    MethodInfo send = typeof(ActionExecutor).GetMethod("SendCustomKeys",
                        BindingFlags.Instance | BindingFlags.NonPublic);
                    // Expose the test-only key sender and click helper so timing can be
                    // driven directly without waiting for a real input device.
                    MethodInfo click = typeof(ActionExecutor).GetMethod("ClickButton",
                        BindingFlags.Instance | BindingFlags.NonPublic, null,
                        new Type[] { typeof(Keys), typeof(int) }, null);
                    if (send == null || click == null) throw new InvalidOperationException("hold test method missing");

                    sink.Reset();
                    send.Invoke(executor, new object[] { "F9", 1500 });
                    int kDowns = HeldCount(sink, Keys.F9, true, false);
                    int kUps = HeldCount(sink, Keys.F9, false, false);
                    bool keyShape = sink.Events.Count == 47 && sink.Events[0].Down && !sink.Events[0].Mouse
                        && sink.Events[0].Key == Keys.F9 && !sink.Events[46].Down && sink.Events[46].Key == Keys.F9;
                    long keySpan = sink.Events[46].AtMs - sink.Events[0].AtMs;
                    long keyFirstGap = HeldCount(sink, Keys.F9, true, false) > 1
                        ? sink.Events[1].AtMs - sink.Events[0].AtMs : -1;
                    Check("hold emit: F9 1500 ms immediately sends 46 downs then one up",
                        keyShape && kDowns == 46 && kUps == 1 && sink.Events[0].AtMs < 300
                        && keySpan >= 1400 && keyFirstGap >= 15 && keyFirstGap < 250,
                        "events=" + sink.Events.Count + " downs=" + kDowns + " firstGap=" + keyFirstGap + " span=" + keySpan);

                    sink.Reset();
                    click.Invoke(executor, new object[] { (Keys)MouseKeys.Left, 1500 });
                    int mDowns = HeldCount(sink, (Keys)MouseKeys.Left, true, true);
                    int mUps = HeldCount(sink, (Keys)MouseKeys.Left, false, true);
                    bool mouseShape = sink.Events.Count == 2 && sink.Events[0].Mouse && sink.Events[0].Down
                        && sink.Events[1].Mouse && !sink.Events[1].Down;
                    long mouseSpan = sink.Events[1].AtMs - sink.Events[0].AtMs;
                    Check("hold emit: left mouse button 1500 ms sends one down, waits, then one up",
                        mouseShape && mDowns == 1 && mUps == 1 && sink.Events[0].AtMs < 300 && mouseSpan >= 1400,
                        "events=" + sink.Events.Count + " downs=" + mDowns + " span=" + mouseSpan);

                    bool allMouseKeys = true;
                    string[] mouseNames = { "鼠标左键", "鼠标右键", "鼠标中键" };
                    Keys[] mouseButtons = { (Keys)MouseKeys.Left, (Keys)MouseKeys.Right, (Keys)MouseKeys.Middle };
                    for (int i = 0; i < mouseNames.Length; i++)
                    {
                        sink.Reset();
                        executor.ExecuteAction("input.keys", mouseNames[i], 80);
                        if (sink.Events.Count != 2 || HeldCount(sink, mouseButtons[i], true, true) != 1
                            || HeldCount(sink, mouseButtons[i], false, true) != 1
                            || !sink.Events[0].Down || sink.Events[1].Down) allMouseKeys = false;
                    }
                    Check("hold emit: custom-key left, right and middle each send exactly one down and one up",
                        allMouseKeys, "one or more mouse buttons repeated or missed its release");

                    bool allClickButtons = true;
                    string[] clickPrefixes = { "L", "R", "M" }; // same order as mouseButtons above
                    System.Drawing.Point mouseAt = Cursor.Position;
                    for (int i = 0; i < clickPrefixes.Length; i++)
                    {
                        sink.Reset();
                        string clickAt = clickPrefixes[i] + ";" + mouseAt.X + ";" + mouseAt.Y;
                        executor.ExecuteAction("mouse.click", clickAt, 80);
                        if (sink.Events.Count != 2 || HeldCount(sink, mouseButtons[i], true, true) != 1
                            || HeldCount(sink, mouseButtons[i], false, true) != 1
                            || !sink.Events[0].Down || sink.Events[1].Down) allClickButtons = false;
                    }
                    Check("hold emit: mouse.click left, middle and right each send exactly one down and one up",
                        allClickButtons, "one or more mouse.click buttons repeated or missed its release");

                    sink.Reset();
                    send.Invoke(executor, new object[] { "Ctrl + F9", 150 });
                    int ctrlDowns = HeldCount(sink, Keys.LControlKey, true, false);
                    int ctrlUps = HeldCount(sink, Keys.LControlKey, false, false);
                    int comboDowns = HeldCount(sink, Keys.F9, true, false);
                    int comboUps = HeldCount(sink, Keys.F9, false, false);
                    // At a boundary the last beat can be skipped if the wait woke late;
                    // 150 ms leaves room for at least four F9 downs (0 + 33/66/99).
                    int comboLast = sink.Events.Count - 1;
                    bool comboShape = sink.Events.Count == 2 + comboDowns + comboUps
                        && comboLast >= 3 && sink.Events[0].Key == Keys.LControlKey && sink.Events[0].Down
                        && sink.Events[1].Key == Keys.F9 && sink.Events[1].Down
                        && sink.Events[comboLast-1].Key == Keys.F9 && !sink.Events[comboLast-1].Down
                        && sink.Events[comboLast].Key == Keys.LControlKey && !sink.Events[comboLast].Down;
                    Check("hold emit: Ctrl+F9 150 ms holds modifiers once and repeats only F9",
                        comboShape && ctrlDowns == 1 && ctrlUps == 1 && comboDowns >= 4 && comboUps == 1,
                        "events=" + sink.Events.Count + " ctrl=" + ctrlDowns + "/" + ctrlUps + " F9=" + comboDowns + "/" + comboUps);

                    sink.Reset();
                    send.Invoke(executor, new object[] { "F9", 0 });
                    Check("hold emit: 0 ms stays a single down/up pair",
                        sink.Events.Count == 2 && HeldCount(sink, Keys.F9, true, false) == 1
                        && HeldCount(sink, Keys.F9, false, false) == 1, "events=" + sink.Events.Count);

                    sink.Reset();
                    click.Invoke(executor, new object[] { (Keys)MouseKeys.WheelUp, 1500 });
                    Check("hold emit: wheel ignores the hold and sends one notch",
                        sink.Events.Count == 1 && sink.Events[0].Mouse && sink.Events[0].Down
                        && sink.Events[0].Key == (Keys)MouseKeys.WheelUp, "events=" + sink.Events.Count);

                    sink.Reset();
                    send.Invoke(executor, new object[] { "Ctrl", 80 });
                    Check("hold emit: modifiers-only combo still sends one down and one up",
                        sink.Events.Count == 2 && HeldCount(sink, Keys.LControlKey, true, false) == 1
                        && HeldCount(sink, Keys.LControlKey, false, false) == 1, "events=" + sink.Events.Count);
                }
            });
        }

        private sealed class HoldCancelHost : IAppHost
        {
            public string LastStatus;
            public void OpenCalculator() { }
            public void ReloadFromDisk() { }
            public void ShowMainWindow() { }
            public void ShowStatus(string message, MInfoSeverity severity) { LastStatus = message; }
            public void ShowStatus(string message, bool error) { LastStatus = message; }
            public void ShowEscapeResult(string escaped, string original) { }
            public void OpenHelp() { }
        }

        private static void TestHoldCancellation()
        {
            long now = 0;
            int waits = 0;
            bool cancelled = false;
            List<long> repeats = new List<long>();
            HoldCadence.Finish(1500, true, delegate { return now; },
                delegate(int ms) { waits++; now += ms; if (waits == 2) cancelled = true; },
                delegate { repeats.Add(now); }, delegate { return cancelled; });
            Check("hold cancel: cadence stops at the next wake without another repeat",
                repeats.Count == 1 && repeats[0] == 33 && waits == 2,
                "repeats=" + repeats.Count + " waits=" + waits);
            int skippedWaits = 0, skippedRepeats = 0;
            HoldCadence.Finish(1500, true, delegate { return 0; },
                delegate(int ms) { skippedWaits++; }, delegate { skippedRepeats++; },
                delegate { return true; });
            Check("hold cancel: an already cancelled cadence sends no repeats and does not wait",
                skippedWaits == 0 && skippedRepeats == 0,
                "waits=" + skippedWaits + " repeats=" + skippedRepeats);

            HoldInterrupt wakeSignal = new HoldInterrupt();
            Thread waker = new Thread((ThreadStart)delegate { Thread.Sleep(40); wakeSignal.Cancel(); });
            waker.IsBackground = true;
            Stopwatch wakeClock = Stopwatch.StartNew();
            waker.Start();
            bool wokeEarly = wakeSignal.Wait(2000);
            wakeClock.Stop();
            waker.Join();
            wakeSignal.Cancel();
            Check("hold cancel: HoldInterrupt.Wait wakes promptly and stays cancelled",
                wokeEarly && wakeClock.ElapsedMilliseconds < 1000 && wakeSignal.IsCancellationRequested,
                "woke=" + wokeEarly + " elapsed=" + wakeClock.ElapsedMilliseconds);

            WithHoldTestSink(delegate(HoldTestSink sink)
            {
                using (ActionExecutor executor = new ActionExecutor(null))
                {
                    sink.Reset();
                    HoldInterrupt keySignal = new HoldInterrupt();
                    Stopwatch keyClock = Stopwatch.StartNew();
                    Thread keyReleaser = new Thread((ThreadStart)delegate { Thread.Sleep(100); keySignal.Cancel(); });
                    keyReleaser.IsBackground = true;
                    keyReleaser.Start();
                    executor.ExecuteAction("input.keys", "F9", 1500, keySignal);
                    keyClock.Stop(); keyReleaser.Join();
                    int kDowns = HeldCount(sink, Keys.F9, true, false);
                    int kUps = HeldCount(sink, Keys.F9, false, false);
                    HoldTestEvent keyLast = sink.Events[sink.Events.Count - 1];
                    int before = sink.Events.Count;
                    Thread.Sleep(80);
                    Check("hold cancel: F9 wakes from the hold, repeats the key, then sends one up",
                        keyClock.ElapsedMilliseconds < 1000 && kDowns >= 1 && kDowns < 45 && kUps == 1
                        && !keyLast.Down && keyLast.Key == Keys.F9 && sink.Events.Count == before,
                        "elapsed=" + keyClock.ElapsedMilliseconds + " downs=" + kDowns + " ups=" + kUps);

                    sink.Reset();
                    HoldInterrupt preCancelled = new HoldInterrupt(); preCancelled.Cancel();
                    executor.ExecuteAction("input.keys", "F9", 1500, preCancelled);
                    Check("hold cancel: a pre-cancelled action sends nothing", sink.Events.Count == 0,
                        "events=" + sink.Events.Count);

                    sink.Reset();
                    HoldInterrupt mouseSignal = new HoldInterrupt();
                    Stopwatch mouseClock = Stopwatch.StartNew();
                    Thread mouseReleaser = new Thread((ThreadStart)delegate { Thread.Sleep(100); mouseSignal.Cancel(); });
                    mouseReleaser.IsBackground = true;
                    mouseReleaser.Start();
                    executor.ExecuteAction("input.keys", "鼠标左键", 1500, mouseSignal);
                    mouseClock.Stop(); mouseReleaser.Join();
                    int mDowns = HeldCount(sink, (Keys)MouseKeys.Left, true, true);
                    int mUps = HeldCount(sink, (Keys)MouseKeys.Left, false, true);
                    HoldTestEvent mouseLast = sink.Events[sink.Events.Count - 1];
                    before = sink.Events.Count;
                    Thread.Sleep(80);
                    Check("hold cancel: mouse button wakes from the hold and releases once",
                        mouseClock.ElapsedMilliseconds < 1000 && mDowns == 1 && mUps == 1
                        && mouseLast.Mouse && !mouseLast.Down && sink.Events.Count == before,
                        "elapsed=" + mouseClock.ElapsedMilliseconds + " downs=" + mDowns + " ups=" + mUps);

                    sink.Reset();
                    System.Drawing.Point clickPoint = Cursor.Position;
                    string clickParam = "L;" + clickPoint.X + ";" + clickPoint.Y;
                    HoldInterrupt clickSignal = new HoldInterrupt();
                    Stopwatch clickClock = Stopwatch.StartNew();
                    Thread clickReleaser = new Thread((ThreadStart)delegate { Thread.Sleep(100); clickSignal.Cancel(); });
                    clickReleaser.IsBackground = true;
                    clickReleaser.Start();
                    executor.ExecuteAction("mouse.click", clickParam, 1500, clickSignal);
                    clickClock.Stop(); clickReleaser.Join();
                    bool clickClean = !executor.FinishCancelledHold() && !executor.Busy;
                    int clickDowns = HeldCount(sink, (Keys)MouseKeys.Left, true, true);
                    int clickUps = HeldCount(sink, (Keys)MouseKeys.Left, false, true);
                    Check("hold cancel: mouse.click wakes early, releases its button and drains its pin",
                        clickClock.ElapsedMilliseconds < 1000 && clickDowns == 1
                        && clickUps == 1 && clickClean && sink.Events.Count == clickDowns + clickUps,
                        "elapsed=" + clickClock.ElapsedMilliseconds + " mouse=" + clickDowns + "/" + clickUps);

                    sink.Reset();
                    HoldInterrupt modSignal = new HoldInterrupt();
                    Stopwatch modClock = Stopwatch.StartNew();
                    Thread modReleaser = new Thread((ThreadStart)delegate { Thread.Sleep(100); modSignal.Cancel(); });
                    modReleaser.IsBackground = true;
                    modReleaser.Start();
                    executor.ExecuteAction("input.keys", "Ctrl", 1500, modSignal);
                    modClock.Stop(); modReleaser.Join();
                    Check("hold cancel: a modifier-only hold wakes and releases once",
                        modClock.ElapsedMilliseconds < 1000 && sink.Events.Count == 2
                        && HeldCount(sink, Keys.LControlKey, true, false) == 1
                        && HeldCount(sink, Keys.LControlKey, false, false) == 1,
                        "elapsed=" + modClock.ElapsedMilliseconds + " events=" + sink.Events.Count);
                }

                using (Control anchor = new Control())
                {
                    anchor.CreateControl();
                    if (!anchor.IsHandleCreated) throw new InvalidOperationException("hold test anchor missing");
                    using (ActionExecutor executor = new ActionExecutor(null, anchor))
                    {
                        sink.Reset();
                        HoldInterrupt pendingSignal = new HoldInterrupt();
                        Thread pendingReleaser = new Thread((ThreadStart)delegate
                        {
                            Stopwatch limit = Stopwatch.StartNew();
                            while (sink.MouseDownCount == 0 && limit.ElapsedMilliseconds < 2000) Thread.Sleep(1);
                            Thread.Sleep(45);
                            pendingSignal.Cancel();
                        });
                        pendingReleaser.IsBackground = true;
                        pendingReleaser.Start();
                        executor.ExecuteAction("input.keys", "Ctrl + 鼠标左键", 1500, pendingSignal);
                        Stopwatch pump = Stopwatch.StartNew();
                        while (executor.Busy && pump.ElapsedMilliseconds < 2000)
                        {
                            Application.DoEvents();
                            Thread.Sleep(1);
                        }
                        pendingReleaser.Join();
                        bool pendingClean = !executor.FinishCancelledHold() && !executor.Busy;
                        int ctrlDn = HeldCount(sink, Keys.LControlKey, true, false);
                        int ctrlUp = HeldCount(sink, Keys.LControlKey, false, false);
                        int ctrlMouseDn = HeldCount(sink, (Keys)MouseKeys.Left, true, true);
                        int ctrlMouseUp = HeldCount(sink, (Keys)MouseKeys.Left, false, true);
                        HoldTestEvent first = sink.Events[0];
                        HoldTestEvent last = sink.Events[sink.Events.Count - 1];
                        long span = last.AtMs - first.AtMs;
                        Check("hold cancel: deferred Ctrl+click keeps one press and releases its button and modifiers",
                            ctrlDn == 1 && ctrlUp == 1 && ctrlMouseDn == 1
                            && ctrlMouseUp == 1 && span < 1000 && pendingClean && first.Down && !first.Mouse
                            && first.Key == Keys.LControlKey && !last.Down && !last.Mouse
                            && last.Key == Keys.LControlKey
                            && sink.Events.Count == ctrlMouseDn + ctrlMouseUp + ctrlDn + ctrlUp,
                            "span=" + span + " mouse=" + ctrlMouseDn + "/" + ctrlMouseUp
                            + " ctrl=" + ctrlDn + "/" + ctrlUp + " events=" + sink.Events.Count);
                    }
                }

                using (Control anchor = new Control())
                {
                    anchor.CreateControl();
                    using (ActionExecutor executor = new ActionExecutor(null, anchor))
                    {
                        sink.Reset();
                        System.Drawing.Point clickPoint = Cursor.Position;
                        string clickParam = "L;" + clickPoint.X + ";" + clickPoint.Y + ";C";
                        HoldInterrupt clickSignal = new HoldInterrupt();
                        Thread clickReleaser = new Thread((ThreadStart)delegate
                        {
                            Stopwatch limit = Stopwatch.StartNew();
                            while (sink.MouseDownCount == 0 && limit.ElapsedMilliseconds < 2000) Thread.Sleep(1);
                            Thread.Sleep(45);
                            clickSignal.Cancel();
                        });
                        clickReleaser.IsBackground = true;
                        clickReleaser.Start();
                        executor.ExecuteAction("mouse.click", clickParam, 1500, clickSignal);
                        Stopwatch pump = Stopwatch.StartNew();
                        while (executor.Busy && pump.ElapsedMilliseconds < 2000)
                        {
                            Application.DoEvents();
                            Thread.Sleep(1);
                        }
                        clickReleaser.Join();
                        bool clickClean = !executor.FinishCancelledHold() && !executor.Busy;
                        int ctrlDn = HeldCount(sink, Keys.LControlKey, true, false);
                        int ctrlUp = HeldCount(sink, Keys.LControlKey, false, false);
                        int clickDn = HeldCount(sink, (Keys)MouseKeys.Left, true, true);
                        int clickUp = HeldCount(sink, (Keys)MouseKeys.Left, false, true);
                        HoldTestEvent first = sink.Events[0];
                        HoldTestEvent last = sink.Events[sink.Events.Count - 1];
                        Check("hold cancel: deferred mouse.click keeps one press and releases click, modifiers and pin",
                            ctrlDn == 1 && ctrlUp == 1 && clickDn == 1 && clickUp == 1
                            && last.AtMs - first.AtMs < 1000 && clickClean && first.Down && !first.Mouse
                            && first.Key == Keys.LControlKey && last.Key == Keys.LControlKey && !last.Down
                            && sink.Events.Count == clickDn + clickUp + ctrlDn + ctrlUp,
                            "mouse=" + clickDn + "/" + clickUp + " ctrl=" + ctrlDn + "/" + ctrlUp
                            + " events=" + sink.Events.Count);
                    }
                }

                using (Control anchor = new Control())
                {
                    anchor.CreateControl();
                    Macro macro = new Macro { Name = "松开即停", Id = "cancel-high", Kind = MacroKinds.HighOrder };
                    MacroStep press = Step("input.keys", "A");
                    MacroStep held = Step("input.keys", "F9");
                    MacroStep later = Step("input.keys", "B");
                    MacroStep release = Step("input.keys", "C");
                    press.DelayMs = 0;
                    held.DelayMs = 0;
                    held.HoldMs = 1500;
                    later.DelayMs = 3000;
                    release.DelayMs = 0;
                    macro.PressSteps.Add(press);
                    macro.HoldSteps.Add(held);
                    macro.HoldSteps.Add(later);
                    macro.ReleaseSteps.Add(release);
                    List<Macro> macros = new List<Macro>(); macros.Add(macro);
                    HoldCancelHost host = new HoldCancelHost();
                    using (ActionExecutor executor = new ActionExecutor(host, anchor))
                    using (MacroRunner runner = new MacroRunner(executor, host,
                        delegate { return macros; }, delegate { return false; }))
                    {
                        sink.Reset();
                        long token = 0xC0FFEE123L;
                        bool releaseAccepted = false;
                        long cancelAtMs = -1;
                        Thread canceller = new Thread((ThreadStart)delegate
                        {
                            Stopwatch wait = Stopwatch.StartNew();
                            while (sink.F9DownCount == 0 && wait.ElapsedMilliseconds < 2000) Thread.Sleep(1);
                            if (sink.F9DownCount > 0)
                            {
                                Thread.Sleep(40);
                                cancelAtMs = sink.Clock.ElapsedMilliseconds;
                                releaseAccepted = runner.RequestHighOrderRelease(token);
                            }
                        });
                        canceller.IsBackground = true;
                        canceller.Start();
                        string error;
                        Stopwatch runClock = Stopwatch.StartNew();
                        bool started = runner.StartHighOrder(macro.ActionId, token, out error);
                        while (started && runner.IsRunning && runClock.ElapsedMilliseconds < 4000)
                        {
                            Application.DoEvents();
                            Thread.Sleep(2);
                        }
                        bool joined = canceller.Join(2500);
                        bool stopped = !runner.IsRunning;
                        int f9Dn = HeldCount(sink, Keys.F9, true, false);
                        int f9Up = HeldCount(sink, Keys.F9, false, false);
                        int aDn = HeldCount(sink, Keys.A, true, false);
                        int aUp = HeldCount(sink, Keys.A, false, false);
                        int bDn = HeldCount(sink, Keys.B, true, false);
                        int cDn = HeldCount(sink, Keys.C, true, false);
                        int cUp = HeldCount(sink, Keys.C, false, false);
                        long firstHold = -1, lastRelease = -1;
                        for (int i = 0; i < sink.Events.Count; i++)
                        {
                            HoldTestEvent item = sink.Events[i];
                            if (firstHold < 0 && item.Key == Keys.F9 && item.Down && !item.Mouse) firstHold = item.AtMs;
                            if (item.Key == Keys.C && !item.Down && !item.Mouse) lastRelease = item.AtMs;
                        }
                        int tailCount = sink.Events.Count;
                        Application.DoEvents(); Thread.Sleep(80); Application.DoEvents();
                        bool noTail = sink.Events.Count == tailCount;
                        Check("hold cancel: high-order runner wakes immediately, skips remaining hold steps and runs release",
                            started && joined && releaseAccepted && stopped && started && aDn == 1 && aUp == 1
                            && f9Dn >= 1 && f9Dn < 45 && f9Up == 1 && bDn == 0
                            && cDn == 1 && cUp == 1 && firstHold >= 0 && lastRelease > firstHold
                            && lastRelease - firstHold < 1000 && cancelAtMs > 0 && noTail
                            && runner.RunningPhase == null,
                            "started=" + started + " stopped=" + stopped + " accepted=" + releaseAccepted
                            + " F9=" + f9Dn + "/" + f9Up + " B=" + bDn + " C=" + cDn + "/" + cUp
                            + " span=" + (lastRelease - firstHold) + " error=" + (error ?? ""));

                        // The press is posted from the hook thread. A quick tap can release
                        // before that posted start runs: Press still completes, Hold is skipped.
                        sink.Reset();
                        long earlyToken = 0xC0FFEE124L;
                        bool earlyAccepted = runner.RequestHighOrderRelease(earlyToken);
                        bool earlyStarted = runner.StartHighOrder(macro.ActionId, earlyToken, out error);
                        Stopwatch earlyClock = Stopwatch.StartNew();
                        while (earlyStarted && runner.IsRunning && earlyClock.ElapsedMilliseconds < 3000)
                        {
                            Application.DoEvents();
                            Thread.Sleep(2);
                        }
                        Check("hold cancel: a release remembered before start skips Hold but still runs Press and Release",
                            earlyStarted && !earlyAccepted && !runner.IsRunning
                            && HeldCount(sink, Keys.A, true, false) == 1
                            && HeldCount(sink, Keys.A, false, false) == 1
                            && HeldCount(sink, Keys.F9, true, false) == 0
                            && HeldCount(sink, Keys.C, true, false) == 1
                            && HeldCount(sink, Keys.C, false, false) == 1,
                            "started=" + earlyStarted + " accepted=" + earlyAccepted
                            + " F9=" + HeldCount(sink, Keys.F9, true, false)
                            + " error=" + (error ?? ""));
                    }
                }
            });
        }
    }
}
