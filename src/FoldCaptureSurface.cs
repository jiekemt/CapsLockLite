using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace CapsLockLite
{
    /// <summary>
    /// Renders one fold snapshot onto a real GDI device surface. TextRenderer
    /// only emits ClearType into an opaque GDI surface; a GDI+ bitmap gives
    /// grayscale antialiasing, which makes the cached keyboard noticeably
    /// thinner and softer than the live control.
    /// </summary>
    internal static class FoldCaptureSurface
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public uint Size;
            public int Width;
            public int Height;
            public ushort Planes;
            public ushort BitCount;
            public uint Compression;
            public uint SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public uint ClrUsed;
            public uint ClrImportant;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfo
        {
            public BitmapInfoHeader Header;
            public uint Colors;
        }

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BitmapInfo info,
            uint usage, out IntPtr bits, IntPtr section, uint offset);
        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteDC(IntPtr hdc);

        /// <summary>
        /// Paints into a top-down 32bpp DIB and returns an independent opaque
        /// bitmap. Returns null when GDI cannot create the capture surface.
        /// </summary>
        internal static Bitmap Capture(int width, int height, Action<Graphics> paint)
        {
            if (width <= 0 || height <= 0 || paint == null) return null;

            IntPtr dc = CreateCompatibleDC(IntPtr.Zero);
            if (dc == IntPtr.Zero) return null;
            IntPtr bits = IntPtr.Zero;
            IntPtr bmp = IntPtr.Zero;
            IntPtr old = IntPtr.Zero;
            try
            {
                BitmapInfo info = new BitmapInfo();
                info.Header.Size = (uint)Marshal.SizeOf(typeof(BitmapInfoHeader));
                info.Header.Width = width;
                info.Header.Height = -height;
                info.Header.Planes = 1;
                info.Header.BitCount = 32;
                bmp = CreateDIBSection(dc, ref info, 0, out bits, IntPtr.Zero, 0);
                if (bmp == IntPtr.Zero) return null;

                old = SelectObject(dc, bmp);
                if (old == IntPtr.Zero || old == new IntPtr(-1))
                {
                    old = IntPtr.Zero;
                    return null;
                }
                using (Graphics g = Graphics.FromHdc(dc)) paint(g);
                SelectObject(dc, old);
                old = IntPtr.Zero;

                Bitmap result = new Bitmap(width, height, PixelFormat.Format32bppRgb);
                try
                {
                    BitmapData locked = result.LockBits(new Rectangle(0, 0, width, height),
                        ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
                    try
                    {
                        int sourceStride = width * 4;
                        byte[] row = new byte[sourceStride];
                        for (int y = 0; y < height; y++)
                        {
                            Marshal.Copy(IntPtr.Add(bits, y * sourceStride), row, 0, sourceStride);
                            Marshal.Copy(row, 0, IntPtr.Add(locked.Scan0, y * locked.Stride), sourceStride);
                        }
                    }
                    finally { result.UnlockBits(locked); }
                    return result;
                }
                catch
                {
                    result.Dispose();
                    throw;
                }
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(dc, old);
                if (bmp != IntPtr.Zero) DeleteObject(bmp);
                DeleteDC(dc);
            }
        }
    }
}
