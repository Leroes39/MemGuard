using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MemGuard.UI
{
    /// <summary>Segmented pill control with a spring-animated sliding selection (used for 简洁 / 专业).</summary>
    internal sealed class SegmentedSwitch : Control, IThemeAware
    {
        private string[] _options = new string[0];
        private int _selected;
        private SpringFloat _pos;
        private SpringFloat _hoverS;
        private bool _hover;
        private bool _animOn;
        private SurfaceKind _surface = SurfaceKind.Bg;

        public event EventHandler SelectedIndexChanged;

        public SegmentedSwitch()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.Grouping;
            Size = Theme.R(150, 30);
            Animator.Frame += OnFrame;
        }

        public string[] Options { get { return _options; } set { _options = value ?? new string[0]; RefreshAccessible(); Invalidate(); } }
        public int SelectedIndex { get { return _selected; } set { SetSelected(value, true); } }
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        public void RefreshAccessible()
        {
            AccessibleName = "界面模式：" + string.Join(" / ", _options);
            AccessibleDescription = "切换简洁模式与专业模式，立即生效并保存";
        }

        public void ApplyTheme() { BackColor = Theme.SurfaceColor(_surface); Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }

        public void SetSelected(int index, bool animate)
        {
            if (_options.Length == 0) return;
            if (index < 0) index = 0;
            if (index > _options.Length - 1) index = _options.Length - 1;
            bool changed = index != _selected;
            _selected = index;
            if (!Visible || Animator.Reduced || !animate) _pos.Snap(index);
            else if (Math.Abs(_pos.Target - index) > 0.001f) _pos.MoveTo(index);
            _animOn = true;
            Invalidate();
            if (changed)
            {
                EventHandler h = SelectedIndexChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); _pos.Snap(_selected); }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if (!Visible) _pos.Snap(_selected); }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            bool over = new RectangleF(0, 0, ClientSize.Width, ClientSize.Height).Contains(e.X, e.Y);
            if (over != _hover) { _hover = over; _animOn = true; Invalidate(); }
            base.OnMouseMove(e);
        }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _animOn = true; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _options.Length > 0)
            {
                Focus();
                float w = ClientSize.Width / Theme.S;
                float pad = 3f;
                float segW = (w - pad * 2f) / _options.Length;
                int idx = (int)((e.X / Theme.S - pad) / segW);
                if (idx < 0) idx = 0; if (idx >= _options.Length) idx = _options.Length - 1;
                SetSelected(idx, true);
            }
            base.OnMouseDown(e);
        }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) { SetSelected(_selected - 1, true); e.Handled = true; return; }
            if (e.KeyCode == Keys.Right) { SetSelected(_selected + 1, true); e.Handled = true; return; }
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { SetSelected(_selected + 1, true); e.Handled = true; return; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_pos.Update(dt, 380f, 16f)) moving = true;
                if (_hoverS.Update(dt, 340f, 18f)) moving = true;
            }
            else { _pos.Snap(_selected); _hoverS.Snap(0f); }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f || _options.Length == 0) return;
            if (!Visible || Animator.Reduced) _pos.Snap(_selected);
            float pad = 3f;
            float trackR = (h - 1f) / 2f;
            RectangleF track = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            Color tb = Theme.Mix(Theme.SurfaceColor(_surface), Theme.Accent, 0.09f);
            Theme.FillRound(g, track, trackR, tb);
            Theme.StrokeRound(g, track, trackR, Theme.Mix(Theme.SurfaceColor(_surface), Theme.Accent, 0.28f), 1f);
            float segW = (w - pad * 2f) / _options.Length;
            float pos = Math.Max(0f, Math.Min(_options.Length - 1f, _pos.Value));
            RectangleF pill = new RectangleF(pad + pos * segW, pad, segW, h - pad * 2f);
            Color p1 = Theme.Mix(Theme.Accent, Color.White, 0.05f);
            Color p2 = Theme.Mix(Theme.Accent, Theme.Accent2, 0.42f);
            Theme.FillRound(g, new RectangleF(pill.X + 0.5f, pill.Y + 1.2f, pill.Width, pill.Height), (h - pad * 2f) / 2f, Theme.Alpha(Theme.Accent, 44));
            Theme.FillRoundGradient(g, pill, (h - pad * 2f) / 2f, p1, p2, 15f);
            Font f = Theme.F(11.8f, FontStyle.Bold);
            for (int i = 0; i < _options.Length; i++)
            {
                float cx = pad + segW * i + segW / 2f;
                float near = Math.Max(0f, 1f - Math.Abs(pos - i));
                Color tc = Theme.Mix(Theme.TextSoft, Theme.OnAccent, near);
                SizeF ts = Theme.Measure(g, _options[i], f);
                Theme.Draw(g, _options[i], f, tc, cx - ts.Width / 2f, (h - ts.Height) / 2f);
            }
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(1.5f, 1.5f, w - 3f, h - 3f), Math.Max(2f, trackR - 1f), Theme.Alpha(Theme.Accent, 140), 1.2f);
        }
    }

    /// <summary>Circular colour preset swatch with bounce feedback; used on the simple home and in settings.</summary>
    internal sealed class ThemeSwatch : Control, IThemeAware
    {
        public string ThemeId;
        public string DisplayName;
        private bool _selected;
        private bool _hover;
        private SpringFloat _pop;
        private SpringFloat _hoverS;
        private bool _animOn;
        private SurfaceKind _surface = SurfaceKind.Card;

        public event EventHandler Picked;

        public ThemeSwatch(string themeId)
        {
            ThemePalette p = Theme.GetPalette(themeId);
            ThemeId = p.Id;
            DisplayName = p.Name;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Theme.Card;
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.RadioButton;
            AccessibleName = "主题：" + p.Name;
            AccessibleDescription = "切换到" + p.Name + "主题并立即保存";
            Size = Theme.R(96, 80);
            Animator.Frame += OnFrame;
        }

        public bool Selected
        {
            get { return _selected; }
            set
            {
                if (_selected == value) return;
                _selected = value;
                if (value) { _pop.Value = 0f; _pop.Velocity = 0f; _pop.MoveTo(1f); _animOn = true; }
                else { _pop.Snap(0f); }
                Invalidate();
            }
        }
        public SurfaceKind Surface { get { return _surface; } set { _surface = value; BackColor = Theme.SurfaceColor(value); Invalidate(); } }

        public void ApplyTheme() { BackColor = Theme.SurfaceColor(_surface); Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f); _animOn = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; if (Animator.Reduced) _hoverS.Snap(0f); else _hoverS.MoveTo(0f); _animOn = true; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); if (e.Button == MouseButtons.Left) Fire(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) { Fire(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

        private void Fire()
        {
            EventHandler h = Picked;
            if (h != null) h(this, EventArgs.Empty);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_pop.Update(dt, 420f, 14.5f)) moving = true;
                if (_hoverS.Update(dt, 330f, 17f)) moving = true;
            }
            else { _pop.Snap(_selected ? 1f : 0f); _hoverS.Snap(_hover ? 1f : 0f); }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 6f || h <= 6f) return;
            ThemePalette p = Theme.GetPalette(ThemeId);
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            float pop = _pop.Value;
            float scale = 1f + 0.15f * Math.Max(0f, Math.Min(1.35f, pop));
            if (Animator.Reduced) scale = 1f;
            float cx = w / 2f;
            float cy = 29f - ho * 1.6f;
            float rad = 18.2f;
            g.TranslateTransform(cx, cy); g.ScaleTransform(scale, scale); g.TranslateTransform(-cx, -cy);
            // soft coloured shadow
            Theme.Circle(g, cx, cy + 2.2f, rad + 1.2f, Theme.Alpha(p.Accent, (int)(40 + 24 * ho)));
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - rad, cy - rad, rad * 2f, rad * 2f);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(cx - rad, cy - rad, rad * 2f, rad * 2f + 1f), p.Accent, p.Accent2, 42f))
                {
                    g.FillPath(lb, gp);
                }
                // little sparkle: three dots in accent3 / white tones
                Theme.Circle(g, cx + rad * 0.34f, cy - rad * 0.30f, rad * 0.20f, Color.FromArgb(190, Color.White));
                Theme.Circle(g, cx - rad * 0.36f, cy + rad * 0.34f, rad * 0.14f, Color.FromArgb(150, p.Accent3));
                Theme.Circle(g, cx + rad * 0.16f, cy + rad * 0.42f, rad * 0.10f, Color.FromArgb(150, Color.White));
            }
            if (_selected)
            {
                using (Pen pen = new Pen(Theme.AccentText, 2.2f)) g.DrawEllipse(pen, cx - rad - 4.2f, cy - rad - 4.2f, (rad + 4.2f) * 2f, (rad + 4.2f) * 2f);
                Theme.Circle(g, cx + rad * 0.72f, cy + rad * 0.72f, 8.0f, Theme.Accent);
                IconArtist.Draw(g, IconKind.Check, new RectangleF(cx + rad * 0.72f - 5f, cy + rad * 0.72f - 5f, 10f, 10f), Theme.OnAccent, 2.3f);
            }
            g.TranslateTransform(cx, cy); g.ScaleTransform(1f / scale, 1f / scale); g.TranslateTransform(-cx, -cy);
            Font nf = Theme.F(11.6f, _selected ? FontStyle.Bold : FontStyle.Regular);
            SizeF ns = Theme.Measure(g, DisplayName, nf);
            Theme.Draw(g, DisplayName, nf, _selected ? Theme.Text : Theme.Muted, cx - ns.Width / 2f, 59f);
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(2f, 2f, w - 4f, h - 4f), 12f, Theme.Alpha(Theme.Accent, 130), 1.2f);
        }
    }

    /// <summary>Compact pill-shaped radio chip used for the virtual-memory presets.</summary>
    internal sealed class ChipOption : RadioButton, IThemeAware
    {
        private bool _hover;
        private SpringFloat _hoverS;
        private SpringFloat _selS;
        private bool _animOn;

        public ChipOption()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            AutoSize = false;
            BackColor = Theme.Card;
            Cursor = Cursors.Hand;
            UseMnemonic = false;
            TabStop = true;
            AccessibleRole = AccessibleRole.RadioButton;
            Size = Theme.R(92, 34);
            Animator.Frame += OnFrame;
        }

        public void ApplyTheme() { BackColor = Theme.Card; Invalidate(); }
        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }
        protected override void OnEnabledChanged(EventArgs e) { base.OnEnabledChanged(e); Invalidate(); }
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
            if (w <= 4f || h <= 4f) return;
            RectangleF r = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            bool en = Enabled;
            float ho = Math.Max(0f, Math.Min(1f, _hoverS.Value));
            float selRaw = _selS.Value;
            float sel = Math.Max(0f, Math.Min(1f, selRaw));
            Color bg = !en ? Theme.DisabledBg : Theme.Mix(Theme.Mix(Theme.Surface, Theme.RowHover, ho), Theme.SelectedBg, sel);
            Color bd = !en ? Theme.Border : Theme.Mix(Theme.Mix(Theme.Border, Theme.BorderHi, ho), Theme.SelectedBorder, sel);
            Theme.FillRound(g, r, 10f, bg);
            Theme.StrokeRound(g, r, 10f, bd, 1f + 0.4f * sel);
            float textLeft = 10f + 12f * sel;
            if (selRaw > 0.01f)
            {
                Theme.Circle(g, 14f, h / 2f, 3.2f * Math.Min(1.05f, selRaw), Color.FromArgb((int)(255 * Math.Min(1f, selRaw)), en ? Theme.Accent : Theme.Dim));
            }
            Font f = Theme.F(11.6f, Checked && en ? FontStyle.Bold : FontStyle.Regular);
            SizeF ts = Theme.Measure(g, Text, f);
            float tx = textLeft + (w - textLeft - 8f - ts.Width) / 2f;
            if (tx < textLeft) tx = textLeft;
            Color tc = !en ? Theme.DisabledText : Theme.Mix(Theme.TextSoft, Theme.AccentText, sel);
            Theme.DrawEllipsis(g, Text, f, tc, new RectangleF(tx, 0f, Math.Max(10f, w - tx - 6f), h), StringAlignment.Near);
            if (Focused && ShowFocusCues) Theme.StrokeRound(g, new RectangleF(2f, 2f, w - 4f, h - 4f), 8f, Theme.Alpha(Theme.Accent, 130), 1.2f);
        }
    }
}
