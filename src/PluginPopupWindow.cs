using System;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Generic owned popup window used by the plugin sub-pages (plugin market and
    /// plugin-provided settings). It hosts a title/subtitle header and a scroll host,
    /// and is created/shown fresh while the main window stays untouched, so these
    /// sub-pages avoid the in-page view swap that produced mixed frames.
    /// </summary>
    internal sealed class PluginPopupWindow : MotionForm
    {
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly MScrollPanel _scroll;
        private readonly MInfoBar _toastBar;
        private readonly System.Windows.Forms.Timer _toastTimer;
        private Size _normalClientSize;
        private Rectangle _gripBounds;

        public MScrollPanel ScrollHost { get { return _scroll; } }

        /// <summary>Client size while the window was last in the normal (not minimized/maximized) state.</summary>
        public Size NormalClientSize { get { return _normalClientSize; } }

        public PluginPopupWindow(Form owner, string title, string subtitle)
        {
            Text = title ?? "";
            FormBorderStyle = FormBorderStyle.Sizable;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Background;
            ForeColor = Theme.TextPrimary;
            Font = Theme.Body;
            KeyPreview = true;
            DoubleBuffered = true;
            ClientSize = new Size(Theme.S(1080), Theme.S(760));
            MinimumSize = new Size(Theme.S(600), Theme.S(460));
            // WinForms' own size grip is clipped at the client corner on high-DPI
            // monitors, so hide it and paint the same themed grip glyph ourselves
            // inside the client area (see DrawSizeGrip).
            SizeGripStyle = SizeGripStyle.Hide;
            if (owner != null && owner.Icon != null)
            {
                try { Icon = (Icon)owner.Icon.Clone(); }
                catch { }
            }

            _title = Theme.MakeLabel(title ?? "", Theme.Subtitle, Theme.TextPrimary,
                0, 0, Theme.S(300), Theme.S(24));
            Controls.Add(_title);

            _subtitle = Theme.MakeLabel(subtitle ?? "", Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(400), Theme.S(18));
            Controls.Add(_subtitle);

            _scroll = new MScrollPanel();
            Controls.Add(_scroll);

            // Transient in-popup status toast. It lives above the scroll host so a
            // refresh confirmation stays visible regardless of the page scroll offset.
            _toastBar = new MInfoBar();
            _toastBar.Visible = false;
            Controls.Add(_toastBar);
            _toastTimer = new System.Windows.Forms.Timer();
            _toastTimer.Interval = 2600;
            _toastTimer.Tick += delegate
            {
                _toastTimer.Stop();
                if (_toastBar != null) _toastBar.Dismiss();
            };

            _normalClientSize = ClientSize;
        }

        /// <summary>Shows a transient status message near the bottom of the popup.</summary>
        public void ShowToast(string message, MInfoSeverity severity)
        {
            if (IsDisposed || _toastBar == null || _toastTimer == null || string.IsNullOrEmpty(message)) return;
            _toastTimer.Stop();
            _toastBar.Message = message;
            _toastBar.Severity = severity;
            LayoutToast();
            _toastBar.ShowToast(message, severity);
            _toastBar.BringToFront();
            _toastTimer.Start();
        }

        private void LayoutToast()
        {
            if (_toastBar == null) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int pad = Theme.S(24);
            int maxWidth = Math.Max(Theme.S(120), w - pad * 2);
            int textWidth = string.IsNullOrEmpty(_toastBar.Message)
                ? Theme.S(180) : Theme.Measure(_toastBar.Message, Theme.Caption).Width;
            int width = Math.Min(maxWidth, Math.Max(Theme.S(160), textWidth + Theme.S(48)));
            int height = Theme.S(40);
            int x = Math.Max(pad, (w - width) / 2);
            int y = Math.Max(pad, h - pad - height);
            _toastBar.SetBounds(x, y, width, height);
            _toastBar.BringToFront();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _toastTimer != null)
            {
                try { _toastTimer.Stop(); _toastTimer.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetRoundedCorners(Handle, true);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RememberNormalSize();
            LayoutContent();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RememberNormalSize();
            LayoutContent();
            InvalidateSizeGrip();
        }

        /// <summary>
        /// Invalidates the grip at both its old and its new position. Without the old
        /// rectangle the previous grip pixels stay in the resized client area and leave
        /// a trail of dots along the resize path.
        /// </summary>
        private void InvalidateSizeGrip()
        {
            if (!_gripBounds.IsEmpty) Invalidate(_gripBounds);
            if (ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            Rectangle now = SizeGripBounds();
            _gripBounds = now;
            Invalidate(now);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            DrawSizeGrip(e.Graphics);
        }

        private Rectangle SizeGripBounds()
        {
            int size = Theme.S(16);
            return new Rectangle(ClientSize.Width - size, ClientSize.Height - size, size, size);
        }

        private void DrawSizeGrip(Graphics g)
        {
            Rectangle bounds = SizeGripBounds();
            if (bounds.X < 0 || bounds.Y < 0) return;
            // The classic dotted-triangle size grip (same shape the native WinForms
            // grip draws at 96 DPI), scaled with the DPI and painted fully inside
            // the client area so the corner never cuts it off.
            ControlPaint.DrawSizeGrip(g, BackColor, bounds);
        }

        private void RememberNormalSize()
        {
            if (WindowState != FormWindowState.Normal) return;
            Size size = ClientSize;
            if (size.Width > 0 && size.Height > 0) _normalClientSize = size;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RememberNormalSize();
            if (_scroll != null) _scroll.Focus();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Esc closes the popup. Backspace is deliberately not a shortcut: it
            // belongs to the focused text field (market search, plugin editors).
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void LayoutContent()
        {
            if (_scroll == null) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int pad = Theme.S(24);
            // The header starts at the same left edge as the hosted page's cards
            // (both are inset only by this popup padding).
            int titleWidth = Math.Max(Theme.S(120), w - pad * 2);
            Theme.SetOpticalBounds(_title, pad, pad, titleWidth, Theme.S(26));
            Theme.SetOpticalBounds(_subtitle, pad, pad + Theme.S(28), titleWidth,
                Theme.LineHeight(Theme.Caption));
            int scrollTop = pad + Theme.S(58);
            _scroll.SetBounds(pad, scrollTop,
                Math.Max(Theme.S(80), w - pad * 2),
                Math.Max(Theme.S(80), h - scrollTop - pad));
            LayoutToast();
        }
    }
}
