using System;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Generic owned popup window used by the plugin sub-pages (plugin market and
    /// plugin-provided settings). It hosts a back button, a title/subtitle header and
    /// a scroll host, and is created/shown fresh while the main window stays untouched,
    /// so these sub-pages avoid the in-page view swap that produced mixed frames.
    /// </summary>
    internal sealed class PluginPopupWindow : MotionForm
    {
        private readonly MButton _backButton;
        private readonly Label _title;
        private readonly Label _subtitle;
        private readonly MScrollPanel _scroll;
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

            _backButton = new MButton();
            _backButton.Text = "← 返回";
            _backButton.Kind = MButtonKind.Secondary;
            _backButton.Font = Theme.BodyStrong;
            _backButton.Click += delegate { Close(); };
            Controls.Add(_backButton);

            _title = Theme.MakeLabel(title ?? "", Theme.Subtitle, Theme.TextPrimary,
                0, 0, Theme.S(300), Theme.S(24));
            Controls.Add(_title);

            _subtitle = Theme.MakeLabel(subtitle ?? "", Theme.Caption, Theme.TextTertiary,
                0, 0, Theme.S(400), Theme.S(18));
            Controls.Add(_subtitle);

            _scroll = new MScrollPanel();
            Controls.Add(_scroll);

            _normalClientSize = ClientSize;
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
            if (_backButton != null) _backButton.Focus();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // Backspace / Esc return to the plugin list, except while a text field
            // (search box or a plugin settings editor) owns the key.
            if (keyData == Keys.Escape)
            {
                Close();
                return true;
            }
            if (keyData == Keys.Back
                && !PluginSettingsKeyboard.AcceptsTextInput(PluginSettingsKeyboard.FocusedControl()))
            {
                Close();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void LayoutContent()
        {
            if (_backButton == null || _scroll == null) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int pad = Theme.S(24);
            int ctrl = Theme.S(Theme.CtrlHeight);
            _backButton.SetBounds(pad, pad + Theme.S(4), Theme.S(88), ctrl);
            int titleLeft = pad + Theme.S(100);
            int titleWidth = Math.Max(Theme.S(120), w - titleLeft - pad);
            Theme.SetOpticalBounds(_title, titleLeft, pad, titleWidth, Theme.S(26));
            Theme.SetOpticalBounds(_subtitle, titleLeft, pad + Theme.S(28), titleWidth,
                Theme.LineHeight(Theme.Caption));
            int scrollTop = pad + Theme.S(58);
            _scroll.SetBounds(pad, scrollTop,
                Math.Max(Theme.S(80), w - pad * 2),
                Math.Max(Theme.S(80), h - scrollTop - pad));
        }
    }
}
