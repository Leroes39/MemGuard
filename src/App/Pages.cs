using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>Base class for the custom-painted pages: backdrop, entrance slide, pulse and shared header helpers.</summary>
    internal abstract class PageBase : Control, IThemeAware
    {
        protected readonly MainForm Host;
        protected const string BannerText = "受限模式：未取得管理员权限，仅整理用户后台内存；系统缓存与待机列表不可用";

        public bool Active { get; private set; }

        /// <summary>When true the host pauses the drifting ambient backdrop repaints (used by the settings list while scrolling).</summary>
        public virtual bool SuppressAmbient { get { return false; } }
        private float _enterT = 1f;
        private bool _entering;
        private List<Control> _hiddenForEnter;

        protected PageBase(MainForm host)
        {
            Host = host;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            Dock = DockStyle.Fill;
            TabStop = false;
            Visible = false;
            DoubleBuffered = true;
        }

        protected GuardSnapshot Snap { get { return Host.Snap; } }

        /// <summary>True while the 0.30s page entrance is running (child controls are hidden until it ends).</summary>
        protected bool Entering { get { return _entering; } }

        /// <summary>Pages whose main content is a single scrolling child (Settings) keep it visible during the entrance slide so the page never flashes empty.</summary>
        protected virtual bool HideChildrenOnEnter { get { return true; } }

        protected float EnterOffset
        {
            get { return _entering ? 16f * (1f - Ease.OutCubic(_enterT)) : 0f; }
        }

        public virtual void ApplyTheme()
        {
            BackColor = Theme.Bg;
            Invalidate();
        }

        /// <summary>Paints the themed page background (soft pastel gradient + slowly floating colour blobs).</summary>
        protected void PaintPageBackground(Graphics g, float w, float h)
        {
            Theme.PaintBackdrop(g, w, h);
        }

        /// <summary>Call at the end of OnPaint (logical coordinates are still active).</summary>
        protected void PaintPageOverlay(Graphics g, float w, float h)
        {
            Theme.PaintPulse(g, w, h);
        }

        private void SetChildrenVisible(bool visible)
        {
            if (_hiddenForEnter == null) return;
            for (int i = 0; i < _hiddenForEnter.Count; i++)
            {
                Control c = _hiddenForEnter[i];
                if (c != null && !c.IsDisposed) { try { c.Visible = visible; } catch (Exception) { } }
            }
            if (visible) _hiddenForEnter.Clear();
        }

        private void StartEntrance()
        {
            if (Animator.Reduced || !Visible)
            {
                _entering = false; _enterT = 1f;
                SetChildrenVisible(true);
                return;
            }
            _entering = true; _enterT = 0f;
            Animator.Kick();
            _hiddenForEnter = new List<Control>();
            if (!HideChildrenOnEnter) return;
            for (int i = 0; i < Controls.Count; i++)
            {
                Control c = Controls[i];
                if (c.Visible) { c.Visible = false; _hiddenForEnter.Add(c); }
            }
        }

        /// <summary>Driven by MainForm from the shared Animator while this page is current and the window is visible.</summary>
        public void OnAnimFrame(float dt)
        {
            if (_entering)
            {
                Animator.Kick();
                _enterT += dt / 0.30f;
                if (_enterT >= 1f)
                {
                    _enterT = 1f;
                    _entering = false;
                    SetChildrenVisible(true);
                }
                Invalidate();
            }
            OnOwnAnimFrame(dt);
        }

        protected virtual void OnOwnAnimFrame(float dt) { }

        internal void EnterPage()
        {
            Active = true;
            Visible = true;
            OnActivated();
            StartEntrance();
            RefreshData(Host.Snap, true);
        }

        internal void LeavePage()
        {
            Active = false;
            _entering = false; _enterT = 1f;
            SetChildrenVisible(true);
            OnDeactivated();
            Visible = false;
        }

        internal void HostShown()
        {
            if (!Active) return;
            OnHostShown();
            RefreshData(Host.Snap, true);
        }

        protected virtual void OnActivated() { }
        protected virtual void OnDeactivated() { }
        protected virtual void OnHostShown() { }
        /// <summary>Called when the main window is hidden to the tray, so pages can release large rendering caches.</summary>
        public virtual void OnHostHidden() { }
        public virtual void RefreshData(GuardSnapshot snap, bool force) { }
        public virtual void OnThemeChanged() { Invalidate(); }

        /// <summary>Called when MainForm repaints the page backdrop during pulse/ambient animation; pages with custom-painted children that mirror the backdrop should invalidate those children.</summary>
        public virtual void OnBackdropRefreshed() { }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Bg)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected void DrawTitle(Graphics g, float x, float y, string title, string subtitle, float subtitleWidth)
        {
            Theme.Draw(g, title, Theme.F(22f, FontStyle.Bold), Theme.Text, x, y);
            if (!string.IsNullOrEmpty(subtitle))
            {
                Theme.DrawEllipsis(g, subtitle, Theme.F(12f, FontStyle.Regular), Theme.Muted, new RectangleF(x, y + 31f, Math.Max(40f, subtitleWidth), 18f), StringAlignment.Near);
            }
        }

        /// <summary>Draws a status pill anchored at <paramref name="right"/> and moves the anchor left.</summary>
        protected static void DrawPill(Graphics g, ref float right, float y, string text, Color color)
        {
            Font f = Theme.F(11.2f, FontStyle.Bold);
            SizeF ts = Theme.Measure(g, text, f);
            float h = 27f, padX = 12f, dot = 6f, gap = 6f;
            float w = padX + dot + gap + ts.Width + padX;
            float x = right - w;
            RectangleF r = new RectangleF(x, y, w, h);
            Theme.FillRound(g, r, h / 2f, Theme.Mix(Theme.Card, color, 0.15f));
            Theme.StrokeRound(g, new RectangleF(x + 0.5f, y + 0.5f, w - 1f, h - 1f), h / 2f, Theme.Mix(Theme.Card, color, 0.44f), 1f);
            Theme.Circle(g, x + padX + dot / 2f, y + h / 2f, 3.1f, color);
            Theme.Draw(g, text, f, Theme.Ink(color), x + padX + dot + gap, y + (h - ts.Height) / 2f);
            right = x - 8f;
        }

        protected void DrawBanner(Graphics g, RectangleF r, string text)
        {
            Theme.FillRound(g, r, 12f, Theme.BannerBg);
            Theme.StrokeRound(g, new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 1f, r.Height - 1f), 12f, Theme.BannerBorder, 1f);
            IconArtist.Draw(g, IconKind.Lock, new RectangleF(r.X + 12f, r.Y + (r.Height - 14f) / 2f, 14f, 14f), Theme.BannerText, 1.8f);
            Theme.DrawEllipsis(g, text, Theme.F(11.8f, FontStyle.Regular), Theme.BannerText, new RectangleF(r.X + 34f, r.Y, r.Width - 48f, r.Height), StringAlignment.Near);
        }
    }
}
