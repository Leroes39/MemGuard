using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MemGuard.UI
{
    internal enum ButtonKind { Primary, Secondary, Ghost, Danger, Soft }

    /// <summary>Owner-drawn pill button: the pill surface alone springs (hover lift + slight grow, press squish, one soft release overshoot); the label and icon are painted untransformed at a fixed visual center so text never jumps or scales.</summary>
    internal sealed class PillButton : Button, IThemeAware
    {
        private bool _hover;
        private bool _pressed;
        private ButtonKind _kind = ButtonKind.Secondary;
        private IconKind _icon = IconKind.None;
        private float _fontSize = 13f;
        private float _radius = 10f;
        private bool _loading;
        private SurfaceKind _surface = SurfaceKind.Card;
        private SpringFloat _hoverS;
        private SpringFloat _pressS;
        private bool _animOn;

        public PillButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Native(13f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Size = Theme.R(110, 38);
            Animator.Frame += OnFrame;
        }

        public ButtonKind Kind { get { return _kind; } set { _kind = value; Font = Theme.Native(_fontSize, FontStyle.Regular); Invalidate(); } }
        public IconKind Icon { get { return _icon; } set { _icon = value; Invalidate(); } }
        public float FontSize { get { return _fontSize; } set { _fontSize = value; Font = Theme.Native(value, FontStyle.Regular); Invalidate(); } }
        public float Radius { get { return _radius; } set { _radius = value; Invalidate(); } }
        public bool Loading
        {
            get { return _loading; }
            set { if (_loading != value) { _loading = value; if (value) { _animOn = true; Animator.Kick(); } Invalidate(); } }
        }
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        /// <summary>Optional painter used instead of a flat BackColor clear (lets a pill sit on a gradient/custom page backdrop without a square box).</summary>
        public Action<Graphics, Rectangle> PaintBackdrop { get; set; }

        public void ApplyTheme()
        {
            BackColor = Theme.SurfaceColor(_surface);
            ForeColor = Theme.Text;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Animator.Frame -= OnFrame;
            base.Dispose(disposing);
        }

        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            if (!Enabled) { _hover = false; _pressed = false; _hoverS.MoveTo(0f); _pressS.MoveTo(0f); }
            Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f);
            _animOn = true; Invalidate(); base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            _pressed = false;
            if (Animator.Reduced) { _hoverS.Snap(0f); _pressS.Snap(0f); } else { _hoverS.MoveTo(0f); _pressS.MoveTo(0f); }
            _animOn = true; Invalidate(); base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left) { _pressed = true; if (Animator.Reduced) _pressS.Snap(1f); else _pressS.MoveTo(1f); _animOn = true; Invalidate(); }
            base.OnMouseDown(mevent);
        }
        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            if (_pressed) { _pressed = false; if (Animator.Reduced) _pressS.Snap(0f); else _pressS.MoveTo(0f); _animOn = true; Invalidate(); }
            base.OnMouseUp(mevent);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed) return;
            if (!_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_hoverS.Update(dt, 340f, 20f)) moving = true;   // zeta ~0.54: tiny lift overshoot only
                if (_pressS.Update(dt, 520f, 27f)) moving = true;  // zeta ~0.59: crisp squish + one soft rebound
            }
            else { _hoverS.Snap(_hover ? 1f : 0f); _pressS.Snap(_pressed ? 1f : 0f); }
            Invalidate();
            if (moving || _loading) Animator.Kick();
            if (!moving && !_loading) _animOn = false;
        }

        private void Resolve(out Color bg1, out Color bg2, out Color bd, out Color fg, out bool gradient, out Color shadow)
        {
            bg1 = Color.Empty; bg2 = Color.Empty; bd = Color.Empty; fg = Theme.Text; gradient = false; shadow = Color.Empty;
            bool en = Enabled && !_loading;
            switch (_kind)
            {
                case ButtonKind.Primary:
                    if (!Enabled && !_loading) { bg1 = Theme.DisabledBg; bg2 = Theme.DisabledBg; fg = Theme.DisabledText; }
                    else
                    {
                        bg1 = Theme.PrimaryFrom; bg2 = _loading ? Theme.Mix(Theme.PrimaryFrom, Theme.PrimaryTo, 0.45f) : Theme.PrimaryTo;
                        if (en && _hover) { bg1 = Theme.Mix(bg1, Color.White, 0.10f); bg2 = Theme.Mix(bg2, Color.White, 0.10f); }
                        if (en && _pressed) { bg1 = Theme.Mix(bg1, Color.Black, 0.06f); bg2 = Theme.Mix(bg2, Color.Black, 0.06f); }
                        fg = Theme.PrimaryFg; gradient = true; shadow = Theme.Accent;
                    }
                    break;
                case ButtonKind.Ghost:
                    if (!Enabled) { fg = Theme.DisabledText; }
                    else if (_hover || _pressed)
                    {
                        bg1 = Theme.Mix(Theme.SurfaceColor(_surface), Theme.Accent, 0.11f);
                        bd = Theme.Mix(Theme.SurfaceColor(_surface), Theme.Accent, 0.34f);
                        fg = Theme.Text;
                    }
                    else fg = Theme.TextSoft;
                    break;
                case ButtonKind.Danger:
                    if (!Enabled) { bg1 = Theme.DisabledBg; bd = Theme.Border; fg = Theme.DisabledText; }
                    else if (_pressed) { bg1 = Theme.Mix(Theme.Card, Theme.Danger, 0.18f); bd = Theme.Mix(Theme.Border, Theme.Danger, 0.7f); fg = Theme.DangerText; }
                    else if (_hover) { bg1 = Theme.ErrorBg; bd = Theme.Mix(Theme.Border, Theme.Danger, 0.62f); fg = Theme.DangerText; }
                    else { bg1 = Theme.SurfaceHi; bd = Theme.Mix(Theme.Border, Theme.Danger, 0.42f); fg = Theme.DangerText; }
                    break;
                case ButtonKind.Soft:
                    if (!Enabled) { bg1 = Theme.DisabledBg; bd = Theme.Border; fg = Theme.DisabledText; }
                    else { bg1 = _hover || _pressed ? Theme.Mix(Theme.SurfaceHi, Theme.Accent, 0.10f) : Theme.SurfaceHi; bd = Theme.Mix(Theme.Border, Theme.Accent, 0.28f); fg = Theme.AccentText; }
                    break;
                default:
                    if (!Enabled) { bg1 = Theme.DisabledBg; bd = Theme.Border; fg = Theme.DisabledText; }
                    else if (_pressed) { bg1 = Theme.Mix(Theme.Card, Theme.Accent, 0.09f); bd = Theme.Mix(Theme.Border, Theme.Accent, 0.52f); fg = Theme.AccentText; }
                    else if (_hover) { bg1 = Theme.Mix(Theme.Card, Theme.Accent, 0.14f); bd = Theme.Mix(Theme.Border, Theme.Accent, 0.56f); fg = Theme.AccentText; }
                    else { bg1 = Theme.SurfaceHi; bd = Theme.Mix(Theme.Border, Theme.Accent, 0.30f); fg = Theme.AccentText; }
                    break;
            }
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            if (PaintBackdrop != null)
            {
                try { PaintBackdrop(g, ClientRectangle); }
                catch (Exception) { try { g.Clear(BackColor); } catch (Exception) { } }
            }
            else g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 1f || h <= 1f) return;

            float ho = Math.Max(0f, Math.Min(1.25f, _hoverS.Value));
            float pr = Math.Max(0f, Math.Min(1.20f, _pressS.Value));
            // Only the pill surface deforms: hover lifts ~1.1px and grows ~1.2%; press squishes X ~+2.6%, Y ~-5.2% around its bottom edge.
            float scaleX = 1f + 0.012f * ho + 0.026f * pr;
            float scaleY = 1f + 0.010f * ho - 0.052f * pr;
            float offY = -1.1f * ho + 0.55f * pr;
            // Safe inset: leaves room for lift, squash, spring overshoot and shadow so nothing is ever clipped by the control bounds.
            RectangleF r = new RectangleF(1.5f, 4.2f, w - 3f, h - 12.2f);
            if (r.Height < 8f) return;
            float cy = r.Y + r.Height / 2f;          // fixed visual centre shared by pill (at rest) and label
            float anchorX = w / 2f;
            float anchorY = r.Y + r.Height;          // bottom edge: press squashes toward it, hover lifts from it

            Color bg1, bg2, bd, fg, shadow;
            bool gradient;
            Resolve(out bg1, out bg2, out bd, out fg, out gradient, out shadow);

            // ---- 1) Pill surface (transform applies to background/shadow/border only) ----
            GraphicsState st = g.Save();
            g.TranslateTransform(anchorX, anchorY + offY);
            g.ScaleTransform(scaleX, scaleY);
            g.TranslateTransform(-anchorX, -anchorY);
            if (shadow.A > 0 && Enabled)
            {
                Theme.FillRound(g, new RectangleF(r.X + 1f, r.Y + 3.0f + 1.2f * ho, r.Width - 2f, r.Height), _radius, Theme.Alpha(shadow, (int)(30 + 16 * ho)));
                Theme.FillRound(g, new RectangleF(r.X + 2f, r.Y + 5.0f + 1.6f * ho, r.Width - 4f, r.Height), _radius, Theme.Alpha(shadow, (int)(16 + 9 * ho)));
            }
            if (gradient) Theme.FillRoundGradient(g, r, _radius, bg1, bg2, 18f);
            else if (bg1.A > 0) Theme.FillRound(g, r, _radius, bg1);
            if (bd.A > 0) Theme.StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), _radius, bd, 1f);
            if (_loading)
            {
                int pa = 16 + (int)(14 * (0.5 + 0.5 * Math.Sin(Animator.Time * 6.0)));
                Theme.FillRound(g, new RectangleF(r.X + 1f, r.Y + 1f, r.Width - 2f, r.Height - 2f), Math.Max(2f, _radius - 1f), Color.FromArgb(pa, 255, 255, 255));
            }
            if (Focused && ShowFocusCues)
            {
                Theme.StrokeRound(g, new RectangleF(r.X + 1.5f, r.Y + 1.5f, r.Width - 3f, r.Height - 3f), Math.Max(2f, _radius - 1f), Theme.Alpha(Theme.Accent, 150), 1.3f);
            }
            g.Restore(st);

            // ---- 2) Label + icon: drawn in untransformed space at the fixed visual centre (no scale, no lift, no bounce) ----
            Font f = Theme.F(_fontSize, FontStyle.Bold);
            SizeF ts = string.IsNullOrEmpty(Text) ? SizeF.Empty : Theme.Measure(g, Text, f);
            float tw = ts.Width;
            float isz = (_icon == IconKind.None && !_loading) ? 0f : 15f;
            float gap = (tw > 0f && isz > 0f) ? 6f : 0f;
            float total = tw + isz + gap;
            float x = (w - total) / 2f;
            float ty = cy - ts.Height / 2f;
            if (_loading && isz > 0f) DrawSpinner(g, x + isz / 2f, cy, isz, fg);
            else if (isz > 0f) IconArtist.Draw(g, _icon, new RectangleF(x, cy - isz / 2f, isz, isz), fg, 2.0f);
            if (tw > 0f) Theme.Draw(g, Text, f, fg, x + isz + gap, ty);
        }

        /// <summary>Rotating arc shown in the icon slot while Loading is true; becomes a static partial arc when motion is reduced.</summary>
        private static void DrawSpinner(Graphics g, float cx, float cy, float size, Color color)
        {
            float r = size * 0.40f;
            using (Pen track = new Pen(Color.FromArgb(72, color), 2.0f))
            {
                track.StartCap = LineCap.Round; track.EndCap = LineCap.Round;
                g.DrawArc(track, cx - r, cy - r, r * 2f, r * 2f, 0f, 360f);
            }
            float angle = Animator.Reduced ? 35f : (float)((Animator.Time * 320.0) % 360.0);
            using (Pen arc = new Pen(color, 2.3f))
            {
                arc.StartCap = LineCap.Round; arc.EndCap = LineCap.Round;
                g.DrawArc(arc, cx - r, cy - r, r * 2f, r * 2f, angle, 105f);
            }
        }
    }

    /// <summary>Square icon-only button (window chrome, steppers) with soft hover/press feedback.</summary>
    internal sealed class IconButton : Button, IThemeAware
    {
        private bool _pressed;
        private IconKind _icon = IconKind.Close;
        private float _iconSize = 16f;
        private float _radius = 8f;
        private Color _normalIcon = Color.Empty;
        private Color _hoverBack = Color.Empty;
        private Color _hoverIcon = Color.Empty;
        private Color _pressedBack = Color.Empty;
        private bool _dangerHover;
        private SurfaceKind _surface = SurfaceKind.Card;
        private SpringFloat _hoverS, _pressS;
        private bool _animOn;

        public IconButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Card;
            Font = Theme.Native(12f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Size = Theme.R(36, 30);
            Animator.Frame += OnFrame;
        }

        public IconKind Icon { get { return _icon; } set { _icon = value; Invalidate(); } }
        public float IconSize { get { return _iconSize; } set { _iconSize = value; Invalidate(); } }
        public float Radius { get { return _radius; } set { _radius = value; Invalidate(); } }
        public Color NormalIcon { get { return _normalIcon; } set { _normalIcon = value; Invalidate(); } }
        public Color HoverBack { get { return _hoverBack; } set { _hoverBack = value; Invalidate(); } }
        public Color HoverIcon { get { return _hoverIcon; } set { _hoverIcon = value; Invalidate(); } }
        public Color PressedBack { get { return _pressedBack; } set { _pressedBack = value; Invalidate(); } }
        public bool DangerHover { get { return _dangerHover; } set { _dangerHover = value; Invalidate(); } }
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        public void ApplyTheme()
        {
            BackColor = Theme.SurfaceColor(_surface);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Animator.Frame -= OnFrame;
            base.Dispose(disposing);
        }

        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); _pressed = false; _hoverS.Snap(0f); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e)
        {
            if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f); _animOn = true; Invalidate(); base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            _pressed = false;
            if (Animator.Reduced) { _hoverS.Snap(0f); _pressS.Snap(0f); } else { _hoverS.MoveTo(0f); _pressS.MoveTo(0f); }
            _animOn = true; Invalidate(); base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left) { _pressed = true; if (Animator.Reduced) _pressS.Snap(1f); else _pressS.MoveTo(1f); _animOn = true; Invalidate(); }
            base.OnMouseDown(mevent);
        }
        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            if (_pressed) { _pressed = false; if (Animator.Reduced) _pressS.Snap(0f); else _pressS.MoveTo(0f); _animOn = true; Invalidate(); }
            base.OnMouseUp(mevent);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_hoverS.Update(dt, 340f, 17f)) moving = true;
                if (_pressS.Update(dt, 560f, 16f)) moving = true;
            }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 1f || h <= 1f) return;
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            float pr = Math.Max(0f, Math.Min(1f, _pressS.Value));
            float sc = 1f - 0.06f * pr;
            GraphicsState st = g.Save();
            g.TranslateTransform(w / 2f, h / 2f); g.ScaleTransform(sc, sc); g.TranslateTransform(-w / 2f, -h / 2f);
            Color iconColor = _normalIcon.A > 0 ? _normalIcon : Theme.TextSoft;
            if (!Enabled) iconColor = Theme.DisabledText;
            else if (ho > 0.01f || pr > 0.01f)
            {
                Color hb;
                if (_dangerHover) hb = Theme.CloseHover;
                else if (_hoverBack.A > 0) hb = _hoverBack;
                else hb = Theme.SurfaceHi;
                int a = (int)(255 * Math.Min(1f, Math.Max(ho, pr)));
                Theme.FillRound(g, new RectangleF(0f, 0f, w, h), _radius, Color.FromArgb(a, hb));
                Color hi = _hoverIcon.A > 0 ? _hoverIcon : (_dangerHover ? Color.White : Theme.Text);
                if (_dangerHover) iconColor = Color.White;
                else if (hi.A > 150) iconColor = Theme.Mix(iconColor, hi, Math.Min(1f, Math.Max(ho, pr)));
            }
            float s = Math.Min(_iconSize, Math.Min(w, h) - 4f);
            IconArtist.Draw(g, _icon, new RectangleF((w - s) / 2f, (h - s) / 2f, s, s), iconColor, 1.8f);
            if (Focused && ShowFocusCues && Enabled) Theme.StrokeRound(g, new RectangleF(1f, 1f, w - 2f, h - 2f), Math.Max(2f, _radius - 1f), Theme.Alpha(Theme.Accent, 140), 1.2f);
            g.Restore(st);
        }
    }

    /// <summary>Owner-drawn toggle switch on CheckBox (native UIA toggle + Space key) with a springy thumb.</summary>
    internal sealed class ToggleSwitch : CheckBox, IThemeAware
    {
        private bool _hover;
        private Color _onColor = Color.Empty;
        private bool _warningStyle;
        private SurfaceKind _surface = SurfaceKind.Card;
        private SpringFloat _pos;
        private SpringFloat _hoverS;
        private bool _animOn;

        public ToggleSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = false;
            Size = Theme.R(46, 26);
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
            Animator.Frame += OnFrame;
        }

        public Color OnColor { get { return _onColor; } set { _onColor = value; Invalidate(); } }
        public bool WarningStyle { get { return _warningStyle; } set { _warningStyle = value; Invalidate(); } }
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        public void ApplyTheme()
        {
            BackColor = Theme.SurfaceColor(_surface);
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Animator.Frame -= OnFrame;
            base.Dispose(disposing);
        }

        private Color EffectiveOn() { return _warningStyle ? Theme.Warning : (_onColor.A > 0 ? _onColor : Theme.Accent); }

        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            float target = Checked ? 1f : 0f;
            if (Animator.Reduced || !Visible) _pos.Snap(target); else _pos.MoveTo(target);
            _animOn = true;
            Invalidate();
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            _pos.Snap(Checked ? 1f : 0f);
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) _pos.Snap(Checked ? 1f : 0f);
        }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; _animOn = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _animOn = true; Invalidate(); base.OnMouseLeave(e); }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_pos.Update(dt, 330f, 16f)) moving = true;
                if (_hoverS.Update(dt, 320f, 20f)) moving = true;
            }
            else { _pos.Snap(Checked ? 1f : 0f); _hoverS.Snap(_hover ? 1f : 0f); }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f) return;
            if (!Visible || Animator.Reduced) _hoverS.Snap(_hover ? 1f : 0f);
            float kRaw = _pos.Value;
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            float k = Math.Max(0f, Math.Min(1f, kRaw));
            Color on = EffectiveOn();
            RectangleF track = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            float tr = (h - 1f) / 2f;
            Color tb;
            if (!Enabled) tb = Theme.Mix(Theme.TrackOff, on, k * 0.55f);
            else tb = Theme.Mix(Theme.TrackOff, on, k);
            if (Enabled && ho > 0.01f && k < 0.5f) tb = Theme.Mix(tb, Theme.Muted, 0.16f * ho);
            Theme.FillRound(g, track, tr, tb);
            if (k < 0.6f) Theme.StrokeRound(g, track, tr, Theme.Alpha(Theme.Muted, (int)(54 * (1f - k))), 1f);
            float kr = (h - 2f) / 2f - 4f;
            float leftX = 4f + kr;
            float rightX = w - 4f - kr;
            float kx = leftX + (rightX - leftX) * Math.Max(-0.18f, Math.Min(1.18f, kRaw));
            float ky = h / 2f;
            Theme.Circle(g, kx, ky + 1.2f, kr + 0.6f, Color.FromArgb(26, Theme.ShadowColor));
            Theme.Circle(g, kx, ky, kr, Enabled ? Theme.Knob : Theme.Mix(Theme.Knob, Theme.DisabledBg, 0.4f));
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(-1.5f, -1.5f, w + 3f, h + 3f), (h + 3f) / 2f, Theme.Alpha(Theme.Accent, 150), 1.4f);
        }
    }

    /// <summary>Sidebar navigation entry with spring hover tint.</summary>
    internal sealed class NavButton : Button, IThemeAware
    {
        private bool _hover;
        private bool _selected;
        private IconKind _icon = IconKind.Gauge;
        private SpringFloat _hoverS;
        private bool _animOn;

        public NavButton()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Sidebar;
            Font = Theme.Native(13.5f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Size = Theme.R(172, 42);
            Animator.Frame += OnFrame;
        }

        public bool Selected { get { return _selected; } set { if (_selected != value) { _selected = value; Font = Theme.Native(13.5f, value ? FontStyle.Bold : FontStyle.Regular); Invalidate(); } } }
        public IconKind Icon { get { return _icon; } set { _icon = value; Invalidate(); } }

        public void ApplyTheme() { BackColor = Theme.Sidebar; Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f); _animOn = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; if (Animator.Reduced) _hoverS.Snap(0f); else _hoverS.MoveTo(0f); _animOn = true; Invalidate(); base.OnMouseLeave(e); }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced) moving = _hoverS.Update(dt, 340f, 17f);
            else _hoverS.Snap(_hover ? 1f : 0f);
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 2f || h <= 2f) return;
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            RectangleF r = new RectangleF(0f, 0f, w, h);
            if (_selected)
            {
                Theme.FillRound(g, r, 12f, Theme.SelectedBg);
                Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 12f, Theme.SelectedBorder, 1f);
            }
            else if (ho > 0.01f)
            {
                Theme.FillRound(g, r, 12f, Theme.Alpha(Theme.Mix(Theme.Sidebar, Theme.Accent, 0.10f), (int)(255 * ho)));
            }
            Color ic = _selected ? Theme.AccentText : Theme.Mix(Theme.Muted, Theme.Text, 0.35f * ho);
            Color tc = _selected ? Theme.Text : Theme.Mix(Theme.TextSoft, Theme.Text, 0.5f * ho);
            IconArtist.Draw(g, _icon, new RectangleF(15f, (h - 18f) / 2f, 18f, 18f), ic, 1.8f);
            Font f = Theme.F(13.5f, _selected ? FontStyle.Bold : FontStyle.Regular);
            SizeF ts = Theme.Measure(g, Text, f);
            Theme.Draw(g, Text, f, tc, 43f, (h - ts.Height) / 2f);
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(1.5f, 1.5f, w - 3f, h - 3f), 10.5f, Theme.Alpha(Theme.Accent, 140), 1.2f);
        }
    }

    /// <summary>Radio-card used for the trigger-mode selector (real RadioButton for keyboard + grouping).</summary>
    internal sealed class OptionCard : RadioButton, IThemeAware
    {
        private bool _hover;
        private SpringFloat _hoverS;
        private SpringFloat _selS;
        private bool _animOn;
        private string _title = "";
        private string _desc = "";

        public OptionCard()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = false;
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.RadioButton;
            Size = Theme.R(560, 54);
            Animator.Frame += OnFrame;
        }

        public string Title { get { return _title; } set { _title = value ?? ""; Text = _title; AccessibleName = _title; Invalidate(); } }
        public string Desc { get { return _desc; } set { _desc = value ?? ""; AccessibleDescription = _desc; Invalidate(); } }
        public void ApplyTheme() { BackColor = Theme.Card; Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }
        protected override void OnCheckedChanged(EventArgs e)
        {
            base.OnCheckedChanged(e);
            float target = Checked ? 1f : 0f;
            if (Animator.Reduced || !Visible) _selS.Snap(target); else _selS.MoveTo(target);
            _animOn = true; Invalidate();
        }
        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible) { _hoverS.Snap(0f); _selS.Snap(Checked ? 1f : 0f); _animOn = false; }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true; if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f);
            _animOn = true; Invalidate(); base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false; if (Animator.Reduced) _hoverS.Snap(0f); else _hoverS.MoveTo(0f);
            _animOn = true; Invalidate(); base.OnMouseLeave(e);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_hoverS.Update(dt, 340f, 18f)) moving = true;
                if (_selS.Update(dt, 420f, 16f)) moving = true;
            }
            else { _hoverS.Snap(_hover ? 1f : 0f); _selS.Snap(Checked ? 1f : 0f); }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 2f || h <= 2f) return;
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            float selRaw = _selS.Value;
            float sel = Math.Max(0f, Math.Min(1f, selRaw));
            Color bg = Theme.Mix(Theme.Mix(Theme.Surface, Theme.RowHover, ho), Theme.SelectedBg, sel);
            Color bd = Theme.Mix(Theme.Mix(Theme.Border, Theme.BorderHi, ho), Theme.SelectedBorder, sel);
            RectangleF r = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            Theme.FillRound(g, r, 12f, bg);
            Theme.StrokeRound(g, r, 12f, bd, 1f + 0.4f * sel);
            float cx = 22f;
            float cy = h / 2f;
            Color rc = Theme.Mix(Theme.Mix(Theme.Dim, Theme.TextSoft, ho), Theme.Accent, sel);
            using (Pen p = new Pen(rc, 1.6f)) g.DrawEllipse(p, cx - 7.6f, cy - 7.6f, 15.2f, 15.2f);
            if (selRaw > 0.01f) Theme.Circle(g, cx, cy, 3.9f * Math.Min(1.08f, selRaw), Color.FromArgb((int)(255 * Math.Min(1f, selRaw)), Theme.Accent));
            float tx = 40f;
            Font tf = Theme.F(13f, FontStyle.Bold);
            Font df = Theme.F(11.3f, FontStyle.Regular);
            bool twoLines = !string.IsNullOrEmpty(_desc);
            if (twoLines)
            {
                float blockH = 19f + 17f;
                float top = (h - blockH) / 2f;
                Theme.Draw(g, _title, tf, Theme.Mix(Theme.TextSoft, Theme.Text, sel), tx, top - 1f);
                Theme.DrawEllipsis(g, _desc, df, Theme.Muted, new RectangleF(tx, top + 19f, w - tx - 14f, 16f), StringAlignment.Near);
            }
            else
            {
                SizeF ts = Theme.Measure(g, _title, tf);
                Theme.Draw(g, _title, tf, Theme.Mix(Theme.TextSoft, Theme.Text, sel), tx, (h - ts.Height) / 2f);
            }
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(2f, 2f, w - 4f, h - 4f), 10f, Theme.Alpha(Theme.Accent, 120), 1f);
        }
    }

    /// <summary>Custom - value + stepper with unit suffix and clamped range.</summary>
    internal sealed class Stepper : Control, IThemeAware
    {
        private readonly IconButton _minus;
        private readonly IconButton _plus;
        private int _value;
        private int _min;
        private int _max = 100;
        private int _step = 1;
        private string _unit = "";
        private string _fieldName = "";

        public event EventHandler ValueChanged;

        public Stepper()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            TabStop = false;
            Size = Theme.R(176, 34);
            _minus = CreateStepButton(IconKind.Minus);
            _minus.Click += delegate { StepBy(-_step); };
            _plus = CreateStepButton(IconKind.Plus);
            _plus.Click += delegate { StepBy(_step); };
            Controls.Add(_minus);
            Controls.Add(_plus);
            LayoutButtons();
        }

        private IconButton CreateStepButton(IconKind icon)
        {
            IconButton b = new IconButton();
            b.Icon = icon;
            b.IconSize = 13f;
            b.Surface = SurfaceKind.Surface;
            b.Radius = 7f;
            b.Size = Theme.R(30, 30);
            return b;
        }

        public void ApplyTheme() { BackColor = Theme.Card; Invalidate(); }

        public int MinValue { get { return _min; } set { _min = value; } }
        public int MaxValue { get { return _max; } set { _max = value; } }
        public int StepSize { get { return _step; } set { _step = Math.Max(1, value); } }
        public string Unit { get { return _unit; } set { _unit = value ?? ""; RefreshAccessible(); Invalidate(); } }
        public string FieldName
        {
            get { return _fieldName; }
            set
            {
                _fieldName = value ?? "";
                _minus.AccessibleName = "减少：" + _fieldName;
                _minus.Text = _minus.AccessibleName;
                _plus.AccessibleName = "增加：" + _fieldName;
                _plus.Text = _plus.AccessibleName;
                RefreshAccessible();
            }
        }

        public int Value { get { return _value; } set { SetValueInternal(value, true); } }
        public void SetValueSilent(int value) { SetValueInternal(value, false); }

        private void StepBy(int delta) { if (!Enabled) return; SetValueInternal(_value + delta, true); }

        protected override void OnEnabledChanged(EventArgs e)
        {
            base.OnEnabledChanged(e);
            bool en = Enabled;
            if (_minus != null) _minus.Enabled = en;
            if (_plus != null) _plus.Enabled = en;
            Invalidate();
        }

        private void SetValueInternal(int value, bool raise)
        {
            if (value < _min) value = _min;
            if (value > _max) value = _max;
            if (value == _value) return;
            _value = value;
            RefreshAccessible();
            Invalidate();
            if (raise)
            {
                EventHandler h = ValueChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        private string DisplayValue()
        {
            if (string.IsNullOrEmpty(_unit)) return _value.ToString();
            if (_unit == "%") return _value.ToString() + "%";
            return _value.ToString() + " " + _unit;
        }

        private void RefreshAccessible()
        {
            string name = string.IsNullOrEmpty(_fieldName) ? "数值" : _fieldName;
            AccessibleName = name + "：" + DisplayValue();
            AccessibleDescription = "使用加减按钮调整，范围 " + _min + " 到 " + _max;
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutButtons(); }

        private void LayoutButtons()
        {
            if (_minus == null || _plus == null) return;
            int bw = Theme.Px(30);
            int bh = Theme.Px(30);
            int by = Math.Max(0, (ClientSize.Height - bh) / 2);
            _minus.Bounds = new Rectangle(Theme.Px(2), by, bw, bh);
            _plus.Bounds = new Rectangle(Math.Max(Theme.Px(2), ClientSize.Width - Theme.Px(2) - bw), by, bw, bh);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f) return;
            bool en = Enabled;
            RectangleF r = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            Theme.FillRound(g, r, 10f, en ? Theme.Input : Theme.DisabledBg);
            Theme.StrokeRound(g, r, 10f, en ? Theme.BorderHi : Theme.Border, 1f);
            Font nf = Theme.F(13.5f, FontStyle.Bold);
            string num = _value.ToString();
            string unit = _unit;
            SizeF ns = Theme.Measure(g, num, nf);
            float total = ns.Width;
            Font uf = Theme.F(11f, FontStyle.Regular);
            SizeF us = SizeF.Empty;
            float gap = 0f;
            if (!string.IsNullOrEmpty(unit))
            {
                us = Theme.Measure(g, unit, uf);
                gap = unit == "%" ? 1f : 3f;
                total += gap + us.Width;
            }
            float x = (w - total) / 2f;
            Theme.Draw(g, num, nf, en ? Theme.Text : Theme.DisabledText, x, (h - ns.Height) / 2f);
            if (!string.IsNullOrEmpty(unit)) Theme.Draw(g, unit, uf, en ? Theme.Muted : Theme.Dim, x + ns.Width + gap, (h - us.Height) / 2f + 2.2f);
        }
    }

    /// <summary>Multiline TextBox that paints a placeholder when empty and unfocused.</summary>
    internal sealed class PlaceholderTextBox : TextBox
    {
        private const int WM_PAINT = 0x000F;
        public string Placeholder = "";

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_PAINT && Text.Length == 0 && !Focused && !string.IsNullOrEmpty(Placeholder))
            {
                try
                {
                    using (Graphics g = Graphics.FromHwnd(Handle))
                    {
                        Rectangle rc = new Rectangle(1, 1, Math.Max(10, Width - 3), Math.Max(10, Height - 2));
                        TextRenderer.DrawText(g, Placeholder, Font, rc, Theme.Dim, TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                    }
                }
                catch (Exception) { }
            }
        }
    }

    /// <summary>Rounded wrapper around a native multiline TextBox (keeps UIA Edit control and IME support).</summary>
    internal sealed class DarkTextBox : Control, IThemeAware
    {
        private readonly PlaceholderTextBox _box;

        public event EventHandler ValueChanged;

        public DarkTextBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Card;
            TabStop = false;
            Size = Theme.R(400, 84);
            _box = new PlaceholderTextBox();
            _box.BorderStyle = BorderStyle.None;
            _box.BackColor = Theme.Input;
            _box.ForeColor = Theme.Text;
            _box.Font = Theme.Native(12.5f, FontStyle.Regular);
            _box.Multiline = true;
            _box.WordWrap = true;
            _box.AcceptsReturn = true;
            _box.ScrollBars = ScrollBars.None;
            _box.ShortcutsEnabled = true;
            _box.MaxLength = 4000;
            _box.TabStop = true;
            _box.TextChanged += delegate { Invalidate(); OnValueChanged(); };
            _box.GotFocus += delegate { Invalidate(); };
            _box.LostFocus += delegate { Invalidate(); };
            Controls.Add(_box);
            LayoutBox();
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Card;
            _box.BackColor = Theme.Input;
            _box.ForeColor = Theme.Text;
            Invalidate();
        }

        public TextBox Inner { get { return _box; } }
        public string Placeholder { get { return _box.Placeholder; } set { _box.Placeholder = value ?? ""; _box.Invalidate(); } }

        public override string Text
        {
            get { return _box.Text; }
            set { _box.Text = value ?? ""; }
        }

        public void SetTextSilent(string value) { _box.Text = value ?? ""; }

        public void SetAccessibleLabel(string label)
        {
            AccessibleName = label;
            _box.AccessibleName = label;
            AccessibleRole = AccessibleRole.Grouping;
        }

        private void OnValueChanged()
        {
            EventHandler h = ValueChanged;
            if (h != null) h(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutBox(); }

        private void LayoutBox()
        {
            if (_box == null) return;
            int padX = Theme.Px(11);
            int padY = Theme.Px(9);
            _box.Bounds = new Rectangle(padX, padY, Math.Max(12, ClientSize.Width - padX * 2), Math.Max(12, ClientSize.Height - padY - Theme.Px(8)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f) return;
            RectangleF r = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            Theme.FillRound(g, r, 10f, Theme.Input);
            Theme.StrokeRound(g, r, 10f, _box.Focused ? Theme.Mix(Theme.Border, Theme.Accent, 0.72f) : Theme.BorderHi, _box.Focused ? 1.4f : 1f);
        }
    }

    /// <summary>
    /// Small themed checkbox used in the update prompt (16px square + inline muted hint). Keeps native CheckBox
    /// keyboard/UIA toggle behavior (Space, TogglePattern) while painting the same visual language as the app.
    /// </summary>
    internal sealed class MiniCheckBox : CheckBox, IThemeAware
    {
        private bool _hover;

        public MiniCheckBox()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = false;
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Font = Theme.Native(11.2f, FontStyle.Regular);
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.CheckButton;
        }

        /// <summary>Optional muted explanatory text drawn after the label. Kept visual only; set AccessibleDescription on the control.</summary>
        public string Hint { get; set; }

        public void ApplyTheme()
        {
            BackColor = Theme.Card;
            ForeColor = Theme.Text;
            Invalidate();
        }

        protected override void OnCheckedChanged(EventArgs e) { base.OnCheckedChanged(e); Invalidate(); }
        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        protected override void OnPaint(PaintEventArgs pevent)
        {
            Graphics g = pevent.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f) return;

            float boxY = (float)Math.Round((h - 16f) / 2f);
            RectangleF box = new RectangleF(0.5f, boxY + 0.5f, 15f, 15f);
            if (Checked)
            {
                Theme.FillRoundGradient(g, new RectangleF(0.5f, boxY + 0.5f, 15f, 15f), 4f, Theme.PrimaryFrom, Theme.PrimaryTo, 0f);
            }
            else
            {
                Theme.FillRound(g, box, 4f, Theme.Input);
                Theme.StrokeRound(g, box, 4f, _hover ? Theme.Accent : Theme.BorderHi, 1.2f);
            }
            if (Checked)
            {
                using (Pen p = new Pen(Theme.PrimaryFg, 1.9f))
                {
                    p.StartCap = LineCap.Round;
                    p.EndCap = LineCap.Round;
                    p.LineJoin = LineJoin.Round;
                    g.DrawLines(p, new PointF[]
                    {
                        new PointF(4.2f, boxY + 8.4f),
                        new PointF(6.9f, boxY + 11.1f),
                        new PointF(11.8f, boxY + 5.5f)
                    });
                }
            }

            Font f = Theme.F(11.2f, FontStyle.Regular);
            string label = Text ?? "";
            SizeF ts = Theme.Measure(g, label, f);
            Theme.Draw(g, label, f, Enabled ? Theme.Text : Theme.DisabledText, 24f, (h - ts.Height) / 2f);

            if (!string.IsNullOrEmpty(Hint))
            {
                Font hf = Theme.F(9.9f, FontStyle.Regular);
                SizeF hs = Theme.Measure(g, Hint, hf);
                float hx = 24f + ts.Width + 10f;
                RectangleF hr = new RectangleF(hx, (h - hs.Height) / 2f - 0.2f, Math.Max(10f, w - hx - 2f), Math.Max(14f, hs.Height + 2f));
                Theme.DrawEllipsis(g, Hint, hf, Enabled ? Theme.Muted : Theme.Dim, hr, StringAlignment.Near);
            }

            if (Focused && ShowFocusCues)
                Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 5f, Theme.Alpha(Theme.Accent, 150), 1f);
        }
    }

    /// <summary>Double-buffered panel used for page hosting and custom scroll viewports.</summary>
    internal sealed class BufferedPanel : Panel, IThemeAware
    {
        private SurfaceKind _surface = SurfaceKind.Bg;
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        public BufferedPanel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            BackColor = Theme.Bg;
        }

        public void ApplyTheme() { BackColor = Theme.SurfaceColor(_surface); Invalidate(); }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(BackColor)) e.Graphics.FillRectangle(b, ClientRectangle);
        }
    }
}
