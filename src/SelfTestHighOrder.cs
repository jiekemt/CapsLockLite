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
            Check("config schema version is 9", ConfigStore.CreateDefault().ConfigVersion == 9,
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
                    restored.ConfigVersion == 9 && cfg != null && cfg.IsHighOrder && cfg.StepCount == 3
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


    }
}
