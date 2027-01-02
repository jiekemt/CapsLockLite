using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Themed popup menu for the ellipsis button and the drop-downs. A
    /// ContextMenuStrip is a native control with square edges and its own
    /// spacing, which read as a different application next to the rounded cards,
    /// so this menu paints itself with the same palette, radius and type scale.
    /// </summary>
    internal sealed class MPopupMenu : Form
    {
        private sealed class Item
        {
            public string Text;
            public string Shortcut;
            public bool Separator;
            public bool Enabled;
            public bool Checked;
            public EventHandler Click;
        }

        private const int ItemHeight = 34;
        private const int SeparatorHeight = 9;
        private const int PadY = 6;
        private const int PadX = 14;

        private readonly List<Item> _items = new List<Item>();
        private int _hover = -1;
        private int _width = 180;
        private int _scrollOffset;

        // The popup currently on screen. Right-button-down dismisses it before
        // the release that may open another context menu on the surface below.
        private static MPopupMenu _openMenu;
        // Enter/Space both choose and close the menu. Their translated WM_CHAR and
        // matching WM_KEYUP are still generated after that key-down was consumed;
        // WinForms' owner editor can insert text from either one. Remember both
        // trailing pieces and discard each until the physical key is released.
        private static int _pendingResultChar;
        private static Keys _pendingResultKeyUp;
        private static long _pendingResultDeadline;
        // An outside left press dismisses an open menu and passes through. If that
        // same control's click handler opens a fresh menu on button-up, treat it as
        // a toggle-close instead of immediately reopening what the user just closed.
        private static IntPtr _lastExternalDismissHwnd;
        private static long _lastExternalDismissAt;

        // A menu is an owned non-activating window. The owner stays the
        // foreground/active window, so its title bar keeps its active colour and
        // opening or closing a menu never steals focus. PopupInputFilter routes
        // keyboard input to the menu and returns outside presses to their target.
        private const int WS_EX_NOACTIVATE = 0x08000000;
        private const int WM_MOUSEACTIVATE = 0x0021;
        private const int WM_PAINT = 0x000F;
        private const int MA_NOACTIVATE = 3;
        private Form _ownerForm;
        // A new top-level window has a default white DWM surface until its first
        // complete paint. Stay cloaked from handle creation until that frame has
        // been committed, so a busy UI thread cannot expose the blank surface.
        private bool _cloaked;
        private bool _revealingCloakedWindow;
        private int _cloakRetryCount;
        private Timer _cloakRetryTimer;
        private bool _closedByChoice;

        public MPopupMenu()
        {
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Surface;
            Font = Theme.Body;
            DoubleBuffered = true;
            KeyPreview = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams parameters = base.CreateParams;
                parameters.ClassStyle |= 0x00020000;   // CS_DROPSHADOW
                parameters.ExStyle |= WS_EX_NOACTIVATE;
                return parameters;
            }
        }

        // Also stops WinForms from asking the HWND to activate after Show().
        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void WndProc(ref Message m)
        {
            // A click on a menu item is still delivered to this window, but must
            // never make it active or disturb the owner's foreground state.
            if (m.Msg == WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)MA_NOACTIVATE;
                return;
            }
            base.WndProc(ref m);
            // Fallback for show paths that do not raise OnShown. Revealing here
            // is after base.WndProc has completed the double-buffered paint.
            if (m.Msg == WM_PAINT) RevealCloakedWindow();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RevealCloakedWindow();
        }

        private void RevealCloakedWindow()
        {
            // OnShown is the primary trigger. Force the frame into the still-cloaked
            // redirection surface before revealing; RedrawWindow can dispatch
            // WM_PAINT synchronously, so guard against re-entering this method.
            if (!_cloaked || _revealingCloakedWindow) return;
            if (IsDisposed || !IsHandleCreated) return;
            _revealingCloakedWindow = true;
            bool revealed = false;
            try
            {
                Native.RedrawWindowNow(Handle);
                if (IsDisposed || !IsHandleCreated) return;
                revealed = Native.SetWindowCloaked(Handle, false);
                if (revealed) _cloaked = false;
            }
            catch { }
            finally { _revealingCloakedWindow = false; }
            if (_cloaked)
            {
                _cloakRetryCount++;
                if (_cloakRetryCount >= 5) ForceUncloak();
                else ScheduleCloakRetry();
            }
        }

        private void ScheduleCloakRetry()
        {
            if (IsDisposed || Disposing || !_cloaked) return;
            if (_cloakRetryTimer == null)
            {
                _cloakRetryTimer = new Timer();
                _cloakRetryTimer.Interval = 40;
                _cloakRetryTimer.Tick += delegate
                {
                    if (IsDisposed || Disposing || !_cloaked)
                    {
                        StopCloakRetryTimer();
                        return;
                    }
                    if (_cloakRetryCount >= 5) ForceUncloak();
                    else RevealCloakedWindow();
                };
            }
            if (!_cloakRetryTimer.Enabled) _cloakRetryTimer.Start();
        }

        private void ForceUncloak()
        {
            StopCloakRetryTimer();
            if (IsDisposed || !IsHandleCreated)
            {
                _cloaked = false;
                return;
            }
            try { Native.SetWindowCloaked(Handle, false); }
            catch { }
            _cloaked = false;
            try
            {
                Native.ShowWindow(Handle, Native.SW_SHOW);
                Native.RedrawWindowNow(Handle);
            }
            catch { }
        }

        private void StopCloakRetryTimer()
        {
            Timer timer = _cloakRetryTimer;
            _cloakRetryTimer = null;
            if (timer == null) return;
            timer.Stop();
            timer.Dispose();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) StopCloakRetryTimer();
            base.Dispose(disposing);
        }

        /// <summary>
        /// Cuts the window itself to the rounded card. Painting a rounded border
        /// is not enough: the window keeps its square corners, and the surface
        /// fill shows them as light right angles over whatever is behind the menu.
        /// </summary>
        private void UpdateWindowShape()
        {
            if (Width <= 0 || Height <= 0) return;
            using (GraphicsPath path = Theme.Rounded(
                new RectangleF(0f, 0f, Width, Height), Theme.SF(Theme.RadiusCard)))
            {
                Region previous = Region;
                Region = new Region(path);
                if (previous != null) previous.Dispose();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateWindowShape();
        }

        // ---- content ---------------------------------------------------------
        public void AddItem(string text, string shortcut, EventHandler click)
        {
            AddItem(text, shortcut, false, click);
        }

        public void AddItem(string text, string shortcut, bool selected, EventHandler click)
        {
            Item item = new Item();
            item.Text = text == null ? "" : text;
            item.Shortcut = shortcut == null ? "" : shortcut;
            item.Checked = selected;
            item.Enabled = true;
            item.Click = click;
            _items.Add(item);
        }

        /// <summary>
        /// Adds an item that may start greyed out. A disabled item stays visible
        /// (so the menu keeps its shape) but ignores clicks and keyboard.
        /// </summary>
        public void AddItem(string text, string shortcut, EventHandler click, bool enabled)
        {
            AddItem(text, shortcut, false, click);
            _items[_items.Count - 1].Enabled = enabled;
        }

        public void AddSeparator()
        {
            Item item = new Item();
            item.Separator = true;
            _items.Add(item);
        }

        // ---- geometry --------------------------------------------------------
        private void MeasureWidth()
        {
            int textWidth = 0;
            int shortcutWidth = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                Item item = _items[i];
                if (item.Separator) continue;
                Size size = Theme.Measure(item.Text, Theme.BodyStrong);
                if (size.Width > textWidth) textWidth = size.Width;
                if (item.Shortcut.Length > 0)
                {
                    Size key = Theme.Measure(item.Shortcut, Theme.Caption);
                    if (key.Width > shortcutWidth) shortcutWidth = key.Width;
                }
            }

            int width = textWidth + Theme.S(PadX) * 2 + Theme.S(10);
            if (shortcutWidth > 0) width += shortcutWidth + Theme.S(30);
            _width = Math.Max(Theme.S(168), Math.Min(Theme.S(380), width));
        }

        private int ContentHeight()
        {
            int height = Theme.S(PadY) * 2;
            for (int i = 0; i < _items.Count; i++)
                height += _items[i].Separator ? Theme.S(SeparatorHeight) : Theme.S(ItemHeight);
            return height;
        }

        private int ItemTop(int index)
        {
            int y = Theme.S(PadY);
            for (int i = 0; i < index; i++)
                y += _items[i].Separator ? Theme.S(SeparatorHeight) : Theme.S(ItemHeight);
            return y;
        }

        private int IndexAt(int y)
        {
            if (y < 0 || y >= Height) return -1;
            int contentY = y + _scrollOffset;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].Separator) continue;
                int top = ItemTop(i);
                if (contentY >= top && contentY < top + Theme.S(ItemHeight)) return i;
            }
            return -1;
        }

        private void ClampScrollOffset()
        {
            int maxScroll = Math.Max(0, ContentHeight() - Height + Theme.S(PadY));
            if (_scrollOffset < 0) _scrollOffset = 0;
            if (_scrollOffset > maxScroll) _scrollOffset = maxScroll;
        }

        private void EnsureHoverVisible()
        {
            if (_hover < 0 || _hover >= _items.Count) return;
            int pad = Theme.S(PadY);
            int top = ItemTop(_hover);
            int bottom = top + Theme.S(ItemHeight);
            if (top - _scrollOffset < pad) _scrollOffset = top - pad;
            else if (bottom - _scrollOffset > Height - pad) _scrollOffset = bottom - (Height - pad);
            ClampScrollOffset();
        }

        private int FirstSelectable()
        {
            for (int i = 0; i < _items.Count; i++)
                if (!_items[i].Separator && _items[i].Enabled) return i;
            return -1;
        }

        // ---- show ------------------------------------------------------------
        /// <summary>Opens the menu under a control, right- or left-aligned.</summary>
        public void ShowBelow(Control anchor, bool alignRight)
        {
            if (anchor == null || anchor.IsDisposed) return;
            MeasureWidth();
            Point origin = anchor.PointToScreen(Point.Empty);
            int x = alignRight ? origin.X + anchor.Width - _width : origin.X;
            int y = origin.Y + anchor.Height + Theme.S(4);
            Form owner = anchor.FindForm();
            if (owner == null) owner = Form.ActiveForm;
            ShowAtPoint(x, y, owner, Screen.FromControl(anchor), anchor.Handle);
        }

        /// <summary>Opens the menu at a screen position (context menu on a key).</summary>
        public void ShowAt(Point screen)
        {
            MeasureWidth();
            Form owner = Form.ActiveForm;
            ShowAtPoint(screen.X, screen.Y, owner, Screen.FromPoint(screen), IntPtr.Zero);
        }

        private void ShowAtPoint(int x, int y, Form owner, Screen screen, IntPtr sourceHwnd)
        {
            if (_items.Count == 0 || IsDisposed || Disposing) return;

            // Clicking the button that owns an already-open menu dismisses the menu
            // at WM_LBUTTONDOWN and its Click then calls ShowBelow on button-up. If
            // that same window is asking again within 300ms, treat it as toggle-close.
            if (sourceHwnd != IntPtr.Zero && sourceHwnd == _lastExternalDismissHwnd)
            {
                long elapsed = Native.NowMs() - _lastExternalDismissAt;
                _lastExternalDismissHwnd = IntPtr.Zero;
                _lastExternalDismissAt = 0;
                if (elapsed >= 0 && elapsed <= 300)
                {
                    MPopupMenu open = _openMenu;
                    if (open != null) DismissOpen(open);
                    return;
                }
            }

            // Close any previous popup first so _openMenu and owner hooks never point
            // at an older menu left floating on screen.
            MPopupMenu existing = _openMenu;
            if (existing != null && !ReferenceEquals(existing, this))
            {
                _openMenu = null;
                existing.CloseSafely();
            }

            if (screen == null) screen = Screen.PrimaryScreen;
            Rectangle area = screen.WorkingArea;
            int maxHeight = Math.Max(Theme.S(80), area.Height - 16);
            int height = Math.Min(ContentHeight(), maxHeight);
            if (x + _width > area.Right - 4) x = area.Right - _width - 4;
            if (y + height > area.Bottom - 4) y = area.Bottom - height - 4;
            if (x < area.Left + 4) x = area.Left + 4;
            if (y < area.Top + 4) y = area.Top + 4;
            if (owner != null && (owner.IsDisposed || owner.Disposing)) owner = Form.ActiveForm;

            _scrollOffset = 0;
            _hover = -1;
            _cloakRetryCount = 0;
            SetBounds(x, y, _width, height);
            _openMenu = this;
            _ownerForm = owner;
            if (owner != null)
            {
                // The menu never activates itself. Its owner stays active and
                // dismisses it when that owner loses foreground (for example
                // when the user clicks another application).
                owner.Deactivate += OwnerDeactivated;
                owner.FormClosed += OwnerClosed;
            }
            try
            {
                if (owner != null && !owner.IsDisposed) Show(owner);
                else Show();
            }
            catch (ObjectDisposedException)
            {
                _ownerForm = null;
                try { Show(); } catch (ObjectDisposedException) { }
            }
            // The menu can already be closed by the time Show() returns (a click
            // that opens it also dismisses it); touching the handle then would
            // recreate a handle on a disposed form and throw ObjectDisposedException.
            if (IsDisposed || !IsHandleCreated)
            {
                if (!_cloaked) StopCloakRetryTimer();
                return;
            }
            _hover = FirstSelectable();
            EnsureHoverVisible();
            if (_cloaked) RevealCloakedWindow();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // Form still has the handle hidden here. If DWM rejects the attribute
            // (for example on an older Windows), leave the existing show path alone.
            if (Native.SetWindowCloaked(Handle, true)) _cloaked = true;
            Native.SetRoundedCorners(Handle, true);
        }

        // ---- painting ---------------------------------------------------------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);

            // The outer pixel is the border itself, so the rounded cut of the
            // window and the drawn edge are the same curve: no square sliver can
            // remain at a corner.
            using (SolidBrush border = new SolidBrush(Theme.Stroke))
                g.FillRectangle(border, ClientRectangle);
            Theme.FillRound(g, new RectangleF(1f, 1f,
                Math.Max(1f, Width - 2f), Math.Max(1f, Height - 2f)),
                Math.Max(1f, Theme.SF(Theme.RadiusCard) - 1f), Theme.Surface);

            GraphicsState paintState = g.Save();
            try
            {
            g.SetClip(new Rectangle(1, 1, Math.Max(1, Width - 2), Math.Max(1, Height - 2)), CombineMode.Intersect);
            for (int i = 0; i < _items.Count; i++)
            {
                Item item = _items[i];
                int top = ItemTop(i) - _scrollOffset;
                if (top > Height || top + Theme.S(ItemHeight) < 0) continue;

                if (item.Separator)
                {
                    using (SolidBrush line = new SolidBrush(Theme.Stroke))
                        g.FillRectangle(line, Theme.S(PadX), top + Theme.S(SeparatorHeight) / 2,
                            Math.Max(1, Width - Theme.S(PadX) * 2), 1);
                    continue;
                }

                Rectangle bounds = new Rectangle(Theme.S(6), top,
                    Math.Max(1, Width - Theme.S(12)), Theme.S(ItemHeight));
                if (i == _hover && item.Enabled)
                {
                    Theme.FillRound(g, bounds, Theme.SF(Theme.RadiusControl), Theme.SurfaceHover);
                }
                if (item.Checked)
                {
                    Theme.FillRound(g, new RectangleF(bounds.X + Theme.SF(4f),
                        bounds.Y + (bounds.Height - Theme.SF(14f)) / 2f,
                        Theme.SF(3f), Theme.SF(14f)), Theme.SF(1.5f), Theme.Accent);
                }

                int textLeft = bounds.X + Theme.S(PadX);
                int textRight = bounds.Right - Theme.S(PadX);
                int shortcutWidth = 0;
                if (item.Shortcut.Length > 0)
                {
                    shortcutWidth = Theme.Measure(item.Shortcut, Theme.Caption).Width + Theme.S(18);
                    TextRenderer.DrawText(g, item.Shortcut, Theme.Caption,
                        new Rectangle(textRight - shortcutWidth, bounds.Y, shortcutWidth, bounds.Height),
                        Theme.TextTertiary,
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Right |
                        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                }

                int width = Math.Max(1, textRight - shortcutWidth - textLeft);
                TextRenderer.DrawText(g, item.Text, item.Checked ? Theme.BodyStrong : Theme.Body,
                    new Rectangle(textLeft, bounds.Y, width, bounds.Height),
                    item.Enabled ? Theme.TextPrimary : Theme.TextDisabled,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                    TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            }
            finally { g.Restore(paintState); }

            int contentHeight = ContentHeight();
            if (contentHeight > Height)
            {
                int trackTop = Theme.S(PadY);
                int trackHeight = Math.Max(1, Height - Theme.S(PadY) * 2);
                int thumbHeight = Math.Max(Theme.S(18), trackHeight * trackHeight / contentHeight);
                int maxScroll = Math.Max(1, contentHeight - Height + Theme.S(PadY));
                int thumbY = trackTop + (trackHeight - thumbHeight) * _scrollOffset / maxScroll;
                using (SolidBrush thumb = new SolidBrush(Theme.TextTertiary))
                    g.FillRectangle(thumb, Width - Theme.S(4), thumbY, Theme.S(2), thumbHeight);
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollByWheel(e.Delta);
        }

        private void ScrollByWheel(int delta)
        {
            if (delta == 0) return;
            _scrollOffset -= Math.Sign(delta) * Theme.S(ItemHeight) * 3;
            ClampScrollOffset();
            Invalidate();
        }

        // ---- interaction -------------------------------------------------------
        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int index = IndexAt(e.Y);
            if (index == _hover) return;
            _hover = index;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hover = -1;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left)
            {
                Close();
                return;
            }
            int index = IndexAt(e.Y);
            if (index >= 0) Choose(index);
        }

        private bool Choose(int index)
        {
            if (index < 0 || index >= _items.Count) return false;
            Item item = _items[index];
            if (item.Separator || !item.Enabled) return false;

            EventHandler handler = item.Click;
            _closedByChoice = true;
            try
            {
                Close();
            }
            finally { _closedByChoice = false; }
            if (handler != null) handler(this, EventArgs.Empty);
            return true;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            if (keyData == Keys.Up)
            {
                MoveHover(-1);
                return true;
            }
            if (keyData == Keys.Down)
            {
                MoveHover(1);
                return true;
            }
            if (keyData == Keys.Enter || keyData == Keys.Space)
            {
                Choose(_hover);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void MoveHover(int direction)
        {
            if (_items.Count == 0) return;
            int index = _hover;
            for (int step = 0; step < _items.Count; step++)
            {
                index += direction;
                if (index < 0) index = _items.Count - 1;
                if (index >= _items.Count) index = 0;
                if (!_items[index].Separator && _items[index].Enabled)
                {
                    _hover = index;
                    EnsureHoverVisible();
                    Invalidate();
                    return;
                }
            }
        }

        private void OwnerDeactivated(object sender, EventArgs e)
        {
            // The popup itself is never active, so its old OnDeactivate hook no
            // longer fires when the user clicks away. The still-active owner is
            // the reliable signal that the application itself lost foreground.
            if (ReferenceEquals(_openMenu, this)) CloseSafely();
        }

        private void OwnerClosed(object sender, FormClosedEventArgs e)
        {
            CloseSafely();
        }

        private void DetachOwner()
        {
            Form owner = _ownerForm;
            _ownerForm = null;
            if (owner == null) return;
            owner.Deactivate -= OwnerDeactivated;
            owner.FormClosed -= OwnerClosed;
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopCloakRetryTimer();
            // Tokens are armed after Choose returns, so on any non-Choose close
            // path (Escape, click-away, owner deactivation) never leave a pending
            // WM_CHAR/KEYUP filter behind to eat unrelated input later.
            if (!_closedByChoice) ClearResultTokens();
            if (ReferenceEquals(_openMenu, this)) _openMenu = null;
            DetachOwner();
            base.OnFormClosed(e);
            Dispose();
        }

        private void CloseSafely()
        {
            if (IsDisposed || Disposing) return;
            try { Close(); }
            catch (ObjectDisposedException) { }
        }

        /// <summary>
        /// Dismisses the menu that is currently open for a right-button press.
        /// Returns false when there is nothing to dismiss, so an ordinary press
        /// on a context surface is delivered normally.
        /// </summary>
        internal static bool DismissOpenForRightPress()
        {
            MPopupMenu open = _openMenu;
            _openMenu = null;
            if (open == null || open.IsDisposed || open.Disposing) return false;
            open.CloseSafely();
            return true;
        }

        private static bool DismissOpen(MPopupMenu open)
        {
            _openMenu = null;
            if (open != null)
            {
                open._closedByChoice = false;
                open.CloseSafely();
            }
            return true;
        }

        private static void ClearResultTokens()
        {
            _pendingResultChar = 0;
            _pendingResultKeyUp = Keys.None;
            _pendingResultDeadline = 0;
        }

        /// <summary>
        /// Application-wide input router for the non-activating menu. Keyboard
        /// messages would otherwise fall through to the still-active owner's
        /// focused control; outside mouse presses would never raise the popup's
        /// OnDeactivate. Called by PopupInputFilter before WinForms dispatches.
        /// An outside left press is special: dismiss first, then return false so
        /// that same press reaches whichever underlying control the user clicked.
        /// </summary>
        internal static bool HandleInputMessage(ref Message m)
        {
            const int WM_CHAR = 0x0102;
            const int WM_MOUSEWHEEL = 0x020A;
            int msg = m.Msg;

            // Safety valve: never track a swallowed key-down past 1.5s even if its
            // physical KEYUP was lost (focus change, injected input, etc.).
            if (_pendingResultKeyUp != Keys.None && _pendingResultDeadline != 0
                && Native.NowMs() >= _pendingResultDeadline)
            {
                ClearResultTokens();
            }

            if (msg == WM_CHAR && _pendingResultChar != 0)
            {
                int pending = _pendingResultChar;
                _pendingResultChar = 0;
                // If the expected translated character never appeared, do not
                // eat a different character the user typed after the menu closed.
                if ((int)m.WParam == pending) return true;
            }
            if (msg == Native.WM_KEYUP && _pendingResultKeyUp != Keys.None)
            {
                // In this filtered loop the consumed key-down is not translated, so
                // the release is the piece that would otherwise insert a Space/Enter
                // into the still-focused owner editor. Swallow it and clear both
                // tokens; a genuinely new key press afterwards must pass normally.
                if ((Keys)(int)m.WParam == _pendingResultKeyUp)
                {
                    ClearResultTokens();
                    return true;
                }
            }
            // Holding Enter/Space after choosing a menu item must not dump repeat
            // key-downs into the main window's focused button. Swallow until KEYUP.
            if (msg == Native.WM_KEYDOWN && _pendingResultKeyUp != Keys.None
                && (Keys)(int)m.WParam == _pendingResultKeyUp)
            {
                return true;
            }
            MPopupMenu open = _openMenu;
            if (open == null) return false;
            if (open.IsDisposed || open.Disposing)
            {
                _openMenu = null;
                return false;
            }
            if (msg == WM_MOUSEWHEEL)
            {
                // Wheel over the menu scrolls the menu instead of the control
                // underneath. Wheel elsewhere still belongs to the owner window.
                long packed = m.LParam.ToInt64();
                Point screenPoint = new Point((short)(packed & 0xFFFF), (short)((packed >> 16) & 0xFFFF));
                if (open.RectangleToScreen(open.ClientRectangle).Contains(screenPoint))
                {
                    int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                    open.ScrollByWheel(delta);
                    return true;
                }
                return false;
            }
            if (msg == Native.WM_KEYDOWN)
            {
                if (CloseShortcutFilter.HandleMessage(ref m)) return true;
                Keys key = (Keys)(int)m.WParam;
                if (key == Keys.Escape) DismissOpen(open);
                else if (key == Keys.Up) open.MoveHover(-1);
                else if (key == Keys.Down) open.MoveHover(1);
                else if (key == Keys.Enter || key == Keys.Space)
                {
                    ClearResultTokens();
                    if (open.Choose(open._hover))
                    {
                        _pendingResultChar = key == Keys.Space ? ' ' : '\r';
                        _pendingResultKeyUp = key;
                        _pendingResultDeadline = Native.NowMs() + 1500;
                    }
                }
                return true;
            }
            // Keep the owner's editor from receiving text or key releases while
            // this modal-looking menu is open. System-key traffic is left alone
            // so Alt+Tab / Alt+F4 still work; losing foreground closes the menu.
            if (msg == Native.WM_KEYUP || msg == WM_CHAR || msg == 0x0103 || msg == 0x0109 || msg == 0x0286)
                return true;

            const int WM_LBUTTONDBLCLK = 0x0203;
            const int WM_RBUTTONDBLCLK = 0x0206;
            const int WM_MBUTTONDBLCLK = 0x020D;
            const int WM_XBUTTONDOWN = 0x020B;
            const int WM_XBUTTONDBLCLK = 0x020C;
            if (msg == Native.WM_RBUTTONDOWN || msg == WM_RBUTTONDBLCLK)
                return DismissOpenForRightPress();
            if (msg == Native.WM_LBUTTONDOWN || msg == WM_LBUTTONDBLCLK)
            {
                // A left press on the popup is a menu choice, not dismissal.
                if (m.HWnd == open.Handle) return false;
                // Dismiss the non-activating menu, then let this very press reach
                // the control under the pointer. The normal button-up completes
                // its click, so the first outside click interacts immediately
                // instead of being spent on closing the menu alone.
                _lastExternalDismissHwnd = m.HWnd;
                _lastExternalDismissAt = Native.NowMs();
                DismissOpen(open);
                return false;
            }
            if (msg == Native.WM_MBUTTONDOWN || msg == WM_MBUTTONDBLCLK
                || msg == WM_XBUTTONDOWN || msg == WM_XBUTTONDBLCLK)
            {
                // Inside the popup its own OnMouseDown closes on non-left buttons.
                if (m.HWnd == open.Handle) return false;
                return DismissOpen(open);
            }

            // A click on the active owner's caption/border does not reach the
            // popup. Close, but let non-client left/x presses perform their normal
            // caption action (drag, minimise, close) instead of eating them.
            const int WM_NCLBUTTONDOWN = 0x00A1, WM_NCLBUTTONDBLCLK = 0x00A3;
            const int WM_NCRBUTTONDOWN = 0x00A4, WM_NCRBUTTONDBLCLK = 0x00A6;
            const int WM_NCMBUTTONDOWN = 0x00A7, WM_NCMBUTTONDBLCLK = 0x00A9;
            const int WM_NCXBUTTONDOWN = 0x00AB, WM_NCXBUTTONDBLCLK = 0x00AD;
            if (msg == WM_NCLBUTTONDOWN || msg == WM_NCLBUTTONDBLCLK
                || msg == WM_NCMBUTTONDOWN || msg == WM_NCMBUTTONDBLCLK
                || msg == WM_NCXBUTTONDOWN || msg == WM_NCXBUTTONDBLCLK)
            {
                DismissOpen(open);
                return false;
            }
            if (msg == WM_NCRBUTTONDOWN || msg == WM_NCRBUTTONDBLCLK)
                return DismissOpen(open);
            return false;
        }
    }

    /// <summary>
    /// Input front-end for the owned, non-activating themed menus. Keys drive the
    /// menu without moving foreground from its owner. Outside left presses dismiss
    /// and pass through, so one click both closes the menu and operates the control
    /// beneath it. Right presses still dismiss on press and leave the release for
    /// the underlying control's own right-click gesture.
    /// </summary>
    internal sealed class PopupInputFilter : IMessageFilter
    {
        public bool PreFilterMessage(ref Message m)
        {
            return MPopupMenu.HandleInputMessage(ref m);
        }
    }
}
