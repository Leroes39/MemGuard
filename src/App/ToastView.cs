using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MemGuard.UI
{
    /// <summary>
    /// Springy toast rendered as its own child control so it always sits ABOVE sibling controls (theme swatches, toggles, buttons).
    /// The window region is a capsule (no square corners) and WM_NCHITTEST returns HTTRANSPARENT, so it never blocks clicks underneath.
    /// </summary>
    internal sealed class ToastView : Control, IThemeAware
    {
        private string _text = "";
        private bool _warn;
        private bool _hidePending;
        private SpringFloat _spring;

        /// <summary>Raised after the hide animation finished (text cleared, control hidden).</summary>
        public event EventHandler Hidden;

        public ToastView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            TabStop = false;
            Visible = false;
            BackColor = Theme.Card;
            Animator.Frame += OnFrame;
        }

        public void ApplyTheme() { BackColor = Theme.Card; Invalidate(); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Animator.Frame -= OnFrame;
            base.Dispose(disposing);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            try
            {
                using (GraphicsPath p = Theme.Round(new RectangleF(0f, 0f, Math.Max(1, Width), Math.Max(1, Height)), Width / 2f))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0084) { m.Result = (IntPtr)(-1); return; } // HTTRANSPARENT: clicks pass through to controls underneath
            base.WndProc(ref m);
        }

        public void Show(string text, bool warn, float centerXLogical, float topLogical, float maxWidthLogical)
        {
            _text = text ?? "";
            _warn = warn;
            _hidePending = false;
            float textW = 0f;
            try
            {
                using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) textW = Theme.Measure(g, _text, Theme.F(12.4f, FontStyle.Bold)).Width;
            }
            catch (Exception) { textW = 260f; }
            float wLog = textW + 42f + 18f + 10f;
            if (wLog > maxWidthLogical) wLog = maxWidthLogical;
            if (wLog < 190f) wLog = 190f;
            float hLog = 50f;
            int pxW = Theme.Px(wLog);
            int pxH = Theme.Px(hLog);
            Bounds = new Rectangle(Theme.Px(centerXLogical - wLog / 2f), Theme.Px(topLogical), pxW, pxH);
            Visible = true;
            BringToFront();
            if (Animator.Reduced) _spring.Snap(1f);
            else { _spring.Value = 0f; _spring.Velocity = 0f; _spring.MoveTo(1f); }
            Animator.Kick();
            Invalidate();
        }

        public void HideToast()
        {
            if (_text.Length == 0) return;
            if (Animator.Reduced) { ClearNow(); return; }
            _hidePending = true;
            _spring.MoveTo(0f);
            Animator.Kick();
        }

        private void ClearNow()
        {
            _text = "";
            _hidePending = false;
            _spring.Snap(0f);
            Visible = false;
            EventHandler h = Hidden;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed) return;
            bool moving = false;
            if (!Animator.Reduced) moving = _spring.Update(dt, 430f, 15f);
            else _spring.Snap(_hidePending ? 0f : 1f);
            if (_hidePending && _spring.Value <= 0.02f) { ClearNow(); return; }
            Invalidate();
            if (moving) Animator.Kick();
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Fully custom painted; background matches the card for the brief moment before the first frame.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f || _text.Length == 0) return;
            float t = Math.Max(0f, Math.Min(1.06f, _spring.Value));
            if (t <= 0.01f) return;
            float op = Math.Max(0f, Math.Min(1f, t * 1.7f));
            Color accent = _warn ? Theme.Warning : Theme.Success;
            float pad = 2f;
            RectangleF r = new RectangleF(pad, pad, w - pad * 2f, h - pad * 2f);
            float sc = 0.90f + 0.10f * Math.Min(1.05f, t);
            g.TranslateTransform(w / 2f, h / 2f);
            g.ScaleTransform(sc, sc);
            g.TranslateTransform(-w / 2f, -h / 2f);
            Theme.FillRound(g, new RectangleF(r.X + 1f, r.Y + 3.5f, r.Width, r.Height), r.Height / 2f, Color.FromArgb((int)(36 * op), Theme.ShadowColor));
            Theme.FillRound(g, r, r.Height / 2f, Color.FromArgb((int)(251 * op), Theme.Card));
            Theme.StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), r.Height / 2f, Color.FromArgb((int)(165 * op), accent), 1.4f);
            float cy = r.Y + r.Height / 2f;
            Theme.Circle(g, r.X + 24f, cy, 10.5f, Color.FromArgb((int)(48 * op), accent));
            IconArtist.Draw(g, _warn ? IconKind.Warning : IconKind.Check, new RectangleF(r.X + 17.5f, cy - 6.5f, 13f, 13f), Color.FromArgb((int)(255 * op), accent), 2.2f);
            Font tf = Theme.F(12.4f, FontStyle.Bold);
            string shown = Theme.Ellipsize(g, _text, tf, r.Width - 42f - 22f);
            SizeF ts = Theme.Measure(g, shown, tf);
            Theme.Draw(g, shown, tf, Color.FromArgb((int)(255 * op), Theme.Text), r.X + 42f, cy - ts.Height / 2f);
        }
    }
}
