using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static partial class SelfTest
    {
        private static MacroStep Step(string action, string param)
        {
            return new MacroStep { Action = action, Param = param, DelayMs = 0, Count = 1 };
        }

        private static Macro NewHighMacro(string name, string id)
        {
            Macro macro = new Macro();
            macro.Id = id;
            macro.Name = name;
            macro.Kind = MacroKinds.HighOrder;
            macro.PressSteps.Add(Step("input.keys", "A"));
            macro.HoldSteps.Add(Step("input.keys", "B"));
            macro.ReleaseSteps.Add(Step("input.keys", "C"));
            return macro;
        }

        private static Macro NewStandardMacro(string name, string id)
        {
            Macro macro = new Macro();
            macro.Id = id;
            macro.Name = name;
            macro.Steps.Add(Step("input.keys", "D"));
            return macro;
        }

        private static void TestHighOrderMacros()
        {
            TestHighOrderScheduler();
            TestHighOrderDataAndImport();
            TestHighOrderBindings();
            TestHighOrderHoldPassThrough();
            TestHighOrderModifierLifecycle();
            TestHighOrderHoldProbe();
        }

        private static void TestHighOrderScheduler()
        {
            Macro high = NewHighMacro("音量快调", "scheduler-high");
            HighOrderMacroSession session = new HighOrderMacroSession(high, 1000);
            IList<MacroStep> steps;
            int wait;
            bool pressFirst = session.Poll(1000, out steps, out wait) == HighOrderPoll.Start
                && ReferenceEquals(steps, high.PressSteps) && session.InFlight;
            // A key-up during Press is recorded and runs after the press steps.
            // Immediate interruption is reserved for an in-flight Hold round.
            session.RequestRelease();
            bool heldRelease = session.ReleaseRequested && session.Stage == HighOrderPhase.Press;
            bool pressCannotAbort = !session.AbortInFlightHold();
            session.CompletePhase();
            bool releaseAfterPress = session.Poll(1001, out steps, out wait) == HighOrderPoll.Start
                && ReferenceEquals(steps, high.ReleaseSteps);
            session.CompletePhase();
            bool done = session.Poll(1002, out steps, out wait) == HighOrderPoll.Done && session.IsDone;
            Check("high-order: press completes before a pending release", pressFirst && heldRelease && pressCannotAbort && releaseAfterPress, "");
            Check("high-order: release phase is the final phase", done, "");

            HighOrderMacroSession timed = new HighOrderMacroSession(high, 0);
            timed.Poll(0, out steps, out wait); timed.CompletePhase();
            bool waitBeforeFirst = timed.Poll(449, out steps, out wait) == HighOrderPoll.Wait && wait == 1;
            bool firstBeat = timed.Poll(450, out steps, out wait) == HighOrderPoll.Start && ReferenceEquals(steps, high.HoldSteps);
            timed.CompletePhase();
            bool waitInterval = timed.Poll(451, out steps, out wait) == HighOrderPoll.Wait && wait == 32;
            bool nextBeat = timed.Poll(482, out steps, out wait) == HighOrderPoll.Wait && wait == 1
                && timed.Poll(483, out steps, out wait) == HighOrderPoll.Start;
            timed.CompletePhase();
            Check("high-order: first hold waits 450 ms and later rounds follow every 33 ms",
                waitBeforeFirst && firstBeat && waitInterval && nextBeat, "wait=" + wait);
            bool overdue = timed.Poll(1000, out steps, out wait) == HighOrderPoll.Start;
            timed.CompletePhase();
            bool noDebt = timed.Poll(1032, out steps, out wait) == HighOrderPoll.Wait && wait == 1
                && timed.Poll(1033, out steps, out wait) == HighOrderPoll.Start;
            timed.RequestRelease();
            bool abortedHold = timed.AbortInFlightHold();
            bool abortState = !timed.InFlight && timed.Stage == HighOrderPhase.Hold;
            HighOrderPoll releasePoll = timed.Poll(1034, out steps, out wait);
            bool abortOnlyOnce = !timed.AbortInFlightHold();
            timed.CompletePhase();
            Check("high-order: an overrun round starts now and the next beat waits a full interval", overdue && noDebt, "");
            Check("high-order: releasing a key aborts an in-flight hold and starts release immediately",
                abortedHold && abortState && releasePoll == HighOrderPoll.Start
                && ReferenceEquals(steps, high.ReleaseSteps) && abortOnlyOnce, "poll=" + releasePoll);

            HighOrderMacroSession waiting = new HighOrderMacroSession(high, 0);
            waiting.Poll(0, out steps, out wait); waiting.CompletePhase();
            waiting.Poll(1, out steps, out wait);
            bool waitingCannotAbort = !waiting.AbortInFlightHold();
            waiting.RequestRelease();
            HighOrderPoll earlyRelease = waiting.Poll(2, out steps, out wait);
            bool earlyReleaseSteps = ReferenceEquals(steps, high.ReleaseSteps);
            waiting.CompletePhase();
            bool waitDone = waiting.Poll(3, out steps, out wait) == HighOrderPoll.Done;
            Check("high-order: release while waiting for the first hold skips the hold",
                earlyRelease == HighOrderPoll.Start && earlyReleaseSteps && waitDone && waitingCannotAbort,
                "poll=" + earlyRelease + " stage=" + waiting.Stage + " same=" + earlyReleaseSteps + " done=" + waitDone);

            Macro noHold = new Macro { Name = "无按住", Kind = MacroKinds.HighOrder };
            noHold.PressSteps.Add(Step("input.keys", "A"));
            HighOrderMacroSession indefinite = new HighOrderMacroSession(noHold, 0);
            indefinite.Poll(0, out steps, out wait); indefinite.CompletePhase();
            bool waitsForRelease = indefinite.Poll(1, out steps, out wait) == HighOrderPoll.Wait && wait < 0;
            indefinite.RequestRelease();
            bool noHoldDone = indefinite.Poll(2, out steps, out wait) == HighOrderPoll.Done;
            Check("high-order: missing hold phase waits for release without polling timer",
                waitsForRelease && noHoldDone, "");

            Macro releaseOnly = new Macro { Name = "仅抬起", Kind = MacroKinds.HighOrder };
            releaseOnly.ReleaseSteps.Add(Step("input.keys", "C"));
            HighOrderMacroSession emptyPress = new HighOrderMacroSession(releaseOnly, 0);
            HighOrderPoll skip = emptyPress.Poll(0, out steps, out wait);
            emptyPress.RequestRelease();
            HighOrderPoll skippedToRelease = emptyPress.Poll(1, out steps, out wait);
            emptyPress.CompletePhase();
            Check("high-order: empty phases are skipped without losing a pending release",
                skip == HighOrderPoll.Wait && skippedToRelease == HighOrderPoll.Start && emptyPress.Poll(2, out steps, out wait) == HighOrderPoll.Done, "");
        }

        private static void TestHighOrderDataAndImport()
        {
            Check("config schema version is 8", ConfigStore.CreateDefault().ConfigVersion == 8,
                "version=" + ConfigStore.CreateDefault().ConfigVersion);

            Macro high = NewHighMacro("高级测试", "high-original");
            Macro child = NewStandardMacro("子宏", "child-original");
            high.HoldSteps.Add(Step(child.ActionId, ""));
            high.Note = "三轮说明";
            high.RestoreCursor = true;
            Macro clone = high.Clone();
            clone.HoldSteps[0].Param = "changed";
            Check("high-order clone keeps kind and all three phases independently",
                clone.IsHighOrder && clone.PressSteps.Count == 1 && clone.HoldSteps.Count == 2 && clone.ReleaseSteps.Count == 1
                && !ReferenceEquals(high.HoldSteps, clone.HoldSteps) && !ReferenceEquals(high.HoldSteps[0], clone.HoldSteps[0])
                && high.HoldSteps[0].Param == "B", "");

            string path = Path.Combine(ConfigStore.ConfigDirectory, "selftest-high-order.clmacro");
            try
            {
                List<Macro> exportSet = new List<Macro> { high, child };
                MacroFileStore.Save(path, exportSet);
                MacroFile rawFile = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<MacroFile>(File.ReadAllText(path));
                List<Macro> loaded = MacroFileStore.Load(path);
                Macro loadedHigh = MacroLibrary.FindById(loaded, high.Id);
                Check("high-order macro file is version 2 and round-trips every phase",
                    rawFile.Version == 2 && loaded.Count == 2 && loadedHigh != null && loadedHigh.IsHighOrder
                    && loadedHigh.PressSteps.Count == 1 && loadedHigh.HoldSteps.Count == 2 && loadedHigh.ReleaseSteps.Count == 1
                    && loadedHigh.HoldSteps[1].Action == child.ActionId, "");

                MacroFileStore.Save(path, new List<Macro> { child });
                MacroFile standardFile = new System.Web.Script.Serialization.JavaScriptSerializer()
                    .Deserialize<MacroFile>(File.ReadAllText(path));
                Check("standard-only macro files keep version 1", standardFile.Version == 1, "");
                File.WriteAllText(path, "{\"Version\":3,\"Macros\":[]}");
                bool rejected = false;
                try { MacroFileStore.Load(path); }
                catch (InvalidDataException) { rejected = true; }
                Check("a macro file from a newer version is rejected", rejected, "");
            }
            finally { try { File.Delete(path); } catch { } }

            string legacyPath = Path.Combine(ConfigStore.ConfigDirectory, "selftest-legacy-macro.clmacro");
            try
            {
                File.WriteAllText(legacyPath, "{\"Version\":1,\"Macros\":[{\"Id\":\"legacy-id\",\"Name\":\"旧宏\",\"Steps\":[{\"Action\":\"input.keys\",\"Param\":\"A\",\"DelayMs\":0,\"Count\":1}]}]}");
                List<Macro> legacy = MacroFileStore.Load(legacyPath);
                Check("a missing kind in old macro data means standard",
                    legacy.Count == 1 && legacy[0].Kind == MacroKinds.Standard && !legacy[0].IsHighOrder && legacy[0].Steps.Count == 1, "");
            }
            finally { try { File.Delete(legacyPath); } catch { } }

            List<string> missing;
            List<Macro> expanded = MacroLibrary.CollectForExport(new List<Macro> { high, child }, new List<Macro> { high }, out missing);
            Check("exporting a high-order macro recursively includes standard dependencies",
                expanded.Count == 2 && expanded.Contains(child) && missing.Count == 0, "count=" + expanded.Count);
            high.PressSteps.Add(Step("macro.missing-id", ""));
            MacroLibrary.CollectForExport(new List<Macro> { high, child }, new List<Macro> { high }, out missing);
            Check("export reports a missing referenced macro", missing.Count == 1 && missing[0] == "macro.missing-id", "count=" + missing.Count);
            high.PressSteps.RemoveAt(high.PressSteps.Count - 1);

            Macro importedHigh = NewHighMacro("导入高阶", "import-high-old");
            Macro importedChild = NewStandardMacro("导入子宏", "import-child-old");
            importedHigh.HoldSteps.Add(Step(importedChild.ActionId, ""));
            Macro kept = NewStandardMacro("已有宏", "existing-kept");
            List<Macro> incoming = new List<Macro> { importedHigh, importedChild };
            List<Macro> prepared;
            string importError = MacroLibrary.PrepareImport(new List<Macro> { kept }, incoming, out prepared);
            Macro preparedChild = prepared.Count == 2 ? prepared[1] : null;
            Check("import gives every macro a fresh id and rewrites internal references",
                importError == null && prepared.Count == 2 && prepared[0].Id != "import-high-old"
                && preparedChild != null && preparedChild.Id != "import-child-old" && kept.Id == "existing-kept"
                && prepared[0].HoldSteps[1].Action == preparedChild.ActionId, importError ?? "");

            Macro badHigh = NewHighMacro("非法嵌套高阶", "bad-high-old");
            Macro badRoot = NewStandardMacro("非法标准", "bad-root-old");
            badRoot.Steps.Add(Step(badHigh.ActionId, ""));
            List<Macro> refused;
            string nestedError = MacroLibrary.PrepareImport(null, new List<Macro> { badRoot, badHigh }, out refused);
            Check("import rejects a standard macro that references a high-order macro",
                nestedError != null && nestedError.IndexOf("不能嵌套", StringComparison.Ordinal) >= 0, nestedError ?? "");

            Macro cycleA = NewStandardMacro("环A", "cycle-a-old");
            Macro cycleB = NewStandardMacro("环B", "cycle-b-old");
            cycleA.Steps.Add(Step(cycleB.ActionId, ""));
            cycleB.Steps.Add(Step(cycleA.ActionId, ""));
            string cycleError = MacroLibrary.PrepareImport(null, new List<Macro> { cycleA, cycleB }, out refused);
            Check("import validates cycles across the whole batch before committing",
                cycleError != null && cycleError.IndexOf("循环", StringComparison.Ordinal) >= 0, cycleError ?? "");

            AppSettings settings = ConfigStore.CreateDefault();
            settings.Macros = new List<Macro> { NewHighMacro("配置高阶", "config-high"), NewStandardMacro("配置标准", "config-standard") };
            ConfigStore.Normalize(settings);
            string configPath = Path.Combine(ConfigStore.ConfigDirectory, "selftest-high-config.json");
            try
            {
                ConfigStore.Export(settings, configPath);
                AppSettings restored = ConfigStore.Import(configPath);
                Macro cfg = MacroLibrary.FindById(restored.Macros, "config-high");
                Check("config export/import preserves high-order macros and schema version 8",
                    restored.ConfigVersion == 8 && cfg != null && cfg.IsHighOrder && cfg.StepCount == 3
                    && cfg.PressSteps.Count == 1 && cfg.HoldSteps.Count == 1 && cfg.ReleaseSteps.Count == 1, "");
            }
            finally { try { File.Delete(configPath); } catch { } }

            ActionCatalog.RegisterMacros(new List<Macro> { high, child });
            ActionDef highDef = ActionCatalog.Get(high.ActionId);
            ActionDef childDef = ActionCatalog.Get(child.ActionId);
            Check("high-order action is not repeatable; a standard nested action still is",
                highDef.IsHighOrderMacro && !highDef.Repeatable && highDef.MacroStepCount == high.StepCount
                && childDef.IsMacro && !childDef.IsHighOrderMacro && childDef.Repeatable, "");
            ActionCatalog.RegisterMacros(null);
        }

        private static void TestHighOrderBindings()
        {
            Macro high = NewHighMacro("绑定高阶", "binding-high");
            AppSettings settings = ConfigStore.CreateDefault();
            settings.TapAction = "none";
            settings.Macros = new List<Macro> { high };
            settings.Mappings = new List<KeyMapping>();
            KeyMapping mapping = new KeyMapping { Id = "high-binding", Caps = true, KeyCode = Keys.E, Action = high.ActionId, TriggerMode = "hold" };
            settings.Mappings.Add(mapping);
            ActionCatalog.RegisterMacros(settings.Macros);
            HotkeyManager manager = new HotkeyManager(settings, IntPtr.Zero);
            MethodInfo handler = typeof(HotkeyManager).GetMethod("OnHookKey", BindingFlags.Instance | BindingFlags.NonPublic);
            List<long> pressed = new List<long>();
            List<long> released = new List<long>();
            int standardTriggers = 0;
            manager.HighOrderPressed += delegate(KeyMapping m, long token) { pressed.Add(token); };
            manager.HighOrderReleased += delegate(long token) { released.Add(token); };
            manager.ActionTriggered += delegate(KeyMapping m) { standardTriggers++; };
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, true) });
            handler.Invoke(manager, new object[] { Key(Keys.E, true) });
            handler.Invoke(manager, new object[] { Key(Keys.E, true) });
            bool onePress = pressed.Count == 1 && pressed[0] != 0 && standardTriggers == 0;
            handler.Invoke(manager, new object[] { Key(Keys.CapsLock, false) });
            handler.Invoke(manager, new object[] { Key(Keys.E, false) });
            handler.Invoke(manager, new object[] { Key(Keys.E, false) });
            Check("a high-order shortcut fires once on press and its physical release survives Caps up",
                onePress && released.Count == 1 && released[0] == pressed[0], "pressed=" + pressed.Count + " released=" + released.Count);
            manager.Dispose();
            ActionCatalog.RegisterMacros(null);
        }

        private static object ReadPrivateMember(object target, string name)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new Exception("missing field " + name);
            return field.GetValue(target);
        }

        private static void WritePrivateMember(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
            if (field == null) throw new Exception("missing field " + name);
            field.SetValue(target, value);
        }

        private static void TestHighOrderHoldPassThrough()
        {
            Macro high = NewHighMacro("按住直通", "pass-high");
            Macro standard = NewStandardMacro("普通快捷键", "pass-standard");
            AppSettings settings = ConfigStore.CreateDefault();
            settings.TapAction = "none";
            settings.WheelStep = 120;
            settings.Macros = new List<Macro> { high, standard };
            settings.Mappings = new List<KeyMapping>();
            settings.Mappings.Add(new KeyMapping { Id = "pass-high-key", Caps = true, KeyCode = Keys.E, Action = high.ActionId, TriggerMode = "hold" });
            settings.Mappings.Add(new KeyMapping { Id = "pass-standard-key", Caps = true, KeyCode = Keys.F, Action = standard.ActionId, TriggerMode = "once" });
            settings.Mappings.Add(new KeyMapping { Id = "pass-standard-right", Caps = true, KeyCode = (Keys)MouseKeys.Right, Action = standard.ActionId, TriggerMode = "once" });
            settings.Mappings.Add(new KeyMapping { Id = "pass-standard-wheel", Caps = true, KeyCode = (Keys)MouseKeys.WheelUp, Action = standard.ActionId, TriggerMode = "once" });
            ActionCatalog.RegisterMacros(settings.Macros);
            SyntheticLedger.Clear();
            HotkeyManager manager = new HotkeyManager(settings, IntPtr.Zero);
            bool holding = false;
            manager.HighOrderHoldProbe = delegate { return holding; };
            MethodInfo keyHandler = typeof(HotkeyManager).GetMethod("OnHookKey", BindingFlags.Instance | BindingFlags.NonPublic);
            MethodInfo mouseHandler = typeof(HotkeyManager).GetMethod("OnHookMouse", BindingFlags.Instance | BindingFlags.NonPublic);
            Func<Keys, bool, bool> key = delegate(Keys k, bool down)
            {
                return (bool)keyHandler.Invoke(manager, new object[] { Key(k, down) });
            };
            Func<Keys, bool, bool> mouse = delegate(Keys k, bool down)
            {
                MouseButtonEventArgs args = new MouseButtonEventArgs(k, down, !down, false, false, 0);
                return (bool)mouseHandler.Invoke(manager, new object[] { args });
            };
            Func<Keys, int, bool> wheel = delegate(Keys k, int delta)
            {
                MouseButtonEventArgs args = new MouseButtonEventArgs(k, true, false, true, false, delta);
                return (bool)mouseHandler.Invoke(manager, new object[] { args });
            };
            List<long> pressed = new List<long>();
            List<long> released = new List<long>();
            int standardTriggers = 0;
            manager.HighOrderPressed += delegate(KeyMapping m, long token) { pressed.Add(token); };
            manager.HighOrderReleased += delegate(long token) { released.Add(token); };
            manager.ActionTriggered += delegate(KeyMapping m) { standardTriggers++; };

            // Press remains the normal Caps layer: another shortcut still fires.
            bool capsDown = key(Keys.CapsLock, true);
            bool triggerDown = key(Keys.E, true);
            bool pressOtherDown = key(Keys.F, true);
            bool pressOtherUp = key(Keys.F, false);
            bool pressUnboundDown = key(Keys.H, true);
            bool pressUnboundUp = key(Keys.H, false);
            holding = true;
            bool holdOtherDown = key(Keys.F, true);
            bool holdOtherRepeat = key(Keys.F, true);
            HashSet<Keys> swallowedKeys = (HashSet<Keys>)ReadPrivateMember(manager, "_swallowedKeys");
            HashSet<Keys> passedKeys = (HashSet<Keys>)ReadPrivateMember(manager, "_passedThroughKeys");
            bool holdOtherMarked = passedKeys.Contains(Keys.F) && !swallowedKeys.Contains(Keys.F);
            bool holdOtherUp = key(Keys.F, false);
            bool holdOtherClean = !passedKeys.Contains(Keys.F) && !swallowedKeys.Contains(Keys.F);
            bool holdUnboundDown = key(Keys.G, true);
            bool holdUnboundRepeat = key(Keys.G, true);
            bool holdUnboundUp = key(Keys.G, false);
            bool triggerRepeat = key(Keys.E, true);
            bool triggerRepeatSwallowed = pressed.Count == 1;
            int mouseBefore = standardTriggers;

            // A key that went down during Hold stays passed after Hold ends; otherwise
            // its repeats and release would vanish in the middle of being typed.
            bool crossDown = key(Keys.F, true);
            holding = false;
            bool crossRepeat = key(Keys.F, true);
            bool crossUp = key(Keys.F, false);
            bool triggerUp = key(Keys.E, false);
            bool afterReleaseDown = key(Keys.F, true);
            bool afterReleaseUp = key(Keys.F, false);
            bool afterReleaseTriggered = standardTriggers == mouseBefore + 1;
            bool afterReleaseClean = passedKeys.Count == 0 && swallowedKeys.Count == 0;

            // Caps may be lifted and pressed again during Hold; this must not reopen
            // the other shortcuts while the hold probe is still true.
            bool secondTriggerDown = key(Keys.E, true);
            holding = true;
            bool capsUpDuringHold = key(Keys.CapsLock, false);
            bool capsUpOtherDown = key(Keys.F, true);
            bool capsUpOtherRepeat = key(Keys.F, true);
            bool capsUpOtherUp = key(Keys.F, false);
            bool capsDownAgain = key(Keys.CapsLock, true);
            bool heldAcrossCapsDown = key(Keys.G, true);
            bool heldAcrossCapsRepeat = key(Keys.G, true);
            bool heldAcrossCapsUp = key(Keys.G, false);
            bool triggerUpAgain = key(Keys.E, false);
            holding = false;
            bool restoredAgainDown = key(Keys.F, true);
            bool restoredAgainUp = key(Keys.F, false);
            bool finalCapsUp = key(Keys.CapsLock, false);
            bool keyboardPass = capsDown && triggerDown && pressOtherDown && pressOtherUp
                && pressUnboundDown && pressUnboundUp
                && !holdOtherDown && !holdOtherRepeat && holdOtherMarked && !holdOtherUp && holdOtherClean
                && !holdUnboundDown && !holdUnboundRepeat && !holdUnboundUp
                && triggerRepeat && triggerRepeatSwallowed
                && !crossDown && !crossRepeat && !crossUp && triggerUp
                && afterReleaseDown && afterReleaseUp && afterReleaseTriggered && afterReleaseClean
                && secondTriggerDown && capsUpDuringHold
                && !capsUpOtherDown && !capsUpOtherRepeat && !capsUpOtherUp
                && capsDownAgain && !heldAcrossCapsDown && !heldAcrossCapsRepeat && !heldAcrossCapsUp
                && triggerUpAgain && restoredAgainDown && restoredAgainUp && finalCapsUp
                && pressed.Count == 2 && released.Count == 2 && released[0] == pressed[0] && released[1] == pressed[1]
                && standardTriggers == 3;
            Check("high-order hold gate: other keyboard shortcuts pass through for the whole Hold gesture",
                keyboardPass, "triggers=" + standardTriggers + " pressed=" + pressed.Count + " released=" + released.Count
                + " marks=" + passedKeys.Count + "/" + swallowedKeys.Count);

            // Mouse buttons and the wheel use their own hook handler. A bound right
            // button and wheel must pass untouched during Hold, and a partly accumulated
            // wheel gesture must not leak into the next shortcut after Hold ends.
            int beforeMouse = standardTriggers;
            int beforePresses = pressed.Count;
            int beforeReleases = released.Count;
            bool capsDownMouse = key(Keys.CapsLock, true);
            bool triggerDownMouse = key(Keys.E, true);
            holding = true;
            WritePrivateMember(manager, "_wheelAccum", 80);
            WritePrivateMember(manager, "_wheelSign", 1);
            WritePrivateMember(manager, "_wheelAt", DateTime.UtcNow);
            bool rightDown = mouse((Keys)MouseKeys.Right, true);
            bool rightRepeat = mouse((Keys)MouseKeys.Right, true);
            HashSet<Keys> swallowedMouse = (HashSet<Keys>)ReadPrivateMember(manager, "_swallowedMouseButtons");
            HashSet<Keys> passedMouse = (HashSet<Keys>)ReadPrivateMember(manager, "_passedThroughMouseButtons");
            bool rightMarked = passedMouse.Contains((Keys)MouseKeys.Right) && !swallowedMouse.Contains((Keys)MouseKeys.Right);
            bool rightUp = mouse((Keys)MouseKeys.Right, false);
            bool leftDown = mouse((Keys)MouseKeys.Left, true);
            bool leftUp = mouse((Keys)MouseKeys.Left, false);
            bool wheelDuringHold = wheel((Keys)MouseKeys.WheelUp, 60);
            int wheelAccumAfterPass = (int)ReadPrivateMember(manager, "_wheelAccum");
            int wheelSignAfterPass = (int)ReadPrivateMember(manager, "_wheelSign");
            bool mouseCleanDuringHold = passedMouse.Count == 0 && swallowedMouse.Count == 0;
            bool triggerUpMouse = key(Keys.E, false);
            holding = false;
            bool rightRestoredDown = mouse((Keys)MouseKeys.Right, true);
            bool rightRestoredUp = mouse((Keys)MouseKeys.Right, false);
            bool wheelBelowStep = wheel((Keys)MouseKeys.WheelUp, 60);
            int triggersBeforeWheel = standardTriggers;
            bool wheelAfterHold = wheel((Keys)MouseKeys.WheelUp, 60);
            bool mousePass = capsDownMouse && triggerDownMouse
                && !rightDown && !rightRepeat && rightMarked && !rightUp
                && !leftDown && !leftUp
                && !wheelDuringHold && wheelAccumAfterPass == 0 && wheelSignAfterPass == 0
                && mouseCleanDuringHold && triggerUpMouse
                && rightRestoredDown && rightRestoredUp
                && wheelBelowStep && triggersBeforeWheel == beforeMouse + 1
                && wheelAfterHold && standardTriggers == beforeMouse + 2
                && key(Keys.CapsLock, false)
                && pressed.Count == beforePresses + 1 && released.Count == beforeReleases + 1
                && ((HashSet<Keys>)ReadPrivateMember(manager, "_swallowedMouseButtons")).Count == 0
                && ((HashSet<Keys>)ReadPrivateMember(manager, "_passedThroughMouseButtons")).Count == 0;
            Check("high-order hold gate: mouse buttons and wheel pass without stale Caps-layer marks",
                mousePass, "triggers=" + standardTriggers + " wheelAccum=" + wheelAccumAfterPass
                + " marks=" + passedMouse.Count + "/" + swallowedMouse.Count);

            manager.Dispose();
            ActionCatalog.RegisterMacros(null);
            SyntheticLedger.Clear();
        }


        private static void TestHighOrderModifierLifecycle()
        {
            Macro high = NewHighMacro("修饰键直通", "modifier-high");
            AppSettings settings = ConfigStore.CreateDefault();
            settings.TapAction = "none";
            settings.Macros = new List<Macro> { high };
            settings.Mappings = new List<KeyMapping>();
            settings.Mappings.Add(new KeyMapping { Id = "modifier-high-key", Caps = true, KeyCode = Keys.E, Action = high.ActionId, TriggerMode = "hold" });
            ActionCatalog.RegisterMacros(settings.Macros);
            MethodInfo handler = typeof(HotkeyManager).GetMethod("OnHookKey", BindingFlags.Instance | BindingFlags.NonPublic);

            // 1. Ctrl is held before Caps: its repeat must stay on the suppressed side
            //    of the Caps layer, so its eventual real up passes to the target.
            HotkeyManager manager = new HotkeyManager(settings, IntPtr.Zero);
            try
            {
                bool targetDown = false;
                int syntheticDowns = 0, syntheticUps = 0;
                manager.SendKeyState = delegate(Keys k, bool up)
                {
                    if (k != Keys.LControlKey) return;
                    if (up) { targetDown = false; syntheticUps++; }
                    else { targetDown = true; syntheticDowns++; }
                };
                Func<Keys, bool, bool> key = delegate(Keys k, bool down)
                {
                    bool swallowed = (bool)handler.Invoke(manager, new object[] { Key(k, down) });
                    if (!swallowed && k == Keys.LControlKey) targetDown = down;
                    return swallowed;
                };
                bool firstCtrlDownPassed = !key(Keys.LControlKey, true);
                bool capsDown = key(Keys.CapsLock, true);
                bool ctrlWasSuppressed = !targetDown;
                bool ctrlRepeatSwallowed = key(Keys.LControlKey, true);
                bool triggerDown = key(Keys.E, true);
                bool capsUp = key(Keys.CapsLock, false);
                bool ctrlRestoredDown = targetDown;
                bool ctrlUpPassed = !key(Keys.LControlKey, false);
                bool ctrlReleasedAtTarget = !targetDown;
                bool triggerUp = key(Keys.E, false);
                bool setsClean = ((HashSet<Keys>)ReadPrivateMember(manager, "_swallowedModifiers")).Count == 0
                    && ((HashSet<Keys>)ReadPrivateMember(manager, "_suppressedModifiers")).Count == 0
                    && ((HashSet<Keys>)ReadPrivateMember(manager, "_physicalModifiers")).Count == 0;
                Check("held-before-Caps modifier keeps its repeat suppressed and its up reaches the target",
                    firstCtrlDownPassed && capsDown && ctrlWasSuppressed && ctrlRepeatSwallowed
                    && triggerDown && capsUp && ctrlRestoredDown && ctrlUpPassed && ctrlReleasedAtTarget && triggerUp
                    && syntheticDowns == 1 && syntheticUps == 1 && setsClean,
                    "downPass=" + firstCtrlDownPassed + " caps=" + capsDown + " sweep=" + ctrlWasSuppressed
                    + " repeat=" + ctrlRepeatSwallowed + " capsUp=" + capsUp + " restored=" + ctrlRestoredDown
                    + " upPass=" + ctrlUpPassed + " targetDown=" + targetDown
                    + " emitted=" + syntheticDowns + "/" + syntheticUps + " sets=" + setsClean);
            }
            finally { manager.Dispose(); }

            // 2. Ctrl is first swallowed under Caps. Caps closes while Ctrl stays down;
            //    its later Windows repeat must remain swallowed and its up must end it.
            manager = new HotkeyManager(settings, IntPtr.Zero);
            try
            {
                bool targetDown = false;
                bool holding = false;
                int synthetic = 0;
                manager.HighOrderHoldProbe = delegate { return holding; };
                manager.SendKeyState = delegate(Keys k, bool up)
                {
                    if (k == Keys.LControlKey) { targetDown = !up; synthetic++; }
                };
                Func<Keys, bool, bool> key = delegate(Keys k, bool down)
                {
                    bool swallowed = (bool)handler.Invoke(manager, new object[] { Key(k, down) });
                    if (!swallowed && k == Keys.LControlKey) targetDown = down;
                    return swallowed;
                };
                bool capsDown = key(Keys.CapsLock, true);
                bool triggerDown = key(Keys.E, true);
                bool firstCtrlDownSwallowed = key(Keys.LControlKey, true);
                holding = true;
                bool capsUp = key(Keys.CapsLock, false);
                bool triggerUp = key(Keys.E, false);
                holding = false;
                bool repeatAfterCapsSwallowed = key(Keys.LControlKey, true);
                bool ctrlUpSwallowed = key(Keys.LControlKey, false);
                bool neverReachedTarget = !targetDown && synthetic == 0;
                bool marksCleared = ((HashSet<Keys>)ReadPrivateMember(manager, "_swallowedModifiers")).Count == 0;
                bool freshCtrlDownPassed = !key(Keys.LControlKey, true);
                bool freshCtrlUpPassed = !key(Keys.LControlKey, false);
                bool freshCtrlReleased = !targetDown;
                Check("caps-swallowed modifier stays swallowed through post-Caps repeats, then releases cleanly",
                    capsDown && triggerDown && firstCtrlDownSwallowed && triggerUp && capsUp
                    && repeatAfterCapsSwallowed && ctrlUpSwallowed && neverReachedTarget && marksCleared
                    && freshCtrlDownPassed && freshCtrlUpPassed && freshCtrlReleased,
                    "first=" + firstCtrlDownSwallowed + " repeat=" + repeatAfterCapsSwallowed
                    + " up=" + ctrlUpSwallowed + " targetDown=" + targetDown + " emitted=" + synthetic
                    + " marksClear=" + marksCleared + " fresh=" + freshCtrlDownPassed + "/" + freshCtrlUpPassed);
            }
            finally { manager.Dispose(); }

            // 3. A pre-Caps modifier released during Caps is consumed as suppressed. It
            //    must not leave a swallowed mark that breaks the next fresh Ctrl press.
            manager = new HotkeyManager(settings, IntPtr.Zero);
            try
            {
                bool targetDown = false;
                manager.SendKeyState = delegate(Keys k, bool up)
                {
                    if (k == Keys.LControlKey) targetDown = !up;
                };
                Func<Keys, bool, bool> key = delegate(Keys k, bool down)
                {
                    bool swallowed = (bool)handler.Invoke(manager, new object[] { Key(k, down) });
                    if (!swallowed && k == Keys.LControlKey) targetDown = down;
                    return swallowed;
                };
                bool ctrlDownPassed = !key(Keys.LControlKey, true);
                bool capsDown = key(Keys.CapsLock, true);
                bool suppressedUp = !targetDown;
                bool ctrlRepeatSwallowed = key(Keys.LControlKey, true);
                bool physicalUpSwallowed = key(Keys.LControlKey, false);
                bool stayReleasedDuringCaps = !targetDown;
                bool capsUpDidNothing = key(Keys.CapsLock, false) && !targetDown;
                bool setsClean = ((HashSet<Keys>)ReadPrivateMember(manager, "_swallowedModifiers")).Count == 0
                    && ((HashSet<Keys>)ReadPrivateMember(manager, "_suppressedModifiers")).Count == 0;
                bool freshDownPassed = !key(Keys.LControlKey, true);
                bool freshUpPassed = !key(Keys.LControlKey, false);
                Check("modifier released during Caps does not leave a swallowed mark behind",
                    ctrlDownPassed && capsDown && suppressedUp && ctrlRepeatSwallowed && physicalUpSwallowed
                    && stayReleasedDuringCaps && capsUpDidNothing && setsClean
                    && freshDownPassed && freshUpPassed && !targetDown,
                    "caps=" + capsDown + " repeat=" + ctrlRepeatSwallowed + " up=" + physicalUpSwallowed
                    + " duringCaps=" + stayReleasedDuringCaps + " afterCaps=" + targetDown + " sets=" + setsClean);
            }
            finally { manager.Dispose(); }

            ActionCatalog.RegisterMacros(null);
        }

        private static void TestHighOrderHoldProbe()
        {
            Macro high = new Macro { Name = "按住探针", Id = "probe-high", Kind = MacroKinds.HighOrder };
            MacroStep press = Step(ActionCatalog.None, "");
            press.Count = 24;
            high.PressSteps.Add(press);
            high.HoldSteps.Add(Step(ActionCatalog.None, ""));
            MacroStep release = Step(ActionCatalog.None, "");
            release.Count = 24;
            high.ReleaseSteps.Add(release);
            Macro standard = new Macro { Name = "标准探针", Id = "probe-standard", Kind = MacroKinds.Standard };
            MacroStep standardStep = Step(ActionCatalog.None, "");
            standardStep.Count = 24;
            standard.Steps.Add(standardStep);
            List<Macro> macros = new List<Macro> { high, standard };
            HoldCancelHost host = new HoldCancelHost();
            using (Control anchor = new Control())
            {
                anchor.CreateControl();
                using (ActionExecutor executor = new ActionExecutor(host, anchor))
                using (MacroRunner runner = new MacroRunner(executor, host, delegate { return macros; }, delegate { return false; }))
                {
                    string error;
                    long token = 0x51A7E001L;
                    bool started = runner.StartHighOrder(high.ActionId, token, out error);
                    bool pressFalse = started && runner.RunningPhase == "按下" && !runner.IsHighOrderHolding;
                    Stopwatch clock = Stopwatch.StartNew();
                    bool holdTrue = false;
                    bool falseOnlyInHold = true;
                    while (started && runner.IsRunning && clock.ElapsedMilliseconds < 2500 && !holdTrue)
                    {
                        Application.DoEvents();
                        if (runner.IsHighOrderHolding && runner.RunningPhase == "按住") holdTrue = true;
                        if (runner.IsHighOrderHolding && runner.RunningPhase != "按住") falseOnlyInHold = false;
                        Thread.Sleep(1);
                    }
                    bool accepted = runner.RequestHighOrderRelease(token);
                    bool falseWhenReleaseRequested = !runner.IsHighOrderHolding;
                    bool sawRelease = false;
                    bool releaseFalse = true;
                    Stopwatch finishClock = Stopwatch.StartNew();
                    while (runner.IsRunning && finishClock.ElapsedMilliseconds < 2500)
                    {
                        Application.DoEvents();
                        if (runner.RunningPhase == "抬起")
                        {
                            sawRelease = true;
                            if (runner.IsHighOrderHolding) releaseFalse = false;
                        }
                        Thread.Sleep(1);
                    }
                    bool finished = !runner.IsRunning && !runner.IsHighOrderHolding;
                    Check("high-order hold probe: true only in Hold and false as soon as release is requested",
                        started && pressFalse && holdTrue && falseOnlyInHold && accepted && falseWhenReleaseRequested
                        && sawRelease && releaseFalse && finished,
                        "started=" + started + " pressFalse=" + pressFalse + " holdTrue=" + holdTrue
                        + " accepted=" + accepted + " sawRelease=" + sawRelease + " finished=" + finished
                        + " error=" + (error ?? ""));

                    long token2 = 0x51A7E002L;
                    bool started2 = runner.StartHighOrder(high.ActionId, token2, out error);
                    Stopwatch holdClock = Stopwatch.StartNew();
                    while (started2 && runner.IsRunning && holdClock.ElapsedMilliseconds < 2500 && !runner.IsHighOrderHolding)
                    {
                        Application.DoEvents();
                        Thread.Sleep(1);
                    }
                    bool heldBeforeStop = runner.IsHighOrderHolding;
                    runner.Stop();
                    bool stoppedFalse = !runner.IsHighOrderHolding && !runner.IsRunning;
                    string standardError;
                    bool standardStarted = runner.Start(standard.ActionId, out standardError);
                    bool standardFalse = standardStarted && runner.IsRunning && !runner.IsHighOrderHolding;
                    runner.Stop();
                    Check("high-order hold probe: Stop clears Hold and a standard macro never reports holding",
                        started2 && heldBeforeStop && stoppedFalse && standardStarted && standardFalse && !runner.IsHighOrderHolding,
                        "started2=" + started2 + " held=" + heldBeforeStop + " stopped=" + stoppedFalse
                        + " standard=" + standardStarted + "/" + standardFalse + " error=" + (standardError ?? ""));
                }
            }
        }
    }
}
