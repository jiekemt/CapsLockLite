using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal static partial class SelfTest
    {
        private sealed class MacroStateTestHost : IAppHost
        {
            public readonly List<string> Statuses = new List<string>();
            public void OpenCalculator() { }
            public void ReloadFromDisk() { }
            public void ShowMainWindow() { }
            public void ShowStatus(string message, MInfoSeverity severity) { Statuses.Add(message); }
            public void ShowStatus(string message, bool error) { Statuses.Add(message); }
            public void ShowEscapeResult(string escaped, string original) { }
            public void OpenHelp() { }
        }

        private static void TestMacroRunnerState()
        {
            const string name = "运行状态回归";
            // Pure None steps plus a two-step delay exercise scheduling without
            // injecting any real keyboard or mouse input.
            Macro pending = new Macro { Name = name, Id = "state-pending", Kind = MacroKinds.Standard };
            MacroStep wait = Step(ActionCatalog.None, "");
            wait.DelayMs = 160;
            pending.Steps.Add(wait);
            pending.Steps.Add(Step(ActionCatalog.None, ""));
            Macro instant = new Macro { Name = name, Id = "state-instant", Kind = MacroKinds.Standard };
            instant.Steps.Add(Step(ActionCatalog.None, ""));
            // Wait is documented as "after this step finishes", including the last
            // repetition, the last step of a child macro and the parent's delay after it.
            const int trailingMs = 240;
            const int twoStepMs = 200;
            const int repeatMs = 160;
            const int nestedMs = 200;
            Macro singleDelay = new Macro { Name = name, Id = "state-final-single", Kind = MacroKinds.Standard };
            MacroStep finalWait = Step(ActionCatalog.None, "");
            finalWait.DelayMs = trailingMs;
            singleDelay.Steps.Add(finalWait);
            Macro twoDelays = new Macro { Name = name, Id = "state-final-two", Kind = MacroKinds.Standard };
            MacroStep firstWait = Step(ActionCatalog.None, "");
            firstWait.DelayMs = twoStepMs;
            twoDelays.Steps.Add(firstWait);
            MacroStep secondWait = Step(ActionCatalog.None, "");
            secondWait.DelayMs = twoStepMs;
            twoDelays.Steps.Add(secondWait);
            Macro repeatedDelay = new Macro { Name = name, Id = "state-final-repeated", Kind = MacroKinds.Standard };
            MacroStep repeatedWait = Step(ActionCatalog.None, "");
            repeatedWait.DelayMs = repeatMs;
            repeatedWait.Count = 3;
            repeatedDelay.Steps.Add(repeatedWait);
            Macro childDelay = new Macro { Name = name, Id = "state-final-child", Kind = MacroKinds.Standard };
            MacroStep childWait = Step(ActionCatalog.None, "");
            childWait.DelayMs = nestedMs;
            childDelay.Steps.Add(childWait);
            Macro parentDelay = new Macro { Name = name, Id = "state-final-parent", Kind = MacroKinds.Standard };
            MacroStep callChild = Step(childDelay.ActionId, "");
            callChild.DelayMs = nestedMs;
            parentDelay.Steps.Add(callChild);
            List<Macro> macros = new List<Macro> { pending, instant, singleDelay, twoDelays, repeatedDelay, childDelay, parentDelay };
            MacroStateTestHost host = new MacroStateTestHost();
            List<string> states = new List<string>();
            using (Control anchor = new Control())
            {
                anchor.CreateControl();
                using (ActionExecutor executor = new ActionExecutor(host, anchor))
                using (MacroRunner runner = new MacroRunner(executor, host, delegate { return macros; }, delegate { return false; }))
                {
                    runner.StateChanged += delegate { states.Add(runner.IsRunning ? "running:" + runner.RunningName : "stopped"); };
                    string error;
                    bool started = runner.Start(pending.ActionId, out error);
                    bool pendingAtReturn = runner.IsRunning;
                    int immediate = states.Count;
                    string runningNotice = "正在运行宏“" + name + "”";
                    Check("macro state: pending standard run publishes its start edge and notice",
                        started && pendingAtReturn && immediate == 1 && states[0] == "running:" + name
                        && host.Statuses.Count == 1 && host.Statuses[0] == runningNotice,
                        "started=" + started + " pending=" + pendingAtReturn + " immediate=" + immediate + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));
                    Check("macro state: pending run's live-run guard accepts only the active macro",
                        runner.IsRunningNamed(name) && !runner.IsRunningNamed(name + "另一个"),
                        "name=" + (runner.RunningName ?? "null"));
                    Stopwatch clock = Stopwatch.StartNew();
                    while (runner.IsRunning && clock.ElapsedMilliseconds < 2500)
                    {
                        Application.DoEvents();
                        Thread.Sleep(1);
                    }
                    Application.DoEvents();
                    Check("macro state: pending standard run publishes stopped and completion feedback",
                        !runner.IsRunning && states.Count == 2 && states[1] == "stopped" && states[0] == "running:" + name
                        && host.Statuses.Contains("宏执行完毕。"),
                        "states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()));
                    Check("macro state: live-run guard rejects a late UI callback after completion",
                        !runner.IsRunningNamed(name) && runner.RunningName == null,
                        "name=" + (runner.RunningName ?? "null"));

                    states.Clear();
                    host.Statuses.Clear();
                    started = runner.Start(instant.ActionId, out error);
                    bool finishedSynchronously = started && !runner.IsRunning;
                    Check("macro state: a synchronous standard run still reports both edges once",
                        finishedSynchronously && states.Count == 2 && states[0] == "running:" + name && states[1] == "stopped"
                        && host.Statuses.Count == 2 && host.Statuses[0] == runningNotice && host.Statuses[1] == "宏执行完毕。",
                        "started=" + started + " finished=" + finishedSynchronously + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));
                    Check("macro state: an instant run leaves no live authorization for a later running notice",
                        finishedSynchronously && !runner.IsRunningNamed(name),
                        "finished=" + finishedSynchronously + " name=" + (runner.RunningName ?? "null"));
                    Application.DoEvents();
                    Check("macro state: a completed standard run stays idle after queued updates are drained",
                        !runner.IsRunning && runner.RunningName == null && states.Count == 2,
                        "running=" + runner.IsRunning + " name=" + (runner.RunningName ?? "null") + " states=" + string.Join(",", states.ToArray()));

                    // These are real wall-clock runs; only None steps are used, so no
                    // key, mouse event, hook or user configuration is touched.
                    states.Clear();
                    host.Statuses.Clear();
                    started = runner.Start(singleDelay.ActionId, out error);
                    bool runningBeforeTrailingWait = started && runner.IsRunning;
                    long singleElapsed = RunMacroUntilIdle(runner, 1800);
                    Check("macro delay: a one-step macro stays running through its final delay",
                        runningBeforeTrailingWait && !runner.IsRunning && singleElapsed >= trailingMs - 10 && singleElapsed < trailingMs + 1500
                        && states.Count == 2 && states[0] == "running:" + name && states[1] == "stopped"
                        && host.Statuses.Count == 2 && host.Statuses[1] == "宏执行完毕。",
                        "started=" + started + " runningAtStart=" + runningBeforeTrailingWait + " elapsedMs=" + singleElapsed + " expectedMs=" + trailingMs + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));

                    states.Clear();
                    host.Statuses.Clear();
                    started = runner.Start(twoDelays.ActionId, out error);
                    bool twoRunningAtStart = started && runner.IsRunning;
                    long twoElapsed = RunMacroUntilIdle(runner, 2400);
                    Check("macro delay: both waits of a two-step macro are honored",
                        twoRunningAtStart && !runner.IsRunning && twoElapsed >= twoStepMs * 2 - 10 && twoElapsed < twoStepMs * 2 + 1500
                        && states.Count == 2 && states[0] == "running:" + name && states[1] == "stopped"
                        && host.Statuses.Count == 2 && host.Statuses[1] == "宏执行完毕。",
                        "started=" + started + " runningAtStart=" + twoRunningAtStart + " elapsedMs=" + twoElapsed + " expectedMs=" + (twoStepMs * 2) + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));

                    states.Clear();
                    host.Statuses.Clear();
                    started = runner.Start(repeatedDelay.ActionId, out error);
                    bool repeatRunningAtStart = started && runner.IsRunning;
                    long repeatElapsed = RunMacroUntilIdle(runner, 2300);
                    Check("macro delay: every repetition waits, including the last one",
                        repeatRunningAtStart && !runner.IsRunning && repeatElapsed >= repeatMs * 3 - 10 && repeatElapsed < repeatMs * 3 + 1500
                        && states.Count == 2 && host.Statuses.Count == 2 && host.Statuses[1] == "宏执行完毕。",
                        "started=" + started + " runningAtStart=" + repeatRunningAtStart + " elapsedMs=" + repeatElapsed + " expectedMs=" + (repeatMs * 3) + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));

                    states.Clear();
                    host.Statuses.Clear();
                    started = runner.Start(parentDelay.ActionId, out error);
                    bool nestedRunningAtStart = started && runner.IsRunning;
                    long nestedElapsed = RunMacroUntilIdle(runner, 2300);
                    Check("macro delay: child trailing wait and the parent's delay after the call both run",
                        nestedRunningAtStart && !runner.IsRunning && nestedElapsed >= nestedMs * 2 - 10 && nestedElapsed < nestedMs * 2 + 1500
                        && states.Count == 2 && states[0] == "running:" + name && states[1] == "stopped"
                        && host.Statuses.Count == 2 && host.Statuses[1] == "宏执行完毕。",
                        "started=" + started + " runningAtStart=" + nestedRunningAtStart + " elapsedMs=" + nestedElapsed + " expectedMs=" + (nestedMs * 2) + " states=" + string.Join(",", states.ToArray()) + " statuses=" + string.Join("|", host.Statuses.ToArray()) + " error=" + (error ?? ""));
                }
            }
        }

        private static long RunMacroUntilIdle(MacroRunner runner, int watchdogMs)
        {
            Stopwatch clock = Stopwatch.StartNew();
            while (runner.IsRunning && clock.ElapsedMilliseconds < watchdogMs)
            {
                Application.DoEvents();
                Thread.Sleep(1);
            }
            Application.DoEvents();
            return clock.ElapsedMilliseconds;
        }
    }
}
