using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Word wrapping shared by the custom text surfaces. Measuring with the
    /// renderer keeps the result identical to what is painted a moment later.
    /// </summary>
    internal static class MTextLayout
    {
        public static string Normalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            return text.Replace("\r\n", "\n").Replace('\r', '\n');
        }

        public static List<string> Wrap(string text, Font font, int width, bool wrap)
        {
            List<string> lines = new List<string>();
            string normalized = Normalize(text);
            string[] raw = normalized.Split('\n');
            int limit = Math.Max(Theme.S(24), width);
            for (int i = 0; i < raw.Length; i++)
            {
                string line = raw[i];
                if (!wrap || line.Length == 0)
                {
                    lines.Add(line);
                    continue;
                }
                WrapOne(line, font, limit, lines);
            }
            if (lines.Count == 0) lines.Add(string.Empty);
            return lines;
        }

        private static void WrapOne(string line, Font font, int limit, List<string> output)
        {
            int start = 0;
            while (start < line.Length)
            {
                int fit = Fit(line, start, font, limit);
                if (fit <= start) fit = start + 1;
                if (fit < line.Length)
                {
                    int space = line.LastIndexOf(' ', fit - 1, fit - start);
                    if (space > start && NextTokenFits(line, space, font, limit)) fit = space + 1;
                }
                output.Add(line.Substring(start, fit - start).TrimEnd());
                start = fit;
            }
            if (output.Count == 0) output.Add(string.Empty);
        }

        // Greedy word wrapping should not move a word to the next line when that
        // word is already wider than a whole line: doing so only wastes the rest
        // of the current line (a lone label above a SHA-256 or URL). In that case
        // let the long token break at the line edge instead.
        private static bool NextTokenFits(string line, int space, Font font, int limit)
        {
            int next = space + 1;
            while (next < line.Length && line[next] == ' ') next++;
            if (next >= line.Length) return true;
            int end = line.IndexOf(' ', next);
            if (end < 0) end = line.Length;
            return Theme.Measure(line.Substring(next, end - next), font).Width <= limit;
        }

        private static int Fit(string line, int start, Font font, int limit)
        {
            int low = start + 1;
            int high = line.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                Size size = Theme.Measure(line.Substring(start, mid - start), font);
                if (size.Width <= limit) low = mid;
                else high = mid - 1;
            }
            return low;
        }

        public static int LineHeight(Font font)
        {
            return Math.Max(Theme.S(14), TextRenderer.MeasureText("Ag", font).Height);
        }

        public static int Height(List<string> lines, Font font)
        {
            return lines.Count * LineHeight(font);
        }
    }

    /// <summary>
    /// Rounded, themed replacement for a plain single-line TextBox. The real
    /// edit control is borderless inside the painted shell; focus is shown by
    /// an accent ring instead of the system focus rectangle.
    /// </summary>
    internal sealed class MTextBox : Control, IThemeAware
    {
        private readonly TextBox _inner;
        private bool _focused;
        private bool _autoSelectOnFocus = true;

        public MTextBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            Font = Theme.Body;
            // Transparent: the field sits on cards (Theme.Surface), so a solid
            // Background would paint a square behind the rounded shell.
            BackColor = Color.Transparent;

            _inner = new TextBox();
            _inner.BorderStyle = BorderStyle.None;
            _inner.Font = Theme.Body;
            _inner.BackColor = Theme.Field;
            _inner.ForeColor = Theme.TextPrimary;
            _inner.TextChanged += delegate { Invalidate(); OnTextChanged(EventArgs.Empty); };
            _inner.GotFocus += delegate
            {
                _focused = true;
                Invalidate();
                if (!_autoSelectOnFocus)
                {
                    // Tab/activation focuses a native edit with its whole value
                    // selected. Fields that opt out keep the caret ready at the
                    // end instead, without changing explicit select-all calls.
                    _inner.SelectionStart = _inner.TextLength;
                    _inner.SelectionLength = 0;
                }
            };
            _inner.LostFocus += delegate { _focused = false; Invalidate(); };
            _inner.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                KeyEventHandler handler = InnerKeyDown;
                if (handler != null) handler(this, e);
            };
            _inner.HandleCreated += delegate
            {
                // The cue banner needs a real edit handle: setting Cue before the
                // inner box is created would otherwise be lost.
                if (_cue.Length > 0) Native.SetCueBanner(_inner, _cue);
            };
            Controls.Add(_inner);
            Height = Theme.S(Theme.CtrlHeight);
        }

        public TextBox Inner { get { return _inner; } }

        public event KeyEventHandler InnerKeyDown;

        public override string Text
        {
            get { return _inner.Text; }
            set { _inner.Text = value == null ? string.Empty : value; }
        }

        public string Cue
        {
            get { return _cue; }
            set
            {
                _cue = value == null ? string.Empty : value;
                if (_inner.IsHandleCreated) Native.SetCueBanner(_inner, _cue);
            }
        }

        private string _cue = string.Empty;

        public bool ReadOnlyField
        {
            get { return _inner.ReadOnly; }
            set
            {
                _inner.ReadOnly = value;
                _inner.BackColor = Theme.Field;
                Invalidate();
            }
        }

        public void ApplyPalette()
        {
            Font = Theme.Body;
            _inner.Font = Theme.Body;
            _inner.BackColor = Theme.Field;
            _inner.ForeColor = Theme.TextPrimary;
            BackColor = Color.Transparent;
            Height = Theme.S(Theme.CtrlHeight);
            LayoutInner();
            Invalidate();
        }

        /// <summary>When false, ordinary focus activation leaves existing text
        /// unselected. FocusInner still selects all for explicit rename flows.</summary>
        public bool AutoSelectOnFocus
        {
            get { return _autoSelectOnFocus; }
            set { _autoSelectOnFocus = value; }
        }

        public void FocusInner()
        {
            _inner.Focus();
            _inner.SelectAll();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (_cue.Length > 0 && _inner.IsHandleCreated) Native.SetCueBanner(_inner, _cue);
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutInner();
        }

        private void LayoutInner()
        {
            if (_inner == null) return;
            int pad = Theme.S(9);
            int height = _inner.PreferredHeight;
            _inner.SetBounds(pad, Math.Max(Theme.S(2), (Height - height) / 2),
                Math.Max(Theme.S(10), Width - pad * 2), height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Prepare(e.Graphics);
            RectangleF shell = new RectangleF(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, shell, Theme.SF(Theme.RadiusControl), Theme.Field);
            Theme.StrokeRound(e.Graphics, shell, Theme.SF(Theme.RadiusControl),
                _focused ? Theme.Accent : Theme.Stroke, _focused ? 1.6f : 1f);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            _inner.Focus();
        }
    }

    /// <summary>
    /// Multiline field with a painted slim scrollbar. The inner TextBox keeps
    /// the caret, selection and IME behaviour; only the chrome is ours.
    /// </summary>
    internal sealed class MTextArea : Control, IThemeAware
    {
        private readonly TextBox _inner;
        private bool _focused;
        private bool _barHover;
        private bool _barDrag;
        private int _dragGrab;
        private bool _monospace;

        public MTextArea()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            Font = Theme.Body;
            BackColor = Color.Transparent;

            _inner = new TextBox();
            _inner.BorderStyle = BorderStyle.None;
            _inner.Multiline = true;
            _inner.ScrollBars = ScrollBars.None;
            _inner.WordWrap = true;
            _inner.Font = Theme.Body;
            _inner.BackColor = Theme.Field;
            _inner.ForeColor = Theme.TextPrimary;
            _inner.TextChanged += delegate { Invalidate(); OnTextChanged(EventArgs.Empty); };
            _inner.GotFocus += delegate { _focused = true; Invalidate(); };
            _inner.LostFocus += delegate { _focused = false; Invalidate(); };
            _inner.KeyUp += delegate { Invalidate(); };
            _inner.MouseUp += delegate { Invalidate(); };
            Controls.Add(_inner);
            Height = Theme.S(92);
        }

        public TextBox Inner { get { return _inner; } }

        public override string Text
        {
            get { return _inner.Text; }
            set { _inner.Text = value == null ? string.Empty : value; }
        }

        public bool ReadOnlyField
        {
            get { return _inner.ReadOnly; }
            set { _inner.ReadOnly = value; Invalidate(); }
        }

        public bool Monospace
        {
            get { return _monospace; }
            set
            {
                _monospace = value;
                Font = value ? Theme.Mono : Theme.Body;
                _inner.Font = Font;
                _inner.BackColor = Theme.Field;
                Invalidate();
            }
        }

        public void ApplyPalette()
        {
            Font = _monospace ? Theme.Mono : Theme.Body;
            _inner.Font = Font;
            _inner.BackColor = Theme.Field;
            _inner.ForeColor = Theme.TextPrimary;
            BackColor = Color.Transparent;
            PositionInner();
            Invalidate();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            PositionInner();
        }

        private int BarWidth { get { return Theme.S(6); } }
        private int BarZone { get { return Theme.S(12); } }
        private int Pad { get { return Theme.S(10); } }

        private void PositionInner()
        {
            if (_inner == null) return;
            _inner.SetBounds(Pad, Theme.S(8),
                Math.Max(Theme.S(20), Width - Pad * 2 - Theme.S(4)),
                Math.Max(Theme.S(16), Height - Theme.S(16)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Prepare(e.Graphics);
            RectangleF shell = new RectangleF(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, shell, Theme.SF(Theme.RadiusControl), Theme.Field);
            Theme.StrokeRound(e.Graphics, shell, Theme.SF(Theme.RadiusControl),
                _focused ? Theme.Accent : Theme.Stroke, _focused ? 1.6f : 1f);
            PaintBar(e.Graphics);
        }

        private int LineCount()
        {
            return Math.Max(1, Native.EditLineCount(_inner));
        }

        private int VisibleLines()
        {
            int lineHeight = MTextLayout.LineHeight(_inner.Font);
            return Math.Max(1, (_inner.ClientSize.Height + lineHeight - 1) / lineHeight);
        }

        private RectangleF BarTrack()
        {
            return new RectangleF(Width - BarZone + Theme.S(3), Theme.S(8),
                BarWidth, Math.Max(Theme.S(10), Height - Theme.S(16)));
        }

        private RectangleF BarThumb()
        {
            int total = LineCount();
            int visible = VisibleLines();
            RectangleF track = BarTrack();
            if (total <= visible) return RectangleF.Empty;
            float ratio = visible / (float)total;
            float height = Math.Max(Theme.S(24), track.Height * ratio);
            int first = Native.EditFirstVisibleLine(_inner);
            float maxScroll = Math.Max(1, total - visible);
            float y = track.Y + (track.Height - height) * Math.Min(1f, Math.Max(0f, first / maxScroll));
            return new RectangleF(track.X, y, track.Width, height);
        }

        private void PaintBar(Graphics g)
        {
            RectangleF thumb = BarThumb();
            if (thumb.IsEmpty) return;
            Theme.FillRound(g, thumb, BarWidth / 2f,
                _barHover || _barDrag ? Theme.ScrollThumbHover : Theme.ScrollThumb);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            foreach (Control child in Controls) child.Focus();
            RectangleF thumb = BarThumb();
            if (thumb.IsEmpty) return;
            if (e.X < Width - BarZone) return;
            if (thumb.Contains(e.X, e.Y))
            {
                _barDrag = true;
                _dragGrab = (int)(e.Y - thumb.Y);
                Capture = true;
                Invalidate();
            }
            else
            {
                int total = LineCount();
                int visible = VisibleLines();
                int target = (int)((e.Y - BarTrack().Y) / BarTrack().Height * (total - visible));
                int delta = target - Native.EditFirstVisibleLine(_inner);
                Native.EditScrollLines(_inner, delta);
                Invalidate();
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hover = e.X >= Width - BarZone && !BarThumb().IsEmpty;
            if (hover != _barHover) { _barHover = hover; Invalidate(); }
            if (!_barDrag) return;
            RectangleF track = BarTrack();
            RectangleF thumb = BarThumb();
            int total = LineCount();
            int visible = VisibleLines();
            float travel = Math.Max(1f, track.Height - (thumb.IsEmpty ? 0f : thumb.Height));
            float ratio = Math.Min(1f, Math.Max(0f, (e.Y - _dragGrab - track.Y) / travel));
            int target = (int)Math.Round(ratio * Math.Max(0, total - visible));
            int delta = target - Native.EditFirstVisibleLine(_inner);
            Native.EditScrollLines(_inner, delta);
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_barDrag) return;
            _barDrag = false;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_barHover && !_barDrag) return;
            _barHover = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Native.EditScrollLines(_inner, e.Delta > 0 ? -3 : 3);
            Invalidate();
        }
    }

    /// <summary>
    /// Numeric field painted in the app palette: the native spinner arrows are
    /// replaced by two chevron zones that step the value.
    /// </summary>
    internal sealed class MNumberBox : Control, IThemeAware
    {
        private int _value = 1;
        private int _minimum = 1;
        private int _maximum = 100;
        private int _increment = 1;
        private bool _hoverUp;
        private bool _hoverDown;
        private bool _focused;
        private string _edit;
        private bool _replaceOnType;
        private int _caret;
        private int _selectionAnchor = -1;
        private bool _draggingText;
        private readonly Timer _repeat;

        public MNumberBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Font = Theme.Body;
            Height = Theme.S(28);
            BackColor = Color.Transparent;
            _repeat = new Timer();
            // Hold to repeat: a single click must step exactly once, so the first
            // repeat tick only arrives after a deliberate hold.
            _repeat.Interval = 450;
            _repeat.Tick += delegate
            {
                if (IsDisposed || Disposing) return;
                if (_repeat.Interval != 70)
                {
                    _repeat.Interval = 70;
                    return;
                }
                Step(_repeat.Tag != null && (string)_repeat.Tag == "down" ? -1 : 1);
            };
        }

        public event EventHandler ValueChanged;

        public int Value
        {
            get { return _value; }
            set
            {
                int next = Math.Max(_minimum, Math.Min(_maximum, value));
                if (next == _value) return;
                _value = next;
                Invalidate();
                EventHandler handler = ValueChanged;
                if (handler != null) handler(this, EventArgs.Empty);
            }
        }

        public int Minimum
        {
            get { return _minimum; }
            set { _minimum = value; if (_value < _minimum) Value = _minimum; }
        }

        public int Maximum
        {
            get { return _maximum; }
            set { _maximum = value; if (_value > _maximum) Value = _maximum; }
        }

        public int Increment
        {
            get { return _increment; }
            set { _increment = Math.Max(1, value); }
        }

        public void ApplyPalette()
        {
            Font = Theme.Body;
            Height = Theme.S(28);
            Invalidate();
        }

        private Rectangle UpZone()
        {
            int w = Theme.S(20);
            return new Rectangle(Width - w, 0, w, Height / 2);
        }

        private Rectangle DownZone()
        {
            int w = Theme.S(20);
            return new Rectangle(Width - w, Height / 2, w, Height - Height / 2);
        }

        private int TextRight
        {
            get { return Width - Theme.S(24); }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Prepare(e.Graphics);
            Graphics g = e.Graphics;
            RectangleF shell = new RectangleF(0, 0, Width, Height);
            Theme.FillRound(g, shell, Theme.SF(Theme.RadiusControl), Theme.Field);
            Theme.StrokeRound(g, shell, Theme.SF(Theme.RadiusControl),
                _focused ? Theme.Accent : Theme.Stroke, _focused ? 1.6f : 1f);

            Rectangle up = UpZone();
            Rectangle down = DownZone();
            if (_hoverUp) Theme.FillRound(g, new RectangleF(up.X, Theme.S(1), up.Width - Theme.S(1), up.Height - Theme.S(2)), Theme.SF(3), Theme.SurfaceHover);
            if (_hoverDown) Theme.FillRound(g, new RectangleF(down.X, down.Y + Theme.S(1), down.Width - Theme.S(1), down.Height - Theme.S(2)), Theme.SF(3), Theme.SurfaceHover);

            Color arrow = Theme.TextSecondary;
            using (Pen pen = new Pen(arrow, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                int cx = up.X + up.Width / 2;
                int cy = up.Y + up.Height / 2;
                g.DrawLines(pen, new Point[] {
                    new Point(cx - Theme.S(3), cy + Theme.S(2)),
                    new Point(cx, cy - Theme.S(2)),
                    new Point(cx + Theme.S(3), cy + Theme.S(2)) });
                int dx = down.X + down.Width / 2;
                int dy = down.Y + down.Height / 2;
                g.DrawLines(pen, new Point[] {
                    new Point(dx - Theme.S(3), dy - Theme.S(2)),
                    new Point(dx, dy + Theme.S(2)),
                    new Point(dx + Theme.S(3), dy - Theme.S(2)) });
            }

            string text = _edit == null ? _value.ToString() : _edit;
            Rectangle area = new Rectangle(Theme.S(9), 0, Math.Max(Theme.S(8), TextRight - Theme.S(9)), Height);
            ClampSelection();
            if (_selectionAnchor >= 0 && SelEnd > SelStart)
            {
                int x0 = area.X + PrefixWidth(g, text, SelStart);
                int x1 = area.X + PrefixWidth(g, text, SelEnd);
                using (SolidBrush backdrop = new SolidBrush(Theme.Alpha(Theme.IsDark ? Theme.Accent : Theme.AccentBorder, 100)))
                    g.FillRectangle(backdrop, x0, area.Y + Theme.S(4), Math.Max(1, x1 - x0), area.Height - Theme.S(8));
            }
            TextRenderer.DrawText(g, text, Font, area, Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                TextFormatFlags.NoPrefix);
            if (_focused && !HasSelection)
            {
                int caretX = area.X + PrefixWidth(g, text, _caret);
                using (Pen caretPen = new Pen(Theme.TextPrimary, 1f))
                    g.DrawLine(caretPen, caretX, area.Y + Theme.S(6), caretX, area.Bottom - Theme.S(6));
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool up = UpZone().Contains(e.Location);
            bool down = DownZone().Contains(e.Location);
            Cursor = up || down ? Cursors.Default : Cursors.IBeam;
            if (_draggingText && _selectionAnchor >= 0)
            {
                if (_edit == null) _edit = _value.ToString();
                using (Graphics g = CreateGraphics())
                    _caret = CaretIndexAt(g, _edit, e.X);
                Invalidate();
            }
            if (up != _hoverUp || down != _hoverDown)
            {
                _hoverUp = up;
                _hoverDown = down;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _hoverUp = false;
            _hoverDown = false;
            _repeat.Stop();
            _repeat.Interval = 450;
            if (!_draggingText) Cursor = Cursors.Default;
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (UpZone().Contains(e.Location))
            {
                Focus();
                Step(1);
                _repeat.Tag = "up";
                _repeat.Interval = 450;
                _repeat.Start();
            }
            else if (DownZone().Contains(e.Location))
            {
                Focus();
                Step(-1);
                _repeat.Tag = "down";
                _repeat.Interval = 450;
                _repeat.Start();
            }
            else
            {
                // Clicking the text places the caret at that character, like a
                // conventional text field; dragging extends the selection.
                Focus();
                BeginEdit();
                using (Graphics g = CreateGraphics())
                    _caret = CaretIndexAt(g, _edit, e.X);
                _selectionAnchor = _caret;
                _draggingText = true;
                _replaceOnType = false;
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _draggingText = false;
            Capture = false;
            _repeat.Stop();
            _repeat.Interval = 450;
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (UpZone().Contains(e.Location) || DownZone().Contains(e.Location)) return;
            Focus();
            string text = BeginEdit();
            _selectionAnchor = 0;
            _caret = text.Length;
            _replaceOnType = false;
            _draggingText = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            Step(e.Delta > 0 ? 1 : -1);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            // Enter must reach OnKeyDown (commit + drop focus) instead of being
            // turned into the dialog's AcceptButton by the message loop.
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Enter || code == Keys.Left || code == Keys.Right ||
                code == Keys.Up || code == Keys.Down ||
                code == Keys.Home || code == Keys.End || code == Keys.Delete || code == Keys.Back)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up) { Step(1); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Down) { Step(-1); e.Handled = true; e.SuppressKeyPress = true; return; }
            if (e.KeyCode == Keys.Enter)
            {
                CommitEdit();
                e.Handled = true;
                e.SuppressKeyPress = true;
                Form owner = FindForm();
                if (owner != null) owner.ActiveControl = null;
                Invalidate();
                return;
            }
            if (e.KeyCode == Keys.Escape)
            {
                _edit = null;
                ResetSelection();
                Invalidate();
                e.Handled = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.A)
            {
                string all = BeginEdit();
                _selectionAnchor = 0;
                _caret = all.Length;
                _replaceOnType = false;
                Invalidate();
                e.Handled = true;
                return;
            }
            if (e.Control && e.KeyCode == Keys.V)
            {
                PasteClipboard();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (!e.Control && !e.Alt && (e.KeyCode == Keys.OemMinus || e.KeyCode == Keys.Subtract))
            {
                ToggleMinus();
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Left) { MoveCaret(-1, e.Shift); e.Handled = true; return; }
            if (e.KeyCode == Keys.Right) { MoveCaret(1, e.Shift); e.Handled = true; return; }
            if (e.KeyCode == Keys.Home) { MoveCaretTo(0, e.Shift); e.Handled = true; return; }
            if (e.KeyCode == Keys.End) { MoveCaretTo(DisplayText.Length, e.Shift); e.Handled = true; return; }
            if (!e.Control && !e.Alt && e.KeyCode >= Keys.D0 && e.KeyCode <= Keys.D9)
            {
                Append((char)('0' + (e.KeyCode - Keys.D0)));
                // The physical digit also produces WM_CHAR. It has been handled here;
                // suppress the duplicate character before OnKeyPress adds it again.
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (!e.Control && !e.Alt && e.KeyCode >= Keys.NumPad0 && e.KeyCode <= Keys.NumPad9)
            {
                Append((char)('0' + (e.KeyCode - Keys.NumPad0)));
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            if (e.KeyCode == Keys.Back)
            {
                Backspace();
                e.Handled = true;
                return;
            }
            if (e.KeyCode == Keys.Delete)
            {
                DeleteForward();
                e.Handled = true;
                return;
            }
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            base.OnKeyPress(e);
            if (e.KeyChar < '0' || e.KeyChar > '9') return;
            // Character input need not come from a physical digit key. The screen
            // numpad sends KEYEVENTF_UNICODE characters (WM_CHAR with no matching
            // D0-D9 key code), so accepting text here is required, not optional.
            Append(e.KeyChar);
            e.Handled = true;
        }

        private void Append(char c)
        {
            string text = BeginEdit();
            ClampSelection();
            if (_replaceOnType)
            {
                text = string.Empty;
                _caret = 0;
                _selectionAnchor = -1;
            }
            else if (HasSelection)
            {
                text = text.Remove(SelStart, SelEnd - SelStart);
                _caret = SelStart;
                _selectionAnchor = -1;
            }
            // The editable length includes a leading minus when Minimum allows negatives.
            int maxDigits = MaxEditLength();
            if (text.Length < maxDigits) text = text.Insert(_caret, c.ToString());
            else { _edit = text; _replaceOnType = false; Invalidate(); return; }
            if (text.IndexOf('-') > 0)
            {
                text = "-" + text.Replace("-", "");
            }
            _edit = text;
            _caret++;
            if (_caret > _edit.Length) _caret = _edit.Length;
            _selectionAnchor = -1;
            _replaceOnType = false;
            Invalidate();
        }

        private void CommitEdit()
        {
            if (_edit == null) return;
            int parsed;
            if (int.TryParse(_edit, out parsed)) Value = parsed;
            _edit = null;
            _replaceOnType = false;
            ResetSelection();
            Invalidate();
        }

        private int MaxEditLength()
        {
            return Math.Max(Math.Max(1, _maximum.ToString().Length), _minimum.ToString().Length);
        }

        private static string FilterNumeric(string source, bool allowMinus, int maxLength)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < source.Length; i++)
            {
                char ch = source[i];
                if (ch >= '0' && ch <= '9') sb.Append(ch);
                else if (ch == '-' && allowMinus && sb.Length == 0) sb.Append(ch);
            }
            string result = sb.ToString();
            if (result.Length > maxLength) result = result.Substring(0, maxLength);
            return result;
        }

        private void ToggleMinus()
        {
            if (_minimum >= 0) return;
            string text = BeginEdit();
            if (_replaceOnType)
            {
                _edit = "-";
                _caret = 1;
                _selectionAnchor = -1;
            }
            else
            {
                if (HasSelection)
                {
                    text = text.Remove(SelStart, SelEnd - SelStart);
                    _caret = SelStart;
                    _selectionAnchor = -1;
                }
                string digitsOnly = text.Replace("-", "");
                if (text.StartsWith("-"))
                {
                    _edit = digitsOnly;
                }
                else if (digitsOnly.Length + 1 <= MaxEditLength())
                {
                    _edit = "-" + digitsOnly;
                }
                else
                {
                    _edit = text;
                }
                _caret = _edit.Length;
                _selectionAnchor = -1;
            }
            _replaceOnType = false;
            Invalidate();
        }

        private void PasteClipboard()
        {
            try
            {
                if (!Clipboard.ContainsText()) return;
                string raw = Clipboard.GetText();
                if (string.IsNullOrEmpty(raw)) return;
                string filtered = FilterNumeric(raw, _minimum < 0, MaxEditLength());
                if (filtered.Length == 0) return;

                string text = BeginEdit();
                ClampSelection();
                if (_replaceOnType)
                {
                    text = string.Empty;
                    _caret = 0;
                    _selectionAnchor = -1;
                }
                else if (HasSelection)
                {
                    text = text.Remove(SelStart, SelEnd - SelStart);
                    _caret = SelStart;
                    _selectionAnchor = -1;
                }
                string combined = FilterNumeric(text.Insert(_caret, filtered), _minimum < 0, MaxEditLength());
                _edit = combined;
                _caret = Math.Min(combined.Length, _caret + filtered.Length);
                _selectionAnchor = -1;
                _replaceOnType = false;
                Invalidate();
            }
            catch { }
        }

        private void Step(int direction)
        {
            if (IsDisposed || Disposing || !Enabled) return;
            CommitEdit();
            long next = (long)_value + (long)direction * (long)_increment;
            if (next > int.MaxValue) next = int.MaxValue;
            if (next < int.MinValue) next = int.MinValue;
            Value = (int)next;
            _edit = null;
            _replaceOnType = false;
            ResetSelection();
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _repeat.Stop();
                _repeat.Dispose();
            }
            base.Dispose(disposing);
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            _focused = true;
            _edit = null;
            _replaceOnType = true;
            _selectionAnchor = 0;
            _caret = _value.ToString().Length;
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            _focused = false;
            _repeat.Stop();
            _repeat.Interval = 450;
            CommitEdit();
            Invalidate();
        }

        private string DisplayText
        {
            get { return _edit == null ? _value.ToString() : _edit; }
        }

        private bool HasSelection
        {
            get { return _selectionAnchor >= 0 && _selectionAnchor != _caret; }
        }

        private int SelStart
        {
            get
            {
                int anchor = _selectionAnchor < 0 ? _caret : _selectionAnchor;
                return Math.Min(_caret, anchor);
            }
        }

        private int SelEnd
        {
            get
            {
                int anchor = _selectionAnchor < 0 ? _caret : _selectionAnchor;
                return Math.Max(_caret, anchor);
            }
        }

        private string BeginEdit()
        {
            if (_edit == null) _edit = _value.ToString();
            return _edit;
        }

        private void ClampSelection()
        {
            string text = DisplayText;
            if (_caret < 0) _caret = 0;
            if (_caret > text.Length) _caret = text.Length;
            if (_selectionAnchor > text.Length) _selectionAnchor = text.Length;
        }

        private void ResetSelection()
        {
            _caret = 0;
            _selectionAnchor = -1;
            _draggingText = false;
        }

        private int PrefixWidth(Graphics g, string text, int index)
        {
            if (index <= 0) return 0;
            if (index > text.Length) index = text.Length;
            return TextRenderer.MeasureText(g, text.Substring(0, index), Font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
        }

        private int CaretIndexAt(Graphics g, string text, int x)
        {
            int rel = x - Theme.S(9);
            if (rel <= 0 || text.Length == 0) return 0;
            int best = 0;
            int bestDist = Math.Abs(rel);
            for (int i = 1; i <= text.Length; i++)
            {
                int w = PrefixWidth(g, text, i);
                int d = Math.Abs(rel - w);
                if (d <= bestDist)
                {
                    best = i;
                    bestDist = d;
                }
            }
            return best;
        }

        private void MoveCaret(int delta, bool extend)
        {
            string text = BeginEdit();
            ClampSelection();
            if (!extend)
            {
                if (HasSelection) _caret = delta < 0 ? SelStart : SelEnd;
                _selectionAnchor = -1;
            }
            else if (_selectionAnchor < 0)
            {
                _selectionAnchor = _caret;
            }
            _caret = Math.Max(0, Math.Min(text.Length, _caret + delta));
            _replaceOnType = false;
            Invalidate();
        }

        private void MoveCaretTo(int index, bool extend)
        {
            string text = BeginEdit();
            ClampSelection();
            if (!extend)
            {
                _selectionAnchor = -1;
            }
            else if (_selectionAnchor < 0)
            {
                _selectionAnchor = _caret;
            }
            _caret = Math.Max(0, Math.Min(text.Length, index));
            _replaceOnType = false;
            Invalidate();
        }

        private void Backspace()
        {
            string text = BeginEdit();
            ClampSelection();
            if (HasSelection)
            {
                _edit = text.Remove(SelStart, SelEnd - SelStart);
                _caret = SelStart;
            }
            else if (_caret > 0)
            {
                _edit = text.Remove(_caret - 1, 1);
                _caret--;
            }
            _selectionAnchor = -1;
            _replaceOnType = false;
            Invalidate();
        }

        private void DeleteForward()
        {
            string text = BeginEdit();
            ClampSelection();
            if (HasSelection)
            {
                _edit = text.Remove(SelStart, SelEnd - SelStart);
                _caret = SelStart;
            }
            else if (_caret < text.Length)
            {
                _edit = text.Remove(_caret, 1);
            }
            _selectionAnchor = -1;
            _replaceOnType = false;
            Invalidate();
        }
    }

    /// <summary>
    /// Read-only text surface that paints wrapped lines and its own scrollbar.
    /// Used for plugin details, JSON previews and escape results so no native
    /// scrollbar ever appears inside a card.
    /// </summary>
    internal sealed class MTextView : Control, IThemeAware
    {
        private string _text = string.Empty;
        private List<string> _lines = new List<string>();
        private int _firstLine;
        private int _lineHeight = 16;
        private bool _barHover;
        private bool _barDrag;
        private int _dragGrab;
        private Font _font;

        public MTextView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
                ControlStyles.Selectable, true);
            TabStop = false;
            Font = Theme.Body;
            _font = Theme.Body;
            BackColor = Theme.Field;
            _lineHeight = MTextLayout.LineHeight(Theme.Body);
        }

        public override string Text
        {
            get { return _text; }
            set
            {
                _text = value == null ? string.Empty : value;
                Rewrap();
                Invalidate();
            }
        }

        public bool Monospace
        {
            get { return _font == Theme.Mono; }
            set
            {
                _font = value ? Theme.Mono : Theme.Body;
                Font = _font;
                Rewrap();
                Invalidate();
            }
        }

        public void ApplyPalette()
        {
            _font = Font == null ? Theme.Body : Font;
            _lineHeight = MTextLayout.LineHeight(_font);
            BackColor = Theme.Field;
            Rewrap();
            Invalidate();
        }

        private int BarWidth { get { return Theme.S(6); } }
        private int BarZone { get { return Theme.S(14); } }
        private int Pad { get { return Theme.S(10); } }

        private int ContentWidth
        {
            get { return Math.Max(Theme.S(40), Width - Pad * 2 - BarZone); }
        }

        private int VisibleLines
        {
            get { return Math.Max(1, (Height - Pad * 2) / _lineHeight); }
        }

        private void Rewrap()
        {
            _lineHeight = MTextLayout.LineHeight(_font);
            _lines = MTextLayout.Wrap(_text, _font, ContentWidth, true);
            int maxFirst = Math.Max(0, _lines.Count - VisibleLines);
            if (_firstLine > maxFirst) _firstLine = maxFirst;
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            Rewrap();
        }

        private RectangleF BarTrack()
        {
            return new RectangleF(Width - BarZone + Theme.S(4), Pad,
                BarWidth, Math.Max(Theme.S(10), Height - Pad * 2));
        }

        private RectangleF BarThumb()
        {
            RectangleF track = BarTrack();
            int total = _lines.Count;
            int visible = VisibleLines;
            if (total <= visible) return RectangleF.Empty;
            float ratio = visible / (float)total;
            float height = Math.Max(Theme.S(22), track.Height * ratio);
            float maxScroll = Math.Max(1, total - visible);
            float y = track.Y + (track.Height - height) * Math.Min(1f, Math.Max(0f, _firstLine / maxScroll));
            return new RectangleF(track.X, y, track.Width, height);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Prepare(e.Graphics);
            Graphics g = e.Graphics;
            Theme.FillRound(g, new RectangleF(0, 0, Width, Height),
                Theme.SF(Theme.RadiusControl), Theme.Field);

            Rectangle clip = new Rectangle(Pad, Pad, Math.Max(0, Width - Pad * 2 - BarZone), Math.Max(0, Height - Pad * 2));
            Region old = g.Clip;
            g.SetClip(clip);
            int y = Pad;
            int last = Math.Min(_lines.Count, _firstLine + VisibleLines + 1);
            for (int i = _firstLine; i < last; i++)
            {
                TextRenderer.DrawText(g, _lines[i], _font,
                    new Point(Pad, y), Theme.TextPrimary,
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                y += _lineHeight;
            }
            g.Clip = old;

            RectangleF thumb = BarThumb();
            if (!thumb.IsEmpty)
            {
                Theme.FillRound(g, thumb, BarWidth / 2f,
                    _barHover || _barDrag ? Theme.ScrollThumbHover : Theme.ScrollThumb);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            RectangleF thumb = BarThumb();
            if (thumb.IsEmpty || e.X < Width - BarZone) return;
            if (thumb.Contains(e.X, e.Y))
            {
                _barDrag = true;
                _dragGrab = (int)(e.Y - thumb.Y);
                Capture = true;
                Invalidate();
            }
            else
            {
                int target = (int)((e.Y - BarTrack().Y) / BarTrack().Height * (_lines.Count - VisibleLines));
                ScrollTo(target);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            bool hover = e.X >= Width - BarZone && !BarThumb().IsEmpty;
            if (hover != _barHover) { _barHover = hover; Invalidate(); }
            if (!_barDrag) return;
            RectangleF track = BarTrack();
            RectangleF thumb = BarThumb();
            float travel = Math.Max(1f, track.Height - (thumb.IsEmpty ? 0f : thumb.Height));
            float ratio = Math.Min(1f, Math.Max(0f, (e.Y - _dragGrab - track.Y) / travel));
            ScrollTo((int)Math.Round(ratio * Math.Max(0, _lines.Count - VisibleLines)));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!_barDrag) return;
            _barDrag = false;
            Capture = false;
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            _barHover = false;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollTo(_firstLine + (e.Delta > 0 ? -3 : 3));
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Down) { ScrollTo(_firstLine + 1); e.Handled = true; }
            else if (e.KeyCode == Keys.Up) { ScrollTo(_firstLine - 1); e.Handled = true; }
            else if (e.KeyCode == Keys.PageDown) { ScrollTo(_firstLine + VisibleLines); e.Handled = true; }
            else if (e.KeyCode == Keys.PageUp) { ScrollTo(_firstLine - VisibleLines); e.Handled = true; }
            else if (e.KeyCode == Keys.Home) { ScrollTo(0); e.Handled = true; }
            else if (e.KeyCode == Keys.End) { ScrollTo(_lines.Count); e.Handled = true; }
            else if (e.Control && e.KeyCode == Keys.C)
            {
                try { Clipboard.SetText(_text); } catch (Exception) { }
                e.Handled = true;
            }
        }

        private void ScrollTo(int line)
        {
            int maxFirst = Math.Max(0, _lines.Count - VisibleLines);
            int next = Math.Max(0, Math.Min(maxFirst, line));
            if (next == _firstLine) return;
            _firstLine = next;
            Invalidate();
        }
    }

    /// <summary>
    /// Inline editor for the key combination a "send keys" action emits: four
    /// modifier chips, a key capture box and a live preview. It used to open a
    /// separate modal dialog, which made the shortcut editor feel like a dialog
    /// inside a dialog; keeping it inline also keeps focus in one window, so Esc
    /// and Tab behave predictably.
    /// </summary>
    internal sealed class MKeyComboField : Control
    {
        private readonly MChipToggle _ctrl;
        private readonly MChipToggle _alt;
        private readonly MChipToggle _shift;
        private readonly MChipToggle _win;
        private readonly MKeyCapture _key;
        private readonly Label _preview;
        private bool _mainKeyEnabled = true;

        public event EventHandler ComboChanged;

        public MKeyComboField()
        {
            SetStyle(ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Theme.S(74);

            _ctrl = MakeChip("Ctrl");
            _alt = MakeChip("Alt");
            _shift = MakeChip("Shift");
            _win = MakeChip("Win");

            _key = new MKeyCapture();
            // The key field records a mouse button too: "发送按键" can click or
            // scroll, so a mouse key is a legal combination here.
            _key.AllowMouse = true;
            Controls.Add(_key);

            _preview = Theme.MakeLine("", new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold),
                Theme.Accent, 0, 0, Theme.S(160));
            _preview.TextAlign = ContentAlignment.MiddleLeft;
            Controls.Add(_preview);

            EventHandler changed = delegate { UpdatePreview(); RaiseChanged(); };
            _ctrl.CheckedChanged += changed;
            _alt.CheckedChanged += changed;
            _shift.CheckedChanged += changed;
            _win.CheckedChanged += changed;
            _key.KeyChanged += changed;
            UpdatePreview();
        }

        public string ComboText
        {
            get
            {
                if (!_mainKeyEnabled)
                    return KeyText.FormatModifiers(false, _ctrl.Checked, _alt.Checked, _shift.Checked, _win.Checked);
                if (_key.KeyCode == Keys.None) return "";
                return KeyText.BuildComboParam(_ctrl.Checked, _alt.Checked, _shift.Checked,
                    _win.Checked, _key.KeyCode);
            }
            set
            {
                bool c, a, s, w;
                Keys k;
                // Check modifiers-only first: "Ctrl + Alt" is also a parseable
                // key combo because Keys.Alt exists as a modifier flag, but a
                // standalone modifier is never meant to be the main key.
                bool modsOnly = KeyText.TryParseModifiersOnly(value, out c, out a, out s, out w);
                bool parsed;
                if (modsOnly)
                {
                    k = Keys.None;
                    parsed = true;
                }
                else
                {
                    parsed = KeyText.TryParseCombo(value, out c, out a, out s, out w, out k);
                }
                if (!parsed)
                {
                    // An empty (or unreadable) combo means "nothing chosen yet":
                    // do not pre-check Ctrl, which used to silently turn a blank
                    // field into Ctrl + C.
                    c = a = s = w = false;
                    k = Keys.None;
                }
                if (parsed) _mainKeyEnabled = !modsOnly;
                _ctrl.Checked = c;
                _alt.Checked = a;
                _shift.Checked = s;
                _win.Checked = w;
                _key.KeyCode = k;
                _key.Enabled = _mainKeyEnabled;
                UpdatePreview();
            }
        }

        /// <summary>
        /// When false the field represents a modifiers-only combo: the main key
        /// capture is disabled and ComboText is e.g. "Ctrl + Alt".
        /// </summary>
        public bool MainKeyEnabled
        {
            get { return _mainKeyEnabled; }
            set
            {
                if (_mainKeyEnabled == value) return;
                _mainKeyEnabled = value;
                _key.Enabled = value;
                UpdatePreview();
                RaiseChanged();
            }
        }

        public Keys KeyCode
        {
            get { return _key.KeyCode; }
        }

        /// <summary>Self-test hook: the key box accepts the five mouse keys here.</summary>
        internal bool RecordsMouse
        {
            get { return _key.AllowMouse; }
        }

        private MChipToggle MakeChip(string text)
        {
            MChipToggle chip = new MChipToggle();
            chip.Text = text;
            chip.FitToText();
            Controls.Add(chip);
            return chip;
        }

        private void RaiseChanged()
        {
            EventHandler h = ComboChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void UpdatePreview()
        {
            string mods = KeyText.FormatModifiers(false, _ctrl.Checked, _alt.Checked,
                _shift.Checked, _win.Checked);
            if (!_mainKeyEnabled)
            {
                _preview.Text = mods.Length == 0 ? "请勾选修饰键" : mods;
                _preview.ForeColor = mods.Length == 0 ? Theme.TextTertiary : Theme.Accent;
                return;
            }
            string keyName = _key.KeyCode == Keys.None ? "请按主键" : KeyText.FormatKey(_key.KeyCode);
            _preview.Text = mods.Length == 0 ? keyName : mods + " + " + keyName;
            _preview.ForeColor = _key.KeyCode == Keys.None ? Theme.TextTertiary : Theme.Accent;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_ctrl == null || _key == null || _preview == null) return;
            int x = 0;
            MChipToggle[] chips = new MChipToggle[] { _ctrl, _alt, _shift, _win };
            for (int i = 0; i < chips.Length; i++)
            {
                chips[i].Location = new Point(x, 0);
                x = chips[i].Right + Theme.S(8);
            }
            int rowY = Theme.S(36);
            _key.SetBounds(0, rowY, Theme.S(150), Theme.S(32));
            _preview.SetBounds(Theme.S(160), rowY + Theme.S(2),
                Math.Max(Theme.S(60), Width - Theme.S(160)), Theme.S(28));
        }
    }
}
