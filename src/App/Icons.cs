using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MemGuard.UI
{
    internal enum IconKind
    {
        None, Gauge, List, Sliders, Document, Power, Minimize, Maximize, Restore, Close,
        Bolt, Leaf, Refresh, Folder, Copy, Save, Undo, Gamepad, Briefcase, Shield,
        Clock, Warning, Check, Info, Plus, Minus, Drop, Lock, Chip, Play, ChevronRight
    }

    /// <summary>Vector icon set drawn in a 24x24 design space with GDI+ (no font/emoji dependencies).</summary>
    internal static class IconArtist
    {
        public static void Draw(Graphics g, IconKind kind, RectangleF rect, Color color, float stroke)
        {
            if (kind == IconKind.None) return;
            if (rect.Width <= 0f || rect.Height <= 0f) return;
            GraphicsState st = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(rect.X, rect.Y);
            float k = Math.Min(rect.Width, rect.Height) / 24f;
            g.ScaleTransform(k, k);
            float w = stroke / k;
            if (w < 0.9f) w = 0.9f;
            using (Pen p = new Pen(color, w))
            using (SolidBrush b = new SolidBrush(color))
            {
                p.StartCap = LineCap.Round;
                p.EndCap = LineCap.Round;
                p.LineJoin = LineJoin.Round;
                switch (kind)
                {
                    case IconKind.Gauge:
                    {
                        g.DrawArc(p, 3.4f, 4.6f, 17.2f, 17.2f, 152f, 236f);
                        g.DrawLine(p, 12f, 13.2f, 16.6f, 8.6f);
                        g.FillEllipse(b, 10.3f, 11.5f, 3.4f, 3.4f);
                        g.DrawLine(p, 6.3f, 16.6f, 7.5f, 15.5f);
                        g.DrawLine(p, 17.7f, 16.6f, 16.5f, 15.5f);
                        }
                        break;
                    case IconKind.List:
                    {
                        g.FillEllipse(b, 3.6f, 5.6f, 2.8f, 2.8f);
                        g.FillEllipse(b, 3.6f, 10.6f, 2.8f, 2.8f);
                        g.FillEllipse(b, 3.6f, 15.6f, 2.8f, 2.8f);
                        g.DrawLine(p, 9.2f, 7f, 20.6f, 7f);
                        g.DrawLine(p, 9.2f, 12f, 20.6f, 12f);
                        g.DrawLine(p, 9.2f, 17f, 16.8f, 17f);
                        }
                        break;
                    case IconKind.Sliders:
                    {
                        g.DrawLine(p, 3f, 7f, 21f, 7f);
                        g.DrawLine(p, 3f, 12f, 21f, 12f);
                        g.DrawLine(p, 3f, 17f, 21f, 17f);
                        g.FillEllipse(b, 6.2f, 4.7f, 4.6f, 4.6f);
                        g.FillEllipse(b, 13.2f, 9.7f, 4.6f, 4.6f);
                        g.FillEllipse(b, 7.8f, 14.7f, 4.6f, 4.6f);
                        }
                        break;
                    case IconKind.Document:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(4.6f, 3f, 14.8f, 18f), 2.4f)) g.DrawPath(p, gp);
                        g.DrawLine(p, 8.8f, 8f, 15.2f, 8f);
                        g.DrawLine(p, 8.8f, 12f, 15.2f, 12f);
                        g.DrawLine(p, 8.8f, 16f, 13f, 16f);
                        }
                        break;
                    case IconKind.Power:
                    {
                        g.DrawArc(p, 4.6f, 4.8f, 14.8f, 14.8f, -52f, 284f);
                        g.DrawLine(p, 12f, 3f, 12f, 11.4f);
                        }
                        break;
                    case IconKind.Minimize:
                    {
                        g.DrawLine(p, 6f, 12f, 18f, 12f);
                        }
                        break;
                    case IconKind.Maximize:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(5.8f, 5.8f, 12.4f, 12.4f), 2f)) g.DrawPath(p, gp);
                        }
                        break;
                    case IconKind.Restore:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(8.6f, 4.4f, 11f, 11f), 2f)) g.DrawPath(p, gp);
                        using (GraphicsPath gp = Theme.Round(new RectangleF(4.4f, 8.6f, 11f, 11f), 2f)) g.DrawPath(p, gp);
                        }
                        break;
                    case IconKind.Close:
                    {
                        g.DrawLine(p, 6.6f, 6.6f, 17.4f, 17.4f);
                        g.DrawLine(p, 17.4f, 6.6f, 6.6f, 17.4f);
                        }
                        break;
                    case IconKind.Bolt:
                    {
                        PointF[] bolt = new PointF[] { new PointF(13.6f, 2.2f), new PointF(4.9f, 13.6f), new PointF(10.6f, 13.6f), new PointF(9.3f, 21.8f), new PointF(19.2f, 10.2f), new PointF(13.2f, 10.2f) };
                        g.FillPolygon(b, bolt);
                        }
                        break;
                    case IconKind.Leaf:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.StartFigure();
                            gp.AddBezier(4.6f, 19.4f, 4.6f, 10.4f, 10.3f, 4.7f, 19.6f, 4.4f);
                            gp.AddBezier(19.6f, 4.4f, 19.6f, 13.7f, 13.8f, 19.4f, 4.6f, 19.4f);
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        g.DrawLine(p, 4.8f, 19.2f, 13.4f, 10.6f);
                        }
                        break;
                    case IconKind.Refresh:
                    {
                        g.DrawArc(p, 4.4f, 4.4f, 15.2f, 15.2f, 35f, 286f);
                        g.DrawLines(p, new PointF[] { new PointF(13.4f, 7.2f), new PointF(17.9f, 6.9f), new PointF(17.6f, 11.4f) });
                        }
                        break;
                    case IconKind.Folder:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddLines(new PointF[] { new PointF(3.2f, 19.2f), new PointF(3.2f, 6.2f), new PointF(9.2f, 6.2f), new PointF(11.4f, 8.8f), new PointF(20.8f, 8.8f), new PointF(20.8f, 19.2f) });
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        }
                        break;
                    case IconKind.Copy:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(8.4f, 3.4f, 11.8f, 13.6f), 2.2f)) g.DrawPath(p, gp);
                        using (GraphicsPath gp = Theme.Round(new RectangleF(3.8f, 7.6f, 12f, 13f), 2.2f)) g.DrawPath(p, gp);
                        }
                        break;
                    case IconKind.Save:
                    {
                        g.DrawEllipse(p, 3.2f, 3.2f, 17.6f, 17.6f);
                        g.DrawLines(p, new PointF[] { new PointF(7.8f, 12.3f), new PointF(10.9f, 15.3f), new PointF(16.4f, 9.2f) });
                        }
                        break;
                    case IconKind.Undo:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddLine(4f, 9f, 14.2f, 9f);
                            gp.AddArc(9.6f, 9f, 9.2f, 9.2f, -90f, 180f);
                            gp.AddLine(7.6f, 18.2f, 7.6f, 18.2f);
                            g.DrawPath(p, gp);
                        }
                        g.DrawLines(p, new PointF[] { new PointF(8f, 5f), new PointF(4f, 9f), new PointF(8f, 13f) });
                        }
                        break;
                    case IconKind.Gamepad:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.StartFigure();
                            gp.AddLine(6.5f, 8.2f, 17.5f, 8.2f);
                            gp.AddBezier(17.5f, 8.2f, 19.2f, 8.2f, 20.4f, 9.2f, 21.0f, 11.0f);
                            gp.AddLine(21.0f, 11.0f, 22.4f, 15.6f);
                            gp.AddBezier(22.4f, 15.6f, 23.0f, 17.8f, 21.6f, 19.6f, 19.6f, 19.2f);
                            gp.AddBezier(19.6f, 19.2f, 18.6f, 19.0f, 17.8f, 18.4f, 17.0f, 17.4f);
                            gp.AddLine(17.0f, 17.4f, 15.4f, 15.4f);
                            gp.AddLine(15.4f, 15.4f, 8.6f, 15.4f);
                            gp.AddLine(8.6f, 15.4f, 7.0f, 17.4f);
                            gp.AddBezier(7.0f, 17.4f, 6.2f, 18.4f, 5.4f, 19.0f, 4.4f, 19.2f);
                            gp.AddBezier(4.4f, 19.2f, 2.4f, 19.6f, 1.0f, 17.8f, 1.6f, 15.6f);
                            gp.AddLine(1.6f, 15.6f, 3.0f, 11.0f);
                            gp.AddBezier(3.0f, 11.0f, 3.6f, 9.2f, 4.8f, 8.2f, 6.5f, 8.2f);
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        g.DrawLine(p, 6.3f, 10.6f, 6.3f, 14f);
                        g.DrawLine(p, 4.6f, 12.3f, 8f, 12.3f);
                        g.FillEllipse(b, 15.2f, 11.4f, 2.2f, 2.2f);
                        g.FillEllipse(b, 17.9f, 13f, 2.2f, 2.2f);
                        }
                        break;
                    case IconKind.Briefcase:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(2.8f, 7.4f, 18.4f, 12.8f), 2.4f)) g.DrawPath(p, gp);
                        g.DrawLines(p, new PointF[] { new PointF(8.4f, 7.4f), new PointF(8.4f, 6f), new PointF(15.6f, 6f), new PointF(15.6f, 7.4f) });
                        g.DrawLine(p, 3.2f, 12.6f, 20.8f, 12.6f);
                        g.DrawLine(p, 10.6f, 12.2f, 10.6f, 14.2f);
                        g.DrawLine(p, 13.4f, 12.2f, 13.4f, 14.2f);
                        }
                        break;
                    case IconKind.Shield:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.StartFigure();
                            gp.AddLine(12f, 2.8f, 20f, 6f);
                            gp.AddLine(20f, 6f, 20f, 12f);
                            gp.AddBezier(20f, 12f, 20f, 17f, 16.5f, 20.3f, 12f, 21.8f);
                            gp.AddBezier(12f, 21.8f, 7.5f, 20.3f, 4f, 17f, 4f, 12f);
                            gp.AddLine(4f, 12f, 4f, 6f);
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        g.DrawLines(p, new PointF[] { new PointF(8.5f, 12f), new PointF(11.1f, 14.6f), new PointF(15.7f, 9.5f) });
                        }
                        break;
                    case IconKind.Clock:
                    {
                        g.DrawEllipse(p, 3.2f, 3.2f, 17.6f, 17.6f);
                        g.DrawLines(p, new PointF[] { new PointF(12f, 7f), new PointF(12f, 12.2f), new PointF(15.8f, 14.4f) });
                        }
                        break;
                    case IconKind.Warning:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddLines(new PointF[] { new PointF(12f, 3.6f), new PointF(21.8f, 19.8f), new PointF(2.2f, 19.8f) });
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        g.DrawLine(p, 12f, 9.4f, 12f, 14.6f);
                        g.FillEllipse(b, 10.85f, 16.2f, 2.3f, 2.3f);
                        }
                        break;
                    case IconKind.Check:
                    {
                        g.DrawLines(p, new PointF[] { new PointF(5f, 12.6f), new PointF(10f, 17.6f), new PointF(19f, 7f) });
                        }
                        break;
                    case IconKind.Info:
                    {
                        g.DrawEllipse(p, 3.2f, 3.2f, 17.6f, 17.6f);
                        g.DrawLine(p, 12f, 10.8f, 12f, 16.4f);
                        g.FillEllipse(b, 10.8f, 6.5f, 2.4f, 2.4f);
                        }
                        break;
                    case IconKind.Plus:
                    {
                        g.DrawLine(p, 12f, 5.4f, 12f, 18.6f);
                        g.DrawLine(p, 5.4f, 12f, 18.6f, 12f);
                        }
                        break;
                    case IconKind.Minus:
                    {
                        g.DrawLine(p, 5.4f, 12f, 18.6f, 12f);
                        }
                        break;
                    case IconKind.Drop:
                    {
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.StartFigure();
                            gp.AddBezier(12f, 3.2f, 12f, 3.2f, 5.6f, 10.6f, 5.6f, 14.9f);
                            gp.AddArc(5.6f, 8.5f, 12.8f, 12.8f, 0f, 180f);
                            gp.AddBezier(18.4f, 14.9f, 18.4f, 10.6f, 12f, 3.2f, 12f, 3.2f);
                            gp.CloseFigure();
                            g.DrawPath(p, gp);
                        }
                        }
                        break;
                    case IconKind.Lock:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(5f, 10.6f, 14f, 9.8f), 2.4f)) g.DrawPath(p, gp);
                        using (GraphicsPath gp = new GraphicsPath())
                        {
                            gp.AddArc(8.2f, 4.4f, 7.6f, 7.6f, 180f, 180f);
                            gp.AddLine(8.2f, 8.2f, 8.2f, 10.8f);
                            gp.AddLine(15.8f, 8.2f, 15.8f, 10.8f);
                            g.DrawPath(p, gp);
                        }
                        g.FillEllipse(b, 10.8f, 13.8f, 2.4f, 2.4f);
                        }
                        break;
                    case IconKind.Chip:
                    {
                        using (GraphicsPath gp = Theme.Round(new RectangleF(6.8f, 6.8f, 10.4f, 10.4f), 2.2f)) g.DrawPath(p, gp);
                        g.FillRectangle(b, 10.2f, 10.2f, 3.6f, 3.6f);
                        g.DrawLine(p, 9.4f, 3.4f, 9.4f, 6.8f);
                        g.DrawLine(p, 14.6f, 3.4f, 14.6f, 6.8f);
                        g.DrawLine(p, 9.4f, 17.2f, 9.4f, 20.6f);
                        g.DrawLine(p, 14.6f, 17.2f, 14.6f, 20.6f);
                        g.DrawLine(p, 3.4f, 9.4f, 6.8f, 9.4f);
                        g.DrawLine(p, 3.4f, 14.6f, 6.8f, 14.6f);
                        g.DrawLine(p, 17.2f, 9.4f, 20.6f, 9.4f);
                        g.DrawLine(p, 17.2f, 14.6f, 20.6f, 14.6f);
                        }
                        break;
                    case IconKind.Play:
                    {
                        g.FillPolygon(b, new PointF[] { new PointF(8f, 5f), new PointF(19f, 12f), new PointF(8f, 19f) });
                        }
                        break;
                    case IconKind.ChevronRight:
                    {
                        g.DrawLines(p, new PointF[] { new PointF(9f, 5.6f), new PointF(15.4f, 12f), new PointF(9f, 18.4f) });
                        }
                        break;
                }
            }
            g.Restore(st);
        }
    }
}
