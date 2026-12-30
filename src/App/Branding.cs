using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace MemGuard.UI
{
    /// <summary>Brand mark helpers: uses the application icon embedded in the exe (new “内存小憩” icon) with a vector fallback.</summary>
    internal static class Brand
    {
        private static Bitmap _appIconBitmap;
        private static bool _tried;

        public static Bitmap AppIconBitmap()
        {
            if (_tried) return _appIconBitmap;
            _tried = true;
            try
            {
                using (Icon ic = new Icon(Application.ExecutablePath, new Size(128, 128)))
                {
                    _appIconBitmap = ic.ToBitmap();
                }
            }
            catch (Exception) { _appIconBitmap = null; }
            if (_appIconBitmap == null)
            {
                try
                {
                    using (Icon ic = Icon.ExtractAssociatedIcon(Application.ExecutablePath))
                    {
                        if (ic != null) _appIconBitmap = ic.ToBitmap();
                    }
                }
                catch (Exception) { }
            }
            return _appIconBitmap;
        }

        /// <summary>Draws the branded app tile: the exe icon when available, else a themed vector tile.</summary>
        public static void DrawAppIcon(Graphics g, RectangleF rect)
        {
            Bitmap bmp = AppIconBitmap();
            if (bmp != null)
            {
                g.DrawImage(bmp, rect);
                return;
            }
            DrawTile(g, rect, Theme.Accent, Theme.Mix(Theme.Accent, Theme.Accent2, 0.55f));
        }

        public static void DrawTile(Graphics g, RectangleF rect, Color c1, Color c2)
        {
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float s = rect.Width;
            g.TranslateTransform(rect.X, rect.Y);
            g.ScaleTransform(s / 100f, s / 100f);
            float pad = 6.5f;
            RectangleF tile = new RectangleF(pad, pad, 100f - pad * 2f, 100f - pad * 2f);
            using (GraphicsPath p = Theme.Round(tile, 23f))
            using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(tile.X, tile.Y, tile.Width, tile.Height + 1f), c1, c2, 55f))
            {
                g.FillPath(b, p);
            }
            using (GraphicsPath p = Theme.Round(tile, 23f))
            {
                GraphicsState st2 = g.Save();
                g.SetClip(p, CombineMode.Intersect);
                using (LinearGradientBrush gl = new LinearGradientBrush(new RectangleF(0f, 0f, 100f, 54f), Color.FromArgb(40, 255, 255, 255), Color.FromArgb(0, 255, 255, 255), LinearGradientMode.Vertical))
                {
                    g.FillRectangle(gl, 0f, 0f, 100f, 54f);
                }
                g.Restore(st2);
            }
            PointF[] shield = new PointF[] {
                new PointF(30f, 21.5f), new PointF(70f, 21.5f), new PointF(73.2f, 23.6f), new PointF(74f, 27f),
                new PointF(74f, 45f), new PointF(73f, 53f), new PointF(68.5f, 62.5f), new PointF(61.5f, 71.5f),
                new PointF(50f, 80.5f), new PointF(38.5f, 71.5f), new PointF(31.5f, 62.5f), new PointF(27f, 53f),
                new PointF(26f, 45f), new PointF(26f, 27f), new PointF(26.8f, 23.6f)
            };
            using (SolidBrush sb = new SolidBrush(Color.FromArgb(11, 18, 32))) g.FillPolygon(sb, shield);
            PointF[] pulse = new PointF[] {
                new PointF(32.5f, 49.5f), new PointF(41.2f, 49.5f), new PointF(45.2f, 40.2f), new PointF(50.2f, 61.5f),
                new PointF(55.0f, 44.8f), new PointF(58.2f, 49.5f), new PointF(67.8f, 49.5f)
            };
            using (Pen pen = new Pen(Color.FromArgb(240, 253, 250), 5.4f))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round; pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, pulse);
            }
            g.Restore(st);
        }
    }

    /// <summary>Runtime tray icon that owns its bitmap and HICON handle.</summary>
    internal sealed class OwnedIcon : IDisposable
    {
        public Icon Icon;
        private Bitmap _bmp;
        private IntPtr _hIcon;

        public static OwnedIcon Create(Color c1, Color c2, int size)
        {
            if (size < 16) size = 16;
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                Brand.DrawTile(g, new RectangleF(0f, 0f, size, size), c1, c2);
            }
            return Wrap(bmp);
        }

        public static OwnedIcon CreateBrand(int size)
        {
            if (size < 16) size = 16;
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.Transparent);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                Brand.DrawAppIcon(g, new RectangleF(0f, 0f, size, size));
            }
            return Wrap(bmp);
        }

        private static OwnedIcon Wrap(Bitmap bmp)
        {
            IntPtr h = bmp.GetHicon();
            OwnedIcon oi = new OwnedIcon();
            oi._bmp = bmp;
            oi._hIcon = h;
            oi.Icon = Icon.FromHandle(h);
            return oi;
        }

        public void Dispose()
        {
            try { if (Icon != null) { Icon.Dispose(); Icon = null; } } catch (Exception) { }
            try { if (_hIcon != IntPtr.Zero) { Native.DestroyIcon(_hIcon); _hIcon = IntPtr.Zero; } } catch (Exception) { }
            try { if (_bmp != null) { _bmp.Dispose(); _bmp = null; } } catch (Exception) { }
        }
    }
}
