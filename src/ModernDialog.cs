using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal enum MDialogKind
    {
        Info,
        Warning,
        Question,
        Error
    }

    /// <summary>
    /// Themed replacement for MessageBox. Every alert in the app goes through
    /// here so the buttons, icon and typography match the rest of the window
    /// instead of falling back to the system dialog look.
    /// </summary>
    internal static class MDialog
    {
        public static void Tell(IWin32Window owner, string title, string message)
        {
            Tell(owner, title, message, MDialogKind.Info);
        }

        public static void Tell(IWin32Window owner, string title, string message, MDialogKind kind)
        {
            using (MDialogForm form = new MDialogForm(title, message, kind, false, "确定", "取消"))
                form.ShowDialog(owner);
        }

        public static bool Confirm(IWin32Window owner, string title, string message)
        {
            return Confirm(owner, title, message, "确定", "取消", MDialogKind.Question);
        }

        public static bool Confirm(IWin32Window owner, string title, string message,
            string yesText, string noText)
        {
            return Confirm(owner, title, message, yesText, noText, MDialogKind.Question);
        }

        public static bool Confirm(IWin32Window owner, string title, string message,
            string yesText, string noText, MDialogKind kind)
        {
            using (MDialogForm form = new MDialogForm(title, message, kind, true, yesText, noText))
            {
                form.ShowDialog(owner);
                return form.Accepted;
            }
        }
    }

    /// <summary>
    /// Flat alert sheet: icon + message on the window colour, a hairline above
    /// the action row, then the buttons. No inset card, because a card inside a
    /// short fixed-size dialog reads as a misplaced panel rather than a sheet.
    /// The message is never silently truncated: the sheet grows to show every
    /// wrapped line, and only becomes scrollable when it would exceed the
    /// current screen's working area.
    /// </summary>
    internal sealed class MDialogForm : MotionForm
    {
        private readonly string _message;
        private readonly MDialogKind _kind;
        private readonly bool _confirm;
        private readonly string _yesText;
        private readonly string _noText;
        private string[] _lines = new string[0];
        private bool _accepted;
        private int _pad;
        private int _textLeft;
        private int _lineHeight;
        private int _separatorY;
        private Rectangle _iconBounds;
        private int _iconSize;
        private int _gap;
        private int _messageWidth;
        private int _layoutWidth;
        private int _contentTop;
        private int _buttonHeight;
        private int _buttonWidth;
        private int _visibleLines;
        private int _firstLine;
        private int _viewportTop;
        private int _viewportHeight;
        private int _wheelDelta;
        private bool _scrollable;
        private MButton _primaryButton;
        private MButton _secondaryButton;

        public bool Accepted { get { return _accepted; } }

        public MDialogForm(string title, string message, MDialogKind kind,
            bool confirm, string yesText, string noText)
        {
            _message = message == null ? string.Empty : message;
            _kind = kind;
            _confirm = confirm;
            _yesText = yesText;
            _noText = noText;

            Text = title;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Surface;
            ForeColor = Theme.TextPrimary;
            Font = Theme.Body;
            KeyPreview = true;
            DoubleBuffered = true;

            BuildLayout();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.SetDarkTitleBar(Handle, Theme.IsDark);
            Native.SetRoundedCorners(Handle, true);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            // The preferred size may be taller than a small or scaled screen.
            // Keep the complete message reachable with a scrollbar instead of
            // cutting off the tail (which used to drop the confirm question).
            Control owner = Owner as Control;
            Rectangle area = Screen.FromControl(owner != null ? owner : (Control)this).WorkingArea;
            int chromeHeight = Height - ClientSize.Height;
            int maxClientHeight = Math.Max(Theme.S(160), area.Height - Theme.S(24) - chromeHeight);
            int fixedHeight = _contentTop + Theme.S(20) + Theme.S(14) + _buttonHeight + Theme.S(20);
            if (fixedHeight + _viewportHeight > maxClientHeight)
            {
                int fit = Math.Max(1, (maxClientHeight - fixedHeight) / _lineHeight);
                ApplyLayout(fit);
                if (owner != null)
                {
                    // Re-centre on the owner and keep the clamped sheet inside
                    // the owner's working area rather than letting the original
                    // tall size push the buttons off-screen.
                    int x = owner.Left + (owner.Width - Width) / 2;
                    int y = owner.Top + (owner.Height - Height) / 2;
                    x = Math.Max(area.Left, Math.Min(area.Right - Width, x));
                    y = Math.Max(area.Top, Math.Min(area.Bottom - Height, y));
                    StartPosition = FormStartPosition.Manual;
                    Location = new Point(x, y);
                }
            }
        }

        private void BuildLayout()
        {
            _pad = Theme.S(24);
            _iconSize = Theme.S(36);
            _gap = Theme.S(16);
            _messageWidth = Theme.S(392);
            _lineHeight = MTextLayout.LineHeight(Theme.Body);

            List<string> lines = MTextLayout.Wrap(_message, Theme.Body, _messageWidth, true);
            _lines = new string[0];
            if (lines.Count > 0) _lines = lines.ToArray();

            _layoutWidth = _pad * 2 + _iconSize + _gap + _messageWidth;
            _buttonHeight = Theme.S(Theme.CtrlHeight);

            // Give the header the final width first so its label measures and
            // ellipsizes against the close-button safe area, then lay the
            // message beneath it.
            ClientSize = new Size(_layoutWidth, Theme.S(10));
            int headerBottom = Theme.DialogHeader(this, Text, "");
            _contentTop = headerBottom + Theme.S(2);

            // Size to the label instead of a fixed 92px: "下载并卸载" needs more
            // room than "确定" and would otherwise ellipsize mid-word.
            string yesLabel = _confirm ? _yesText : "确定";
            string noLabel = string.IsNullOrEmpty(_noText) ? "取消" : _noText;
            _buttonWidth = Theme.S(92);
            if (!string.IsNullOrEmpty(yesLabel))
                _buttonWidth = Math.Max(_buttonWidth, Theme.Measure(yesLabel, Theme.Body).Width + Theme.S(28));
            if (_confirm && !string.IsNullOrEmpty(noLabel))
                _buttonWidth = Math.Max(_buttonWidth, Theme.Measure(noLabel, Theme.Body).Width + Theme.S(28));

            _primaryButton = new MButton();
            _primaryButton.Kind = MButtonKind.Primary;
            _primaryButton.Text = yesLabel;
            _primaryButton.Click += delegate { Finish(true); };
            Controls.Add(_primaryButton);

            if (_confirm)
            {
                _secondaryButton = new MButton();
                _secondaryButton.Kind = MButtonKind.Secondary;
                _secondaryButton.Text = noLabel;
                _secondaryButton.Click += delegate { Finish(false); };
                Controls.Add(_secondaryButton);
            }

            AcceptButton = null;
            CancelButton = null;
            ApplyLayout(_lines.Length);
        }

        private void ApplyLayout(int visibleLines)
        {
            int total = Math.Max(1, _lines.Length);
            _visibleLines = Math.Min(total, Math.Max(1, visibleLines));
            _scrollable = _visibleLines < total;
            int maxFirstLine = Math.Max(0, _lines.Length - _visibleLines);
            if (_firstLine > maxFirstLine) _firstLine = maxFirstLine;
            if (_firstLine < 0) _firstLine = 0;

            _viewportHeight = _visibleLines * _lineHeight;
            int contentHeight = Math.Max(_iconSize, _viewportHeight);

            // Body, then breathing room, a hairline, and the action row. The
            // line is what separates "message" from "buttons" here, so the
            // dialog no longer needs a tinted card to look designed.
            _separatorY = _contentTop + contentHeight + Theme.S(20);
            int buttonsY = _separatorY + Theme.S(14);
            int height = buttonsY + _buttonHeight + Theme.S(20);

            ClientSize = new Size(_layoutWidth, height);
            _iconBounds = new Rectangle(_pad, _contentTop + (contentHeight - _iconSize) / 2,
                _iconSize, _iconSize);
            _textLeft = _pad + _iconSize + _gap;
            _viewportTop = _contentTop + (contentHeight - _viewportHeight) / 2;

            int right = _layoutWidth - _pad;
            _primaryButton.SetBounds(right - _buttonWidth, buttonsY, _buttonWidth, _buttonHeight);
            if (_secondaryButton != null)
                _secondaryButton.SetBounds(right - _buttonWidth * 2 - Theme.S(10), buttonsY,
                    _buttonWidth, _buttonHeight);

            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Theme.Prepare(e.Graphics);
            Graphics g = e.Graphics;

            using (Pen rule = new Pen(Theme.Stroke, 1f))
                g.DrawLine(rule, _pad, _separatorY + 0.5f, ClientSize.Width - _pad, _separatorY + 0.5f);

            Rectangle circle = _iconBounds;

            Color tint;
            Color glyph;
            string symbol;
            switch (_kind)
            {
                case MDialogKind.Warning:
                    tint = Theme.WarningSoft;
                    glyph = Theme.Warning;
                    symbol = "!";
                    break;
                case MDialogKind.Error:
                    tint = Theme.DangerSoft;
                    glyph = Theme.Danger;
                    symbol = "×";
                    break;
                case MDialogKind.Question:
                    tint = Theme.AccentSoft;
                    glyph = Theme.Accent;
                    symbol = "?";
                    break;
                default:
                    tint = Theme.AccentSoft;
                    glyph = Theme.Accent;
                    symbol = "i";
                    break;
            }

            Theme.FillRound(g, new RectangleF(circle.X, circle.Y, circle.Width, circle.Height),
                circle.Width / 2f, tint);
            using (Font bold = new Font(Theme.Body.FontFamily, 14f, FontStyle.Bold))
            {
                TextRenderer.DrawText(g, symbol, bold, circle, glyph,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }

            Rectangle viewport = new Rectangle(_textLeft, _viewportTop, _messageWidth, _viewportHeight);
            GraphicsState state = g.Save();
            g.SetClip(viewport, CombineMode.Intersect);
            for (int i = _firstLine; i < _firstLine + _visibleLines && i < _lines.Length; i++)
            {
                TextRenderer.DrawText(g, _lines[i], Theme.Body,
                    new Point(_textLeft, _viewportTop + (i - _firstLine) * _lineHeight), Theme.TextPrimary,
                    TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
            }
            g.Restore(state);

            if (_scrollable) DrawScrollbar(g);
        }

        private void DrawScrollbar(Graphics g)
        {
            if (_viewportHeight <= 0 || _lines.Length <= _visibleLines) return;
            int trackWidth = Theme.S(4);
            int trackX = _layoutWidth - _pad + Theme.S(8);
            Theme.FillRound(g, new RectangleF(trackX, _viewportTop, trackWidth, _viewportHeight),
                trackWidth / 2f, Theme.Layer);

            int thumbHeight = (int)Math.Round(_viewportHeight * (_visibleLines / (float)_lines.Length));
            thumbHeight = Math.Min(_viewportHeight, Math.Max(Theme.S(24), thumbHeight));
            int maxFirstLine = Math.Max(0, _lines.Length - _visibleLines);
            int travel = Math.Max(0, _viewportHeight - thumbHeight);
            int thumbY = maxFirstLine == 0 ? _viewportTop
                : _viewportTop + (int)Math.Round(travel * (_firstLine / (float)maxFirstLine));
            Theme.FillRound(g, new RectangleF(trackX, thumbY, trackWidth, thumbHeight),
                trackWidth / 2f, Theme.ScrollThumb);
        }

        private void SetFirstLine(int firstLine)
        {
            int maxFirstLine = Math.Max(0, _lines.Length - _visibleLines);
            int next = Math.Max(0, Math.Min(maxFirstLine, firstLine));
            if (next == _firstLine) return;
            _firstLine = next;
            Invalidate();
            Update();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (!_scrollable)
            {
                base.OnMouseWheel(e);
                return;
            }
            _wheelDelta += e.Delta;
            int notches = _wheelDelta / 120;
            _wheelDelta -= notches * 120;
            if (notches == 0) return;
            int step = SystemInformation.MouseWheelScrollLines;
            if (step == 0) return;
            if (step < 0) step = Math.Max(1, _visibleLines - 1);
            SetFirstLine(_firstLine - notches * step);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (_scrollable)
            {
                if (e.KeyCode == Keys.PageUp)
                {
                    SetFirstLine(_firstLine - Math.Max(1, _visibleLines - 1));
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.PageDown)
                {
                    SetFirstLine(_firstLine + Math.Max(1, _visibleLines - 1));
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Home && e.Control)
                {
                    SetFirstLine(0);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.End && e.Control)
                {
                    SetFirstLine(_lines.Length);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Up)
                {
                    SetFirstLine(_firstLine - 1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
                if (e.KeyCode == Keys.Down)
                {
                    SetFirstLine(_firstLine + 1);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    return;
                }
            }
            if (e.KeyCode == Keys.Escape)
            {
                Finish(false);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            else if (e.KeyCode == Keys.Enter)
            {
                MButton button = ActiveControl as MButton;
                if (button != null) button.PerformClick();
                else Finish(true);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
        }

        private void Finish(bool accepted)
        {
            _accepted = accepted;
            DialogResult = accepted ? DialogResult.OK : DialogResult.Cancel;
            Close();
        }
    }
}
