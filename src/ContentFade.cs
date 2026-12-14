using System;
using System.Drawing;
using System.Windows.Forms;

namespace CapsLockLite
{
    /// <summary>
    /// Crossfades the painted pixels of one control while its live content changes.
    /// The overlay is a sibling of the host (same parent, same bounds), so the host
    /// itself can still be snapshotted for the incoming frame without the old
    /// cover being baked into it.
    /// </summary>
    internal sealed class ContentFade
    {
        private readonly Control _host;
        private PageTransitionOverlay _overlay;
        private MotionHandle _anim;

        public ContentFade(Control host)
        {
            _host = host;
        }

        public static Bitmap Capture(Control control)
        {
            if (control == null || control.Width <= 0 || control.Height <= 0) return null;
            Bitmap bitmap = null;
            try
            {
                bitmap = new Bitmap(control.Width, control.Height);
                control.DrawToBitmap(bitmap, new Rectangle(0, 0, control.Width, control.Height));
                return bitmap;
            }
            catch
            {
                if (bitmap != null) bitmap.Dispose();
                return null;
            }
        }

        /// <summary>Covers the host with oldBitmap before its live content changes.</summary>
        public bool Begin(Bitmap oldBitmap)
        {
            if (oldBitmap == null || _host == null || _host.Parent == null ||
                _host.IsDisposed || _host.Width <= 0 || _host.Height <= 0)
            {
                if (oldBitmap != null) oldBitmap.Dispose();
                return false;
            }
            Finish();
            PageTransitionOverlay overlay = new PageTransitionOverlay();
            overlay.Bounds = _host.Bounds;
            overlay.SetFrames(oldBitmap, null);
            _overlay = overlay;
            _host.Parent.Controls.Add(overlay);
            overlay.BringToFront();
            return true;
        }

        /// <summary>Starts the fade from the old picture to newBitmap.</summary>
        public void Animate(Bitmap newBitmap, int durationMs)
        {
            PageTransitionOverlay overlay = _overlay;
            if (overlay == null || newBitmap == null || _host == null || _host.IsDisposed)
            {
                if (newBitmap != null) newBitmap.Dispose();
                Finish();
                return;
            }
            if (_anim != null)
            {
                _anim.Cancel();
                _anim = null;
            }
            overlay.SetTarget(newBitmap);
            MotionHandle handle = Motion.Animate(0f, 1f, durationMs, MotionEase.Standard,
                delegate(float t) { if (_overlay == overlay) overlay.SetProgress(t); },
                delegate
                {
                    if (_overlay != overlay) return;
                    _anim = null;
                    Finish();
                });
            if (!handle.Cancelled) _anim = handle;
        }

        /// <summary>Keeps the cover aligned if the host moves while the fade runs.</summary>
        public void UpdateBounds()
        {
            if (_overlay != null && _host != null && !_host.IsDisposed)
                _overlay.Bounds = _host.Bounds;
        }

        public void Finish()
        {
            if (_anim != null)
            {
                _anim.Cancel();
                _anim = null;
            }
            if (_overlay != null)
            {
                PageTransitionOverlay overlay = _overlay;
                _overlay = null;
                if (overlay.Parent != null) overlay.Parent.Controls.Remove(overlay);
                overlay.Dispose();
                if (_host != null && !_host.IsDisposed) _host.Invalidate(true);
            }
        }
    }
}
