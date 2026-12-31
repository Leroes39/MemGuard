using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class SlidePill : Control, IThemeAware
    {
        public SlidePill()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            TabStop = false;
            BackColor = Theme.Accent;
            Size = Theme.R(4, 20);
        }

        public void ApplyTheme() { BackColor = Theme.Accent; Invalidate(); }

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

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(BackColor);
        }
    }

    /// <summary>Compact sidebar card that jumps to 专业模式 → 设置 → 虚拟内存 (simple mode only).</summary>
    internal sealed class SidebarVmLink : Button, IThemeAware
    {
        private bool _hover;
        private bool _pressed;
        private SpringFloat _hoverS, _pressS;
        private bool _animOn;

        public SidebarVmLink()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            FlatStyle = FlatStyle.Flat;
            FlatAppearance.BorderSize = 0;
            BackColor = Theme.Sidebar;
            ForeColor = Theme.Text;
            Cursor = Cursors.Hand;
            TabStop = true;
            UseMnemonic = false;
            AccessibleRole = AccessibleRole.PushButton;
            AccessibleName = "虚拟内存：查看 / 设置";
            AccessibleDescription = "跳转到专业模式 → 设置 → 虚拟内存，查看或修改页面文件设置";
            Size = Theme.R(168, 34);
            Animator.Frame += OnFrame;
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Sidebar;
            ForeColor = Theme.Text;
            Invalidate();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) Animator.Frame -= OnFrame;
            base.Dispose(disposing);
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled)
            {
                _hover = false;
                _pressed = false;
                if (Animator.Reduced) { _hoverS.Snap(0f); _pressS.Snap(0f); }
                else { _hoverS.MoveTo(0f); _pressS.MoveTo(0f); }
            }
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hover = true;
            if (Animator.Reduced) _hoverS.Snap(1f); else _hoverS.MoveTo(1f);
            _animOn = true; Invalidate(); base.OnMouseEnter(e);
        }
        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = false; _pressed = false;
            if (Animator.Reduced) { _hoverS.Snap(0f); _pressS.Snap(0f); } else { _hoverS.MoveTo(0f); _pressS.MoveTo(0f); }
            _animOn = true; Invalidate(); base.OnMouseLeave(e);
        }
        protected override void OnMouseDown(MouseEventArgs mevent)
        {
            if (mevent.Button == MouseButtons.Left)
            {
                _pressed = true;
                if (Animator.Reduced) _pressS.Snap(1f); else _pressS.MoveTo(1f);
                _animOn = true; Invalidate();
            }
            base.OnMouseDown(mevent);
        }
        protected override void OnMouseUp(MouseEventArgs mevent)
        {
            if (_pressed)
            {
                _pressed = false;
                if (Animator.Reduced) _pressS.Snap(0f); else _pressS.MoveTo(0f);
                _animOn = true; Invalidate();
            }
            base.OnMouseUp(mevent);
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced)
            {
                if (_hoverS.Update(dt, 340f, 20f)) moving = true;
                if (_pressS.Update(dt, 520f, 27f)) moving = true;
            }
            else { _hoverS.Snap(_hover ? 1f : 0f); _pressS.Snap(_pressed ? 1f : 0f); }
            Invalidate();
            if (moving) Animator.Kick();
            if (!moving) _animOn = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 2f || h <= 2f) return;
            g.ScaleTransform(Theme.S, Theme.S);
            float ho = Enabled ? Math.Max(0f, Math.Min(1.25f, _hoverS.Value)) : 0f;
            float pr = Enabled ? Math.Max(0f, Math.Min(1.20f, _pressS.Value)) : 0f;
            float active = Math.Max(0f, Math.Min(1f, ho + pr));
            RectangleF r = new RectangleF(0.5f, 0.5f, w - 1f, h - 1f);
            Color fill = Theme.Mix(Theme.Card, Theme.Accent, 0.055f + 0.060f * ho + 0.055f * pr);
            Color border = Theme.Mix(Theme.SelectedBorder, Theme.Accent, 0.40f * active);
            Theme.FillRound(g, r, 13f, fill);
            Theme.StrokeRound(g, r, 13f, border, 1f);
            if (Focused && ShowFocusCues && Enabled)
                Theme.StrokeRound(g, new RectangleF(1.8f, 1.8f, w - 3.6f, h - 3.6f), 11.2f, Theme.Alpha(Theme.Accent, 190), 1.3f);
            float cy = h / 2f;
            Theme.Circle(g, 23f, cy, 13.5f, Theme.Mix(Theme.Card, Theme.Accent, 0.18f + 0.09f * active));
            IconArtist.Draw(g, IconKind.Chip, new RectangleF(15.5f, cy - 7.5f, 15f, 15f), Theme.AccentText, 1.8f);
            Theme.Draw(g, "虚拟内存", Theme.F(11.6f, FontStyle.Bold), Theme.Text, 44f, 4.2f);
            Theme.Draw(g, "查看 / 设置", Theme.F(9.4f, FontStyle.Regular), Theme.Mix(Theme.Muted, Theme.AccentText, active), 44f, 21f);
            // Arrow nudges gently to the right as the hover/press spring engages.
            IconArtist.Draw(g, IconKind.ChevronRight, new RectangleF(w - 25f + 2.4f * active, cy - 6f, 12f, 12f), Theme.Mix(Theme.Muted, Theme.AccentText, active), 1.7f);
        }
    }

    /// <summary>Left navigation rail: brand, nav buttons with spring indicator, guard mascot card in simple mode, badge and exit.</summary>
    internal sealed class Sidebar : Control, IThemeAware
    {
        private readonly MainForm _host;
        private readonly NavButton[] _nav = new NavButton[4];
        private readonly SlidePill _indicator;
        private readonly PillButton _exit;
        private readonly SidebarVmLink _vmLink;
        private readonly ToggleSwitch _proGameToggle;
        private const float SimpleVmHeight = 40f;
        private const float SimpleVmGap = 20f;
        private const float SimpleCardHeight = 172f;
        private const float ProGameCardTop = 292f;
        private const float ProGameCardHeight = 92f;
        private const float ProGameMinHeight = 520f;
        private bool _elevated;
        private bool _simple;
        private bool _autoOn = true;
        private string _modeText = "办公模式";
        private bool _gameManual;
        private bool _gameActive;
        private bool _gameSync;
        private int _selIndex;
        private SpringFloat _selPos;
        private bool _animOn;
        private GuardSnapshot _stats;
        private string _statsSig = "";

        public Sidebar(MainForm host)
        {
            _host = host;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Sidebar;
            TabStop = false;
            string[] titles = new string[] { "总览", "进程", "设置", "日志" };
            IconKind[] icons = new IconKind[] { IconKind.Gauge, IconKind.List, IconKind.Sliders, IconKind.Document };
            for (int i = 0; i < 4; i++)
            {
                NavButton b = new NavButton();
                b.Text = titles[i];
                b.Icon = icons[i];
                b.Tag = i;
                b.AccessibleName = "导航：" + titles[i];
                b.AccessibleDescription = "切换到" + titles[i] + "页面";
                b.Click += OnNavClick;
                _nav[i] = b;
                Controls.Add(b);
            }
            _indicator = new SlidePill();
            Controls.Add(_indicator);
            _indicator.BringToFront();

            _exit = new PillButton();
            _exit.Kind = ButtonKind.Ghost;
            _exit.Icon = IconKind.Power;
            _exit.Text = "退出程序";
            _exit.FontSize = 12.5f;
            _exit.Surface = SurfaceKind.Sidebar;
            _exit.AccessibleName = "退出程序";
            _exit.AccessibleDescription = "退出内存小憩并停止后台守护";
            _exit.Click += delegate { _host.RequestExit(); };
            Controls.Add(_exit);
            for (int i = 0; i < _nav.Length; i++) _nav[i].TabIndex = i;
            _vmLink = new SidebarVmLink();
            _vmLink.TabIndex = 5;
            _vmLink.Click += delegate { _host.OpenVirtualMemorySettings(); };
            _vmLink.Visible = false;
            Controls.Add(_vmLink);
            // Professional mode quick control: manual game mode is available on every pro page without returning to simple mode.
            _proGameToggle = new ToggleSwitch();
            _proGameToggle.Surface = SurfaceKind.Card;
            _proGameToggle.Text = "游戏模式";
            _proGameToggle.AccessibleName = "游戏模式";
            _proGameToggle.AccessibleDescription = "手动开关游戏模式：开启后立即进入游戏模式并保护游戏；关闭后由自动识别决定是否进入游戏模式";
            _proGameToggle.CheckedChanged += OnGameToggleChanged;
            _proGameToggle.TabIndex = 4;
            Controls.Add(_proGameToggle);
            // Hidden until LayoutChildren positions it for professional mode. Without this the toggle can briefly (or,
            // when the parent chain is not yet visible, persistently) appear at its default (0,0) position in simple mode.
            _proGameToggle.Visible = false;
            _exit.TabIndex = 6;
            Animator.Frame += OnFrame;
        }

        public void ApplyTheme() { BackColor = Theme.Sidebar; Invalidate(); }

        protected override void Dispose(bool disposing) { if (disposing) Animator.Frame -= OnFrame; base.Dispose(disposing); }

        private void OnNavClick(object sender, EventArgs e)
        {
            Button b = sender as Button;
            if (b == null) return;
            _host.ShowPage((PageId)(int)b.Tag);
        }

        private float NavCenter(int idx) { return 92f + idx * 47f + 21f; }

        public void SetSelected(PageId page)
        {
            int idx = (int)page;
            for (int i = 0; i < _nav.Length; i++) _nav[i].Selected = i == idx;
            if (_selIndex != idx || !_animOn)
            {
                _selIndex = idx;
                if (Animator.Reduced || !Visible) _selPos.Snap(NavCenter(idx));
                else _selPos.MoveTo(NavCenter(idx));
                _animOn = true;
                PositionIndicator();
            }
        }

        public void SetElevated(bool elevated)
        {
            if (_elevated == elevated) return;
            _elevated = elevated;
            Invalidate();
        }

        public void SetSimpleMode(bool simple)
        {
            if (_simple == simple) return;
            _simple = simple;
            for (int i = 0; i < _nav.Length; i++) _nav[i].Visible = !simple;
            _indicator.Visible = !simple;
            LayoutChildren();
            Invalidate();
        }

        public void SetGuardState(bool autoOn, string modeText)
        {
            if (_autoOn == autoOn && _modeText == modeText) return;
            _autoOn = autoOn;
            _modeText = modeText ?? "办公模式";
            if (_simple) Invalidate();
        }

        /// <summary>Keeps the professional-mode quick game toggle in sync with manual game mode and the effective mode (including auto-detected games).</summary>
        public void SetGameModeState(bool manualOn, bool gameOn)
        {
            if (_gameManual == manualOn && _gameActive == gameOn) return;
            _gameManual = manualOn;
            _gameActive = gameOn;
            if (_proGameToggle != null && _proGameToggle.Checked != manualOn)
            {
                _gameSync = true;
                _proGameToggle.Checked = manualOn;
                _gameSync = false;
            }
            if (!_simple) Invalidate();
        }

        private void OnGameToggleChanged(object sender, EventArgs e)
        {
            if (_gameSync) return;
            bool want = _proGameToggle.Checked;
            bool ok = false;
            try { ok = _host.SetManualGameMode(want); } catch (Exception) { ok = false; }
            if (!ok)
            {
                _gameSync = true;
                _proGameToggle.Checked = _gameManual;
                _gameSync = false;
                Invalidate();
            }
        }

        /// <summary>Daily guard summary shown in the simple-mode sidebar between the mascot card and the status badge.</summary>
        public void SetStats(GuardSnapshot snap)
        {
            string sig = "";
            if (snap != null)
            {
                int mins = -1;
                if (snap.NextScheduledCheck.HasValue)
                {
                    double m = (snap.NextScheduledCheck.Value - DateTime.Now).TotalMinutes;
                    mins = m <= 0 ? 0 : (int)Math.Ceiling(m);
                }
                sig = snap.ReleasedTodayBytes + "|" + snap.CleanCountToday + "|" + (snap.LastClean != null ? snap.LastClean.FinishedAt.Ticks.ToString() : "") + "|" + (snap.AutoGuard ? "1" : "0") + "|" + (snap.TriggerMode ?? "") + "|" + mins;
            }
            if (sig == _statsSig) return;
            _statsSig = sig;
            _stats = snap;
            if (_simple) Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateRoundedRegion();
            LayoutChildren();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible) LayoutChildren();
        }

        /// <summary>Rounds only the sidebar's outer-left corners concentrically with the 18px window curve (5px frame + 13px radius). The right edge stays square and flush with the title bar and page host, avoiding a notch at their seams. Maximized windows stay square/edge-to-edge.</summary>
        private void UpdateRoundedRegion()
        {
            try
            {
                if (ClientSize.Width <= 2 || ClientSize.Height <= 2) { Region = null; return; }
                if (_host != null && _host.WindowState == FormWindowState.Maximized) { Region = null; return; }
                float r = Theme.Px(13f);
                if (r < 1f) { Region = null; return; }
                float w = ClientSize.Width, h = ClientSize.Height;
                if (r * 2f > w) r = w / 2f;
                if (r * 2f > h) r = h / 2f;
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddLine(new PointF(r, 0f), new PointF(w, 0f));
                    path.AddLine(new PointF(w, 0f), new PointF(w, h));
                    path.AddLine(new PointF(w, h), new PointF(r, h));
                    path.AddArc(0f, h - r * 2f, r * 2f, r * 2f, 90f, 90f);
                    path.AddLine(new PointF(0f, h - r), new PointF(0f, r));
                    path.AddArc(0f, 0f, r * 2f, r * 2f, 180f, 90f);
                    path.CloseFigure();
                    Region old = Region;
                    Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        private void LayoutChildren()
        {
            if (_nav[0] == null) return;
            int x = Theme.Px(12);
            int bw = Math.Max(10, ClientSize.Width - Theme.Px(24));
            int bh = Theme.Px(42);
            int gap = Theme.Px(5);
            int y = Theme.Px(92);
            for (int i = 0; i < _nav.Length; i++)
            {
                _nav[i].Bounds = new Rectangle(x, y, bw, bh);
                y += bh + gap;
            }
            int eh = Theme.Px(38);
            int ey = Math.Max(Theme.Px(20), ClientSize.Height - Theme.Px(12) - eh);
            _exit.Bounds = new Rectangle(x, ey, bw, eh);
            _indicator.Bounds = new Rectangle(Theme.Px(4), Theme.Px(_selPos.Value - 10f), Theme.Px(4), Theme.Px(20));
            if (_vmLink != null)
            {
                float statsTop, statsH, vmTop;
                bool showVm;
                ComputeSimpleCardLayout(ClientSize.Height / Theme.S, out statsTop, out statsH, out vmTop, out showVm);
                _vmLink.Bounds = new Rectangle(Theme.Px(14f), Theme.Px(vmTop), Math.Max(10, ClientSize.Width - Theme.Px(28f)), Theme.Px(SimpleVmHeight));
                _vmLink.Visible = _simple && showVm;
            }
            if (_proGameToggle != null)
            {
                float hLog = ClientSize.Height / Theme.S;
                bool showGame = !_simple && ProGameCardVisible(hLog);
                if (showGame)
                {
                    RectangleF card = ProGameCardRect(ClientSize.Width / Theme.S);
                    _proGameToggle.Bounds = Theme.R(card.Right - 12f - 46f, card.Y + 10f, 46f, 26f);
                }
                // Always assign instead of comparing with Visible: while a parent is not visible, the Visible getter
                // returns false even when the control's own state is true, which previously skipped hiding it at startup.
                _proGameToggle.Visible = showGame;
            }
            PositionIndicator();
        }

        private float _lastIndicatorTop = float.NaN;
        private void PositionIndicator()
        {
            if (_indicator == null) return;
            float top = Theme.Px(_selPos.Value - 10f);
            if (Math.Abs(top - _lastIndicatorTop) < 0.4f) return;
            _lastIndicatorTop = top;
            _indicator.Top = (int)Math.Round(top);
            _indicator.Left = Theme.Px(4);
        }

        private void OnFrame(float dt)
        {
            if (!Visible || IsDisposed || !_animOn) return;
            bool moving = false;
            if (!Animator.Reduced) moving = _selPos.Update(dt, 360f, 23f);
            else _selPos.Snap(NavCenter(_selIndex));
            PositionIndicator();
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
            if (w <= 2f || h <= 2f) return;

            // soft pastel gradient at the top of the rail, blending into the flat rail colour before the nav buttons begin
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 0f, w, 76f), Theme.SidebarFrom, Theme.SidebarTo, LinearGradientMode.Vertical))
            {
                g.FillRectangle(lb, 0f, 0f, w, 76f);
            }
            using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(0f, 75f, w, 20f), Theme.SidebarTo, Theme.Sidebar, LinearGradientMode.Vertical))
            {
                g.FillRectangle(lb, 0f, 75f, w, 20f);
            }
            using (Pen p = new Pen(Theme.Border, 1f)) g.DrawLine(p, w - 0.5f, 0f, w - 0.5f, h);

            // Brand
            Brand.DrawAppIcon(g, new RectangleF(13f, 15f, 38f, 38f));
            Theme.Draw(g, "内存小憩", Theme.F(18.5f, FontStyle.Bold), Theme.Text, 59f, 14f);
            Theme.Draw(g, "MemGuard · 轻松守护", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, 60f, 39f);
            Theme.HLine(g, 16f, w - 16f, 72f, Theme.Alpha(Theme.Muted, 60));
            if (!_simple) Theme.Draw(g, "工作台", Theme.F(10.2f, FontStyle.Bold), Theme.Alpha(Theme.Muted, 220), 24f, 77f);

            if (_simple) PaintMascotCard(g, w);
            else if (ProGameCardVisible(h)) PaintProGameCard(g, w);

            // Bottom cluster (mirrors LayoutChildren)
            float err = 12f;
            float exitY = h - err - 38f;
            float verY = exitY - 8f - 15f;
            float sigY = verY - 5f - 13f;
            float badgeY = sigY - 6f - 32f;

            if (_simple) PaintStatsCard(g, w, h);

            RectangleF badge = new RectangleF(12f, badgeY, w - 24f, 32f);
            Color bbg = _elevated ? Theme.Mix(Theme.Card, Theme.Success, 0.15f) : Theme.BannerBg;
            Color bbd = _elevated ? Theme.Mix(Theme.Card, Theme.Success, 0.42f) : Theme.BannerBorder;
            Color bfg = _elevated ? Theme.SuccessText : Theme.BannerText;
            Theme.FillRound(g, badge, 10f, bbg);
            Theme.StrokeRound(g, new RectangleF(badge.X + 0.5f, badge.Y + 0.5f, badge.Width - 1f, badge.Height - 1f), 10f, bbd, 1f);
            Theme.Circle(g, badge.X + 15f, badge.Y + 16f, 3.6f, _elevated ? Theme.Success : Theme.Warning);
            if (_elevated) IconArtist.Draw(g, IconKind.Shield, new RectangleF(badge.X + 24f, badge.Y + 9f, 13f, 13f), bfg, 1.7f);
            else IconArtist.Draw(g, IconKind.Lock, new RectangleF(badge.X + 24f, badge.Y + 9f, 13f, 13f), bfg, 1.7f);
            Theme.DrawEllipsis(g, _elevated ? "管理员模式 · 完整功能" : "受限模式 · 仅用户态整理", Theme.F(11.2f, FontStyle.Bold), bfg, new RectangleF(badge.X + 43f, badge.Y, badge.Width - 48f, badge.Height), StringAlignment.Near);

            Theme.Draw(g, "v" + UpdateChecker.CurrentVersion, Theme.F(10.8f, FontStyle.Regular), Theme.Muted, 22f, verY + 1f);
            Theme.DrawRight(g, "本地运行 · 不自动联网", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, w - 22f, verY + 1.5f);
            // Developer credit (shared by simple & professional modes, above the version row).
            Theme.DrawEllipsis(g, "开发：路人酒九 & 鲸宝", Theme.F(9.9f, FontStyle.Regular), Theme.Muted, new RectangleF(22f, sigY, w - 40f, 14f), StringAlignment.Near);
        }

        private static bool ProGameCardVisible(float h) { return h >= ProGameMinHeight; }

        private static RectangleF ProGameCardRect(float w)
        {
            return new RectangleF(14f, ProGameCardTop, Math.Max(40f, w - 28f), ProGameCardHeight);
        }

        /// <summary>Compact professional-mode game switch card (manual game mode). The real ToggleSwitch child draws the switch itself.</summary>
        private void PaintProGameCard(Graphics g, float w)
        {
            RectangleF c = ProGameCardRect(w);
            Theme.DrawCard(g, c, 16f);
            bool active = _gameActive || _gameManual;
            Color accent = active ? Theme.Accent : Theme.Sky;
            float ix = c.X + 12f, iy = c.Y + 12f;
            Theme.Circle(g, ix + 13f, iy + 13f, 13f, Theme.Mix(Theme.Card, accent, active ? 0.22f : 0.13f));
            IconArtist.Draw(g, IconKind.Gamepad, new RectangleF(ix + 6f, iy + 6f, 14f, 14f), Theme.Ink(accent), 1.8f);
            Theme.Draw(g, "游戏模式", Theme.F(12.2f, FontStyle.Bold), Theme.Text, c.X + 46f, c.Y + 11f);

            string status, hint;
            Color dot, statusColor;
            if (_gameManual)
            {
                status = "已手动开启";
                hint = "关闭后恢复常规策略";
                dot = Theme.Success; statusColor = Theme.SuccessText;
            }
            else if (_gameActive)
            {
                status = "检测到游戏，自动保护中";
                hint = "手动开启可固定游戏模式";
                dot = Theme.Accent; statusColor = Theme.AccentText;
            }
            else
            {
                status = "未开启";
                hint = "手动开启后立即进入游戏模式";
                dot = Theme.Muted; statusColor = Theme.Muted;
            }
            float sx = c.X + 14f, sy = c.Y + 44f;
            Theme.Circle(g, sx + 3.4f, sy + 8.2f, 3.4f, dot);
            Theme.DrawEllipsis(g, status, Theme.F(10.2f, FontStyle.Bold), statusColor, new RectangleF(sx + 12f, sy, c.Width - 24f - 12f, 17f), StringAlignment.Near);
            Theme.DrawEllipsis(g, hint, Theme.F(9.4f, FontStyle.Regular), Theme.Muted, new RectangleF(c.X + 14f, c.Y + 65f, c.Width - 28f, 16f), StringAlignment.Near);
        }

        private void PaintMascotCard(Graphics g, float w)
        {
            RectangleF c = new RectangleF(14f, 94f, w - 28f, 160f);
            Theme.FillRound(g, c, 18f, Theme.Mix(Theme.Card, Theme.Accent, 0.07f));
            Theme.StrokeRound(g, new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1f, c.Height - 1f), 18f, Theme.SelectedBorder, 1f);
            float cx = c.X + c.Width / 2f;
            float cy = c.Y + 50f;
            // round mascot face with gradient and a tiny smile
            Theme.Circle(g, cx, cy + 3f, 29f, Theme.Alpha(Theme.Accent, 46));
            using (GraphicsPath gp = new GraphicsPath())
            {
                gp.AddEllipse(cx - 25f, cy - 25f, 50f, 50f);
                using (LinearGradientBrush lb = new LinearGradientBrush(new RectangleF(cx - 25f, cy - 25f, 50f, 51f), Theme.Accent, Theme.Mix(Theme.Accent, Theme.Accent2, 0.55f), 55f))
                {
                    g.FillPath(lb, gp);
                }
            }
            Theme.Circle(g, cx - 8f, cy - 3f, 3.1f, Theme.OnAccent);
            Theme.Circle(g, cx + 8f, cy - 3f, 3.1f, Theme.OnAccent);
            Theme.Circle(g, cx - 12.5f, cy + 5f, 3.6f, Color.FromArgb(70, Color.White));
            Theme.Circle(g, cx + 12.5f, cy + 5f, 3.6f, Color.FromArgb(70, Color.White));
            using (Pen pen = new Pen(Theme.OnAccent, 2f))
            {
                pen.StartCap = LineCap.Round; pen.EndCap = LineCap.Round;
                g.DrawArc(pen, cx - 7f, cy + 1f, 14f, 10f, 20f, 140f);
            }
            Theme.DrawCentered(g, _autoOn ? "我在认真守护" : "自动守护已暂停", Theme.F(12.5f, FontStyle.Bold), Theme.Text, cx, c.Y + 86f);
            string st = _autoOn ? ("自动守护中 · " + _modeText) : "点“一键轻松”可手动整理";
            Font stf = Theme.F(10.8f, FontStyle.Regular);
            float stw = Math.Min(c.Width - 32f, Theme.Measure(g, st, stf).Width);
            Theme.Circle(g, Math.Max(c.X + 12f, cx - stw / 2f - 9f), c.Y + 112.5f, 3.2f, _autoOn ? Theme.Success : Theme.Warning);
            Theme.DrawEllipsis(g, st, stf, Theme.Muted, new RectangleF(c.X + 12f, c.Y + 104f, c.Width - 24f, 17f), StringAlignment.Center);
            Theme.DrawCentered(g, "轻轻一点，让电脑松口气～", Theme.F(10.6f, FontStyle.Regular), Theme.Muted, cx, c.Y + 130f);
        }

        private static void DrawStatRow(Graphics g, float x, float rx, float y, string label, string value)
        {
            Theme.Draw(g, label, Theme.F(10.2f, FontStyle.Regular), Theme.Muted, x, y + 1f);
            Theme.DrawRight(g, value, Theme.F(10.8f, FontStyle.Bold), Theme.Text, rx, y);
        }

        /// <summary>Shared geometry for the simple-mode stats card and the optional virtual-memory jump entry.</summary>
        private static void ComputeSimpleCardLayout(float h, out float statsTop, out float statsH, out float vmTop, out bool showVm)
        {
            statsTop = 0f; statsH = 0f; vmTop = 0f; showVm = false;
            float badgeY = h - 129f;
            float regionTop = 268f;
            float regionBottom = badgeY - 12f;
            float avail = regionBottom - regionTop;
            if (avail < 128f) return;
            // The stats card + jump entry form one vertically centred block, using a 20px rhythm inside and a small margin to the badge.
            const float minStatsH = 150f;
            if (avail >= minStatsH + SimpleVmGap + SimpleVmHeight)
            {
                showVm = true;
                statsH = Math.Min(SimpleCardHeight, avail - SimpleVmGap - SimpleVmHeight);
                float blockH = statsH + SimpleVmGap + SimpleVmHeight;
                statsTop = regionTop + Math.Max(0f, (avail - blockH) / 2f);
                vmTop = statsTop + statsH + SimpleVmGap;
                return;
            }
            // Short windows: keep the two cards without the jump entry; it returns as soon as there is room for both.
            statsH = Math.Min(SimpleCardHeight, avail);
            statsTop = regionTop + Math.Max(0f, (avail - statsH) / 2f);
        }

        private void PaintStatsCard(Graphics g, float w, float h)
        {
            GuardSnapshot s = _stats;
            float top, cardH, vmTop;
            bool showVm;
            ComputeSimpleCardLayout(h, out top, out cardH, out vmTop, out showVm);
            if (cardH < 1f) return;
            bool compact = cardH < 170f;
            RectangleF c = new RectangleF(14f, top, w - 28f, cardH);
            Theme.FillRound(g, c, 16f, Theme.Mix(Theme.Card, Theme.Accent, 0.045f));
            Theme.StrokeRound(g, new RectangleF(c.X + 0.5f, c.Y + 0.5f, c.Width - 1f, c.Height - 1f), 16f, Theme.SelectedBorder, 1f);

            float x = c.X + 13f;
            float rx = c.Right - 13f;
            // header: leaf badge + title + today's date
            Theme.Circle(g, x + 9f, c.Y + 22f, 10f, Theme.Mix(Theme.Card, Theme.Accent, 0.20f));
            IconArtist.Draw(g, IconKind.Leaf, new RectangleF(x + 2.5f, c.Y + 15.5f, 13f, 13f), Theme.AccentText, 1.7f);
            Theme.Draw(g, "今日守护", Theme.F(12.2f, FontStyle.Bold), Theme.Text, x + 25f, c.Y + 13f);
            Theme.DrawRight(g, DateTime.Now.ToString("MM/dd"), Theme.F(9.6f, FontStyle.Regular), Theme.Muted, rx, c.Y + 15f);

            // today's released memory
            string released = Theme.Bytes(s != null ? s.ReleasedTodayBytes : 0);
            Theme.Draw(g, "今日已释放", Theme.F(9.9f, FontStyle.Regular), Theme.Muted, x, c.Y + (compact ? 35f : 43f));
            Theme.Draw(g, released, Theme.F(compact ? 18.5f : 21f, FontStyle.Bold), Theme.AccentText, x - 1f, c.Y + (compact ? 46f : 55f));

            // small rows
            float r1 = c.Y + (compact ? 80f : 96f);
            float r2 = r1 + 19f;
            int count = s != null ? s.CleanCountToday : 0;
            string lastTxt = "还没有";
            if (s != null && s.LastClean != null) lastTxt = Theme.Clock(s.LastClean.FinishedAt);
            DrawStatRow(g, x, rx, r1, "今日整理", count + " 次");
            DrawStatRow(g, x, rx, r2, "本次整理", lastTxt);

            // bottom status pill: next check countdown / paused state
            float pillH = 24f;
            float pillY = c.Bottom - 10f - pillH;
            RectangleF pill = new RectangleF(x, pillY, rx - x, pillH);
            bool auto = s == null || s.AutoGuard;
            string status;
            Color dot;
            if (!auto) { status = "自动守护已暂停"; dot = Theme.Warning; }
            else if (s != null && s.NextScheduledCheck.HasValue)
            {
                double m = (s.NextScheduledCheck.Value - DateTime.Now).TotalMinutes;
                int mins = m <= 0 ? 0 : (int)Math.Ceiling(m);
                status = mins <= 1 ? "约 1 分钟内复查" : ("约 " + mins + " 分钟后复查");
                dot = Theme.Success;
            }
            else { status = s != null && s.TriggerMode == "interval" ? "固定周期守护中" : "等待下一次检查"; dot = Theme.Success; }
            Theme.FillRound(g, pill, 12f, Theme.Mix(Theme.Card, auto ? Theme.Accent : Theme.Warning, 0.12f));
            Font sf = Theme.F(9.9f, FontStyle.Bold);
            SizeF sw = Theme.Measure(g, status, sf);
            float dotX = x + (pill.Width - sw.Width - 11f) / 2f;
            if (dotX < x + 8f) dotX = x + 8f;
            Theme.Circle(g, dotX, pillY + pillH / 2f, 2.9f, dot);
            Theme.DrawEllipsis(g, status, sf, Theme.TextSoft, new RectangleF(dotX + 7f, pillY, Math.Max(20f, rx - dotX - 7f - 6f), pillH), StringAlignment.Near);
        }
    }

    /// <summary>Custom title bar: caption, 简洁/专业 segmented switch and minimize / maximize / close-to-tray buttons.</summary>
    internal sealed class TitleBar : Control, IThemeAware
    {
        private readonly MainForm _host;
        private readonly IconButton _min;
        private readonly IconButton _max;
        private readonly IconButton _close;
        private readonly SegmentedSwitch _modeSwitch;
        private bool _syncingMode;

        public TitleBar(MainForm host)
        {
            _host = host;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Theme.Bg;
            TabStop = false;
            _min = MakeButton(IconKind.Minimize, "最小化到任务栏");
            _min.Click += delegate { _host.MinimizeWindow(); };
            _max = MakeButton(IconKind.Maximize, "最大化");
            _max.Click += delegate { _host.ToggleMaximize(); };
            _close = MakeButton(IconKind.Close, "关闭到托盘");
            _close.DangerHover = true;
            _close.Click += delegate { _host.CloseToTray(); };
            Controls.Add(_min);
            Controls.Add(_max);
            Controls.Add(_close);
            _modeSwitch = new SegmentedSwitch();
            _modeSwitch.Options = new string[] { "简洁", "专业" };
            _modeSwitch.Surface = SurfaceKind.Bg;
            _modeSwitch.Size = Theme.R(140, 28);
            _modeSwitch.SelectedIndexChanged += delegate
            {
                if (_syncingMode) return;
                _host.SetSimpleModeFromUi(_modeSwitch.SelectedIndex == 0);
            };
            Controls.Add(_modeSwitch);
        }

        public void ApplyTheme() { BackColor = Theme.Bg; Invalidate(); }

        private IconButton MakeButton(IconKind icon, string name)
        {
            IconButton b = new IconButton();
            b.Icon = icon;
            b.IconSize = 15f;
            b.Surface = SurfaceKind.Bg;
            b.Radius = 9f;
            b.AccessibleName = name;
            b.Text = name;
            b.Size = Theme.R(38, 30);
            return b;
        }

        public void SetMaximized(bool max)
        {
            _max.Icon = max ? IconKind.Restore : IconKind.Maximize;
            _max.AccessibleName = max ? "还原窗口" : "最大化";
            _max.Text = _max.AccessibleName;
            _close.AccessibleName = "关闭到托盘";
            _close.Text = "关闭到托盘";
        }

        public void SetSimpleMode(bool simple, bool animate)
        {
            _syncingMode = true;
            _modeSwitch.SetSelected(simple ? 0 : 1, animate);
            _syncingMode = false;
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            LayoutButtons();
            UpdateTopRightCornerRegion();
        }

        /// <summary>Rounds the title bar's top-right corner concentrically with the 18px window border (5px frame + 13px radius) and keeps the outer border visible. Maximized windows stay edge-to-edge.</summary>
        private void UpdateTopRightCornerRegion()
        {
            try
            {
                if (ClientSize.Width <= 2 || ClientSize.Height <= 2 || _host == null || _host.WindowState == FormWindowState.Maximized)
                {
                    Region oldMax = Region;
                    Region = null;
                    if (oldMax != null) oldMax.Dispose();
                    return;
                }
                float radius = Theme.Px(13f);
                if (radius < 1f)
                {
                    Region oldNone = Region;
                    Region = null;
                    if (oldNone != null) oldNone.Dispose();
                    return;
                }
                float w = ClientSize.Width, h = ClientSize.Height;
                if (radius * 2f > w) radius = w / 2f;
                if (radius * 2f > h) radius = h / 2f;
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddLine(new PointF(0f, 0f), new PointF(w - radius, 0f));
                    path.AddArc(w - radius * 2f, 0f, radius * 2f, radius * 2f, 270f, 90f);
                    path.AddLine(new PointF(w, radius), new PointF(w, h));
                    path.AddLine(new PointF(w, h), new PointF(0f, h));
                    path.CloseFigure();
                    Region old = Region;
                    Region = new Region(path);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        private void LayoutButtons()
        {
            if (_min == null) return;
            int bw = Theme.Px(38), bh = Theme.Px(30), gap = Theme.Px(3), right = Theme.Px(8);
            int y = (ClientSize.Height - bh) / 2;
            int x = ClientSize.Width - right - bw;
            _close.Bounds = new Rectangle(x, y, bw, bh); x -= bw + gap;
            _max.Bounds = new Rectangle(x, y, bw, bh); x -= bw + gap;
            _min.Bounds = new Rectangle(x, y, bw, bh);
            int sw = Theme.Px(140), sh = Theme.Px(28);
            _modeSwitch.Bounds = new Rectangle(Theme.Px(146), Math.Max(0, (ClientSize.Height - sh) / 2), sw, sh);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(BackColor);
            g.ScaleTransform(Theme.S, Theme.S);
            float h = ClientSize.Height / Theme.S;
            if (h <= 2f) return;
            Theme.Draw(g, "内存小憩", Theme.F(12.5f, FontStyle.Bold), Theme.TextSoft, 20f, (h - 17f) / 2f);
            Theme.Draw(g, "MemGuard", Theme.F(10.5f, FontStyle.Regular), Theme.Muted, 74f, (h - 14f) / 2f + 1f);
        }
    }

    internal sealed class DarkColorTable : ProfessionalColorTable
    {
        private static Color MenuBg { get { return Theme.Mix(Theme.Card, Theme.Bg, 0.25f); } }
        private static Color MenuSel { get { return Theme.SelectedBg; } }
        public override Color ToolStripDropDownBackground { get { return MenuBg; } }
        public override Color MenuBorder { get { return Theme.BorderHi; } }
        public override Color MenuItemSelected { get { return MenuSel; } }
        public override Color MenuItemSelectedGradientBegin { get { return MenuSel; } }
        public override Color MenuItemSelectedGradientEnd { get { return MenuSel; } }
        public override Color MenuItemBorder { get { return MenuSel; } }
        public override Color MenuItemPressedGradientBegin { get { return MenuSel; } }
        public override Color MenuItemPressedGradientEnd { get { return MenuSel; } }
        public override Color ImageMarginGradientBegin { get { return MenuBg; } }
        public override Color ImageMarginGradientMiddle { get { return MenuBg; } }
        public override Color ImageMarginGradientEnd { get { return MenuBg; } }
        public override Color SeparatorDark { get { return Theme.Divider; } }
        public override Color SeparatorLight { get { return Theme.Divider; } }
        public override Color CheckBackground { get { return MenuBg; } }
        public override Color CheckSelectedBackground { get { return MenuSel; } }
        public override Color CheckPressedBackground { get { return MenuSel; } }
    }


    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { RoundedEdges = false; }

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(e.ToolStrip.BackColor)) e.Graphics.FillRectangle(b, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            Rectangle r = new Rectangle(0, 0, e.AffectedBounds.Width - 1, e.AffectedBounds.Height - 1);
            using (Pen p = new Pen(Theme.BorderHi, 1f)) e.Graphics.DrawRectangle(p, r);
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected && !e.Item.Pressed) return;
            Rectangle r = new Rectangle(4, 1, Math.Max(4, e.Item.Width - 8), e.Item.Height - 2);
            using (GraphicsPath p = Theme.Round(new RectangleF(r.X, r.Y, r.Width, r.Height), 7f))
            using (SolidBrush b = new SolidBrush(Theme.SelectedBg)) e.Graphics.FillPath(b, p);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Rectangle r = e.ImageRectangle;
            int sz = Math.Max(12, Theme.Px(13f));
            if (r.Width <= 0 || r.Height <= 0) r = new Rectangle(10, (e.Item.Height - sz) / 2, sz, sz);
            RectangleF target = new RectangleF(r.X + (r.Width - sz) / 2f, r.Y + (r.Height - sz) / 2f, sz, sz);
            IconArtist.Draw(e.Graphics, IconKind.Check, target, Theme.AccentText, Math.Max(2.1f, 1.9f * Theme.S));
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? (e.Item.Selected ? Theme.Text : Theme.TextSoft) : Theme.DisabledText;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using (Pen p = new Pen(Theme.Divider, 1f)) e.Graphics.DrawLine(p, 10, y, Math.Max(12, e.Item.Width - 10), y);
        }
    }
}
