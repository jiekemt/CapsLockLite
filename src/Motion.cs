using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal enum MotionEase
    {
        Standard,
        Soft,
        Decelerate,
        Accelerate,
        Linear
    }

    /// <summary>One running transition. Cancel is safe to call at any time.</summary>
    internal sealed class MotionHandle
    {
        internal float From;
        internal float To;
        internal int DurationMs;
        internal int FrameCount;
        internal int FrameIndex;
        internal long Started;
        internal MotionEase Ease;
        internal Action<float> Apply;
        internal Action<float, float> ApplySpring;
        internal CardFoldSpring Spring;
        internal Action Complete;
        internal bool Cancelled;

        /// <summary>Latest real-time spring position; meaningful only for spring handles.</summary>
        internal float SpringValue { get { return Spring == null ? From : Spring.Value; } }

        /// <summary>Current spring velocity in openness units per second (kept when retargeting).</summary>
        internal float SpringVelocity { get { return Spring == null ? 0f : Spring.Velocity; } }

        public void Cancel()
        {
            if (Cancelled) return;
            Cancelled = true;
            Motion.Remove(this);
        }
    }

    /// <summary>
    /// Single UI-thread animation scheduler. One 15 ms timer exists only while at
    /// least one transition is running, so idle controls cost nothing.
    /// </summary>
    internal static class Motion
    {
        private const float StandardX1 = 0.8f, StandardY1 = 0f, StandardX2 = 0.2f, StandardY2 = 1f;
        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        private const int TickMs = 15;

        [DllImport("user32.dll")]
        private static extern bool SystemParametersInfo(uint action, uint param, ref int value, uint flags);

        private static readonly object Sync = new object();
        private static readonly List<MotionHandle> Active = new List<MotionHandle>();
        private static Timer _timer;
        private static bool _reduceMotion;

        /// <summary>User preference (设置 → 外观 → 减少动画).</summary>
        public static bool ReduceMotion
        {
            get { return _reduceMotion; }
            set { _reduceMotion = value; }
        }

        /// <summary>True when animation is enabled by both the system and the app setting.</summary>
        public static bool AnimationsEnabled
        {
            get
            {
                if (_reduceMotion) return false;
                try
                {
                    int enabled = 1;
                    if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, ref enabled, 0))
                        return enabled != 0;
                }
                catch { }
                return true;
            }
        }

        public static MotionHandle Animate(float from, float to, int durationMs, MotionEase ease,
            Action<float> apply, Action complete)
        {
            MotionHandle handle = new MotionHandle();
            handle.From = from;
            handle.To = to;
            handle.DurationMs = durationMs;
            handle.Ease = ease;
            handle.Apply = apply;
            handle.Complete = complete;
            handle.Started = Stopwatch.GetTimestamp();

            if (durationMs <= 0 || Math.Abs(to - from) < 0.0001f || !AnimationsEnabled)
            {
                handle.Cancelled = true;
                SafeInvoke(apply, to);
                SafeComplete(complete);
                return handle;
            }

            lock (Sync)
            {
                Active.Add(handle);
                EnsureTimer();
            }
            return handle;
        }

        /// <summary>
        /// Frame-stepped transition: emits exactly <paramref name="frames"/> eased
        /// updates (one per timer tick), regardless of how long a paint takes.
        /// The final update carries the exact target value.
        /// </summary>
        public static MotionHandle AnimateFrames(float from, float to, int frames, MotionEase ease,
            Action<float> apply, Action complete)
        {
            MotionHandle handle = new MotionHandle();
            handle.From = from;
            handle.To = to;
            handle.DurationMs = frames * TickMs;
            handle.FrameCount = Math.Max(1, frames);
            handle.Ease = ease;
            handle.Apply = apply;
            handle.Complete = complete;
            handle.Started = Stopwatch.GetTimestamp();

            if (Math.Abs(to - from) < 0.0001f || !AnimationsEnabled)
            {
                handle.Cancelled = true;
                SafeInvoke(apply, to);
                SafeComplete(complete);
                return handle;
            }

            lock (Sync)
            {
                Active.Add(handle);
                EnsureTimer();
            }
            return handle;
        }

        /// <summary>
        /// Real-time damped spring. Unlike AnimateFrames this samples elapsed
        /// time rather than the number of timer ticks, so a busy paint can only
        /// lower the frame rate, never change the duration or trajectory.
        /// initialVelocity is in the same units per second as from/to.
        /// </summary>
        public static MotionHandle AnimateSpring(float from, float to, float initialVelocity,
            float angularFrequency, float dampingRatio, Action<float, float> apply, Action complete)
        {
            MotionHandle handle = new MotionHandle();
            handle.From = from;
            handle.To = to;
            handle.DurationMs = 0;
            handle.ApplySpring = apply;
            handle.Complete = complete;
            handle.Started = Stopwatch.GetTimestamp();
            handle.Spring = new CardFoldSpring(from, to, initialVelocity, angularFrequency, dampingRatio);
            if (angularFrequency <= 0f || dampingRatio <= 0f
                || (Math.Abs(to - from) < 0.00005f && Math.Abs(initialVelocity) < 0.0005f)
                || !AnimationsEnabled)
            {
                handle.Cancelled = true;
                handle.Spring.Value = to;
                handle.Spring.Velocity = 0f;
                SafeInvokeSpring(apply, to, 0f);
                SafeComplete(complete);
                return handle;
            }
            lock (Sync)
            {
                Active.Add(handle);
                EnsureTimer();
            }
            return handle;
        }

        internal static void Remove(MotionHandle handle)
        {
            lock (Sync) { Active.Remove(handle); }
        }

        public static void CancelAll()
        {
            MotionHandle[] list;
            lock (Sync)
            {
                list = Active.ToArray();
                Active.Clear();
            }
            for (int i = 0; i < list.Length; i++) list[i].Cancelled = true;
            if (_timer != null && _timer.Enabled) _timer.Stop();
        }

        private static void EnsureTimer()
        {
            if (_timer == null)
            {
                _timer = new Timer();
                _timer.Interval = TickMs;
                _timer.Tick += delegate { OnTick(); };
            }
            if (!_timer.Enabled) _timer.Start();
        }

        private static void OnTick()
        {
            MotionHandle[] list;
            lock (Sync) { list = Active.ToArray(); }
            if (list.Length == 0)
            {
                if (_timer != null && _timer.Enabled) _timer.Stop();
                return;
            }

            long now = Stopwatch.GetTimestamp();
            double frequency = Stopwatch.Frequency;
            for (int i = 0; i < list.Length; i++)
            {
                MotionHandle h = list[i];
                if (h.Cancelled) continue;
                if (h.Spring != null)
                {
                    double elapsed = (now - h.Started) / frequency;
                    h.Started = now;
                    bool landed = h.Spring.Advance((float)elapsed);
                    if (landed)
                    {
                        lock (Sync) { Active.Remove(h); }
                        h.Cancelled = true;
                        SafeInvokeSpring(h.ApplySpring, h.To, 0f);
                        SafeComplete(h.Complete);
                    }
                    else SafeInvokeSpring(h.ApplySpring, h.Spring.Value, h.Spring.Velocity);
                    continue;
                }
                float linear;
                if (h.FrameCount > 0)
                {
                    h.FrameIndex++;
                    linear = (float)h.FrameIndex / h.FrameCount;
                }
                else
                {
                    linear = (float)((now - h.Started) / frequency * 1000.0 / h.DurationMs);
                }
                if (linear >= 1f)
                {
                    lock (Sync) { Active.Remove(h); }
                    h.Cancelled = true;
                    SafeInvoke(h.Apply, h.To);
                    SafeComplete(h.Complete);
                }
                else
                {
                    if (linear < 0f) linear = 0f;
                    float eased = Ease(h.Ease, linear);
                    SafeInvoke(h.Apply, h.From + (h.To - h.From) * eased);
                }
            }
            lock (Sync) { if (Active.Count == 0 && _timer != null && _timer.Enabled) _timer.Stop(); }
        }

        private static void SafeInvoke(Action<float> apply, float value)
        {
            if (apply == null) return;
            try { apply(value); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static void SafeInvokeSpring(Action<float, float> apply, float value, float velocity)
        {
            if (apply == null) return;
            try { apply(value, velocity); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static void SafeComplete(Action complete)
        {
            if (complete == null) return;
            try { complete(); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private static float Ease(MotionEase ease, float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            if (ease == MotionEase.Linear) return t;
            // Gentle sine in/out: softer at both ends than Standard, so discrete
            // frame animations no longer lurch through the middle.
            if (ease == MotionEase.Soft) return 0.5f - 0.5f * (float)Math.Cos(Math.PI * t);
            if (ease == MotionEase.Decelerate) return Bezier(t, 0f, 0f, 0f, 1f);
            if (ease == MotionEase.Accelerate) return Bezier(t, 1f, 0f, 1f, 0f);
            return Bezier(t, StandardX1, StandardY1, StandardX2, StandardY2);
        }

        /// <summary>CSS-style cubic-bezier(x1,y1,x2,y2) with endpoints (0,0) and (1,1).</summary>
        private static float Bezier(float x, float x1, float y1, float x2, float y2)
        {
            float lo = 0f, hi = 1f;
            for (int i = 0; i < 18; i++)
            {
                float u = (lo + hi) * 0.5f;
                float v = 1f - u;
                float bx = 3f * v * v * u * x1 + 3f * v * u * u * x2 + u * u * u;
                if (bx < x) lo = u; else hi = u;
            }
            float s = (lo + hi) * 0.5f;
            float r = 1f - s;
            return 3f * r * r * s * y1 + 3f * r * s * s * y2 + s * s * s;
        }
    }

    /// <summary>Dialog base that fades in over 150 ms when animations are enabled.</summary>
    internal class MotionForm : Form
    {
        private MotionHandle _fadeAnim;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (Motion.AnimationsEnabled) Opacity = 0;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (!Motion.AnimationsEnabled)
            {
                Opacity = 1;
                return;
            }
            if (_fadeAnim != null) { _fadeAnim.Cancel(); _fadeAnim = null; }
            Opacity = 0;
            MotionHandle handle = Motion.Animate(0f, 1f, 150, MotionEase.Decelerate,
                delegate(float t) { if (!IsDisposed) Opacity = t; },
                delegate { _fadeAnim = null; if (!IsDisposed) Opacity = 1; });
            if (!handle.Cancelled) _fadeAnim = handle;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _fadeAnim != null)
            {
                _fadeAnim.Cancel();
                _fadeAnim = null;
            }
            base.Dispose(disposing);
        }
    }
}
