using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CapsLockLite
{
    internal enum FavoriteVisualState
    {
        None = 0,
        Resting = 1,
        Hint = 2,
        HoverHint = 3,
        Engaged = 4
    }

    /// <summary>
    /// Shared painter for the approved "Amber Star" favourite treatment. The
    /// keyboard and the mouse card pass their real face outline, so the gold layer
    /// follows rounded keycaps and the mouse card's irregular shapes alike.
    /// </summary>
    internal static class FavoriteVisual
    {
        private static Cursor _sparkleCursor;

        // ---- V1 theme-adaptive Amber Star palette ---------------------------
        // Dark resting is low-saturation brushed brass; only the engaged (Alt-held)
        // state is brighter champagne. Light uses luminous honey so the outline and
        // star never read as the old dark ochre, and a peach-apricot wash replaces
        // the yellow-brown tint that turned pale blue caps muddy.

        /// <summary>Resting outline. Kept as Outline for existing small-star callers.</summary>
        public static Color Outline { get { return RestLine; } }

        public static Color RestLine
        {
            get { return Theme.IsDark ? Color.FromArgb(194, 163, 110) : Color.FromArgb(221, 160, 51); }
        }

        /// <summary>Brighter engaged line; Highlight remains the burst colour for compatibility.</summary>
        public static Color Highlight { get { return EngagedLine; } }

        public static Color EngagedLine
        {
            get { return Theme.IsDark ? Color.FromArgb(240, 209, 142) : Color.FromArgb(242, 163, 24); }
        }

        public static Color HintColor
        {
            get { return Theme.IsDark ? Color.FromArgb(215, 183, 122) : Color.FromArgb(217, 152, 39); }
        }

        /// <summary>Resting star body (filled shortcut-row stars also use this colour).</summary>
        public static Color StarFill
        {
            get { return Theme.IsDark ? Color.FromArgb(210, 178, 116) : Color.FromArgb(255, 190, 61); }
        }

        public static Color StarFacet
        {
            get { return Theme.IsDark ? Color.FromArgb(241, 224, 180) : Color.FromArgb(255, 240, 176); }
        }

        public static Color EngagedStar
        {
            get { return Theme.IsDark ? Color.FromArgb(231, 200, 131) : Color.FromArgb(255, 202, 74); }
        }

        public static Color EngagedFacet
        {
            get { return Theme.IsDark ? Color.FromArgb(255, 241, 200) : Color.FromArgb(255, 248, 211); }
        }

        /// <summary>Resting halo, deliberately quieter than the old saturated glow.</summary>
        public static Color Glow
        {
            get { return Theme.IsDark ? Color.FromArgb(214, 163, 92) : Color.FromArgb(255, 181, 46); }
        }

        public static Color EngagedGlow
        {
            get { return Theme.IsDark ? Color.FromArgb(240, 194, 110) : Color.FromArgb(255, 173, 36); }
        }

        public static Color Tint
        {
            get { return Theme.IsDark ? Color.FromArgb(214, 163, 92) : Color.FromArgb(255, 173, 92); }
        }

        public static Color Ink
        {
            get { return Theme.IsDark ? Color.FromArgb(38, 31, 21) : Color.FromArgb(166, 102, 13); }
        }

        private static Color A(Color c, int alpha)
        {
            return Color.FromArgb(Math.Max(0, Math.Min(255, alpha)), c.R, c.G, c.B);
        }

        private static PointF[] StarCentered(float cx, float cy, float outer, float inner, float scale)
        {
            PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                float r = (i % 2 == 0 ? outer : inner) * scale;
                double a = -Math.PI / 2.0 + i * Math.PI / 5.0;
                pts[i] = new PointF(cx + (float)Math.Cos(a) * r, cy + (float)Math.Sin(a) * r);
            }
            return pts;
        }

        private static PointF[] Star(RectangleF face, float outer, float inner, float scale)
        {
            float size = Math.Min(face.Width, face.Height);
            // Inset follows the short side so Tab, Shift, Space and other wide caps
            // keep the star at their own top-right corner instead of drifting inward.
            // Anchor the star on the same corner arc centre as the cap itself.
            // With the studio 8 px key curve the star (outer radius ≈5.9 px when
            // engaged) fits inside the arc with a clear rim, so it never fights
            // the rounded outline. The approved V1 colours and scales are untouched.
            float inset = Math.Max(Math.Max(Theme.SF(8f), size * 0.165f), KeyVisual.CornerRadius(face.Height));
            float cx = face.Right - inset;
            float cy = face.Top + inset;
            return StarCentered(cx, cy, outer, inner, scale);
        }

        /// <summary>
        /// Mouse left/right buttons are irregular clipped polygons. Their anchor lives
        /// on the flat top shoulder beside the wheel: right corner of the left button,
        /// left corner of the right button.
        /// </summary>
        private static void IrregularStarCenter(RectangleF face, float radius, bool nearWheelOnRight,
            out float cx, out float cy)
        {
            float size = Math.Min(face.Width, face.Height);
            float inset = Math.Max(Theme.SF(8f), Math.Min(size * 0.18f, radius * 1.35f));
            cx = nearWheelOnRight ? face.Right - inset : face.Left + inset;
            cy = face.Top + inset;
        }

        private static float StarRadius(RectangleF face)
        {
            float r = Math.Min(face.Width, face.Height) * 0.155f;
            return Math.Max(Theme.SF(5f), Math.Min(Theme.SF(11.5f), r));
        }

        private static float RestingScale
        {
            // Dark resting recedes a little; light stays the same clear size.
            get { return Theme.IsDark ? 0.93f : 1f; }
        }

        private static float EngagedScale
        {
            get { return Theme.IsDark ? 1.10f : 1.08f; }
        }

        private static int TintAlpha(FavoriteVisualState state)
        {
            if (Theme.IsDark)
            {
                if (state == FavoriteVisualState.Resting) return 22;   // ~8.6%
                if (state == FavoriteVisualState.Engaged) return 56;   // ~22%
                return 8;
            }
            if (state == FavoriteVisualState.Resting) return 61;       // ~24%
            if (state == FavoriteVisualState.Engaged) return 77;       // ~30%
            return 16;
        }

        private static void Halo(Graphics g, GraphicsPath path, Color color, int alpha, float width)
        {
            using (Pen pen = new Pen(A(color, alpha), width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPath(pen, path);
            }
        }

        private static void DrawStarOutline(Graphics g, PointF[] pts, Color color, float width)
        {
            using (Pen pen = new Pen(color, width))
            {
                pen.LineJoin = LineJoin.Round;
                g.DrawPolygon(pen, pts);
            }
        }

        private static void DrawBackdropHalos(Graphics g, GraphicsPath path, bool engaged)
        {
            if (engaged)
            {
                if (Theme.IsDark)
                {
                    Halo(g, path, EngagedGlow, 58, Theme.SF(7.2f));
                    Halo(g, path, EngagedLine, 46, Theme.SF(3.6f));
                }
                else
                {
                    Halo(g, path, EngagedGlow, 72, Theme.SF(7.4f));
                    Halo(g, path, EngagedLine, 48, Theme.SF(3.8f));
                }
                return;
            }
            if (Theme.IsDark)
            {
                Halo(g, path, Glow, 22, Theme.SF(4.6f));
                Halo(g, path, Glow, 12, Theme.SF(1.8f));
            }
            else
            {
                Halo(g, path, Glow, 52, Theme.SF(4.6f));
                Halo(g, path, Glow, 30, Theme.SF(2f));
            }
        }

        /// <summary>
        /// Background warmth only: tint, soft halo and (for regular caps) the quiet top
        /// glint. Views call this before painting labels so the wash never veils text.
        /// </summary>
        public static void DrawBackdrop(Graphics g, GraphicsPath facePath, RectangleF face, FavoriteVisualState state)
        {
            if (facePath == null || state == FavoriteVisualState.None || state == FavoriteVisualState.Hint) return;
            bool engaged = state == FavoriteVisualState.Engaged;
            bool hoverHint = state == FavoriteVisualState.HoverHint;
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (SolidBrush tint = new SolidBrush(A(Tint, TintAlpha(state))))
                    g.FillPath(tint, facePath);
                if (hoverHint)
                {
                    Halo(g, facePath, Glow, Theme.IsDark ? 30 : 44, Theme.SF(4f));
                    return;
                }
                DrawBackdropHalos(g, facePath, engaged);
                if (!engaged)
                {
                    Color glintColor = Theme.IsDark ? Color.FromArgb(255, 232, 193) : Color.FromArgb(255, 246, 206);
                    using (Pen glint = new Pen(A(glintColor, Theme.IsDark ? 46 : 156), Theme.SF(1f)))
                    {
                        float x1 = face.Left + Math.Min(face.Width * 0.2f, Theme.SF(14f));
                        float x2 = face.Right - Math.Min(face.Width * 0.22f, Theme.SF(16f));
                        g.DrawLine(glint, x1, face.Top + Theme.SF(2f), x2, face.Top + Theme.SF(2f));
                    }
                }
            }
            finally
            {
                g.SmoothingMode = previous;
            }
        }

        /// <summary>Foreground of the approved look: crisp line, star and engaged ring.</summary>
        public static void DrawForeground(Graphics g, GraphicsPath facePath, RectangleF face, FavoriteVisualState state)
        {
            if (facePath == null || state == FavoriteVisualState.None) return;
            float r = StarRadius(face);
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                if (state == FavoriteVisualState.Hint)
                {
                    PointF[] ghost = Star(face, r, r * 0.43f, 1f);
                    DrawStarOutline(g, ghost, A(HintColor, Theme.IsDark ? 150 : 188), Math.Max(1f, Theme.SF(1.1f)));
                    return;
                }
                bool engaged = state == FavoriteVisualState.Engaged;
                if (state == FavoriteVisualState.HoverHint)
                {
                    using (Pen dash = new Pen(A(HintColor, Theme.IsDark ? 225 : 240), Math.Max(1.25f, Theme.SF(Theme.IsDark ? 1.55f : 1.7f))))
                    {
                        dash.DashStyle = DashStyle.Custom;
                        dash.DashPattern = new float[] { 2.4f, 1.5f };
                        dash.LineJoin = LineJoin.Round;
                        dash.StartCap = LineCap.Round;
                        dash.EndCap = LineCap.Round;
                        g.DrawPath(dash, facePath);
                    }
                    PointF[] empty = Star(face, r, r * 0.43f, 0.94f);
                    DrawStarOutline(g, empty, A(Ink, 230), Math.Max(3.2f, Theme.SF(3f)));
                    DrawStarOutline(g, empty, A(HintColor, 255), Math.Max(1.5f, Theme.SF(1.6f)));
                    return;
                }

                Color lineColor = engaged ? EngagedLine : RestLine;
                float lineLogical = Theme.IsDark ? (engaged ? 1.8f : 1.45f) : (engaged ? 2f : 1.75f);
                using (Pen line = new Pen(lineColor, Math.Max(1.15f, Theme.SF(lineLogical))))
                {
                    line.LineJoin = LineJoin.Round;
                    g.DrawPath(line, facePath);
                }

                float scale = engaged ? EngagedScale : RestingScale;
                PointF[] star = Star(face, r, r * 0.43f, scale);
                float cx = star[0].X;
                float cy = star[0].Y + r * scale;
                if (engaged)
                {
                    using (Pen ring = new Pen(A(EngagedLine, Theme.IsDark ? 112 : 148), Theme.SF(1.2f)))
                        g.DrawEllipse(ring, cx - r * 1.62f, cy - r * 1.62f, r * 3.24f, r * 3.24f);
                }
                using (SolidBrush shade = new SolidBrush(A(Ink, 190)))
                {
                    PointF[] rim = Star(face, r + Theme.SF(1.2f), r * 0.43f + Theme.SF(0.6f), scale);
                    for (int i = 0; i < rim.Length; i++) rim[i] = new PointF(rim[i].X + 0.4f, rim[i].Y + 0.8f);
                    g.FillPolygon(shade, rim);
                }
                using (SolidBrush fill = new SolidBrush(engaged ? EngagedStar : StarFill))
                    g.FillPolygon(fill, star);
                PointF[] facet = Star(face, r * 0.53f, r * 0.22f, scale);
                for (int i = 0; i < facet.Length; i++) facet[i] = new PointF(facet[i].X - Theme.SF(0.8f), facet[i].Y - Theme.SF(0.9f));
                using (SolidBrush shine = new SolidBrush(A(engaged ? EngagedFacet : StarFacet, engaged ? 235 : 220)))
                    g.FillPolygon(shine, facet);
            }
            finally
            {
                g.SmoothingMode = previous;
            }
        }

        /// <summary>Complete regular-cap appearance for standalone callers and rendering tests.</summary>
        public static void Draw(Graphics g, GraphicsPath facePath, RectangleF face, FavoriteVisualState state)
        {
            DrawBackdrop(g, facePath, face, state);
            DrawForeground(g, facePath, face, state);
        }

        /// <summary>
        /// Mouse left/right buttons are irregular clipped polygons. Their wash and
        /// soft layers are clipped INSIDE the real silhouette; the foreground line
        /// follows the rounded contour and the star uses the shoulder anchor.
        /// </summary>
        public static void DrawIrregularBackdrop(Graphics g, GraphicsPath facePath, RectangleF face,
            FavoriteVisualState state, bool nearWheelOnRight)
        {
            if (facePath == null || state == FavoriteVisualState.None || state == FavoriteVisualState.Hint) return;
            float r = StarRadius(face);
            float cx, cy;
            IrregularStarCenter(face, r, nearWheelOnRight, out cx, out cy);
            bool engaged = state == FavoriteVisualState.Engaged;
            bool hoverHint = state == FavoriteVisualState.HoverHint;
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (SolidBrush tint = new SolidBrush(A(Tint, TintAlpha(state))))
                    g.FillPath(tint, facePath);
                GraphicsState interior = g.Save();
                try
                {
                    g.SetClip(facePath, CombineMode.Intersect);
                    if (hoverHint)
                    {
                        Halo(g, facePath, Glow, Theme.IsDark ? 30 : 44, Theme.SF(4f));
                    }
                    else
                    {
                        DrawBackdropHalos(g, facePath, engaged);
                        if (engaged)
                        {
                            using (Pen ring = new Pen(A(EngagedLine, Theme.IsDark ? 112 : 148), Theme.SF(1.2f)))
                                g.DrawEllipse(ring, cx - r * 1.62f, cy - r * 1.62f, r * 3.24f, r * 3.24f);
                        }
                    }
                }
                finally { g.Restore(interior); }
            }
            finally { g.SmoothingMode = previous; }
        }

        public static void DrawIrregularForeground(Graphics g, GraphicsPath facePath, RectangleF face,
            FavoriteVisualState state, bool nearWheelOnRight)
        {
            if (facePath == null || state == FavoriteVisualState.None) return;
            float r = StarRadius(face);
            float cx, cy;
            IrregularStarCenter(face, r, nearWheelOnRight, out cx, out cy);
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                if (state == FavoriteVisualState.Hint)
                {
                    PointF[] ghost = StarCentered(cx, cy, r, r * 0.43f, 1f);
                    DrawStarOutline(g, ghost, A(HintColor, Theme.IsDark ? 150 : 188), Math.Max(1f, Theme.SF(1.1f)));
                    return;
                }
                bool engaged = state == FavoriteVisualState.Engaged;
                if (state == FavoriteVisualState.HoverHint)
                {
                    using (Pen dash = new Pen(A(HintColor, Theme.IsDark ? 225 : 240), Math.Max(1.25f, Theme.SF(Theme.IsDark ? 1.55f : 1.7f))))
                    {
                        dash.DashStyle = DashStyle.Custom;
                        dash.DashPattern = new float[] { 3.2f, 2.1f };
                        dash.LineJoin = LineJoin.Round;
                        dash.StartCap = LineCap.Round;
                        dash.EndCap = LineCap.Round;
                        g.DrawPath(dash, facePath);
                    }
                    PointF[] empty = StarCentered(cx, cy, r, r * 0.43f, 0.94f);
                    DrawStarOutline(g, empty, A(Ink, 230), Math.Max(3.2f, Theme.SF(3f)));
                    DrawStarOutline(g, empty, A(HintColor, 255), Math.Max(1.5f, Theme.SF(1.6f)));
                    return;
                }

                Color lineColor = engaged ? EngagedLine : RestLine;
                float lineLogical = Theme.IsDark ? (engaged ? 1.8f : 1.45f) : (engaged ? 2f : 1.75f);
                using (Pen line = new Pen(lineColor, Math.Max(1.15f, Theme.SF(lineLogical))))
                {
                    line.LineJoin = LineJoin.Round;
                    g.DrawPath(line, facePath);
                }
                float scale = engaged ? EngagedScale : RestingScale;
                PointF[] star = StarCentered(cx, cy, r, r * 0.43f, scale);
                using (SolidBrush shade = new SolidBrush(A(Ink, 190)))
                {
                    PointF[] rim = StarCentered(cx + 0.4f, cy + 0.8f, r + Theme.SF(1.2f), r * 0.43f + Theme.SF(0.6f), scale);
                    g.FillPolygon(shade, rim);
                }
                using (SolidBrush fill = new SolidBrush(engaged ? EngagedStar : StarFill))
                    g.FillPolygon(fill, star);
                PointF[] facet = StarCentered(cx - Theme.SF(0.8f), cy - Theme.SF(0.9f), r * 0.53f, r * 0.22f, scale);
                using (SolidBrush shine = new SolidBrush(A(engaged ? EngagedFacet : StarFacet, engaged ? 235 : 220)))
                    g.FillPolygon(shine, facet);
            }
            finally { g.SmoothingMode = previous; }
        }

        /// <summary>Complete irregular-button appearance for standalone callers and tests.</summary>
        public static void DrawIrregular(Graphics g, GraphicsPath facePath, RectangleF face,
            FavoriteVisualState state, bool nearWheelOnRight)
        {
            DrawIrregularBackdrop(g, facePath, face, state, nearWheelOnRight);
            DrawIrregularForeground(g, facePath, face, state, nearWheelOnRight);
        }

        /// <summary>Sparkle around the irregular button's interior anchor, clipped to its contour.</summary>
        public static void DrawIrregularBurst(Graphics g, GraphicsPath facePath, RectangleF face,
            bool nearWheelOnRight, float progress)
        {
            float r = StarRadius(face);
            float cx, cy;
            IrregularStarCenter(face, r, nearWheelOnRight, out cx, out cy);
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(facePath, CombineMode.Intersect);
                DrawBurstCore(g, new PointF(cx, cy), r, progress);
            }
            finally { g.Restore(state); }
        }

        /// <summary>A small filled five-point star used by shortcut rows.</summary>
        public static void DrawSmallStar(Graphics g, float cx, float cy, float radius, Color fill)
        {
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                PointF[] pts = new PointF[10];
                for (int i = 0; i < 10; i++)
                {
                    float rr = i % 2 == 0 ? radius : radius * 0.43f;
                    double a = -Math.PI / 2.0 + i * Math.PI / 5.0;
                    pts[i] = new PointF(cx + (float)Math.Cos(a) * rr, cy + (float)Math.Sin(a) * rr);
                }
                using (SolidBrush b = new SolidBrush(fill)) g.FillPolygon(b, pts);
            }
            finally { g.SmoothingMode = previous; }
        }

        /// <summary>Short outward rays and an expanding ring around the star; progress is 0..1.</summary>
        public static void DrawBurst(Graphics g, RectangleF face, float progress)
        {
            float r = StarRadius(face);
            PointF[] star = Star(face, r, r * 0.43f, 1f);
            DrawBurstCore(g, new PointF(star[0].X, star[0].Y + r), r, progress);
        }

        private static void DrawBurstCore(Graphics g, PointF center, float r, float progress)
        {
            if (progress < 0f) progress = 0f;
            if (progress > 1f) progress = 1f;
            float cx = center.X;
            float cy = center.Y;
            float fade = 1f - progress;
            float ring = r * (1.35f + progress * 1.15f);
            SmoothingMode previous = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            try
            {
                using (Pen ringPen = new Pen(A(Highlight, (int)(165 * fade)), Math.Max(1f, Theme.SF(1.1f))))
                    g.DrawEllipse(ringPen, cx - ring, cy - ring, ring * 2f, ring * 2f);
                using (Pen ray = new Pen(A(Highlight, (int)(235 * fade)), Math.Max(1.2f, Theme.SF(1.8f))))
                {
                    ray.StartCap = LineCap.Round;
                    ray.EndCap = LineCap.Round;
                    for (int i = 0; i < 8; i++)
                    {
                        double a = -Math.PI / 2.0 + i * Math.PI / 4.0;
                        float inner = r * (i % 2 == 0 ? 1.42f : 1.55f);
                        float outer = r * ((i % 2 == 0 ? 2.05f : 1.82f) + progress * 0.35f);
                        g.DrawLine(ray, cx + (float)Math.Cos(a) * inner, cy + (float)Math.Sin(a) * inner,
                            cx + (float)Math.Cos(a) * outer, cy + (float)Math.Sin(a) * outer);
                    }
                }
            }
            finally { g.SmoothingMode = previous; }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        private static Cursor CreateSparkleCursor()
        {
            int size = 32;
            using (Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    float cx = 16f, cy = 16f;
                    PointF[] outer = new PointF[8];
                    for (int i = 0; i < 8; i++)
                    {
                        float rad = i % 2 == 0 ? 13f : 3.6f;
                        double a = -Math.PI / 2.0 + i * Math.PI / 4.0;
                        outer[i] = new PointF(cx + (float)Math.Cos(a) * rad, cy + (float)Math.Sin(a) * rad);
                    }
                    using (SolidBrush shadow = new SolidBrush(Color.FromArgb(190, 22, 16, 8)))
                    {
                        PointF[] off = new PointF[8];
                        for (int i = 0; i < 8; i++) off[i] = new PointF(outer[i].X + 0.8f, outer[i].Y + 1.2f);
                        g.FillPolygon(shadow, off);
                    }
                    using (SolidBrush fill = new SolidBrush(Color.FromArgb(255, 217, 115)))
                        g.FillPolygon(fill, outer);
                    using (SolidBrush shine = new SolidBrush(Color.FromArgb(230, 255, 248, 208)))
                    {
                        PointF[] small = new PointF[8];
                        for (int i = 0; i < 8; i++)
                        {
                            float rad = i % 2 == 0 ? 6f : 1.8f;
                            double a = -Math.PI / 2.0 + i * Math.PI / 4.0;
                            small[i] = new PointF(cx - 1.2f + (float)Math.Cos(a) * rad, cy - 1.2f + (float)Math.Sin(a) * rad);
                        }
                        g.FillPolygon(shine, small);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try { return new Cursor(h); }
                finally { DestroyIcon(h); }
            }
        }

        public static Cursor SparkleCursor
        {
            get
            {
                if (_sparkleCursor == null)
                {
                    try { _sparkleCursor = CreateSparkleCursor(); }
                    catch { _sparkleCursor = Cursors.Hand; }
                }
                return _sparkleCursor;
            }
        }
    }
}
