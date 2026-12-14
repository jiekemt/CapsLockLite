using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Crossfades two complete content snapshots while a page switch runs. Both are
    /// composited over the background, the old one fading out while the new one fades
    /// in, so the previous page is never kept at full opacity behind the next page.
    /// The live control tree is not asked to repaint or re-layout during the transition.
    /// </summary>
    internal sealed class PageTransitionOverlay : Control
    {
        private Bitmap _from;
        private Bitmap _to;
        private float _progress;

        public PageTransitionOverlay()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Background;
            TabStop = false;
        }

        public void SetFrames(Bitmap from, Bitmap to)
        {
            if (_from != null) { _from.Dispose(); _from = null; }
            if (_to != null) { _to.Dispose(); _to = null; }
            _from = from;
            _to = to;
            _progress = 0f;
            Invalidate();
        }

        /// <summary>Adds the incoming picture once the page behind the overlay has
        /// been switched and snapshotted. The old picture stays in place for the fade.</summary>
        public void SetTarget(Bitmap to)
        {
            if (_to != null) { _to.Dispose(); _to = null; }
            _to = to;
            _progress = 0f;
            Invalidate();
        }

        public void SetProgress(float progress)
        {
            if (progress < 0f) progress = 0f;
            if (progress > 1f) progress = 1f;
            if (Math.Abs(progress - _progress) < 0.0005f) return;
            _progress = progress;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.Background);
            float progress = _progress;
            if (progress < 0f) progress = 0f;
            if (progress > 1f) progress = 1f;
            DrawLayer(g, _from, 1f - progress);
            DrawLayer(g, _to, progress);
        }

        private static void DrawLayer(Graphics g, Bitmap bitmap, float alpha)
        {
            if (bitmap == null || alpha <= 0.001f) return;
            if (alpha >= 0.999f)
            {
                g.DrawImageUnscaled(bitmap, 0, 0);
                return;
            }
            using (ImageAttributes attributes = new ImageAttributes())
            {
                ColorMatrix matrix = new ColorMatrix();
                matrix.Matrix33 = alpha;
                attributes.SetColorMatrix(matrix);
                g.DrawImage(bitmap,
                    new Rectangle(0, 0, bitmap.Width, bitmap.Height),
                    0, 0, bitmap.Width, bitmap.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_from != null) { _from.Dispose(); _from = null; }
                if (_to != null) { _to.Dispose(); _to = null; }
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// Full-client crossfade used by the theme switch: one opaque base frame plus a
    /// fading snapshot of the previous look. Painting stays inside this single
    /// double-buffered control so the rest of the control tree is never invalidated
    /// per animation frame.
    /// </summary>
    internal sealed class CrossfadeOverlay : Control
    {
        private Bitmap _from;
        private Bitmap _to;
        private float _progress;

        public CrossfadeOverlay()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Background;
            TabStop = false;
        }

        public void SetFrames(Bitmap from, Bitmap to)
        {
            if (_from != null) { _from.Dispose(); _from = null; }
            if (_to != null) { _to.Dispose(); _to = null; }
            _from = from;
            _to = to;
            _progress = 0f;
            Invalidate();
        }

        public void SetProgress(float progress)
        {
            if (progress < 0f) progress = 0f;
            if (progress > 1f) progress = 1f;
            if (Math.Abs(progress - _progress) < 0.0005f) return;
            _progress = progress;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            if (_to != null) g.DrawImageUnscaled(_to, 0, 0);
            if (_from == null) return;
            float alpha = 1f - _progress;
            if (alpha <= 0.001f) return;
            if (alpha >= 0.999f)
            {
                g.DrawImageUnscaled(_from, 0, 0);
                return;
            }
            using (ImageAttributes attributes = new ImageAttributes())
            {
                ColorMatrix matrix = new ColorMatrix();
                matrix.Matrix33 = alpha;
                attributes.SetColorMatrix(matrix);
                g.DrawImage(_from,
                    new Rectangle(0, 0, _from.Width, _from.Height),
                    0, 0, _from.Width, _from.Height, GraphicsUnit.Pixel, attributes);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_from != null) { _from.Dispose(); _from = null; }
                if (_to != null) { _to.Dispose(); _to = null; }
            }
            base.Dispose(disposing);
        }
    }
}
