using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Regression checks for injected key repeats mistaken for new holds.</summary>
    internal static partial class SelfTest
    {
        private sealed class RepeatProbeSink : IInputSink
        {
            public readonly List<InputStroke> Sent = new List<InputStroke>();
            public string Name { get { return "repeat-selftest"; } }
            public bool MarksOwnEvents { get { return false; } }
            public bool SendStrokes(IList<InputStroke> strokes)
            {
                for (int i = 0; i < strokes.Count; i++) Sent.Add(strokes[i]);
                return true;
            }
            public bool SendText(string text) { return false; }
            public bool SendMouseButton(Keys key, bool up) { return false; }
            public bool SendWheel(int delta) { return false; }
        }

        private static void TestSyntheticRepeat()
        {
            FieldInfo backend = typeof(InputPipeline).GetField("_backend",
                BindingFlags.Static | BindingFlags.NonPublic);
            IInputSink previous = (IInputSink)backend.GetValue(null);
            RepeatProbeSink sink = new RepeatProbeSink();
            int oldTtl = SyntheticLedger.TtlMs;
            HotkeyManager manager = null;
            try
            {
                backend.SetValue(null, sink);
                SyntheticLedger.Clear();
                SyntheticLedger.TtlMs = 2000;
                bool first = InputPipeline.SendKeyState(Keys.A, false);
                bool downOwn = SyntheticLedger.Consume(Keys.A, true);
                bool repeat1 = InputPipeline.SendRepeatKeyDown(Keys.A);
                bool repeat1Own = SyntheticLedger.Consume(Keys.A, true);
                bool repeat2 = InputPipeline.SendRepeatKeyDown(Keys.A);
                bool repeat2Own = SyntheticLedger.Consume(Keys.A, true);
                bool heldDuring = SyntheticLedger.IsHeldRepeat(Keys.A);
                bool sentThreeDowns = sink.Sent.Count == 3
                    && sink.Sent[0].Down && sink.Sent[1].Down && sink.Sent[2].Down
                    && sink.Sent[0].Key == Keys.A && sink.Sent[1].Key == Keys.A && sink.Sent[2].Key == Keys.A;
                bool released = InputPipeline.SendKeyState(Keys.A, true);
                bool upOwn = SyntheticLedger.Consume(Keys.A, false);
                bool heldAfterRelease = SyntheticLedger.IsHeldRepeat(Keys.A);
                bool physicalClaimed = SyntheticLedger.Consume(Keys.A, true);
                AppSettings settings = ConfigStore.CreateDefault();
                settings.TapAction = "none";
                manager = new HotkeyManager(settings, IntPtr.Zero);
                MethodInfo handler = typeof(HotkeyManager).GetMethod("OnHookKey",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                bool physicalDown = (bool)handler.Invoke(manager,
                    new object[] { new KeyboardEventArgs(Keys.A, true, false, false, 0) });
                handler.Invoke(manager, new object[] { new KeyboardEventArgs(Keys.A, false, true, false, 0) });
                Check("injected repeats keep one real hold until its release",
                    first && downOwn && repeat1 && repeat1Own && repeat2 && repeat2Own
                    && heldDuring && sentThreeDowns && released && upOwn,
                    "owns=" + downOwn + "/" + repeat1Own + "/" + repeat2Own + " sent=" + sink.Sent.Count);
                Check("physical key works after injected repeats and release",
                    !heldAfterRelease && !physicalClaimed && !physicalDown,
                    "held=" + heldAfterRelease + " claimedOwn=" + physicalClaimed + " swallowed=" + physicalDown);
                manager.Dispose();
                manager = null;

                // A fresh press of the same key is still an independent hold.
                SyntheticLedger.Clear();
                InputPipeline.SendKeyState(Keys.A, false);
                SyntheticLedger.Consume(Keys.A, true);
                InputPipeline.SendKeyState(Keys.A, false);
                SyntheticLedger.Consume(Keys.A, true);
                InputPipeline.SendKeyState(Keys.A, true);
                SyntheticLedger.Consume(Keys.A, false);
                bool olderStillHeld = SyntheticLedger.IsHeldRepeat(Keys.A);
                InputPipeline.SendKeyState(Keys.A, true);
                SyntheticLedger.Consume(Keys.A, false);
                Check("overlapping real presses still release newest first",
                    olderStillHeld && !SyntheticLedger.IsHeldRepeat(Keys.A),
                    "olderStillHeld=" + olderStillHeld + " final=" + SyntheticLedger.IsHeldRepeat(Keys.A));

                // A repeat sent without a preceding down is the only press, so it
                // must get a hold of its own and retire normally.
                SyntheticLedger.Clear();
                InputPipeline.SendRepeatKeyDown(Keys.B);
                SyntheticLedger.Consume(Keys.B, true);
                bool standaloneHeld = SyntheticLedger.IsHeldRepeat(Keys.B);
                InputPipeline.SendKeyState(Keys.B, true);
                SyntheticLedger.Consume(Keys.B, false);
                Check("standalone repeat down falls back to a complete hold",
                    standaloneHeld && !SyntheticLedger.IsHeldRepeat(Keys.B),
                    "held=" + standaloneHeld + " final=" + SyntheticLedger.IsHeldRepeat(Keys.B));
            }
            finally
            {
                if (manager != null) manager.Dispose();
                backend.SetValue(null, previous);
                SyntheticLedger.Clear();
                SyntheticLedger.TtlMs = oldTtl;
            }
        }
    }
}