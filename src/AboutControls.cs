using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// The version number at the bottom of the sidebar. It is painted with the
    /// same TextRenderer flags and height as MUpdateBadge so the version text and
    /// the update pill sit on exactly the same ink centre line at every DPI.
    /// </summary>
    internal sealed class MFooterVersionLabel : Control
    {
        public MFooterVersionLabel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Caption;
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        public int PreferredTextWidth
        {
            get { return Theme.Measure(Text ?? "", Font).Width; }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            TextRenderer.DrawText(g, Text ?? "", Font, ClientRectangle, Theme.TextTertiary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>
    /// Non-interactive status pill used in the About page's update card.
    /// It follows the same recipe as the success notification bar (MInfoBar).
    /// </summary>
    internal sealed class MUpdateStatusPill : Control
    {
        private MInfoSeverity _severity = MInfoSeverity.Success;

        public MUpdateStatusPill()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.Caption;
            Height = Theme.S(28);
            TabStop = false;
            AccessibleRole = AccessibleRole.StaticText;
        }

        public const int LogicalHeight = 28;

        public int PreferredWidth
        {
            get { return Theme.S(12 + 6 + 8 + 14) + Theme.Measure(Text ?? "", Font).Width; }
        }

        public void SetStatus(string text, MInfoSeverity severity)
        {
            bool changed = Text != (text ?? "");
            if (changed) Text = text ?? "";
            _severity = severity;
            AccessibleName = Text;
            if (changed) Invalidate(); else Invalidate();
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            Color fore, fill;
            if (_severity == MInfoSeverity.Error) { fore = Theme.Danger; fill = Theme.DangerSoft; }
            else if (_severity == MInfoSeverity.Warning) { fore = Theme.Warning; fill = Theme.WarningSoft; }
            else if (_severity == MInfoSeverity.Success) { fore = Theme.Success; fill = Theme.SuccessSoft; }
            else { fore = Theme.Accent; fill = Theme.AccentSoft; }
            RectangleF r = new RectangleF(0.5f, 0.5f, Math.Max(0f, Width - 1f), Math.Max(0f, Height - 1f));
            float radius = Theme.SF(Theme.RadiusControl);
            Theme.FillRound(g, r, radius, fill);
            Theme.StrokeRound(g, r, radius, Theme.Alpha(fore, Theme.IsDark ? 92 : 64), 1f);
            float dot = Theme.SF(6f);
            using (SolidBrush dotBrush = new SolidBrush(fore))
                g.FillEllipse(dotBrush, Theme.SF(12f), (Height - dot) / 2f, dot, dot);
            int textLeft = Theme.S(26);
            Rectangle textRect = new Rectangle(textLeft, 0,
                Math.Max(1, Width - textLeft - Theme.S(14)), Height);
            TextRenderer.DrawText(g, Text ?? "", Font, textRect, fore,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }
    }

    /// <summary>Rounded inset well painted with theme tokens (used by the update notice row).</summary>
    internal sealed class MWellPanel : Panel
    {
        public MWellPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            RectangleF r = new RectangleF(0.5f, 0.5f, Math.Max(0f, Width - 1f), Math.Max(0f, Height - 1f));
            float radius = Theme.SF(Theme.RadiusRow);
            Theme.FillRound(g, r, radius, Theme.Layer);
            Theme.StrokeRound(g, r, radius, Theme.Stroke, 1f);
        }
    }

    /// <summary>
    /// A clickable link row with a brand tile, title, subtitle and external-link
    /// arrow. Mouse and keyboard (Tab / Enter / Space) both activate it.
    /// </summary>
    internal sealed class MLinkRow : Control
    {
        private BrandMark _mark;
        private bool _hover;
        private bool _pressed;
        private string _url = "";

        public MLinkRow()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable |
                ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            TabStop = true;
            AccessibleRole = AccessibleRole.Link;
            Height = Theme.S(60);
        }

        public string Url { get { return _url; } }

        public void Configure(BrandMark mark, string title, string subtitle, string url)
        {
            _mark = mark;
            Text = title;
            _url = url;
            Tag = subtitle;
            AccessibleName = title + "：" + subtitle;
            AccessibleDescription = url;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { _pressed = true; Focus(); Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_pressed) { _pressed = false; Invalidate(); }
            base.OnMouseUp(e);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            Color fill = _pressed ? Theme.SurfacePressed : _hover ? Theme.RowHover : Theme.Row;
            RectangleF r = new RectangleF(0.5f, 0.5f, Math.Max(0f, Width - 1f), Math.Max(0f, Height - 1f));
            float radius = Theme.SF(Theme.RadiusRow);
            Theme.FillRound(g, r, radius, fill);
            if (Focused && ShowFocusCues)
                Theme.StrokeRound(g, new RectangleF(Theme.SF(2f), Theme.SF(2f),
                    Math.Max(0f, Width - Theme.SF(4f)), Math.Max(0f, Height - Theme.SF(4f))),
                    Math.Max(1f, radius - 1f), Theme.Alpha(Theme.TextPrimary, 90), 1f);

            int tile = Theme.S(36);
            RectangleF iconRect = new RectangleF(Theme.S(14), (Height - tile) / 2f, tile, tile);
            BrandIcons.Draw(g, _mark, iconRect);

            int textLeft = Theme.S(64);
            int textWidth = Math.Max(Theme.S(20), Width - textLeft - Theme.S(44));
            int titleH = Theme.LineHeight(Theme.BodyStrong);
            int subH = Theme.LineHeight(Theme.Caption);
            int top = (Height - (titleH + subH)) / 2;
            TextRenderer.DrawText(g, Text ?? "", Theme.BodyStrong,
                new Rectangle(textLeft, top, textWidth, titleH), Theme.TextPrimary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, (Tag as string) ?? "", Theme.Caption,
                new Rectangle(textLeft, top + titleH, textWidth, subH), Theme.TextTertiary,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);

            // External-link arrow: a small diagonal with a corner head.
            float ax = Width - Theme.SF(31f), ay = Height / 2f;
            using (Pen pen = new Pen(Theme.TextTertiary, Theme.SF(1.4f)))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, ax - Theme.SF(4f), ay + Theme.SF(4f), ax + Theme.SF(4f), ay - Theme.SF(4f));
                g.DrawLine(pen, ax - Theme.SF(1f), ay - Theme.SF(4f), ax + Theme.SF(4f), ay - Theme.SF(4f));
                g.DrawLine(pen, ax + Theme.SF(4f), ay - Theme.SF(4f), ax + Theme.SF(4f), ay + Theme.SF(1f));
            }
        }
    }
}
