using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>
    /// Self-contained animated ring gauge. It is a real child control covering only the circular ring area, so each
    /// 60fps frame repaints just this small disc (track + gradient arc + moving soft glow/streak + center texts) and never
    /// the whole page. The disc is clipped to a circular window region; the background is the card colour.
    /// Every value change (including ±1%) is animated from the current interpolated value with an analytic critically
    /// damped spring: no snapping, no reset on mid-flight retargets, no overshoot / backward progress.
    /// </summary>
    internal sealed class RingView : Control, IThemeAware
    {
        public string Label = "内存占用";
        private const float Omega = 26f; // critical damping; ~0.19s for ±1%, ~0.35s for big changes
        private PressureLevel _pressure = PressureLevel.Normal;
        private int _target;
        private float _value;
        private float _vel;
        private float _a0, _b0, _time;
        private bool _init;
        private bool _animating;

        public RingView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.Card;
            Animator.Frame += OnFrame;
        }

        public PressureLevel Pressure { get { return _pressure; } set { if (_pressure != value) { _pressure = value; Invalidate(); } } }
        internal float CurrentValue { get { return _value; } }
        internal bool IsAnimating { get { return _animating; } }

        public void ApplyTheme() { Invalidate(); }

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
                int w = Math.Max(1, Width), h = Math.Max(1, Height);
                using (GraphicsPath p = new GraphicsPath())
                {
                    p.AddEllipse(0f, 0f, w - 1f, h - 1f);
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        /// <summary>Sets the target percentage. Every change flows smoothly from the current interpolated value.</summary>
        public void SetTarget(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            if (!_init)
            {
                _init = true;
                _target = percent;
                _value = percent;
                _vel = 0f;
                _animating = false;
                Invalidate();
                return;
            }
            if (percent == _target)
            {
                // Resume a spring that was paused while the page was hidden.
                if (!_animating && Math.Abs(_value - _target) > 0.04f) StartAnim();
                return;
            }
            _target = percent;
            StartAnim();
        }

        private void StartAnim()
        {
            if (Animator.Reduced)
            {
                _value = _target;
                _vel = 0f;
                _animating = false;
                Invalidate();
                return;
            }
            // Re-anchor the analytic spring at the current interpolated value & velocity: retargeting never jumps or restarts from an old value.
            _a0 = _target - _value;
            _b0 = _vel + Omega * _a0;
            _time = 0f;
            _animating = true;
            Animator.Kick();
        }

        private void OnFrame(float dt)
        {
            if (!_animating || IsDisposed) return;
            _time += dt;
            float e = (float)Math.Exp(-Omega * _time);
            float s = _a0 + _b0 * _time;
            _value = _target - s * e;
            _vel = (_b0 - Omega * s) * e;
            if (_value < 0f) { _value = 0f; _vel = 0f; }
            if (_value > 100f) { _value = 100f; _vel = 0f; }
            bool settled = Math.Abs(_target - _value) < 0.04f && Math.Abs(_vel) < 1.2f;
            if (settled)
            {
                _value = _target;
                _vel = 0f;
                _animating = false;
            }
            if (Visible)
            {
                Invalidate();
                if (!settled) Animator.Kick();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Card)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            // Lightweight setup for the hot path (keeps 60fps frames cheap).
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w < 40f || h < 40f) return;
            float D = Math.Min(w, h);
            float cx = w / 2f, cy = h / 2f;
            float thick = Math.Max(10f, Math.Min(17f, D * 0.085f));
            float rad = D / 2f - thick / 2f - 5.5f;
            Color c1, c2;
            if (_pressure == PressureLevel.Critical) { c1 = Theme.Danger; c2 = Theme.Mix(Theme.Danger, Theme.Accent2, 0.45f); }
            else if (_pressure == PressureLevel.High) { c1 = Theme.Warning; c2 = Theme.Mix(Theme.Warning, Theme.Accent2, 0.55f); }
            else { c1 = Theme.Accent; c2 = Theme.Mix(Theme.Accent, Theme.Accent2, 0.62f); }

            using (Pen track = new Pen(Theme.Track, thick))
            {
                g.DrawEllipse(track, cx - rad, cy - rad, rad * 2f, rad * 2f);
            }
            Theme.Circle(g, cx, cy, Math.Max(10f, rad - thick / 2f - 8f), Theme.Mix(Theme.Card, c1, 0.05f));

            float frac = Math.Max(0f, Math.Min(1f, _value / 100f));
            float sweep = Math.Min(359.5f, 360f * frac);
            if (frac > 0.003f)
            {
                RectangleF rr = new RectangleF(cx - rad, cy - rad, rad * 2f, rad * 2f);
                // Fixed-position gradient: colours stay put while the arc extends, so the gradient flows along with the arc instead of flickering.
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(rr.X - 1f, rr.Y - 1f, rr.Width + 2f, rr.Height + 2f), c1, c2, 45f))
                using (Pen arc = new Pen(lb, thick))
                {
                    arc.StartCap = LineCap.Round;
                    arc.EndCap = LineCap.Round;
                    g.DrawArc(arc, rr.X, rr.Y, rr.Width, rr.Height, -90f, sweep);
                }
                // Soft glow + bright travelling streak near the leading head (subtle flowing highlight).
                double ang = (-90.0 + sweep) * Math.PI / 180.0;
                float hx = cx + (float)(rad * Math.Cos(ang));
                float hy = cy + (float)(rad * Math.Sin(ang));
                Color glow = Theme.Mix(c2, Color.White, 0.55f);
                Theme.Circle(g, hx, hy, thick * 0.72f, Theme.Alpha(glow, 38));
                Theme.Circle(g, hx, hy, Math.Max(1.6f, thick * 0.24f), Theme.Mix(c2, Color.White, 0.66f));
                float streak = Math.Min(30f, sweep * 0.45f);
                if (streak > 4f)
                {
                    using (Pen shine = new Pen(Color.FromArgb(80, 255, 255, 255), Math.Max(2f, thick * 0.30f)))
                    {
                        shine.StartCap = LineCap.Round;
                        shine.EndCap = LineCap.Round;
                        g.DrawArc(shine, rr.X, rr.Y, rr.Width, rr.Height, -90f + sweep - streak, streak);
                    }
                }
            }

            // Center number uses the interpolated value, so digits tick smoothly while the arc is moving.
            int shown = (int)Math.Round(_value);
            if (shown < 0) shown = 0;
            if (shown > 100) shown = 100;
            string num = shown.ToString(CultureInfo.InvariantCulture);
            float numSize = Math.Max(28f, Math.Min(48f, D * 0.235f));
            Font nf = Theme.F(numSize, FontStyle.Bold);
            Font pf = Theme.F(Math.Max(13f, numSize * 0.38f), FontStyle.Bold);
            Font lf = Theme.F(11f, FontStyle.Regular);
            SizeF ns = Theme.Measure(g, num, nf);
            SizeF ps = Theme.Measure(g, "%", pf);
            SizeF ls = Theme.Measure(g, Label, lf);
            float tw = ns.Width + 2f + ps.Width;
            float blockH = ns.Height + 2f + ls.Height;
            float topY = cy - blockH / 2f - 1f;
            float tx0 = cx - tw / 2f;
            Theme.Draw(g, num, nf, Theme.Text, tx0, topY);
            Theme.Draw(g, "%", pf, Theme.AccentText, tx0 + ns.Width + 2f, topY + ns.Height - ps.Height - 3f);
            Theme.Draw(g, Label, lf, Theme.Muted, cx - ls.Width / 2f, topY + ns.Height + 1f);
        }
    }

    /// <summary>
    /// Thin capsule progress bar whose fill length is animated with the same analytic critically damped spring as the ring,
    /// so the composition bar never jumps for ±1% or big changes. Repaints only its own capsule region.
    /// </summary>
    internal sealed class FlowBarView : Control, IThemeAware
    {
        private const float Omega = 24f;
        private PressureLevel _pressure = PressureLevel.Normal;
        private int _target;
        private float _value;
        private float _vel;
        private float _a0, _b0, _time;
        private bool _init;
        private bool _animating;

        public FlowBarView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.Track;
            Animator.Frame += OnFrame;
        }

        public PressureLevel Pressure { get { return _pressure; } set { if (_pressure != value) { _pressure = value; Invalidate(); } } }
        internal bool IsAnimating { get { return _animating; } }
        public void ApplyTheme() { Invalidate(); }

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
                using (GraphicsPath p = Theme.Round(new RectangleF(0f, 0f, Math.Max(1, Width), Math.Max(1, Height)), Height / 2f))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        public void SetTarget(int percent)
        {
            if (percent < 0) percent = 0;
            if (percent > 100) percent = 100;
            if (!_init)
            {
                _init = true;
                _target = percent;
                _value = percent;
                _vel = 0f;
                _animating = false;
                Invalidate();
                return;
            }
            if (percent == _target)
            {
                if (!_animating && Math.Abs(_value - _target) > 0.04f) StartAnim();
                return;
            }
            _target = percent;
            StartAnim();
        }

        private void StartAnim()
        {
            if (Animator.Reduced) { _value = _target; _vel = 0f; _animating = false; Invalidate(); return; }
            _a0 = _target - _value;
            _b0 = _vel + Omega * _a0;
            _time = 0f;
            _animating = true;
            Animator.Kick();
        }

        private void OnFrame(float dt)
        {
            if (!_animating || IsDisposed) return;
            _time += dt;
            float e = (float)Math.Exp(-Omega * _time);
            float s = _a0 + _b0 * _time;
            _value = _target - s * e;
            _vel = (_b0 - Omega * s) * e;
            if (_value < 0f) { _value = 0f; _vel = 0f; }
            if (_value > 100f) { _value = 100f; _vel = 0f; }
            bool settled = Math.Abs(_target - _value) < 0.04f && Math.Abs(_vel) < 1.1f;
            if (settled) { _value = _target; _vel = 0f; _animating = false; }
            if (Visible)
            {
                Invalidate();
                if (!settled) Animator.Kick();
            }
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Track)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Default;
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 2f || h <= 2f) return;
            float r = h / 2f;
            using (SolidBrush tb = new SolidBrush(Theme.Track))
            using (GraphicsPath tp = Theme.Round(new RectangleF(0f, 0f, w, h), r)) g.FillPath(tb, tp);
            float frac = Math.Max(0f, Math.Min(1f, _value / 100f));
            float fw = w * frac;
            if (fw > 0.5f)
            {
                if (fw < h) fw = Math.Min(w, h);
                Color c1, c2;
                if (_pressure == PressureLevel.Critical) { c1 = Theme.Danger; c2 = Theme.Mix(Theme.Danger, Theme.Accent2, 0.42f); }
                else if (_pressure == PressureLevel.High) { c1 = Theme.Warning; c2 = Theme.Mix(Theme.Warning, Theme.Accent2, 0.5f); }
                else { c1 = Theme.Accent; c2 = Theme.Mix(Theme.Accent, Theme.Accent2, 0.58f); }
                GraphicsState st = g.Save();
                using (GraphicsPath clip = Theme.Round(new RectangleF(0f, 0f, fw, h), r)) g.SetClip(clip, CombineMode.Intersect);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 0f, Math.Max(2f, w), Math.Max(2f, h)), c1, c2, 0f))
                {
                    g.FillRectangle(lb, 0f, 0f, fw, h);
                }
                if (fw > h * 1.4f)
                {
                    Color glow = Theme.Mix(c2, Color.White, 0.6f);
                    Theme.Circle(g, fw - r, h / 2f, h * 0.42f, Theme.Alpha(glow, 70));
                }
                g.Restore(st);
            }
        }
    }
}
