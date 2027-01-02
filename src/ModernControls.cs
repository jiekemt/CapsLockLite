using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal enum MButtonKind
    {
        Primary,
        Secondary,
        Subtle,
        Danger
    }

    /// <summary>Fluent style push button: 32 px tall, 4 px corners, clear states.</summary>
    internal sealed class MButton : Control
    {
        private bool _pressed;
        private float _hoverT;
        private float _pressT;
        private MotionHandle _hoverAnim;
        private MotionHandle _pressAnim;
        private MButtonKind _kind = MButtonKind.Secondary;

        public MButtonKind Kind
        {
            get { return _kind; }
            set { _kind = value; Invalidate(); }
        }

        /// <summary>Runs the Click handlers as if the button had been pressed.</summary>
        public void PerformClick()
        {
            if (Enabled) OnClick(EventArgs.Empty);
        }

        /// <summary>First opaque colour behind this button, used by the subtle look.</summary>
        private Color ParentSurface()
        {
            Control parent = Parent;
            while (parent != null && parent.BackColor.A < 255) parent = parent.Parent;
            return parent == null ? Theme.Background : parent.BackColor;
        }

        public MButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            // Control raises Click from WmMouseUp when StandardClick is on; the custom
            // pressed-state logic below raises Click itself, so switch it off to avoid
            // firing every button action twice.
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            Font = Theme.BodyStrong;
            Cursor = Cursors.Hand;
            TabStop = true;
            Size = new Size(Theme.S(84), Theme.S(Theme.CtrlHeight));
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Theme.SF(Theme.RadiusControl);

            Color fill;
            Color border = Color.Empty;
            Color fore;
            Color baseFill;
            Color hoverFill;
            Color pressFill;

            switch (_kind)
            {
                case MButtonKind.Primary:
                    baseFill = Theme.Accent;
                    hoverFill = Theme.AccentHover;
                    pressFill = Theme.AccentPressed;
                    fill = !Enabled ? Theme.SurfaceAlt : AnimatedFill(baseFill, hoverFill, pressFill);
                    fore = Enabled ? Theme.OnAccent : Theme.TextDisabled;
                    break;
                case MButtonKind.Danger:
                    baseFill = Theme.Surface;
                    hoverFill = Theme.DangerSoft;
                    pressFill = Theme.DangerSoft;
                    fill = AnimatedFill(baseFill, hoverFill, pressFill);
                    border = Theme.Blend(Theme.Danger, Theme.Stroke, 0.55f);
                    fore = Enabled ? Theme.Danger : Theme.TextDisabled;
                    break;
                case MButtonKind.Subtle:
                    // Subtle buttons still paint an opaque plate: drawing ClearType
                    // glyphs over a transparent control leaves colour fringes behind
                    // and makes the label look thinner than its neighbours.
                    baseFill = ParentSurface();
                    hoverFill = Theme.SurfaceHover;
                    pressFill = Theme.SurfacePressed;
                    fill = AnimatedFill(baseFill, hoverFill, pressFill);
                    fore = Enabled ? Theme.TextPrimary : Theme.TextDisabled;
                    break;
                default:
                    baseFill = Theme.Surface;
                    hoverFill = Theme.SurfaceHover;
                    pressFill = Theme.SurfacePressed;
                    fill = !Enabled ? Theme.Layer : AnimatedFill(baseFill, hoverFill, pressFill);
                    border = Theme.Stroke;
                    fore = Enabled ? Theme.TextPrimary : Theme.TextDisabled;
                    break;
            }

            if (fill.A > 0) Theme.FillRound(g, r, radius, fill);
            if (border.A > 0 && Enabled) Theme.StrokeRound(g, r, radius, border, 1f);

            // The ring is a keyboard affordance only: after a mouse click the
            // control keeps focus, and a permanent outline reads as "still active".
            if (Focused && Enabled && ShowFocusCues)
                Theme.StrokeRound(g, new RectangleF(Theme.SF(2f), Theme.SF(2f),
                    Width - Theme.SF(4f), Height - Theme.SF(4f)), Math.Max(1f, radius - 1f),
                    Theme.Alpha(Theme.TextPrimary, 90), 1f);

            // Inset the text so long labels ellipsize inside the rounded frame
            // instead of running into the border.
            Rectangle textRect = new Rectangle(Theme.S(8), 0,
                Math.Max(Theme.S(8), Width - Theme.S(16)), Height);
            TextRenderer.DrawText(g, Text, Font, textRect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        private Color AnimatedFill(Color baseFill, Color hoverFill, Color pressFill)
        {
            Color c = Theme.Blend(baseFill, hoverFill, _hoverT);
            return Theme.Blend(c, pressFill, _pressT);
        }

        private void AnimateHover(float target)
        {
            if (_hoverAnim != null) _hoverAnim.Cancel();
            _hoverAnim = Motion.Animate(_hoverT, target, 90, MotionEase.Standard,
                delegate(float v) { _hoverT = v; Invalidate(); }, null);
        }

        private void AnimatePress(float target, int duration)
        {
            if (_pressAnim != null) _pressAnim.Cancel();
            _pressAnim = Motion.Animate(_pressT, target, duration, MotionEase.Standard,
                delegate(float v) { _pressT = v; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e)
        {
            _pressed = false;
            AnimateHover(0f);
            AnimatePress(0f, 90);
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Focus(); AnimatePress(1f, 70); }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool fire = _pressed && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
            _pressed = false;
            AnimatePress(0f, 90);
            if (fire) OnClick(EventArgs.Empty);
            base.OnMouseUp(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }
    }

    /// <summary>Square icon-only button, used for the overflow menu.</summary>
    internal sealed class MIconButton : Control
    {
        private bool _pressed;
        private float _hoverT;
        private float _pressT;
        private MotionHandle _hoverAnim;
        private MotionHandle _pressAnim;

        public string Glyph { get; set; }

        public MIconButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            // Click is raised explicitly from the press/release pairs below. Letting
            // Control also raise it would double-fire the menu and would swallow the
            // fast second right-button release as a double-click.
            SetStyle(ControlStyles.StandardClick | ControlStyles.StandardDoubleClick, false);
            Glyph = "\uE712";
            Cursor = Cursors.Hand;
            Size = new Size(Theme.S(Theme.CtrlHeight), Theme.S(Theme.CtrlHeight));
            BackColor = Color.Transparent;
            TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            if (_pressT > 0.001f)
                Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl),
                    Theme.Alpha(Theme.SurfacePressed, (int)(255f * _pressT)));
            if (_hoverT > 0.001f)
                Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl),
                    Theme.Alpha(Theme.SurfaceHover, (int)(255f * _hoverT)));
            Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusControl), Theme.Stroke, 1f);
            using (Font f = new Font("Segoe MDL2 Assets", 10f, FontStyle.Regular, GraphicsUnit.Point))
            {
                TextRenderer.DrawText(g, Glyph, f, ClientRectangle, Theme.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }
            if (Focused)
                Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
                    Theme.SF(Theme.RadiusControl), Theme.Alpha(Theme.TextPrimary, 90), 1f);
        }

        private void AnimateHover(float target)
        {
            if (_hoverAnim != null) _hoverAnim.Cancel();
            _hoverAnim = Motion.Animate(_hoverT, target, 90, MotionEase.Standard,
                delegate(float v) { _hoverT = v; Invalidate(); }, null);
        }

        private void AnimatePress(float target, int duration)
        {
            if (_pressAnim != null) _pressAnim.Cancel();
            _pressAnim = Motion.Animate(_pressT, target, duration, MotionEase.Standard,
                delegate(float v) { _pressT = v; Invalidate(); }, null);
        }

        protected override void OnMouseEnter(EventArgs e) { AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e)
        {
            _pressed = false;
            AnimateHover(0f);
            AnimatePress(0f, 90);
            base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            // Only the left button owns the pressed visual. A right press belongs
            // to dismissing the menu (the global right-press filter), never to it.
            if (e.Button == MouseButtons.Left) { _pressed = true; Focus(); AnimatePress(1f, 70); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            bool inside = ClientRectangle.Contains(e.Location);
            bool fire;
            if (e.Button == MouseButtons.Right)
            {
                // Open on every right release over the button, including the click that
                // dismissed the previous menu on its press (that press was swallowed).
                fire = inside;
                AnimatePress(0f, 90);
            }
            else
            {
                fire = _pressed && e.Button == MouseButtons.Left && inside;
                _pressed = false;
                AnimatePress(0f, 90);
            }
            if (fire) OnClick(EventArgs.Empty);
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    /// <summary>Windows 11 style switch: 40x20 track, 12 px knob.</summary>
    internal sealed class MToggle : Control
    {
        private bool _checked;
        private bool _hover;
        private float _knobT;
        private MotionHandle _knobAnim;

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                AnimateKnob(value ? 1f : 0f);
                EventHandler h = CheckedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private void AnimateKnob(float target)
        {
            if (_knobAnim != null) _knobAnim.Cancel();
            if (!IsHandleCreated)
            {
                _knobT = target;
                Invalidate();
                return;
            }
            _knobAnim = Motion.Animate(_knobT, target, 180, MotionEase.Standard,
                delegate(float v) { _knobT = v; Invalidate(); }, null);
        }

        public MToggle()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Size = new Size(Theme.S(40), Theme.S(20));
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            TabStop = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            float h = Height - Theme.SF(1f);
            RectangleF track = new RectangleF(0.5f, 0.5f, Width - 1f, h);
            float radius = track.Height / 2f;

            Color onFill = !Enabled ? Theme.Blend(Theme.Accent, Theme.Background, 0.6f)
                : _hover ? Theme.AccentHover : Theme.Accent;
            Theme.FillRound(g, track, radius, Theme.Blend(Theme.Layer, onFill, _knobT));
            if (_knobT < 0.999f)
            {
                Color stroke = !Enabled ? Theme.Stroke
                    : _hover ? Theme.TextSecondary : Theme.StrokeStrong;
                Theme.StrokeRound(g, track, radius,
                    Theme.Alpha(stroke, (int)(255f * (1f - _knobT))), 1f);
            }

            float knob = track.Height - Theme.SF(4f);
            float x = Theme.SF(2f) + (track.Width - knob - Theme.SF(4f)) * _knobT + track.Left;
            RectangleF circle = new RectangleF(x, track.Top + Theme.SF(2f), knob, knob);
            Color offKnob = !Enabled ? Theme.TextDisabled
                : (_hover ? Theme.TextPrimary : Theme.TextSecondary);
            Color onKnob = Enabled ? Theme.ToggleKnob : Theme.TextDisabled;
            Color knobColor = Theme.Blend(offKnob, onKnob, _knobT);
            using (SolidBrush b = new SolidBrush(knobColor))
                g.FillEllipse(b, circle);

            if (Focused)
                Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f),
                    radius, Theme.Alpha(Theme.TextPrimary, 110), 1f);
        }

        protected override void OnClick(EventArgs e)
        {
            if (Enabled) { Checked = !Checked; Focus(); }
            base.OnClick(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter)
            {
                if (Enabled) Checked = !Checked;
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Cursor = Enabled ? Cursors.Hand : Cursors.Default; Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    /// <summary>Left navigation entry used by the settings shell.</summary>
    internal sealed class MNavItem : Control
    {
        private bool _selected;
        private float _selectedT;
        private float _hoverT;
        private MotionHandle _selectedAnim;
        private MotionHandle _hoverAnim;
        private readonly RoundedSurfaceCache _pillCache = new RoundedSurfaceCache();

        public string Glyph { get; set; }

        /// <summary>The exact selected-pill bounds inside one navigation entry.</summary>
        internal static Rectangle SelectionPillBounds(Rectangle itemBounds)
        {
            int padX = Theme.S(4);
            int padY = Theme.S(2);
            return new Rectangle(itemBounds.X + padX, itemBounds.Y + padY,
                Math.Max(1, itemBounds.Width - padX * 2), Math.Max(1, itemBounds.Height - padY * 2));
        }

        /// <summary>
        /// When false the selected pill is painted by the parent sidebar so it can
        /// slide between entries; the item still animates its own text colours.
        /// </summary>
        public bool ShowSelectionIndicator { get; set; }

        public bool Selected
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                AnimateSelected(value ? 1f : 0f);
            }
        }

        private void AnimateSelected(float target)
        {
            if (_selectedAnim != null) _selectedAnim.Cancel();
            if (!IsHandleCreated)
            {
                _selectedT = target;
                Invalidate();
                return;
            }
            _selectedAnim = Motion.Animate(_selectedT, target, 180, MotionEase.Standard,
                delegate(float v) { _selectedT = v; Invalidate(); }, null);
        }

        private void AnimateHover(float target)
        {
            if (_hoverAnim != null) _hoverAnim.Cancel();
            _hoverAnim = Motion.Animate(_hoverT, target, 90, MotionEase.Standard,
                delegate(float v) { _hoverT = v; Invalidate(); }, null);
        }

        public MNavItem()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            Height = Theme.S(40);
            BackColor = Color.Transparent;
            TabStop = true;
            Glyph = "";
            ShowSelectionIndicator = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            Rectangle pill = SelectionPillBounds(new Rectangle(0, 0, Width, Height));
            float radius = Theme.SF(Theme.RadiusNav);

            if (ShowSelectionIndicator && _selected)
                _pillCache.Draw(g, pill, radius, Theme.NavActive, Theme.NavActiveBorder, 1f);
            float hoverAlpha = 255f * _hoverT;
            if (!ShowSelectionIndicator && _selected) hoverAlpha *= (1f - _selectedT);
            if (hoverAlpha > 0.5f)
                Theme.FillRound(g, pill, radius, Theme.Alpha(Theme.NavHover, (int)hoverAlpha));

            if (ShowSelectionIndicator && _selected)
            {
                int barW = Math.Max(1, Theme.S(3));
                int barH = Math.Min(pill.Height, Math.Max(1, Theme.S(20)));
                Rectangle bar = new Rectangle(pill.Left + Theme.S(6), pill.Top + (pill.Height - barH) / 2, barW, barH);
                Theme.FillRound(g, bar, Theme.SF(1.5f), Theme.NavIndicator);
            }

            int textX = Theme.S(20);
            if (!string.IsNullOrEmpty(Glyph))
            {
                int glyphX = Theme.S(16) + (int)Math.Round(Theme.S(2) * _selectedT);
                using (Font f = new Font("Segoe MDL2 Assets", 11f, FontStyle.Regular, GraphicsUnit.Point))
                {
                    TextRenderer.DrawText(g, Glyph, f,
                        new Rectangle(glyphX, 0, Theme.S(20), Height),
                        Theme.Blend(Theme.TextSecondary, Theme.NavActiveIcon, _selectedT),
                        TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding |
                        TextFormatFlags.NoPrefix);
                }
                textX = Theme.S(44);
            }

            TextRenderer.DrawText(g, Text, _selected ? Theme.BodyStrong : Theme.Body,
                new Rectangle(textX, 0, Width - textX - Theme.S(10), Height),
                Theme.Blend(Theme.TextSecondary, Theme.NavActiveText, _selectedT),
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        protected override void OnMouseEnter(EventArgs e) { AnimateHover(1f); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { AnimateHover(0f); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { Focus(); base.OnClick(e); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)
            {
                OnClick(EventArgs.Empty);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void Dispose(bool disposing)
        {
            if (disposing) _pillCache.Dispose();
            base.Dispose(disposing);
        }
    }

    /// <summary>Win11 search field: inset well, magnifier glyph, placeholder.</summary>
    internal sealed class MSearchBox : Control, IThemeAware
    {
        private readonly TextBox _inner;
        private bool _focused;
        private string _cue = "搜索";
        private bool _hover;

        public event EventHandler SearchTextChanged;

        public override string Text
        {
            get { return _inner.Text; }
            set { _inner.Text = value; }
        }

        public string CueText
        {
            get { return _cue; }
            set { _cue = value; ApplyCue(); }
        }

        public TextBox Inner { get { return _inner; } }

        public MSearchBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = Theme.S(Theme.CtrlHeight);
            // Transparent, not Background: these fields sit on cards (Theme.Surface),
            // and a solid background paints a square behind the rounded shell.
            BackColor = Color.Transparent;
            Cursor = Cursors.IBeam;

            _inner = new TextBox();
            _inner.BorderStyle = BorderStyle.None;
            _inner.Font = Theme.Body;
            _inner.ForeColor = Theme.TextPrimary;
            _inner.BackColor = Theme.Field;
            _inner.TextChanged += delegate
            {
                EventHandler h = SearchTextChanged;
                if (h != null) h(this, EventArgs.Empty);
            };
            _inner.GotFocus += delegate { _focused = true; Invalidate(); };
            _inner.LostFocus += delegate { _focused = false; Invalidate(); };
            _inner.HandleCreated += delegate { ApplyCue(); };
            Controls.Add(_inner);
        }

        public void ApplyPalette()
        {
            BackColor = Color.Transparent;
            _inner.BackColor = Theme.Field;
            _inner.ForeColor = Theme.TextPrimary;
            ApplyCue();
            Invalidate();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyCue();
        }

        private void ApplyCue()
        {
            if (_inner != null && _inner.IsHandleCreated && !string.IsNullOrEmpty(_cue))
                Native.SetCueBanner(_inner, _cue);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_inner == null) return;
            int left = Theme.S(30);
            _inner.SetBounds(left, (Height - _inner.PreferredHeight) / 2,
                Math.Max(Theme.S(20), Width - left - Theme.S(10)), _inner.PreferredHeight);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl), Theme.Field);
            Color stroke = _focused ? Theme.Accent : (_hover ? Theme.StrokeStrong : Theme.Stroke);
            Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusControl), stroke, 1f);

            using (Font f = new Font("Segoe MDL2 Assets", 9.5f, FontStyle.Regular, GraphicsUnit.Point))
            {
                TextRenderer.DrawText(g, "\uE721", f,
                    new Rectangle(Theme.S(9), 0, Theme.S(18), Height),
                    _focused ? Theme.TextSecondary : Theme.TextTertiary,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPadding |
                    TextFormatFlags.NoPrefix);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnClick(EventArgs e) { _inner.Focus(); base.OnClick(e); }
    }

    /// <summary>Drop-down that opens a themed menu instead of a native combo box.</summary>
    internal sealed class MComboBox : Control, IThemeAware
    {
        private readonly List<string> _items = new List<string>();
        private int _selectedIndex = -1;
        private bool _hover;
        private string _displayText;

        public event EventHandler SelectedIndexChanged;

        public IList<string> Items { get { return _items; } }

        /// <summary>
        /// Text shown when the field is a picker rather than a real drop-down
        /// (the action slot opens its own dialog).
        /// </summary>
        public string DisplayText
        {
            get { return _displayText; }
            set { _displayText = value; Invalidate(); }
        }

        public int SelectedIndex
        {
            get { return _selectedIndex; }
            set
            {
                int index = value;
                if (index < -1) index = -1;
                if (_items.Count == 0) index = -1;
                else if (index >= _items.Count) index = _items.Count - 1;
                if (index == _selectedIndex) return;
                _selectedIndex = index;
                Invalidate();
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public MComboBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Height = Theme.S(Theme.CtrlHeight);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            TabStop = true;
        }

        public void ApplyPalette()
        {
            BackColor = Color.Transparent;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl),
                _hover ? Theme.SurfaceHover : Theme.Surface);
            Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusControl),
                Focused ? Theme.Accent : Theme.Stroke, 1f);

            string text = _displayText;
            if (text == null)
                text = _selectedIndex >= 0 && _selectedIndex < _items.Count
                    ? _items[_selectedIndex] : "";
            TextRenderer.DrawText(g, text, Font,
                new Rectangle(Theme.S(10), 0, Width - Theme.S(34), Height),
                Enabled ? Theme.TextPrimary : Theme.TextDisabled,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            using (Pen pen = new Pen(Theme.TextSecondary, Theme.SF(1.3f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                float x = Width - Theme.SF(18f);
                float y = Height / 2f - Theme.SF(2f);
                g.DrawLine(pen, x, y, x + Theme.SF(4f), y + Theme.SF(4f));
                g.DrawLine(pen, x + Theme.SF(4f), y + Theme.SF(4f), x + Theme.SF(8f), y);
            }
        }

        protected override void OnClick(EventArgs e)
        {
            Focus();
            base.OnClick(e);
            if (!Enabled || _items.Count == 0) return;
            ShowMenu();
        }

        private void ShowMenu()
        {
            // Same themed popup as the ellipsis menu: a ContextMenuStrip here was
            // the last piece of the old native look.
            MPopupMenu menu = new MPopupMenu();
            for (int i = 0; i < _items.Count; i++)
            {
                int index = i;
                menu.AddItem(_items[i], "", i == _selectedIndex,
                    delegate { SelectedIndex = index; });
            }
            menu.ShowBelow(this, false);
        }

        public bool UseClickOnKeyboardOpen { get; set; }

        public void OpenDropdown()
        {
            if (!Enabled) return;
            if (UseClickOnKeyboardOpen)
            {
                OnClick(EventArgs.Empty);
                return;
            }
            if (_items.Count > 0) ShowMenu();
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Down) return true;
            if (UseClickOnKeyboardOpen && (key == Keys.Enter || key == Keys.Space)) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space || e.KeyCode == Keys.Down)
            {
                if (!Enabled || (!UseClickOnKeyboardOpen && _items.Count == 0)) return;
                OpenDropdown();
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    /// <summary>Segmented control for switching sub-sections without scrolling.</summary>
    internal sealed class MSegmented : Control, IThemeAware
    {
        private readonly List<string> _items = new List<string>();
        private int _selected;
        private int _hover = -1;
        private bool _hideFocusRing;
        private float _pillPos;
        private MotionHandle _pillAnim;

        public event EventHandler SelectedIndexChanged;

        public IList<string> Items { get { return _items; } }

        public int SelectedIndex
        {
            get { return _selected; }
            set
            {
                int index = value;
                if (index < 0) index = 0;
                if (_items.Count > 0 && index >= _items.Count) index = _items.Count - 1;
                if (index == _selected) return;
                _selected = index;
                AnimatePill(index);
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private void AnimatePill(float target)
        {
            if (_pillAnim != null) _pillAnim.Cancel();
            if (!IsHandleCreated)
            {
                _pillPos = target;
                Invalidate();
                return;
            }
            _pillAnim = Motion.Animate(_pillPos, target, 180, MotionEase.Standard,
                delegate(float v) { _pillPos = v; Invalidate(); }, null);
        }

        public MSegmented()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            Height = Theme.S(34);
            Font = Theme.Body;
            Cursor = Cursors.Hand;
            TabStop = true;
            BackColor = Color.Transparent;
        }

        public void ApplyPalette() { BackColor = Color.Transparent; Invalidate(); }

        private Rectangle ItemBounds(int index)
        {
            if (_items.Count == 0) return Rectangle.Empty;
            int w = (Width - 2) / _items.Count;
            return new Rectangle(1 + index * w, 1, w, Height - 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);

            // Control.Enabled only gates input; owner-drawn controls must also
            // change what they paint, otherwise a disabled segment still looks
            // live and the user cannot tell why clicks do nothing.
            bool enabled = Enabled;
            RectangleF outer = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            // Nested corners must share one centre, not one radius. The moving
            // pill and hover wash sit 1.5 logical px inside this outer stroke,
            // so their radius is outer radius minus that inset. Using a larger
            // inner radius (the old 9px pill inside a 6px track) opened wedges
            // at all four corners and made the selected tab look detached.
            float outerRadius = Theme.SF(Theme.RadiusControl);
            float innerInset = Theme.SF(1.5f);
            float innerRadius = Math.Max(Theme.SF(2f), outerRadius - innerInset);
            Theme.FillRound(g, outer, outerRadius, Theme.Layer);
            Theme.StrokeRound(g, outer, outerRadius, Theme.Stroke, 1f);

            int count = _items.Count;
            if (enabled && count > 0)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i == _hover && i != _selected)
                    {
                        Rectangle hb = ItemBounds(i);
                        Theme.FillRound(g, new RectangleF(hb.X + Theme.SF(1f), hb.Y + Theme.SF(1f),
                            hb.Width - Theme.SF(2f), hb.Height - Theme.SF(2f)),
                            innerRadius, Theme.SurfaceHover);
                    }
                }
                int itemW = (Width - 2) / count;
                float p = _pillPos;
                if (p < 0f) p = 0f;
                if (p > count - 1) p = count - 1;
                RectangleF moving = new RectangleF(
                    1f + p * itemW + Theme.SF(1f),
                    1f + Theme.SF(1f),
                    itemW - Theme.SF(2f),
                    Height - 2f - Theme.SF(2f));
                // On dark the selected pill must rise above the recessed track;
                // on light the pure-white pill already does. One role cannot do
                // both, so choose the raised surface calibrated for each theme.
                Theme.FillRound(g, moving, innerRadius, Theme.IsDark ? Theme.SurfaceAlt : Theme.Surface);
                Theme.StrokeRound(g, moving, innerRadius, Theme.IsDark ? Theme.StrokeStrong : Theme.Stroke, 1f);
            }

            for (int i = 0; i < _items.Count; i++)
            {
                Rectangle bounds = ItemBounds(i);
                bool selected = i == _selected;
                TextRenderer.DrawText(g, _items[i], enabled && selected ? Theme.BodyStrong : Theme.Body, bounds,
                    !enabled ? Theme.TextDisabled
                        : selected ? Theme.TextPrimary : Theme.TextSecondary,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            }

            if (Focused && !_hideFocusRing)
                Theme.StrokeRound(g, outer, outerRadius, Theme.Alpha(Theme.TextPrimary, 80), 1f);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!Enabled)
            {
                if (_hover != -1) { _hover = -1; Invalidate(); }
                return;
            }
            int index = -1;
            for (int i = 0; i < _items.Count; i++)
                if (ItemBounds(i).Contains(e.Location)) { index = i; break; }
            if (index != _hover) { _hover = index; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled) return;
            _hideFocusRing = true; // 鼠标点选不画外圈焦点框，避免抢内容视线
            Focus();
            for (int i = 0; i < _items.Count; i++)
                if (ItemBounds(i).Contains(e.Location)) { SelectedIndex = i; break; }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down
                || key == Keys.Home || key == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            Keys key = e.KeyCode;
            bool navKey = key == Keys.Left || key == Keys.Right || key == Keys.Up
                || key == Keys.Down || key == Keys.Home || key == Keys.End;
            if (navKey && Enabled && _items.Count > 0)
            {
                int target = _selected;
                if (key == Keys.Left || key == Keys.Up) target--;
                else if (key == Keys.Right || key == Keys.Down) target++;
                else if (key == Keys.Home) target = 0;
                else if (key == Keys.End) target = _items.Count - 1;
                target = Math.Max(0, Math.Min(_items.Count - 1, target));

                if (target != _selected)
                {
                    _hideFocusRing = false;
                    SelectedIndex = target;
                }
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _hideFocusRing = false; Invalidate(); base.OnLostFocus(e); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            _hover = -1;
            Cursor = Enabled ? Cursors.Hand : Cursors.Default;
            Invalidate();
            base.OnEnabledChanged(e);
        }
    }

    /// <summary>Captures a single key press for the mapping recorder.</summary>
    internal sealed class MKeyCapture : Control, IThemeAware
    {
        private Keys _key = Keys.None;
        private bool _hover;
        private bool _capsBefore;
        private bool _allowMouse;
        private bool _mouseArmed;
        private MouseHook _mouseHook;

        public event EventHandler KeyChanged;

        /// <summary>
        /// Lets the box also record the five mouse triggers. Off by default: the
        /// trigger field of a shortcut only takes a keyboard key plus the modifier
        /// chips, while the "发送按键" combination accepts a mouse button too.
        /// </summary>
        public bool AllowMouse
        {
            get { return _allowMouse; }
            set
            {
                _allowMouse = value;
                if (value && Focused) ArmMouse();
                else StopMouseHook();
                Invalidate();
            }
        }

        public Keys KeyCode
        {
            get { return _key; }
            set
            {
                _key = value;
                Invalidate();
                EventHandler h = KeyChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public MKeyCapture()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            Height = Theme.S(36);
            Font = Theme.BodyStrong;
            Cursor = Cursors.Hand;
            BackColor = Color.Transparent;
            TabStop = true;
        }

        public void ApplyPalette() { BackColor = Color.Transparent; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);

            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            bool active = Enabled;
            Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl),
                !active ? Theme.SurfaceAlt : (_hover || Focused ? Theme.Layer : Theme.Surface));
            Color stroke = !active ? Theme.Stroke : (Focused ? Theme.Accent : (_hover ? Theme.StrokeStrong : Theme.Stroke));
            Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusControl), stroke, 1f);

            string text;
            if (_key != Keys.None) text = KeyText.FormatKey(_key);
            else if (_allowMouse && Focused) text = "等待按键或鼠标…";
            else text = _allowMouse ? "按一个键或鼠标" : "点击后按一个键";
            if (!active) Cursor = Cursors.Default;
            TextRenderer.DrawText(g, text, _key == Keys.None ? Theme.Body : Theme.BodyStrong,
                ClientRectangle, !active || _key == Keys.None ? Theme.TextTertiary : Theme.TextPrimary,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        protected override void OnEnter(EventArgs e)
        {
            _capsBefore = Control.IsKeyLocked(Keys.CapsLock);
            base.OnEnter(e);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!Enabled) { base.OnKeyDown(e); return; }
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (KeyText.IsModifier(e.KeyCode) || e.KeyCode == Keys.CapsLock) return;
            CaptureKey(e.KeyCode & Keys.KeyCode);
        }

        /// <summary>
        /// The message parameters still carry the E0 bit that WinForms drops
        /// from KeyEventArgs: without it the numpad Enter would be recorded as
        /// the main Enter.
        /// </summary>
        protected override bool ProcessKeyMessage(ref Message m)
        {
            const int WM_KEYDOWN = 0x0100;
            if (!Enabled) return base.ProcessKeyMessage(ref m);
            if (m.Msg == WM_KEYDOWN && (int)m.WParam == 0x0D
                && (m.LParam.ToInt64() & (1L << 24)) != 0)
            {
                CaptureKey(Keys.LineFeed);
                return true;
            }
            return base.ProcessKeyMessage(ref m);
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.CapsLock)
            {
                bool now = Control.IsKeyLocked(Keys.CapsLock);
                if (now != _capsBefore) Native.ToggleCapsLock();
            }
            e.Handled = true;
            e.SuppressKeyPress = true;
            base.OnKeyUp(e);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys key = keyData & Keys.KeyCode;
            // Tab, Escape and the four arrows are dialog navigation keys by
            // default; in the capture box they are the keys the user wants to
            // bind, so they must arrive as input instead of moving focus out.
            if (key == Keys.Tab || key == Keys.Escape || IsNavigationKey(key)) return true;
            return base.IsInputKey(keyData);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            // The dialog still cancels on Escape and navigates with the arrows
            // before the key ever reaches OnKeyDown, so take those keys here.
            if (!Enabled) return base.ProcessCmdKey(ref msg, keyData);
            Keys key = keyData & Keys.KeyCode;
            if (key == Keys.Escape || IsNavigationKey(key))
            {
                CaptureKey(key);
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        /// <summary>
        /// A keyboard key ends the mouse recording too: leaving the hook armed
        /// would turn the next click on "保存" into a mouse trigger.
        /// </summary>
        private void CaptureKey(Keys key)
        {
            _mouseArmed = false;
            KeyCode = key;
        }

        private static bool IsNavigationKey(Keys key)
        {
            return key == Keys.Up || key == Keys.Down || key == Keys.Left || key == Keys.Right;
        }

        /// <summary>
        /// Self-test hook: replays a navigation key through the same path as the
        /// message loop, so the Esc/arrow capture can be tested without a window.
        /// </summary>
        internal bool ProcessNavigationForTest(Keys key)
        {
            Message msg = new Message();
            return ProcessCmdKey(ref msg, key);
        }

        /// <summary>Self-test hook: exposes the input-key decision for dialogs.</summary>
        internal bool IsInputKeyForTest(Keys key)
        {
            return IsInputKey(key);
        }

        /// <summary>
        /// True when a capture box (or a combo field containing one) anywhere under
        /// <paramref name="root"/> has focus, so a dialog can leave Escape/arrows to it.
        /// </summary>
        internal static bool AnyFocused(Control root)
        {
            if (root == null) return false;
            foreach (Control child in root.Controls)
            {
                if ((child is MKeyCapture || child is MKeyComboField) && child.ContainsFocus) return true;
                if (AnyFocused(child)) return true;
            }
            return false;
        }

        protected override void OnKeyPress(KeyPressEventArgs e) { e.Handled = true; base.OnKeyPress(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (!Enabled) return;
            Focus();
            // A second click on an already-focused box starts a fresh recording:
            // the previous capture disarmed the hook so normal clicks could reach
            // the dialog buttons again.
            if (_allowMouse && Focused) ArmMouse();
            base.OnMouseDown(e);
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e)
        {
            if (_allowMouse) ArmMouse();
            Invalidate();
            base.OnGotFocus(e);
        }
        protected override void OnLostFocus(EventArgs e)
        {
            StopMouseHook();
            Invalidate();
            base.OnLostFocus(e);
        }

        private void ArmMouse()
        {
            if (!_allowMouse || !Enabled) return;
            _mouseArmed = true;
            if (_mouseHook == null)
            {
                _mouseHook = new MouseHook();
                _mouseHook.MouseEvent += OnMouseHook;
            }
            if (!_mouseHook.IsInstalled) _mouseHook.Install();
        }

        private void StopMouseHook()
        {
            _mouseArmed = false;
            if (_mouseHook != null) _mouseHook.Uninstall();
        }

        /// <summary>
        /// Records the first mouse button or wheel notch while armed, then
        /// disarms: the dialog must stay clickable after the key was recorded.
        /// </summary>
        private bool OnMouseHook(MouseButtonEventArgs e)
        {
            if (!_allowMouse || !_mouseArmed || IsDisposed || !Focused) return false;
            return CaptureMouse(e);
        }

        private bool CaptureMouse(MouseButtonEventArgs e)
        {
            if (!_allowMouse || !Enabled) return false;
            if (e.IsInjected || (!e.IsDown && !e.IsWheel)) return false;
            _mouseArmed = false;
            KeyCode = e.Key & Keys.KeyCode;
            return true;
        }

        /// <summary>Self-test hook: replays a mouse event through the capturer.</summary>
        internal bool CaptureMouseForTest(MouseButtonEventArgs e)
        {
            _mouseArmed = true;
            return CaptureMouse(e);
        }

        /// <summary>Self-test hook: is the mouse recording armed right now?</summary>
        internal bool MouseArmedForTest
        {
            get { return _mouseArmed; }
        }

        /// <summary>Self-test hook: replays a keyboard capture.</summary>
        internal void CaptureKeyForTest(Keys key)
        {
            CaptureKey(key);
        }
    }

    /// <summary>Rounded surface used for grouped settings.</summary>
    internal sealed class MCard : Panel
    {
        private readonly List<int> _separators = new List<int>();
        private int _radius = -1;

        public MCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        /// <summary>
        /// Records a horizontal divider drawn during the card's own paint pass.
        /// Keeping it out of the child collection means no transparent label can
        /// ever paint over it.
        /// </summary>
        public void AddSeparator(int y)
        {
            _separators.Add(y);
        }

        /// <summary>
        /// Replaces every divider after a reflow. Separators are still painted by the
        /// card itself; this only updates the positions recorded for its paint pass.
        /// </summary>
        public void ReplaceSeparators(IEnumerable<int> positions)
        {
            _separators.Clear();
            if (positions != null) _separators.AddRange(positions);
            Invalidate();
        }

        /// <summary>
        /// Corner radius override. -1 keeps the theme radius; 0 makes the card a
        /// plain rectangle, which is what a full-bleed child such as the shortcut
        /// list needs (a rounded card behind a square list shows a mismatched
        /// corner ring).
        /// </summary>
        public int Radius
        {
            get { return _radius; }
            set
            {
                if (_radius == value) return;
                _radius = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            using (SolidBrush b = new SolidBrush(Theme.Background))
                g.FillRectangle(b, ClientRectangle);
            RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            float radius = Theme.SF(_radius < 0 ? Theme.RadiusCard : _radius);
            Theme.FillRound(g, r, radius, Theme.Surface);
            Theme.StrokeRound(g, r, radius, Theme.Stroke, 1f);

            if (_separators.Count > 0)
            {
                using (SolidBrush line = new SolidBrush(Theme.Stroke))
                {
                    for (int i = 0; i < _separators.Count; i++)
                    {
                        int y = _separators[i];
                        if (y <= 0 || y >= Height - 1) continue;
                        g.FillRectangle(line, Theme.S(18), y,
                            Math.Max(0, Width - Theme.S(36)), 1);
                    }
                }
            }
            base.OnPaint(e);
        }
    }

    /// <summary>Small rounded chip showing the accent owned by the current theme.</summary>
    internal sealed class MColorSwatch : Control, IThemeAware
    {
        public MColorSwatch()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(Theme.S(22), Theme.S(22));
            TabStop = false;
        }

        public void ApplyPalette() { Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Prepare(e.Graphics);
            RectangleF r = new RectangleF(0.5f, 0.5f, Math.Max(1f, Width - 1f), Math.Max(1f, Height - 1f));
            float radius = Theme.SF(7f);
            Theme.FillRound(e.Graphics, r, radius, Theme.Accent);
            Theme.StrokeRound(e.Graphics, r, radius, Theme.Alpha(Theme.AccentBorder, 150), 1f);
        }
    }

    internal enum MInfoSeverity
    {
        Info,
        Success,
        Warning,
        Error
    }

    /// <summary>Inline status bar shown at the bottom of the content area.</summary>
    internal sealed class MInfoBar : Control
    {
        private string _message = "";
        private MInfoSeverity _severity = MInfoSeverity.Info;
        private float _showT;
        private MotionHandle _showAnim;

        public string Message
        {
            get { return _message; }
            set { _message = value ?? ""; Invalidate(); }
        }

        public MInfoSeverity Severity
        {
            get { return _severity; }
            set { _severity = value; Invalidate(); }
        }

        public MInfoBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Caption;
            Height = Theme.S(34);
            Visible = false;
        }

        /// <summary>Fades and slides the bar in; called each time a status is reported.</summary>
        public void ShowToast(string message, MInfoSeverity severity)
        {
            Message = message;
            Severity = severity;
            if (_showAnim != null) _showAnim.Cancel();
            if (!Visible)
            {
                _showT = 0f;
                Visible = true;
            }
            _showAnim = Motion.Animate(_showT, 1f, 200, MotionEase.Decelerate,
                delegate(float v) { _showT = v; Invalidate(); },
                delegate { _showT = 1f; Invalidate(); });
        }

        /// <summary>Fades the bar out and hides it once invisible.</summary>
        public void Dismiss()
        {
            if (!Visible) return;
            if (_showAnim != null) _showAnim.Cancel();
            _showAnim = Motion.Animate(_showT, 0f, 150, MotionEase.Accelerate,
                delegate(float v) { _showT = v; Invalidate(); },
                delegate
                {
                    if (_showT <= 0.01f)
                    {
                        _showT = 0f;
                        Visible = false;
                    }
                    Invalidate();
                });
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                if (_showAnim != null) { _showAnim.Cancel(); _showAnim = null; }
                _showT = 0f;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (string.IsNullOrEmpty(_message) || _showT <= 0.001f) return;
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            float t = _showT < 0f ? 0f : (_showT > 1f ? 1f : _showT);
            float dy = Theme.SF(8f) * (1f - t);
            Color fore = _severity == MInfoSeverity.Error ? Theme.Danger
                : _severity == MInfoSeverity.Warning ? Theme.Warning
                : _severity == MInfoSeverity.Success ? Theme.Success : Theme.TextSecondary;
            Color fill = _severity == MInfoSeverity.Error ? Theme.DangerSoft
                : _severity == MInfoSeverity.Warning ? Theme.WarningSoft
                : _severity == MInfoSeverity.Success ? Theme.SuccessSoft
                : Theme.SurfaceAlt;

            fore = Theme.Alpha(fore, (int)(255f * t));
            fill = Theme.Alpha(fill, (int)(fill.A * t));
            // The control reserves S(40) tall while the resting bar stays S(32); the
            // extra space leaves room for the 8px slide-up without clipping it.
            float barHeight = Theme.SF(32f) - Theme.SF(1f);
            float barTop = 0.5f + dy;
            RectangleF r = new RectangleF(0.5f, barTop, Width - 1f, barHeight);
            Theme.FillRound(g, r, Theme.SF(Theme.RadiusChip), fill);
            Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusChip),
                Theme.Alpha(fore, (int)((Theme.IsDark ? 92 : 64) * t)), 1f);

            using (SolidBrush dot = new SolidBrush(fore))
                g.FillEllipse(dot, Theme.SF(12f), barTop + (barHeight - Theme.SF(6f)) / 2f, Theme.SF(6f), Theme.SF(6f));

            TextRenderer.DrawText(g, _message, Font,
                new Rectangle(Theme.S(26), (int)Math.Round(barTop), Width - Theme.S(34), (int)Math.Round(barHeight)), fore,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left |
                TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    /// <summary>Themed menu painting so context menus match the app.</summary>
    internal sealed class MMenuColorTable : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
        public override Color MenuItemSelected { get { return Theme.SurfaceHover; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.SurfaceHover; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.SurfaceHover; } }
        public override Color MenuItemBorder { get { return Theme.SurfaceHover; } }
        public override Color MenuBorder { get { return Theme.Stroke; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
        public override Color SeparatorDark { get { return Theme.Stroke; } }
        public override Color SeparatorLight { get { return Theme.Stroke; } }
    }

    internal sealed class MMenuRenderer : ToolStripProfessionalRenderer
    {
        public MMenuRenderer() : base(new MMenuColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Theme.TextPrimary : Theme.TextDisabled;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Surface))
                e.Graphics.FillRectangle(b, e.AffectedBounds);
        }
    }

    /// <summary>
    /// Six up-front theme previews for the appearance page. Each tile paints its
    /// own palette (independent of the active theme), so switching is a visual
    /// choice rather than a dark/light binary. Mouse, arrow keys, Home/End work.
    /// </summary>
    internal sealed class MThemePicker : Control, IThemeAware
    {
        public const int LogicalHeight = 106;
        private string _selectedId = ThemeIds.Porcelain;
        private int _hover = -1;

        public event EventHandler ThemeSelected;

        public string SelectedId
        {
            get { return _selectedId; }
            set
            {
                string canonical = Theme.NormalizeId(value, false);
                if (_selectedId == canonical) return;
                _selectedId = canonical;
                Invalidate();
            }
        }

        public MThemePicker()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Theme.S(LogicalHeight);
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleName = "主题";
            AccessibleDescription = "六套配色主题，使用左右方向键选择";
        }

        public void ApplyPalette() { Invalidate(); }

        private RectangleF TileBounds(int index)
        {
            int n = Theme.Choices.Count;
            float gap = Theme.SF(8f);
            float w = (Width - gap * (n - 1)) / n;
            return new RectangleF(index * (w + gap), 0f, w, Height);
        }

        private int HitTest(Point p)
        {
            for (int i = 0; i < Theme.Choices.Count; i++)
                if (TileBounds(i).Contains(p)) return i;
            return -1;
        }

        private void Choose(int index)
        {
            if (index < 0 || index >= Theme.Choices.Count) return;
            string id = Theme.Choices[index].Id;
            if (id == _selectedId) return;
            _selectedId = id;
            Invalidate();
            EventHandler h = ThemeSelected;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            float radius = Theme.SF(12f);
            float pad = Theme.SF(11f);
            float bandH = Theme.SF(34f);
            for (int i = 0; i < Theme.Choices.Count; i++)
            {
                ThemeChoice o = Theme.Choices[i];
                RectangleF tile = TileBounds(i);
                bool selected = o.Id == _selectedId;
                bool hovered = Enabled && i == _hover && !selected;
                RectangleF tileRect = new RectangleF(tile.X + 0.5f, tile.Y + 0.5f, tile.Width - 1f, tile.Height - 1f);
                Color face = hovered ? Theme.Blend(o.Card, o.Ink, o.IsDark ? 0.045f : 0.028f) : o.Card;
                Theme.FillRound(g, tileRect, radius, face);
                Color edge = selected ? o.Accent : Theme.Blend(o.StrokeColor, o.Card, 0.20f);
                Theme.StrokeRound(g, tileRect, radius, edge, selected ? Theme.SF(1.8f) : Theme.SF(1f));

                // A miniature slice of the theme: tinted rail, lifted card, accent focus.
                RectangleF band = new RectangleF(tile.X + pad, tile.Y + pad, tile.Width - pad * 2f, bandH);
                float bandRadius = Theme.SF(7f);
                Theme.FillRound(g, band, bandRadius, o.Canvas);
                using (GraphicsPath clip = Theme.Rounded(band, bandRadius))
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(clip, CombineMode.Intersect);
                        float railW = band.Width * 0.27f;
                        using (SolidBrush rb = new SolidBrush(o.RailColor)) g.FillRectangle(rb, band.X, band.Y, railW, band.Height);
                        float barW = Math.Max(Theme.SF(8f), railW * 0.42f);
                        Theme.FillRound(g, new RectangleF(band.X + railW * 0.28f, band.Y + Theme.SF(8f), barW, Theme.SF(3f)), Theme.SF(1.5f), o.Accent);
                        Theme.FillRound(g, new RectangleF(band.X + railW * 0.34f, band.Y + Theme.SF(16f), barW * 0.72f, Theme.SF(2f)), Theme.SF(1f), Theme.Alpha(o.Ink, 95));
                        float cardX = band.X + railW + Theme.SF(5f);
                        float cardW = Math.Max(Theme.SF(8f), band.Right - cardX - Theme.SF(6f));
                        RectangleF mini = new RectangleF(cardX, band.Y + Theme.SF(5f), cardW, band.Height - Theme.SF(10f));
                        Theme.FillRound(g, mini, Theme.SF(4f), o.Card);
                        Theme.StrokeRound(g, mini, Theme.SF(4f), o.StrokeColor, Theme.SF(1f));
                        Theme.FillRound(g, new RectangleF(cardX + Theme.SF(5f), mini.Y + Theme.SF(5f), Math.Max(Theme.SF(5f), Math.Min(cardW * 0.42f, Theme.SF(22f))), Theme.SF(2.5f)), Theme.SF(1.2f), Theme.Alpha(o.Ink, 120));
                        Theme.FillRound(g, new RectangleF(cardX + Theme.SF(5f), mini.Y + Theme.SF(10f), Math.Max(Theme.SF(4f), Math.Min(cardW * 0.27f, Theme.SF(14f))), Theme.SF(2f)), Theme.SF(1f), o.StrokeColor);
                    }
                    finally { g.Restore(state); }
                }

                int textX = (int)Math.Round(tile.X + pad);
                int textW = Math.Max(1, (int)Math.Round(tile.Width - pad * 2f));
                int nameY = (int)Math.Round(tile.Y + pad + bandH + Theme.SF(5f));
                int nameH = Theme.LineHeight(Theme.BodyStrong);
                Color nameColor = (hovered || selected) ? o.Ink : Theme.Blend(o.Ink, o.Card, 0.10f);
                TextRenderer.DrawText(g, o.Name, Theme.BodyStrong, new Rectangle(textX, nameY, textW, nameH), nameColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                int codeY = nameY + nameH - Theme.S(1);
                using (Font codeFont = new Font("Segoe UI", 7.5f, FontStyle.Regular, GraphicsUnit.Point))
                    TextRenderer.DrawText(g, o.Code, codeFont, new Rectangle(textX, codeY, textW, Theme.LineHeight(codeFont)),
                        Theme.Blend(o.Ink, o.Card, selected ? 0.22f : 0.30f), TextFormatFlags.Left |
                        TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis |
                        TextFormatFlags.NoPrefix);

                if (selected)
                {
                    float cx = band.Right - Theme.SF(11f);
                    float cy = band.Y + Theme.SF(11f);
                    float cr = Theme.SF(6.5f);
                    using (SolidBrush cb = new SolidBrush(o.Accent)) g.FillEllipse(cb, cx - cr, cy - cr, cr * 2f, cr * 2f);
                    using (Pen cp = new Pen(o.OnAccentColor, Theme.SF(1.6f)))
                    {
                        cp.StartCap = LineCap.Round; cp.EndCap = LineCap.Round; cp.LineJoin = LineJoin.Round;
                        g.DrawLines(cp, new PointF[] {
                            new PointF(cx - Theme.SF(2.9f), cy + Theme.SF(0.1f)),
                            new PointF(cx - Theme.SF(0.7f), cy + Theme.SF(2.4f)),
                            new PointF(cx + Theme.SF(3.0f), cy - Theme.SF(2.3f)) });
                    }
                }
            }
            if (Focused)
            {
                for (int i = 0; i < Theme.Choices.Count; i++)
                {
                    if (Theme.Choices[i].Id != _selectedId) continue;
                    RectangleF t = TileBounds(i);
                    Theme.StrokeRound(g, new RectangleF(t.X + Theme.SF(3.5f), t.Y + Theme.SF(3.5f), t.Width - Theme.SF(7f), t.Height - Theme.SF(7f)),
                        radius - Theme.SF(2f), Theme.Alpha(Theme.TextPrimary, 95), Theme.SF(1f));
                }
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int h = Enabled ? HitTest(e.Location) : -1;
            if (h != _hover) { _hover = h; Invalidate(); }
        }

        protected override void OnMouseLeave(EventArgs e) { _hover = -1; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!Enabled || e.Button != MouseButtons.Left) return;
            Focus();
            Choose(HitTest(e.Location));
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            return k == Keys.Left || k == Keys.Right;
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (Enabled)
            {
                int index = 0;
                for (int i = 0; i < Theme.Choices.Count; i++) if (Theme.Choices[i].Id == _selectedId) index = i;
                int target = index;
                if (e.KeyCode == Keys.Left) target--;
                else if (e.KeyCode == Keys.Right) target++;
                else if (e.KeyCode == Keys.Home) target = 0;
                else if (e.KeyCode == Keys.End) target = Theme.Choices.Count - 1;
                if (target < 0) target = Theme.Choices.Count - 1;
                if (target >= Theme.Choices.Count) target = 0;
                if (target != index)
                {
                    Focus();
                    Choose(target);
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            }
            base.OnKeyDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnEnabledChanged(EventArgs e) { _hover = -1; Invalidate(); base.OnEnabledChanged(e); }
    }

    /// <summary>
    /// Update pill shown next to the version number when a newer release exists.
    /// Its look matches the success notification bar (soft success fill, success
    /// text and border, leading status dot). The whole pill is the update entry
    /// point; its label is shortened when the sidebar leaves too little room,
    /// but "点击更新" is always kept.
    /// </summary>
    internal sealed class MUpdateBadge : Control
    {
        private const int PadLeft = 8;
        private const int DotSize = 5;
        private const int DotGap = 5;
        private const int PadRight = 8;
        private const int TextLeft = PadLeft + DotSize + DotGap;
        private string _versionText = "";
        private bool _busy;
        private int _percent;
        private bool _hover;
        private bool _pressed;
        private int _maxWidth = int.MaxValue;

        public MUpdateBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Caption;
            Height = Theme.S(24);
            TabStop = false;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.PushButton;
        }

        /// <summary>Width that fits the current text plus symmetric padding.</summary>
        public int PreferredBadgeWidth
        {
            get { return MeasurePill(Text ?? ""); }
        }

        /// <summary>Candidate labels, most informative first. The last one always contains "点击更新".</summary>
        internal static string[] CandidateLabels(string versionText, bool busy, int percent)
        {
            if (busy)
            {
                string pct = percent > 0 && percent < 100 ? " " + percent.ToString() + "%" : "";
                return new string[] { "正在下载" + pct + "…", "下载" + pct + "…" };
            }
            if (string.IsNullOrEmpty(versionText)) return new string[] { "" };
            return new string[]
            {
                "新版 v" + versionText + " · 点击更新",
                "v" + versionText + " · 点击更新",
                "点击更新"
            };
        }

        /// <summary>Picks the first candidate whose measured width fits; falls back to the most compact one.</summary>
        internal static string ChooseLabel(string versionText, bool busy, int percent, int maxWidth, Func<string, int> measure)
        {
            string[] candidates = CandidateLabels(versionText, busy, percent);
            for (int i = 0; i < candidates.Length - 1; i++)
                if (measure(candidates[i]) <= maxWidth) return candidates[i];
            return candidates[candidates.Length - 1];
        }

        private int MeasurePill(string text)
        {
            Size size = TextRenderer.MeasureText(text ?? "", Font, new Size(int.MaxValue, int.MaxValue),
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            return size.Width + Theme.S(TextLeft + PadRight);
        }

        /// <summary>Updates what the pill represents (available release vs. download progress).</summary>
        public void SetState(string versionText, bool busy, int percent)
        {
            _versionText = versionText ?? "";
            _busy = busy;
            _percent = percent;
            RefreshLabel();
        }

        /// <summary>Maximum pill width the sidebar can give it; re-picks the label for that room.</summary>
        public void FitToWidth(int maxWidth)
        {
            _maxWidth = Math.Max(0, maxWidth);
            RefreshLabel();
        }

        private void RefreshLabel()
        {
            string label = ChooseLabel(_versionText, _busy, _percent, _maxWidth, MeasurePill);
            if (Text != label) Text = label;
            Cursor = _busy ? Cursors.Default : Cursors.Hand;
            if (_busy)
                AccessibleName = _percent > 0 && _percent < 100
                    ? "正在下载更新 " + _percent.ToString() + "%"
                    : "正在下载更新";
            else if (!string.IsNullOrEmpty(_versionText))
                AccessibleName = "发现新版本 v" + _versionText + "，点击更新";
            else AccessibleName = "";
            Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed) { _pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            // Same recipe as the success notification bar (MInfoBar): tinted soft
            // surface, tinted border, success text and a leading status dot.
            Color fore = Theme.Success;
            Color fill = Theme.SuccessSoft;
            if (_pressed) fill = Theme.Blend(fill, fore, 0.18f);
            else if (_hover) fill = Theme.Blend(fill, fore, 0.10f);
            int borderAlpha = Theme.IsDark ? 92 : 64;
            if (_hover) borderAlpha = Math.Min(255, borderAlpha + 40);
            if (_pressed) borderAlpha = Math.Min(255, borderAlpha + 70);
            RectangleF r = new RectangleF(0.5f, 0.5f, Math.Max(0f, Width - 1f), Math.Max(0f, Height - 1f));
            float radius = Theme.SF(Theme.RadiusControl);
            Theme.FillRound(g, r, radius, fill);
            Theme.StrokeRound(g, r, radius, Theme.Alpha(fore, borderAlpha), 1f);
            using (SolidBrush dot = new SolidBrush(fore))
                g.FillEllipse(dot, Theme.SF(PadLeft), (Height - Theme.SF(DotSize)) / 2f,
                    Theme.SF(DotSize), Theme.SF(DotSize));
            Rectangle textRect = new Rectangle(Theme.S(TextLeft), 0,
                Math.Max(Theme.S(4), Width - Theme.S(TextLeft) - Theme.S(PadRight)), Height);
            TextRenderer.DrawText(g, Text ?? "", Font, textRect, fore,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>A double-buffered panel for custom painted shells such as the sidebar.</summary>
    internal sealed class BufferedPanel : Panel
    {
        public BufferedPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.ResizeRedraw, true);
        }
    }
}
