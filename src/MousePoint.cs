using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Which mouse button "鼠标点击" presses.</summary>
    internal enum MouseClickButton
    {
        Left = 0,
        Middle = 1,
        Right = 2
    }

    /// <summary>
    /// Parameter of the "鼠标点击" action: one button plus a desktop point in
    /// virtual-screen coordinates, and the modifier keys to hold while clicking.
    /// Stored as "L;x;y" or, with modifiers, "L;x;y;CA" inside
    /// <see cref="KeyMapping.Param"/>.
    /// </summary>
    internal struct MouseClickPoint
    {
        public MouseClickButton Button;
        public int X;
        public int Y;
        public bool Ctrl;
        public bool Alt;
        public bool Shift;
        public bool Win;

        public static readonly MouseClickPoint Empty = new MouseClickPoint
        {
            Button = MouseClickButton.Left,
            X = 0,
            Y = 0
        };

        public bool HasModifiers
        {
            get { return Ctrl || Alt || Shift || Win; }
        }

        /// <summary>"Ctrl + Shift" for display, or "" when no modifier is held.</summary>
        public string ModifierText
        {
            get { return KeyText.FormatModifiers(false, Ctrl, Alt, Shift, Win); }
        }

        public string ButtonName
        {
            get
            {
                switch (Button)
                {
                    case MouseClickButton.Middle: return "中键";
                    case MouseClickButton.Right: return "右键";
                    default: return "左键";
                }
            }
        }

        public static string Format(MouseClickPoint point)
        {
            string prefix = point.Button == MouseClickButton.Middle ? "M"
                : point.Button == MouseClickButton.Right ? "R" : "L";
            string text = prefix + ";" + point.X + ";" + point.Y;
            string mods = FormatModifierFlags(point);
            // The trailing segment is only written when something is held, so
            // old values ("L;12;34") keep their exact form after a round trip.
            return mods.Length == 0 ? text : text + ";" + mods;
        }

        private static string FormatModifierFlags(MouseClickPoint point)
        {
            string flags = "";
            if (point.Ctrl) flags += "C";
            if (point.Alt) flags += "A";
            if (point.Shift) flags += "S";
            if (point.Win) flags += "W";
            return flags;
        }

        /// <summary>
        /// Accepts "L;12;34", "L;12;34;CS", and the legacy "12,34" (a left click
        /// without modifiers). Unknown modifier letters are ignored.
        /// </summary>
        public static bool TryParse(string text, out MouseClickPoint point)
        {
            point = Empty;
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split(new char[] { ';', ',' },
                StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2)
            {
                int px;
                int py;
                if (!int.TryParse(parts[0].Trim(), out px)) return false;
                if (!int.TryParse(parts[1].Trim(), out py)) return false;
                point.X = Clamp(px);
                point.Y = Clamp(py);
                return true;
            }
            if (parts.Length < 3) return false;

            int x;
            int y;
            if (!int.TryParse(parts[1].Trim(), out x)) return false;
            if (!int.TryParse(parts[2].Trim(), out y)) return false;
            string prefix = parts[0].Trim().ToUpperInvariant();
            point.Button = prefix == "M" || prefix == "中" ? MouseClickButton.Middle
                : prefix == "R" || prefix == "右" ? MouseClickButton.Right
                : MouseClickButton.Left;
            point.X = Clamp(x);
            point.Y = Clamp(y);
            if (parts.Length >= 4)
            {
                string mods = parts[3].Trim().ToUpperInvariant();
                point.Ctrl = mods.IndexOf('C') >= 0;
                point.Alt = mods.IndexOf('A') >= 0;
                point.Shift = mods.IndexOf('S') >= 0;
                point.Win = mods.IndexOf('W') >= 0;
            }
            return true;
        }

        public static MouseClickPoint Parse(string text)
        {
            MouseClickPoint point;
            if (TryParse(text, out point)) return point;
            return Empty;
        }

        private static int Clamp(int value)
        {
            if (value < -32768) return -32768;
            if (value > 32767) return 32767;
            return value;
        }
    }

    /// <summary>
    /// Hides every visible app window, waits for CapsLock (Esc cancels), then hands
    /// the cursor position back. CapsLock is swallowed so it neither toggles the
    /// lock nor fires the app's own hotkey while the window is hidden.
    /// </summary>
    internal static class MousePointCapture
    {
        private const int CapsHotkeyId = 0x4C01;
        private const int EscHotkeyId = 0x4C02;

        private static IntPtr _hook;
        private static Native.LowLevelKeyboardProc _proc;
        private static CaptureWindow _window;
        private static bool _capsHotkey;
        private static bool _escHotkey;
        private static Form _owner;
        private static Action<Point> _completed;
        private static List<Form> _hidden;
        private static List<Rectangle> _hiddenBounds;
        private static List<FormWindowState> _hiddenStates;

        private static bool _resetting;

        public static bool IsActive { get { return _owner != null; } }

        public static Form OwnerForm { get { return _owner; } }

        public static bool Begin(Form owner, Action<Point> completed)
        {
            if (_owner != null) return false;
            if (owner == null || owner.IsDisposed || !owner.IsHandleCreated) return false;
            if (_window != null || _hook != IntPtr.Zero || _hidden != null) ResetSession();

            try
            {
                _owner = owner;
                _completed = completed;
                owner.FormClosing += OwnerFormClosing;
                owner.FormClosed += OwnerFormClosed;
                owner.Disposed += OwnerDisposed;
                owner.HandleDestroyed += OwnerHandleDestroyed;

                // Try a real hotkey first: it keeps working while every window is hidden
                // and the system swallows the key for us (CapsLock does not toggle).
                _window = new CaptureWindow();
                _capsHotkey = Native.RegisterHotKey(_window.Handle, CapsHotkeyId, 0, (uint)Keys.CapsLock);
                _escHotkey = Native.RegisterHotKey(_window.Handle, EscHotkeyId, 0, (uint)Keys.Escape);
                if (!_capsHotkey)
                {
                    // Someone else owns CapsLock; fall back to the low level hook.
                    _proc = HookCallback;
                    _hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc,
                        Native.GetModuleHandle(null), 0);
                }

                // Move the windows off screen instead of hiding them. Hiding a form that
                // is shown with ShowDialog leaves its modal loop in a state where a
                // later Show() throws or the dialog never comes back.
                _hidden = new List<Form>();
                _hiddenBounds = new List<Rectangle>();
                _hiddenStates = new List<FormWindowState>();
                foreach (Form form in Application.OpenForms)
                {
                    if (form == null || !form.Visible || form.IsDisposed || !form.IsHandleCreated) continue;
                    if (form.WindowState == FormWindowState.Minimized) continue;

                    _hidden.Add(form);
                    _hiddenBounds.Add(form.WindowState == FormWindowState.Maximized
                        ? form.RestoreBounds : form.Bounds);
                    _hiddenStates.Add(form.WindowState);
                    if (form.WindowState == FormWindowState.Maximized)
                    {
                        // A maximized window ignores SetWindowPos, so hide it normally; the
                        // main window is not modal and comes back with Show().
                        form.Hide();
                    }
                    else
                    {
                        Native.SetWindowPos(form.Handle, IntPtr.Zero, -32000, -32000, 0, 0,
                            Native.SWP_NOSIZE | Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    }
                }

                if (!_capsHotkey && _hook == IntPtr.Zero)
                {
                    ResetSession();
                    return false;
                }
                return true;
            }
            catch
            {
                ResetSession();
                return false;
            }
        }

        /// <summary>Clears the session, unhooks input, and puts hidden windows back.</summary>
        public static void ResetSession()
        {
            if (_resetting) return;
            _resetting = true;
            Form owner = _owner;
            try
            {
                if (owner != null)
                {
                    try
                    {
                        owner.FormClosing -= OwnerFormClosing;
                        owner.FormClosed -= OwnerFormClosed;
                        owner.Disposed -= OwnerDisposed;
                        owner.HandleDestroyed -= OwnerHandleDestroyed;
                    }
                    catch { }
                }
                _owner = null;
                _completed = null;
                Uninstall();
                RestoreWindows();
            }
            finally { _resetting = false; }
        }

        /// <summary>Cancels an active capture owned by the given form (or any capture when null).</summary>
        public static void CancelForOwner(Form form)
        {
            if (_owner == null) return;
            if (form != null && !ReferenceEquals(_owner, form)) return;
            Complete(Point.Empty, false);
        }

        private static void OwnerFormClosing(object sender, FormClosingEventArgs e)
        {
            // Restore every hidden window before any close prompt or dialog can run.
            CancelForOwner(sender as Form);
        }

        private static void OwnerFormClosed(object sender, FormClosedEventArgs e)
        {
            CancelForOwner(sender as Form);
        }

        private static void OwnerDisposed(object sender, EventArgs e)
        {
            CancelForOwner(sender as Form);
        }

        private static void OwnerHandleDestroyed(object sender, EventArgs e)
        {
            CancelForOwner(sender as Form);
        }

        /// <summary>Called by the keyboard hook (CapsLock) while the picker is open.</summary>
        public static void ConfirmAtCursor()
        {
            Point position = Point.Empty;
            try { position = Cursor.Position; } catch { }
            Complete(position, true);
        }

        /// <summary>Called by the keyboard hook (Esc) while the picker is open.</summary>
        public static void Cancel()
        {
            Complete(Point.Empty, false);
        }

        private static IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= 0 && IsActive)
                {
                    Native.KBDLLHOOKSTRUCT data =
                        (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    int message = wParam.ToInt32();
                    bool down = message == Native.WM_KEYDOWN || message == Native.WM_SYSKEYDOWN;
                    if (down)
                    {
                        if (data.vkCode == (uint)Keys.CapsLock)
                        {
                            Point position = Cursor.Position;
                            Post(delegate { Complete(position, true); });
                            return new IntPtr(1);
                        }
                        if (data.vkCode == (uint)Keys.Escape)
                        {
                            Post(delegate { Complete(Point.Empty, false); });
                            return new IntPtr(1);
                        }
                    }
                }
            }
            catch { }
            try { return Native.CallNextHookEx(_hook, nCode, wParam, lParam); }
            catch { return IntPtr.Zero; }
        }

        /// <summary>Schedules the UI part outside the hook callback.</summary>
        private static void Post(Action action)
        {
            try
            {
                Form owner = _owner;
                if (owner == null || owner.IsDisposed || !owner.IsHandleCreated)
                {
                    try { action(); } catch { }
                    return;
                }
                owner.BeginInvoke(new Action(delegate
                {
                    try { action(); } catch { }
                }));
            }
            catch
            {
                try { action(); } catch { }
            }
        }

        /// <summary>Runs the UI part outside the input callback.</summary>
        private static void Complete(Point position, bool accepted)
        {
            Form owner = _owner;
            Action<Point> completed = _completed;
            ResetSession();
            if (owner != null && !owner.IsDisposed)
            {
                try
                {
                    if (owner.Visible)
                    {
                        owner.Activate();
                        owner.Focus();
                    }
                }
                catch { }
            }
            if (accepted && completed != null)
            {
                try { completed(position); } catch { }
            }
        }

        private static void RestoreWindows()
        {
            List<Form> forms = _hidden;
            List<Rectangle> bounds = _hiddenBounds;
            List<FormWindowState> states = _hiddenStates;
            _hidden = null;
            _hiddenBounds = null;
            _hiddenStates = null;
            if (forms == null || bounds == null || states == null) return;
            int count = Math.Min(forms.Count, Math.Min(bounds.Count, states.Count));
            for (int i = 0; i < count; i++)
            {
                try
                {
                    Form form = forms[i];
                    if (form == null || form.IsDisposed) continue;
                    Rectangle b = bounds[i];
                    if (states[i] == FormWindowState.Maximized)
                    {
                        form.Show();
                        form.WindowState = FormWindowState.Maximized;
                        continue;
                    }
                    if (!form.IsHandleCreated) form.SetBounds(b.X, b.Y, b.Width, b.Height);
                    else
                    {
                        Native.SetWindowPos(form.Handle, IntPtr.Zero, b.X, b.Y,
                            b.Width, b.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
                    }
                }
                catch { }
            }
        }

        private static void Uninstall()
        {
            CaptureWindow window = _window;
            bool caps = _capsHotkey, esc = _escHotkey;
            _capsHotkey = false;
            _escHotkey = false;
            _window = null;
            try
            {
                if (window != null && window.Handle != IntPtr.Zero)
                {
                    if (caps) { try { Native.UnregisterHotKey(window.Handle, CapsHotkeyId); } catch { } }
                    if (esc) { try { Native.UnregisterHotKey(window.Handle, EscHotkeyId); } catch { } }
                    window.DestroyHandle();
                }
            }
            catch { }
            IntPtr hook = _hook;
            _hook = IntPtr.Zero;
            _proc = null;
            if (hook != IntPtr.Zero)
            {
                try { Native.UnhookWindowsHookEx(hook); } catch { }
            }
        }

        /// <summary>Hidden message window that receives WM_HOTKEY.</summary>
        private sealed class CaptureWindow : NativeWindow
        {
            public CaptureWindow()
            {
                CreateParams cp = new CreateParams();
                cp.Caption = "CapsLockLite.Capture";
                CreateHandle(cp);
            }

            protected override void WndProc(ref Message m)
            {
                try
                {
                    if (m.Msg == Native.WM_HOTKEY)
                    {
                        int id = m.WParam.ToInt32();
                        if (id == CapsHotkeyId)
                        {
                            MousePointCapture.ConfirmAtCursor();
                            return;
                        }
                        if (id == EscHotkeyId)
                        {
                            MousePointCapture.Cancel();
                            return;
                        }
                    }
                }
                catch { }
                base.WndProc(ref m);
            }
        }
    }

    internal sealed class MMousePointField : Control, IThemeAware
    {
        private readonly MChipToggle _ctrl;
        private readonly MChipToggle _alt;
        private readonly MChipToggle _shift;
        private readonly MChipToggle _win;
        private readonly MSegmented _buttons = new MSegmented();
        private readonly MNumberBox _x = new MNumberBox();
        private readonly MNumberBox _y = new MNumberBox();
        private readonly MButton _capture = new MButton();
        private readonly Label _xLabel;
        private readonly Label _yLabel;
        private bool _clickOptions;

        public MMousePointField()
            : this(true)
        {
        }

        /// <summary>
        /// <paramref name="clickOptions"/> false renders a plain point picker for
        /// actions that only need a coordinate ("鼠标移动"): no button choice and no
        /// modifier chips, and the stored value is just "x;y".
        /// </summary>
        public MMousePointField(bool clickOptions)
        {
            _clickOptions = clickOptions;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;

            // Same chips as the send-keys field: a click can be a Ctrl-click,
            // Shift-click, etc., and both the shortcut page and macro steps must
            // offer the same set.
            _ctrl = MakeChip("Ctrl");
            _alt = MakeChip("Alt");
            _shift = MakeChip("Shift");
            _win = MakeChip("Win");

            _buttons.Items.Add("左键");
            _buttons.Items.Add("中键");
            _buttons.Items.Add("右键");
            _buttons.Font = Theme.Body;
            Controls.Add(_buttons);

            _xLabel = Theme.MakeLabel("X", Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(14), Theme.S(22));
            _yLabel = Theme.MakeLabel("Y", Theme.Caption, Theme.TextTertiary, 0, 0, Theme.S(14), Theme.S(22));
            Controls.Add(_xLabel);
            Controls.Add(_yLabel);

            _x.Minimum = -32768;
            _x.Maximum = 32767;
            _y.Minimum = -32768;
            _y.Maximum = 32767;
            Controls.Add(_x);
            Controls.Add(_y);

            _capture.Text = "抓取坐标";
            _capture.Kind = MButtonKind.Secondary;
            _capture.Click += delegate { CapturePoint(); };
            Controls.Add(_capture);

            ApplyClickOptions();
        }

        /// <summary>
        /// False for the "鼠标移动" action: no button choice and no modifier chips. The
        /// shortcut editor builds a fresh field, the macro step editor keeps one field
        /// and switches this on every action change.
        /// </summary>
        public bool ClickOptions
        {
            get { return _clickOptions; }
            set
            {
                if (_clickOptions == value) return;
                _clickOptions = value;
                ApplyClickOptions();
                PerformLayout();
                Invalidate(true);
            }
        }

        private void ApplyClickOptions()
        {
            _buttons.Visible = _clickOptions;
            _ctrl.Visible = _clickOptions;
            _alt.Visible = _clickOptions;
            _shift.Visible = _clickOptions;
            _win.Visible = _clickOptions;
            Height = _clickOptions ? Theme.S(112) : Theme.S(64);
        }

        private MChipToggle MakeChip(string text)
        {
            MChipToggle chip = new MChipToggle();
            chip.Text = text;
            chip.FitToText();
            Controls.Add(chip);
            return chip;
        }

        public void ApplyPalette()
        {
            BackColor = Color.Transparent;
            _buttons.ApplyPalette();
            Invalidate(true);
        }

        public string Value
        {
            get
            {
                if (!_clickOptions) return _x.Value + ";" + _y.Value;
                MouseClickPoint point = new MouseClickPoint();
                point.Button = (MouseClickButton)Math.Max(0, Math.Min(2, _buttons.SelectedIndex));
                point.X = _x.Value;
                point.Y = _y.Value;
                point.Ctrl = _ctrl.Checked;
                point.Alt = _alt.Checked;
                point.Shift = _shift.Checked;
                point.Win = _win.Checked;
                return MouseClickPoint.Format(point);
            }
            set
            {
                MouseClickPoint point = MouseClickPoint.Parse(value);
                _x.Value = point.X;
                _y.Value = point.Y;
                if (!_clickOptions) return;
                _buttons.SelectedIndex = (int)point.Button;
                _ctrl.Checked = point.Ctrl;
                _alt.Checked = point.Alt;
                _shift.Checked = point.Shift;
                _win.Checked = point.Win;
            }
        }

        /// <summary>Captures a point once the user presses CapsLock.</summary>
        private Form _captureOwner;
        private bool _ownCapture;

        private void CapturePoint()
        {
            CancelOwnCapture();
            Form owner = FindForm();
            if (owner == null) return;
            bool started = MousePointCapture.Begin(owner, delegate(Point position)
            {
                _ownCapture = false;
                DetachCaptureOwner();
                if (IsDisposed || Disposing) return;
                _x.Value = position.X;
                _y.Value = position.Y;
            });
            if (!started) return;
            _captureOwner = owner;
            _ownCapture = true;
            owner.FormClosing += CaptureOwnerFormClosing;
            owner.FormClosed += CaptureOwnerFormClosed;
        }

        private void DetachCaptureOwner()
        {
            Form owner = _captureOwner;
            _captureOwner = null;
            if (owner == null) return;
            try
            {
                owner.FormClosing -= CaptureOwnerFormClosing;
                owner.FormClosed -= CaptureOwnerFormClosed;
            }
            catch { }
        }

        private void CancelOwnCapture()
        {
            Form owner = _captureOwner;
            bool own = _ownCapture;
            _ownCapture = false;
            DetachCaptureOwner();
            if (own && MousePointCapture.IsActive
                && (owner == null || ReferenceEquals(MousePointCapture.OwnerForm, owner)))
            {
                MousePointCapture.Cancel();
            }
        }

        private void CaptureOwnerFormClosing(object sender, FormClosingEventArgs e)
        {
            CancelOwnCapture();
        }

        private void CaptureOwnerFormClosed(object sender, FormClosedEventArgs e)
        {
            CancelOwnCapture();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            CancelOwnCapture();
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) CancelOwnCapture();
            base.Dispose(disposing);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            int height = Theme.S(30);
            if (!_clickOptions)
            {
                // One compact row: X, Y and the capture button.
                int compactCapture = Theme.S(92);
                _xLabel.SetBounds(0, Theme.S(3), Theme.S(14), Theme.S(22));
                _x.SetBounds(Theme.S(18), 0, Theme.S(96), Theme.S(28));
                _yLabel.SetBounds(Theme.S(122), Theme.S(3), Theme.S(14), Theme.S(22));
                _y.SetBounds(Theme.S(140), 0, Theme.S(96), Theme.S(28));
                _capture.SetBounds(Width - compactCapture, 0, compactCapture, height);
                return;
            }
            int x = 0;
            MChipToggle[] chips = new MChipToggle[] { _ctrl, _alt, _shift, _win };
            for (int i = 0; i < chips.Length; i++)
            {
                chips[i].Location = new Point(x, 0);
                x = chips[i].Right + Theme.S(8);
            }

            int rowY = Theme.S(38);
            int captureWidth = Theme.S(92);
            int buttonsWidth = Math.Max(Theme.S(120), Width - captureWidth - Theme.S(8));
            _buttons.SetBounds(0, rowY, buttonsWidth, height);
            _capture.SetBounds(Width - captureWidth, rowY, captureWidth, height);

            int pointY = rowY + height + Theme.S(12);
            _xLabel.SetBounds(0, pointY + Theme.S(3), Theme.S(14), Theme.S(22));
            _x.SetBounds(Theme.S(18), pointY, Theme.S(96), Theme.S(28));
            _yLabel.SetBounds(Theme.S(126), pointY + Theme.S(3), Theme.S(14), Theme.S(22));
            _y.SetBounds(Theme.S(144), pointY, Theme.S(96), Theme.S(28));
        }
    }
}