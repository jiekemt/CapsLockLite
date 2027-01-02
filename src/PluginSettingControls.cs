using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>Host-drawn bounded integer slider used by declarative plugin pages.</summary>
    internal sealed class MSlider : Control, IThemeAware
    {
        private int _minimum, _maximum = 100, _increment = 1, _value;
        private bool _hover, _drag, _focusVisible;
        public event EventHandler ValueChanged;
        public MSlider()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; TabStop = true; Cursor = Cursors.Hand; Height = Theme.S(Theme.CtrlHeight);
        }
        public int Minimum { get { return _minimum; } set { _minimum = value; ApplyBounds(); } }
        public int Maximum { get { return _maximum; } set { _maximum = value; ApplyBounds(); } }
        public int Increment { get { return _increment; } set { _increment = Math.Max(1, value); } }
        public string Unit { get; set; }
        public int Value { get { return _value; } set { SetValue(value, true); } }
        private void ApplyBounds() { if (_maximum < _minimum) _maximum = _minimum; SetValue(_value, true); }
        private int Snap(long v)
        {
            if (v < _minimum) v = _minimum; if (v > _maximum) v = _maximum;
            long steps = (long)Math.Round((v - _minimum) / (double)_increment);
            v = _minimum + steps * (long)_increment; if (v > _maximum) v = _maximum; if (v < _minimum) v = _minimum; return (int)v;
        }
        private void SetValue(long v, bool raise)
        {
            int next = Snap(v); if (next == _value) { Invalidate(); return; }
            _value = next; Invalidate();
            if (raise) { EventHandler h = ValueChanged; if (h != null) h(this, EventArgs.Empty); }
        }
        public void ApplyPalette() { BackColor = Color.Transparent; Invalidate(); }
        private string ValueText() { return _value.ToString(CultureInfo.InvariantCulture) + (Unit ?? ""); }
        private const float KnobRadius = 9f;
        private int ValueTextWidth()
        {
            return Math.Max(Theme.S(42), Theme.Measure(ValueText(), Theme.CaptionStrong).Width + Theme.S(4));
        }
        private RectangleF TrackRect()
        {
            // Keep both ends of the track inset by the full knob radius (plus a
            // small margin) so the knob cannot be clipped by the control edge
            // when the value is at minimum or maximum.
            int textW = ValueTextWidth();
            float knob = Theme.SF(KnobRadius);
            float left = knob + Theme.SF(2f);
            float right = Width - textW - Theme.SF(10f) - knob;
            float y = Height / 2f - Theme.SF(3f);
            return new RectangleF(left, y, Math.Max(Theme.SF(12f), right - left), Theme.SF(6f));
        }
        private float KnobX() { RectangleF t = TrackRect(); double span = (double)((long)_maximum - _minimum); double p = span <= 0 ? 0 : ((long)_value - _minimum) / span; return t.X + (float)(t.Width * p); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Prepare(g); RectangleF t = TrackRect(); float r = t.Height / 2f;
            Theme.FillRound(g, t, r, Enabled ? Theme.Layer : Theme.SurfaceAlt);
            Theme.StrokeRound(g, t, r, Enabled ? Theme.Stroke : Theme.SurfaceAlt, 1f);
            float x = KnobX();
            if (x > t.X) Theme.FillRound(g, new RectangleF(t.X, t.Y, x - t.X, t.Height), r, Enabled ? Theme.Accent : Theme.TextDisabled);
            float kr = Theme.SF(KnobRadius); PointF c = new PointF(x, Height / 2f);
            using (SolidBrush b = new SolidBrush(Enabled ? Theme.Surface : Theme.SurfaceAlt)) g.FillEllipse(b, c.X - kr, c.Y - kr, kr * 2, kr * 2);
            using (Pen p = new Pen(Enabled ? (_drag || _hover ? Theme.AccentHover : Theme.Accent) : Theme.TextDisabled, Theme.SF(2f))) g.DrawEllipse(p, c.X - kr, c.Y - kr, kr * 2, kr * 2);
            using (SolidBrush b = new SolidBrush(Enabled ? Theme.TextPrimary : Theme.TextDisabled)) g.FillEllipse(b, c.X - kr + Theme.SF(4.5f), c.Y - kr + Theme.SF(4.5f), kr * 2 - Theme.SF(9f), kr * 2 - Theme.SF(9f));
            float textLeft = t.Right + kr + Theme.SF(4f);
            Rectangle tr = new Rectangle((int)Math.Round(textLeft), 0, Math.Max(1, Width - (int)Math.Round(textLeft)), Height);
            TextRenderer.DrawText(g, ValueText(), Theme.CaptionStrong, tr, Enabled ? Theme.TextPrimary : Theme.TextDisabled, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
            if (Focused && _focusVisible) Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Theme.SF(Theme.RadiusControl), Theme.Alpha(Theme.Accent, 150), 1.3f);
        }
        private void FromMouse(int x) { RectangleF t = TrackRect(); double p = Math.Max(0, Math.Min(1, (x - t.X) / Math.Max(1f, t.Width))); SetValue((long)Math.Round(_minimum + p * ((long)_maximum - _minimum)), true); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); if (!Enabled || e.Button != MouseButtons.Left) return; Focus(); _drag = true; _focusVisible = true; Capture = true; FromMouse(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (_drag && Enabled) FromMouse(e.X); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (_drag) { _drag = false; Capture = false; Invalidate(); } }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); if (!Enabled) return; SetValue((long)_value + (_increment * (long)(e.Delta > 0 ? 1 : -1)), true); }
        protected override bool IsInputKey(Keys keyData) { Keys k = keyData & Keys.KeyCode; return k == Keys.Left || k == Keys.Right || k == Keys.Up || k == Keys.Down || k == Keys.PageUp || k == Keys.PageDown; }
        protected override void OnKeyDown(KeyEventArgs e) { if (!Enabled) return; long step = _increment; if (e.KeyCode == Keys.Left || e.KeyCode == Keys.Down) SetValue((long)_value - step, true); else if (e.KeyCode == Keys.Right || e.KeyCode == Keys.Up) SetValue((long)_value + step, true); else if (e.KeyCode == Keys.PageDown) SetValue((long)_value - step * 5, true); else if (e.KeyCode == Keys.PageUp) SetValue((long)_value + step * 5, true); else if (e.KeyCode == Keys.Home) SetValue(_minimum, true); else if (e.KeyCode == Keys.End) SetValue(_maximum, true); else { base.OnKeyDown(e); return; } e.Handled = true; e.SuppressKeyPress = true; }
        protected override void OnGotFocus(EventArgs e) { _focusVisible = true; Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { _focusVisible = false; Invalidate(); base.OnLostFocus(e); }
    }

    /// <summary>Host-owned colour field: preset swatches plus a themed custom-colour picker.</summary>
    internal sealed class MColorField : Control, IThemeAware
    {
        private readonly List<Color> _colors = new List<Color>();
        private readonly List<string> _names = new List<string>();
        private Color _value = Color.Green; private bool _hover; public event EventHandler ValueChanged;
        public MColorField()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent; TabStop = true; Cursor = Cursors.Hand; Height = Theme.S(Theme.CtrlHeight);
        }
        public IEnumerable<KeyValuePair<Color,string>> Presets { get { return Build(); } }
        private IEnumerable<KeyValuePair<Color,string>> Build() { for (int i = 0; i < _colors.Count; i++) yield return new KeyValuePair<Color,string>(_colors[i], _names[i]); }
        public void AddPreset(string hex, string name)
        {
            Color c; if (!PluginColor.TryParse(hex, out c)) return; _colors.Add(c); _names.Add(string.IsNullOrEmpty(name) ? hex : name); Invalidate();
        }
        public string HexValue { get { return string.Format("#{0:X2}{1:X2}{2:X2}", _value.R, _value.G, _value.B); } }
        public Color Value { get { return _value; } set { if (_value.ToArgb() == value.ToArgb()) return; _value = value; Invalidate(); EventHandler h = ValueChanged; if (h != null) h(this, EventArgs.Empty); } }
        public void ApplyPalette() { BackColor = Color.Transparent; Invalidate(); }
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics; Theme.Prepare(g); RectangleF r = new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f);
            Theme.FillRound(g, r, Theme.SF(Theme.RadiusControl), _hover || Focused ? Theme.SurfaceHover : Theme.Surface); Theme.StrokeRound(g, r, Theme.SF(Theme.RadiusControl), Focused ? Theme.Accent : Theme.Stroke, Focused ? 1.5f : 1f);
            float d = Theme.SF(16f); float cy = Height / 2f; float start = Theme.SF(9f); float gap = Theme.SF(4f); float stride = d + gap;
            int max = Math.Min(_colors.Count, 10);
            for (int i = 0; i < max; i++)
            {
                RectangleF sw = new RectangleF(start + i * stride, cy - d / 2f, d, d);
                using (SolidBrush b = new SolidBrush(_colors[i])) g.FillEllipse(b, sw);
                bool chosen = _colors[i].ToArgb() == _value.ToArgb(); Color ring = chosen ? Theme.TextPrimary : (Theme.IsDark ? Theme.Alpha(Theme.TextPrimary, 45) : Theme.Alpha(Theme.TextSecondary, 80));
                using (Pen p = new Pen(ring, chosen ? Theme.SF(1.7f) : Theme.SF(0.8f))) g.DrawEllipse(p, sw);
            }
            // Keep a dedicated current-colour swatch so a custom hex is visible too.
            float currentX = start + max * stride; RectangleF currentSwatch = new RectangleF(currentX, cy - d / 2f, d, d);
            using (SolidBrush b = new SolidBrush(_value)) g.FillEllipse(b, currentSwatch);
            using (Pen p = new Pen(Theme.StrokeStrong, Theme.SF(1f))) g.DrawEllipse(p, currentSwatch);
            string hex = HexValue; int tx = (int)(currentX + d + Theme.SF(6f));
            if (tx + Theme.S(46) <= Width) TextRenderer.DrawText(g, hex, Theme.Mono, new Rectangle(tx, 0, Width - tx - Theme.S(5), Height), Theme.TextSecondary, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnClick(EventArgs e) { Focus(); base.OnClick(e); using (ColorPickerPopup dlg = new ColorPickerPopup(_value, _colors, _names)) { if (dlg.ShowDialog(FindForm()) == DialogResult.OK) Value = dlg.SelectedColor; } }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { OnClick(EventArgs.Empty); e.Handled = true; e.SuppressKeyPress = true; } base.OnKeyDown(e); }
    }

    internal static class PluginColor
    {
        public static bool TryParse(string text, out Color c)
        {
            c = Color.Empty; if (string.IsNullOrEmpty(text)) return false; string s = text.Trim(); if (s.StartsWith("#")) s = s.Substring(1);
            if (s.Length != 6) return false; int rgb; if (!int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out rgb)) return false;
            c = Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); return true;
        }
        public static string Hex(Color c) { return string.Format("#{0:X2}{1:X2}{2:X2}", c.R, c.G, c.B); }
    }

    /// <summary>Themed custom-colour dialog used only by MColorField.</summary>
    internal sealed class ColorPickerPopup : Form
    {
        private readonly MTextBox _hex; private readonly MColorFieldPreview _preview;
        private readonly List<Color> _base = new List<Color>();
        public Color SelectedColor { get; private set; }
        public ColorPickerPopup(Color initial, List<Color> presets, List<string> names)
        {
            SelectedColor = initial; AutoScaleMode = AutoScaleMode.None; FormBorderStyle = FormBorderStyle.None; StartPosition = FormStartPosition.CenterParent;
            BackColor = Theme.Surface; ClientSize = new Size(Theme.S(354), Theme.S(218)); DoubleBuffered = true; ShowInTaskbar = false; KeyPreview = true;
            HashSet<int> seen = new HashSet<int>();
            Action<Color> addColor = delegate(Color col) { int argb = Color.FromArgb(255, col.R, col.G, col.B).ToArgb(); if (seen.Add(argb)) _base.Add(Color.FromArgb(argb)); };
            addColor(initial);
            if (presets != null) foreach (Color pc in presets) addColor(pc);
            string[] extra = { "#FF3B30","#FF9500","#FFCC00","#34C759","#32ADE6","#5856D6","#AF52DE","#FF2D55","#8E8E93","#FFFFFF","#000000","#26E6B8" };
            foreach (string h in extra) { Color c; if (PluginColor.TryParse(h, out c)) addColor(c); }

            // Grid geometry is computed entirely in scaled units so the last column
            // always fits inside the client rectangle with symmetric margins.
            int cols = 10, cell = Theme.S(26), gap = Theme.S(6), padX = Theme.S(20);
            int gridWidth = cols * cell + (cols - 1) * gap;
            int popupWidth = padX + gridWidth + padX;

            Label title = Theme.MakeLine("自定义颜色", Theme.TextPrimary == Color.Empty ? Theme.BodyStrong : Theme.BodyStrong, Theme.TextPrimary, Theme.S(20), Theme.S(14), popupWidth - Theme.S(64)); Controls.Add(title);
            MPopupClose close = new MPopupClose(); close.SetBounds(popupWidth - Theme.S(40), Theme.S(10), Theme.S(28), Theme.S(28)); close.Click += delegate { DialogResult = DialogResult.Cancel; Close(); }; Controls.Add(close);
            _preview = new MColorFieldPreview(initial); _preview.SetBounds(Theme.S(20), Theme.S(48), Theme.S(42), Theme.S(42)); Controls.Add(_preview);
            int okW = Theme.S(96), okX = popupWidth - padX - Theme.S(96);
            int hexX = Theme.S(74), hexW = Math.Max(Theme.S(80), okX - hexX - Theme.S(12));
            _hex = new MTextBox(); _hex.SetBounds(hexX, Theme.S(50), hexW, Theme.S(Theme.CtrlHeight)); _hex.Text = PluginColor.Hex(initial); Controls.Add(_hex);
            MButton ok = new MButton(); ok.Kind = MButtonKind.Primary; ok.Text = "应用"; ok.SetBounds(okX, Theme.S(50), okW, Theme.S(Theme.CtrlHeight)); Controls.Add(ok);
            int rows = Math.Max(1, (_base.Count + cols - 1) / cols);
            int y0 = Theme.S(118);
            ClientSize = new Size(popupWidth, y0 + rows * (cell + gap) - gap + Theme.S(20));
            for (int i = 0; i < _base.Count; i++)
            {
                MColorCell cellCtl = new MColorCell(_base[i]); cellCtl.SetBounds(padX + (i % cols) * (cell + gap), y0 + (i / cols) * (cell + gap), cell, cell);
                cellCtl.Click += delegate { _hex.Text = PluginColor.Hex(cellCtl.Color); _preview.Color = cellCtl.Color; }; Controls.Add(cellCtl);
            }
            ok.Click += delegate
            {
                Color c; if (!PluginColor.TryParse(_hex.Text, out c)) { _hex.Focus(); return; }
                SelectedColor = Color.FromArgb(255, c.R, c.G, c.B); DialogResult = DialogResult.OK; Close();
            };
            Shown += delegate
            {
                _hex.Focus(); _hex.Inner.SelectAll();
                // Keep the centered dialog inside the current monitor's work area.
                try
                {
                    Rectangle work = Screen.FromHandle(Handle).WorkingArea;
                    Rectangle b = Bounds;
                    int w = Math.Min(b.Width, work.Width), h = Math.Min(b.Height, work.Height);
                    int x = b.Left, y = b.Top;
                    if (x < work.Left) x = work.Left;
                    if (y < work.Top) y = work.Top;
                    if (x + w > work.Right) x = work.Right - w;
                    if (y + h > work.Bottom) y = work.Bottom - h;
                    if (x < work.Left) x = work.Left;
                    if (y < work.Top) y = work.Top;
                    if (x != b.Left || y != b.Top || w != b.Width || h != b.Height) Bounds = new Rectangle(x, y, w, h);
                }
                catch { }
            };
        }
        protected override void OnPaint(PaintEventArgs e) { base.OnPaint(e); Theme.Prepare(e.Graphics); Theme.StrokeRound(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 1f, Height - 1f), Theme.SF(Theme.RadiusCard), Theme.StrokeStrong, 1f); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape || (e.Control && !e.Alt && e.KeyCode == Keys.W))
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
            base.OnKeyDown(e);
        }
    }
    internal sealed class MColorCell : Control
    {
        public Color Color { get; private set; }
        public MColorCell(Color c) { Color = c; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); Cursor = Cursors.Hand; BackColor = Theme.Surface; }
        protected override void OnPaint(PaintEventArgs e) { Theme.Prepare(e.Graphics); RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2); Theme.FillRound(e.Graphics, r, Theme.SF(6f), Color); Theme.StrokeRound(e.Graphics, r, Theme.SF(6f), Theme.StrokeStrong, 1f); }
    }
    internal sealed class MColorFieldPreview : Control
    {
        private Color _color;
        public Color Color { get { return _color; } set { _color = value; Invalidate(); } }
        public MColorFieldPreview(Color c) { _color = c; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Surface; }
        protected override void OnPaint(PaintEventArgs e) { Theme.Prepare(e.Graphics); RectangleF r = new RectangleF(1, 1, Width - 2, Height - 2); Theme.FillRound(e.Graphics, r, Theme.SF(10f), _color); Theme.StrokeRound(e.Graphics, r, Theme.SF(10f), Theme.StrokeStrong, 1f); }
    }
    internal sealed class MPopupClose : Control
    {
        public MPopupClose() { SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Surface; Cursor = Cursors.Hand; }
        protected override void OnPaint(PaintEventArgs e) { Theme.Prepare(e.Graphics); using (Pen p = new Pen(Theme.TextSecondary, Theme.SF(1.4f))) { p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; float a = Width * .32f; e.Graphics.DrawLine(p, a, a, Width - a, Height - a); e.Graphics.DrawLine(p, Width - a, a, a, Height - a); } }
    }

    /// <summary>Bounded host viewport for IPluginSettingsPreview. Only OnPaint delegates.</summary>
    internal sealed class PluginPreviewViewport : Control, IThemeAware
    {
        private readonly IPluginSettingsPreview _renderer; private readonly object _themeOwner; private PluginThemePalette _palette;
        public PluginPreviewViewport(IPluginSettingsPreview renderer, PluginThemePalette palette) : this(renderer, palette, null) { }
        public PluginPreviewViewport(IPluginSettingsPreview renderer, PluginThemePalette palette, object themeOwner) { _renderer = renderer; _themeOwner = themeOwner; _palette = palette; SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.ResizeRedraw, true); BackColor = Theme.Surface; TabStop = false; }
        public void ApplyPalette()
        {
            BackColor = Theme.Surface;
            _palette = PluginThemePalette.Capture();
            IPluginThemeAware aware = (_themeOwner != null ? _themeOwner : _renderer) as IPluginThemeAware;
            if (aware != null) { try { aware.OnThemeChanged(_palette); } catch (Exception ex) { ConfigStore.Log("插件主题通知失败：" + ex.Message); } }
            Invalidate();
        }
        public void RefreshPreview() { Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) { Theme.Prepare(e.Graphics); e.Graphics.Clear(Theme.Surface); if (_renderer == null) return; GraphicsState s = e.Graphics.Save(); try { e.Graphics.SetClip(ClientRectangle); Rectangle b = new Rectangle(Theme.S(8), Theme.S(8), Math.Max(1, Width - Theme.S(16)), Math.Max(1, Height - Theme.S(16))); e.Graphics.SetClip(b, CombineMode.Intersect); _renderer.PaintPreview(e.Graphics, b, _palette); } catch (Exception ex) { ConfigStore.Log("插件预览绘制失败：" + ex.Message); } finally { e.Graphics.Restore(s); } }
    }
}
