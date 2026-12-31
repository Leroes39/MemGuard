using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>Friendly one-screen home for the default simple mode: big memory status, one-tap tidy, big toggles and theme swatches.</summary>
    internal sealed class SimplePage : PageBase
    {
        private const string FriendlyBanner = "未获取管理员权限：系统级深度清理暂不可用，但我会自动帮你整理后台内存";
        private struct Confetti { public float Vx, Vy, Size, Delay, Spin; public int Shape; public Color Color; }

        private readonly PillButton _btnMain;
        private readonly PillButton _btnLight;
        private readonly PillButton _btnCheckUpdate;
        private readonly ToggleSwitch _tglAuto;
        private readonly ToggleSwitch _tglGame;
        private readonly ToggleSwitch _tglAutoStart;
        private readonly ToggleSwitch _tglAdmin;
        private readonly ThemeSwatch[] _swatches = new ThemeSwatch[7];

        private float _x0, _cw, _headerY, _bannerY, _bannerH, _heroY, _heroH, _tilesY, _themeY, _footerY;
        private bool _banner;
        private RectangleF[] _tileRects = new RectangleF[4];

        private bool _sync;
        private bool _loadingStartup;
        private bool _loadingAdmin;
        private bool _runAsAdmin = true;
        private string _tileSig = "";
        private string _paintSig = "";
        private bool _busyShown;
        private bool _updateBusy;
        private readonly RingView _ring;
        private float _ringD = 180f;

        private readonly ToastView _toast;
        private System.Windows.Forms.Timer _toastTimer;
        private string _pendingToast;
        private bool _pendingToastWarn;
        private DateTime _pendingAt;
        private List<Confetti> _confetti;
        private float _confettiT = 1f;
        private readonly Random _rng = new Random(20261229);

        public SimplePage(MainForm host) : base(host)
        {
            _btnMain = new PillButton();
            _btnMain.Kind = ButtonKind.Primary;
            _btnMain.Icon = IconKind.Bolt;
            _btnMain.Text = "一键轻松";
            _btnMain.FontSize = 14f;
            _btnMain.Radius = 14f;
            _btnMain.Surface = SurfaceKind.Card;
            _btnMain.AccessibleName = "一键轻松（立即优化，深度整理）";
            _btnMain.AccessibleDescription = "在后台执行一次深度整理，释放可回收内存";
            _btnMain.Click += delegate { Host.StartClean(CleanLevel.Deep, "一键轻松（深度整理）"); };
            Controls.Add(_btnMain);

            _btnLight = new PillButton();
            _btnLight.Kind = ButtonKind.Secondary;
            _btnLight.Icon = IconKind.Leaf;
            _btnLight.Text = "轻量整理";
            _btnLight.FontSize = 13f;
            _btnLight.Radius = 14f;
            _btnLight.Surface = SurfaceKind.Card;
            _btnLight.AccessibleName = "轻量整理";
            _btnLight.AccessibleDescription = "只整理后台进程工作集，更快更轻";
            _btnLight.Click += delegate { Host.StartClean(CleanLevel.Light, "轻量整理"); };
            Controls.Add(_btnLight);

            _btnCheckUpdate = new PillButton();
            _btnCheckUpdate.Kind = ButtonKind.Secondary;
            _btnCheckUpdate.Icon = IconKind.Refresh;
            _btnCheckUpdate.Text = "检测更新";
            _btnCheckUpdate.FontSize = 11.5f;
            _btnCheckUpdate.Radius = 12f;
            _btnCheckUpdate.Surface = SurfaceKind.Card;
            _btnCheckUpdate.AccessibleName = "检测更新";
            _btnCheckUpdate.AccessibleDescription = "手动访问 GitHub Releases 检查最新版本；启动软件时也会自动检测一次（可在设置 → 项目与更新中关闭）";
            _btnCheckUpdate.Click += OnCheckUpdateClick;
            _btnCheckUpdate.PaintBackdrop = PaintUpdateButtonBackdrop;
            Controls.Add(_btnCheckUpdate);


            _tglAuto = MakeToggle("自动守护", "按需自动整理，省心又轻快");
            _tglAuto.CheckedChanged += OnAutoToggled;
            Controls.Add(_tglAuto);
            _tglGame = MakeToggle("游戏模式", "保护游戏，不打扰");
            _tglGame.CheckedChanged += OnGameToggled;
            Controls.Add(_tglGame);
            _tglAutoStart = MakeToggle("开机自启", "登录后自动守护");
            _tglAutoStart.AccessibleDescription = "开机自动启动；管理员模式使用计划任务，受限模式使用当前用户启动项，移动文件夹后需重新开启";
            _tglAutoStart.CheckedChanged += OnAutoStartToggled;
            Controls.Add(_tglAutoStart);
            _tglAdmin = MakeToggle("管理员模式", "受限模式 · 可请求管理员权限");
            _tglAdmin.AccessibleDescription = "开启后启动时请求管理员权限；关闭后直接以普通权限运行，不再弹出 UAC";
            _tglAdmin.CheckedChanged += OnAdminToggled;
            Controls.Add(_tglAdmin);

            IList<ThemePalette> all = Theme.AllPalettes;
            for (int i = 0; i < _swatches.Length && i < all.Count; i++)
            {
                ThemeSwatch sw = new ThemeSwatch(all[i].Id);
                sw.Surface = SurfaceKind.Card;
                sw.Click += OnSwatchPicked;
                _swatches[i] = sw;
                Controls.Add(sw);
            }
            _toast = new ToastView();
            _toast.Hidden += delegate { Invalidate(); };
            Controls.Add(_toast);
            _ring = new RingView();
            _ring.Label = "已用内存";
            Controls.Add(_ring);
        }

        private ToggleSwitch MakeToggle(string name, string desc)
        {
            ToggleSwitch t = new ToggleSwitch();
            t.Surface = SurfaceKind.Card;
            t.Text = name;
            t.AccessibleName = name;
            t.AccessibleDescription = desc;
            return t;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _toastTimer != null) { try { _toastTimer.Stop(); _toastTimer.Dispose(); } catch (Exception) { } _toastTimer = null; }
            base.Dispose(disposing);
        }

        public override void ApplyTheme()
        {
            base.ApplyTheme();
            SyncSwatches();
        }

        private void SyncSwatches()
        {
            for (int i = 0; i < _swatches.Length; i++)
            {
                if (_swatches[i] != null) _swatches[i].Selected = _swatches[i].ThemeId == Theme.ThemeId;
            }
        }

        // ---- Layout ----
        private void ComputeLayout()
        {
            if (Width <= 0 || Height <= 0) return;
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            float cw = Math.Min(w - 48f, 880f);
            if (cw < 320f) cw = Math.Max(200f, w - 32f);
            _cw = cw; _x0 = (w - cw) / 2f;
            _headerY = 10f;
            _banner = !Host.IsElevatedUi;
            float y = _headerY + 44f + 8f;
            _bannerY = y - 2f; _bannerH = _banner ? 32f : 0f;
            if (_banner) y += 38f;
            _footerY = h - 10f - 20f;
            _themeY = _footerY - 8f - 108f;
            _tilesY = _themeY - 8f - 86f;
            _heroY = y;
            float avail = _tilesY - 8f - _heroY;
            _heroH = Math.Max(150f, Math.Min(340f, avail));
            // Tall windows (e.g. maximized on a 1080p screen): keep the hero, toggles and theme picker as one centred group
            // instead of pinning the controls to the bottom and leaving a large empty band between them and the hero.
            float tallGroupH = 340f + 8f + 86f + 8f + 108f;
            float tallAreaTop = y;
            float tallAreaBottom = _footerY - 8f;
            float tallExtra = (tallAreaBottom - tallAreaTop) - tallGroupH;
            if (avail > 340f + 40f && tallExtra > 0f)
            {
                float topShift = Math.Min(tallExtra / 2f, 180f);
                _heroY = tallAreaTop + topShift;
                _heroH = 340f;
                _tilesY = _heroY + _heroH + 8f;
                _themeY = _tilesY + 86f + 8f;
            }

            // hero children
            float pad = 18f;
            float btnH = 44f;
            float btnMainW = 152f;
            float btnLightW = 116f;
            // ring gauge child (only this small disc repaints during value animations)
            float ringD = Math.Min(_heroH - 28f, Math.Min(220f, _cw * 0.34f));
            if (ringD < 110f) ringD = 110f;
            _ringD = ringD;
            _ring.Bounds = Theme.R(_x0 + pad, _heroY + (_heroH - ringD) / 2f, ringD, ringD);
            float rx = _x0 + pad + ringD + 22f;
            float btnY = _heroY + _heroH - pad - btnH;
            _btnMain.Bounds = Theme.R(rx, btnY, btnMainW, btnH);
            _btnLight.Bounds = Theme.R(rx + btnMainW + 10f, btnY, btnLightW, btnH);
            // 简洁页右上角：手动检测更新入口（与标题同一行）
            _btnCheckUpdate.Bounds = Theme.R(_x0 + _cw - 116f, _headerY + 2f, 116f, 32f);

            // toggle tiles
            float gap = 10f;
            float tileW = (cw - gap * 3f) / 4f;
            for (int i = 0; i < 4; i++) _tileRects[i] = new RectangleF(_x0 + i * (tileW + gap), _tilesY, tileW, 86f);
            ToggleSwitch[] tgl = new ToggleSwitch[] { _tglAuto, _tglGame, _tglAutoStart, _tglAdmin };
            for (int i = 0; i < 4; i++)
            {
                RectangleF tr = _tileRects[i];
                tgl[i].Bounds = Theme.R(tr.Right - 14f - 48f, tr.Y + 14f, 48f, 27f);
            }

            // theme swatches
            float sw = (cw - 16f) / 7f;
            for (int i = 0; i < _swatches.Length; i++)
            {
                if (_swatches[i] != null) _swatches[i].Bounds = Theme.R(_x0 + 8f + i * sw, _themeY + 26f, sw, 78f);
            }

        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            ComputeLayout();
        }

        // ---- Lifecycle ----
        protected override void OnActivated()
        {
            ComputeLayout();
            SyncSwatches();
            RefreshAutoStart();
            RefreshAdminToggle();
            try { Host.EnsureVmInfo(false); } catch (Exception) { }
            if (_pendingToast != null && (DateTime.Now - _pendingAt).TotalSeconds < 6.0)
            {
                string t = _pendingToast; bool w = _pendingToastWarn;
                _pendingToast = null;
                ShowToast(t, w, false);
            }
        }

        protected override void OnHostShown()
        {
            RefreshAutoStart();
        }

        // ---- Toggles ----
        private void OnAutoToggled(object sender, EventArgs e)
        {
            if (_sync) return;
            bool want = _tglAuto.Checked;
            if (!Host.SetAutoGuard(want))
            {
                _sync = true; _tglAuto.Checked = !want; _sync = false;
                ShowToast("切换自动守护没成功，请稍后再试", true, false);
            }
        }

        private void OnGameToggled(object sender, EventArgs e)
        {
            if (_sync) return;
            bool want = _tglGame.Checked;
            if (!Host.SetManualGameMode(want))
            {
                _sync = true; _tglGame.Checked = !want; _sync = false;
                ShowToast("切换游戏模式没成功，请稍后再试", true, false);
            }
        }

        private void RefreshAutoStart()
        {
            bool installed = false;
            try { installed = SystemIntegration.IsStartupInstalled(); } catch (Exception) { }
            _loadingStartup = true;
            _tglAutoStart.Checked = installed;
            _loadingStartup = false;
        }

        private void OnAutoStartToggled(object sender, EventArgs e)
        {
            if (_sync || _loadingStartup) return;
            bool want = _tglAutoStart.Checked;
            StartupResult res = null;
            try
            {
                if (want) res = SystemIntegration.InstallStartup(Application.ExecutablePath);
                else res = SystemIntegration.UninstallStartup();
            }
            catch (Exception ex)
            {
                res = new StartupResult(); res.Success = false; res.Message = "操作失败：" + ex.Message;
            }
            bool installed = false;
            try { installed = SystemIntegration.IsStartupInstalled(); } catch (Exception) { }
            _loadingStartup = true;
            _tglAutoStart.Checked = installed;
            _loadingStartup = false;
            bool ok = res != null && res.Success && installed == want;
            string msg = (res != null && !string.IsNullOrEmpty(res.Message)) ? res.Message : (ok ? (want ? "已开启开机自启" : "已取消开机自启") : "开机自启设置没有成功");
            ShowToast(msg, !ok, false);
            Invalidate();
        }

        private bool CurrentRunAsAdmin()
        {
            try { return Host.Engine.GetConfig().RunAsAdmin; } catch (Exception) { return true; }
        }

        private void RefreshAdminToggle()
        {
            _runAsAdmin = CurrentRunAsAdmin();
            _loadingAdmin = true;
            // Switch reflects effective state: admin + preference. In limited mode it is always OFF so turning it ON requests elevation.
            _tglAdmin.Checked = Host.IsElevatedUi && _runAsAdmin;
            _loadingAdmin = false;
            Invalidate();
        }

        private void OnAdminToggled(object sender, EventArgs e)
        {
            if (_sync || _loadingAdmin) return;
            bool want = _tglAdmin.Checked;
            bool elevated = Host.IsElevatedUi;
            if (!want)
            {
                if (!Host.SetRunAsAdmin(false))
                {
                    _loadingAdmin = true; _tglAdmin.Checked = true; _loadingAdmin = false;
                    ShowToast("保存设置没有成功，请稍后再试", true, false);
                    return;
                }
                _runAsAdmin = false;
                if (elevated)
                {
                    Host.ReapplyStartupForAdminChange();
                    ShowToast("已关闭：下次启动以普通权限运行，不再弹 UAC；本次仍为管理员", false, false);
                }
                else ShowToast("已关闭：下次启动以普通权限运行，不再请求管理员权限", false, false);
            }
            else
            {
                if (elevated)
                {
                    if (!Host.SetRunAsAdmin(true))
                    {
                        _loadingAdmin = true; _tglAdmin.Checked = false; _loadingAdmin = false;
                        ShowToast("保存设置没有成功，请稍后再试", true, false);
                        return;
                    }
                    _runAsAdmin = true;
                    Host.ReapplyStartupForAdminChange();
                    ShowToast("已开启：下次启动仍会请求管理员权限", false, false);
                }
                else
                {
                    if (Host.IsCleaningUi)
                    {
                        _loadingAdmin = true; _tglAdmin.Checked = false; _loadingAdmin = false;
                        ShowToast("正在整理，稍等一下再切换管理员模式", true, false);
                        return;
                    }
                    if (!Host.SetRunAsAdmin(true))
                    {
                        _loadingAdmin = true; _tglAdmin.Checked = false; _loadingAdmin = false;
                        ShowToast("保存设置没有成功，请稍后再试", true, false);
                        return;
                    }
                    _runAsAdmin = true;
                    ShowToast("正在请求管理员权限…", false, false);
                    bool ok = Host.RequestElevateRestart();
                    if (!ok)
                    {
                        Host.SetRunAsAdmin(false);
                        _runAsAdmin = false;
                        _loadingAdmin = true; _tglAdmin.Checked = false; _loadingAdmin = false;
                        ShowToast("未获得管理员权限，仍为受限模式", true, false);
                    }
                }
            }
            Invalidate();
        }
        /// <summary>
        /// Paints the current page backdrop behind the header update pill, so the control does not show a square White box
        /// around the rounded pill on the gradient page background.
        /// </summary>
        /// <summary>Keep the header update pill in sync with ambient backdrop drift and theme-switch pulse repaints.</summary>
        public override void OnBackdropRefreshed()
        {
            if (_btnCheckUpdate != null && _btnCheckUpdate.Visible) _btnCheckUpdate.Invalidate();
        }

        private void PaintUpdateButtonBackdrop(Graphics g, Rectangle bounds)
        {
            try
            {
                // Use the same cached page backdrop and the child's device-pixel offset: the PillButton Graphics is in
                // control pixels, so pass (-Left,-Top) to draw the matching slice of the page background behind it.
                float w = ClientSize.Width / Theme.S;
                float h = ClientSize.Height / Theme.S;
                Theme.PaintBackdropForChild(g, w, h, _btnCheckUpdate.Left, _btnCheckUpdate.Top);
            }
            catch (Exception)
            {
                try { g.Clear(Theme.Bg); } catch (Exception) { }
            }
        }

        private void OnCheckUpdateClick(object sender, EventArgs e)
        {
            if (_updateBusy) return;
            _updateBusy = true;
            _btnCheckUpdate.Enabled = false;
            _btnCheckUpdate.Loading = true;
            _btnCheckUpdate.Text = "检测中…";
            try
            {
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    UpdateCheckResult res;
                    try { res = UpdateChecker.Check(UpdateChecker.CurrentVersion); }
                    catch (Exception ex)
                    {
                        res = new UpdateCheckResult();
                        res.CurrentVersion = UpdateChecker.CurrentVersion;
                        res.Error = string.IsNullOrEmpty(ex.Message) ? "未知错误" : ex.Message;
                    }
                    try
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        BeginInvoke((MethodInvoker)delegate { FinishUpdateCheck(res); });
                    }
                    catch (Exception) { }
                });
            }
            catch (Exception ex)
            {
                UpdateCheckResult fail = new UpdateCheckResult();
                fail.CurrentVersion = UpdateChecker.CurrentVersion;
                fail.Error = string.IsNullOrEmpty(ex.Message) ? "无法启动后台检测" : ex.Message;
                FinishUpdateCheck(fail);
            }
        }

        private void FinishUpdateCheck(UpdateCheckResult res)
        {
            _updateBusy = false;
            if (IsDisposed) return;
            _btnCheckUpdate.Enabled = true;
            _btnCheckUpdate.Loading = false;
            _btnCheckUpdate.Text = "检测更新";
            Invalidate();
            if (res != null && res.Success && res.HasUpdate)
            {
                UpdateDialog.Show(Host, res);
                return;
            }
            if (res == null || !res.Success)
            {
                string err = res == null || string.IsNullOrEmpty(res.Error) ? "未知错误" : res.Error;
                MessageBox.Show(this, "检测更新失败：" + err + "\n\n请检查网络后重试，或到设置 →「项目与更新」手动查看。\n（不影响本地内存整理功能）", "检测更新失败", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            MessageBox.Show(this, "已是最新版本（v" + res.CurrentVersion + "）。", "检测更新", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnSwatchPicked(object sender, EventArgs e)
        {
            ThemeSwatch sw = sender as ThemeSwatch;
            if (sw == null) return;
            Host.ApplyThemeFromUi(sw.ThemeId);
        }

        // ---- Data ----
        public override void RefreshData(GuardSnapshot snap, bool force)
        {
            if (snap == null) return;
            int load = snap.Memory != null ? snap.Memory.LoadPercent : 0;
            if (load < 0) load = 0; if (load > 100) load = 100;
            bool busy = Host.IsCleaningUi;
            SyncControls(snap, busy);
            // Ring/digit animation is fully owned by the RingView child: every target change (including ±1%) flows smoothly,
            // and the parent page is NOT repainted for ring frames.
            _ring.Pressure = snap.Pressure;
            _ring.SetTarget(load);
            string tileSig = (snap.AutoGuard ? "1" : "0") + "|" + (snap.ManualGameMode ? "1" : "0") + "|" + (snap.GameDetected ? (snap.ActiveGameName ?? "") : "") + "|" + (Host.IsElevatedUi ? "1" : "0") + "|" + (_runAsAdmin ? "1" : "0") + "|" + (_tglAutoStart.Checked ? "1" : "0") + "|" + (Host.IsCleaningUi ? "1" : "0");
            bool tileChanged = tileSig != _tileSig;
            _tileSig = tileSig;
            string heroSig = BuildHeroSig(snap);
            bool heroChanged = heroSig != _paintSig;
            _paintSig = heroSig;
            if (force)
            {
                Invalidate();
            }
            else
            {
                if (heroChanged) Invalidate(Theme.R(_x0 - 10f, _heroY - 10f, _cw + 20f, _heroH + 20f));
                if (tileChanged) Invalidate(Theme.R(_x0 - 8f, _tilesY - 8f, _cw + 16f, 86f + 16f));
            }
        }

        /// <summary>Signature of everything the parent page paints inside the hero card; avoids repainting the hero when only the ring value drifts.</summary>
        private string BuildHeroSig(GuardSnapshot snap)
        {
            MemorySnapshot mem = snap.Memory != null ? snap.Memory : new MemorySnapshot();
            StringBuilder sb = new StringBuilder(160);
            sb.Append((int)snap.Pressure).Append('|').Append(snap.IsGameMode ? 'g' : 'o').Append('|').Append(snap.ManualGameMode ? '1' : '0').Append('|').Append(snap.GameDetected ? (snap.ActiveGameName ?? "") : "").Append('|');
            sb.Append(Theme.Gb1(mem.UsedBytes)).Append('|').Append(Theme.Gb1(mem.TotalBytes)).Append('|').Append(Theme.Gb1(mem.AvailableBytes)).Append('|').Append(mem.CommitPercent).Append('|');
            if (snap.LastClean != null) sb.Append(snap.LastClean.FinishedAt.Ticks).Append('|').Append(snap.LastClean.ReleasedBytes).Append('|').Append(snap.LastClean.Level);
            else sb.Append("nolast");
            long gameWs = 0;
            if (snap.TopProcesses != null)
            {
                for (int i = 0; i < snap.TopProcesses.Length; i++)
                {
                    ProcessRow pr = snap.TopProcesses[i];
                    if (pr != null && pr.IsGame && pr.WorkingSetBytes > 0) gameWs += pr.WorkingSetBytes;
                }
            }
            sb.Append('|').Append(gameWs);
            sb.Append('|').Append(BuildVmCompact(Host.VmInfo));
            sb.Append('|').Append(snap.JvmNotice ?? "");
            return sb.ToString();
        }
        private void SyncControls(GuardSnapshot snap, bool busy)
        {
            bool auto = snap != null && snap.AutoGuard;
            bool game = snap != null && snap.ManualGameMode;
            if (_tglAuto.Checked != auto || _tglGame.Checked != game)
            {
                _sync = true;
                _tglAuto.Checked = auto;
                _tglGame.Checked = game;
                _sync = false;
            }
            string mainText = busy ? "正在整理…" : "一键轻松";
            if (_btnMain.Text != mainText) _btnMain.Text = mainText;
            if (_btnMain.Enabled == busy) _btnMain.Enabled = !busy;
            if (_btnMain.Loading != busy) _btnMain.Loading = busy;
            if (_btnLight.Enabled == busy) _btnLight.Enabled = !busy;
            _busyShown = busy;
        }

        protected override void OnOwnAnimFrame(float dt)
        {
            // Confetti only; ring/bar/toast animations live in their own child controls.
            if (_confettiT < 1f)
            {
                _confettiT += dt / 0.95f;
                if (_confettiT > 1f) _confettiT = 1f;
                Animator.Kick();
                Invalidate();
            }
        }
        // ---- Clean toast & confetti ----
        internal void NotifyCleanFinished(CleanResult res)
        {
            string text;
            bool warn = false;
            bool celebrate = false;
            if (res == null)
            {
                text = "整理没有完成，请稍后再试一次";
                warn = true;
            }
            else
            {
                long rel = res.ReleasedBytes > 0 ? res.ReleasedBytes : 0;
                bool hasErr = res.Errors != null && res.Errors.Length > 0;
                if (rel >= 1048576L)
                {
                    text = "可用内存增加约 " + FormatReleased(rel) + "，感觉轻快多了～";
                    celebrate = true;
                }
                else
                {
                    text = "现在已经够清爽啦～暂时没有太多可回收内存";
                }
                if (hasErr && !res.Elevated) text += "（受限模式下仅整理了后台内存）";
                else if (hasErr) { text += "；有 " + res.Errors.Length + " 项系统操作没成功"; warn = true; }
            }
            bool successLook = !warn;
            if (Active && Visible) ShowToast(text, !successLook, celebrate);
            else
            {
                _pendingToast = text; _pendingToastWarn = !successLook; _pendingAt = DateTime.Now;
            }
        }

        private static string FormatReleased(long bytes)
        {
            if (bytes >= 1073741824L) return (bytes / 1073741824.0).ToString("0.0#", CultureInfo.InvariantCulture) + " GB";
            return Math.Max(1L, (long)Math.Round(bytes / 1048576.0)).ToString("0", CultureInfo.InvariantCulture) + " MB";
        }

        private void ShowToast(string text, bool warn, bool celebrate)
        {
            // Toast lives in its own child control so it is always drawn above the theme swatches / toggles / buttons.
            _toast.Show(text ?? "", warn, _x0 + _cw / 2f, _footerY - 58f, _cw - 16f);
            if (celebrate && !warn && !Animator.Reduced) SpawnConfetti();
            Animator.Kick();
            if (_toastTimer == null)
            {
                _toastTimer = new System.Windows.Forms.Timer();
                _toastTimer.Tick += OnToastTimer;
            }
            _toastTimer.Stop();
            _toastTimer.Interval = 3200;
            _toastTimer.Start();
            Invalidate();
        }

        private void OnToastTimer(object sender, EventArgs e)
        {
            _toastTimer.Stop();
            _toast.HideToast();
        }

        private void SpawnConfetti()
        {
            _confetti = new List<Confetti>();
            Color[] cols = new Color[] { Theme.Accent, Theme.Accent2, Theme.Accent3, Theme.Success, Theme.Warning };
            for (int i = 0; i < 26; i++)
            {
                Confetti c = new Confetti();
                double ang = -Math.PI * (0.15 + _rng.NextDouble() * 0.7);
                float sp = 150f + (float)_rng.NextDouble() * 180f;
                c.Vx = (float)Math.Cos(ang) * sp * ((float)_rng.NextDouble() * 1.1f - 0.05f);
                c.Vy = (float)Math.Sin(ang) * sp;
                c.Size = 3.2f + (float)_rng.NextDouble() * 3.4f;
                c.Delay = (float)_rng.NextDouble() * 0.08f;
                c.Spin = (float)(_rng.NextDouble() * 8.0 - 4.0);
                c.Shape = _rng.Next(0, 3);
                c.Color = cols[_rng.Next(0, cols.Length)];
                _confetti.Add(c);
            }
            _confettiT = 0f;
        }

        // ---- Painting ----
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Bg);
            g.ScaleTransform(Theme.S, Theme.S);
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            if (w <= 4f || h <= 4f) return;
            if (_cw <= 0f) ComputeLayout();
            if (_cw <= 0f) return;
            PaintPageBackground(g, w, h);
            g.TranslateTransform(0f, EnterOffset);

            GuardSnapshot snap = Snap;
            MemorySnapshot mem = snap != null && snap.Memory != null ? snap.Memory : new MemorySnapshot();
            PressureLevel pressure = snap != null ? snap.Pressure : PressureLevel.Normal;
            bool gameMode = snap != null && snap.IsGameMode;
            bool autoOn = snap == null || snap.AutoGuard;

            // Header
            Theme.Draw(g, "内存管家", Theme.F(21f, FontStyle.Bold), Theme.Text, _x0, _headerY);
            Theme.DrawEllipsis(g, "我在后台帮你看着内存，让电脑保持轻快～", Theme.F(11.6f, FontStyle.Regular), Theme.Muted, new RectangleF(_x0, _headerY + 27f, Math.Max(80f, _cw - 126f), 16f), StringAlignment.Near);

            // Friendly restricted banner
            if (_banner)
            {
                RectangleF br = new RectangleF(_x0, _bannerY, _cw, _bannerH);
                Theme.FillRound(g, br, 12f, Theme.BannerBg);
                Theme.StrokeRound(g, new RectangleF(br.X + 0.5f, br.Y + 0.5f, br.Width - 1f, br.Height - 1f), 12f, Theme.BannerBorder, 1f);
                IconArtist.Draw(g, IconKind.Lock, new RectangleF(br.X + 12f, br.Y + (br.Height - 14f) / 2f, 14f, 14f), Theme.BannerText, 1.8f);
                Theme.DrawEllipsis(g, "受限模式 · " + FriendlyBanner, Theme.F(11.4f, FontStyle.Regular), Theme.BannerText, new RectangleF(br.X + 34f, br.Y, br.Width - 46f, br.Height), StringAlignment.Near);
            }

            // Hero card
            RectangleF hero = new RectangleF(_x0, _heroY, _cw, _heroH);
            Theme.DrawCard(g, hero, 22f);
            DrawHero(g, hero, snap, mem, pressure, gameMode, autoOn);

            // Toggle tiles
            // Keep tile subtitles short so they still fit at the 860px minimum window width (about 116px of text room).
            // The active game name / details are shown in the hero status text above, not repeated in the tile.
            string gameSub = "保护游戏，不打扰";
            if (snap != null && snap.GameDetected && !string.IsNullOrEmpty(snap.ActiveGameName)) gameSub = "已自动保护";
            else if (snap != null && snap.ManualGameMode) gameSub = "已手动开启，放心玩";
            DrawTile(g, _tileRects[0], IconKind.Shield, "自动守护", autoOn ? "按需自动整理，省心" : "已暂停，可手动整理", _tglAuto.Checked);
            DrawTile(g, _tileRects[1], IconKind.Gamepad, "游戏模式", gameSub, _tglGame.Checked);
            DrawTile(g, _tileRects[2], IconKind.Power, "开机自启", "登录后自动守护", _tglAutoStart.Checked);
            bool elevatedNow = Host.IsElevatedUi;
            string adminSub = elevatedNow ? (_runAsAdmin ? "当前已是管理员" : "下次启动用普通权限") : "受限 · 点击开启管理员";
            DrawTile(g, _tileRects[3], IconKind.Shield, "管理员模式", adminSub, _tglAdmin.Checked);

            // Theme picker: rounded card consistent with the other cards; swatches are inset so the rounded corners stay visible.
            Theme.DrawCard(g, new RectangleF(_x0, _themeY, _cw, 108f), 18f);
            Theme.Draw(g, "挑一个喜欢的颜色", Theme.F(13f, FontStyle.Bold), Theme.Text, _x0 + 16f, _themeY + 9f);
            Theme.DrawRight(g, "当前：" + Theme.ThemeName, Theme.F(11f, FontStyle.Regular), Theme.Muted, _x0 + _cw - 16f, _themeY + 11f);

            // Footer: honesty line only (virtual memory now lives in the hero card under the last-clean line).
            string honesty = "我只整理可回收的缓存与后台内存，不会关闭你的应用，也没法修复应用自身的内存泄漏。";
            Theme.DrawEllipsis(g, honesty, Theme.F(10.5f, FontStyle.Regular), Theme.Muted, new RectangleF(_x0, _footerY + 2f, _cw, 16f), StringAlignment.Near);

            // Confetti (parent paint) — the toast itself is a separate child control (ToastView) above all siblings.
            DrawConfetti(g, w, h);
            PaintPageOverlay(g, w, h);
        }

        private static string BuildVmCompact(VirtualMemoryInfo vm)
        {
            if (vm == null || !vm.QueryOk) return null;
            string drive = (vm.DriveRoot ?? "").TrimEnd('\\');
            string prefix = "虚拟内存 " + (drive.Length > 0 ? drive + " · " : "");
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (vm.AutomaticManaged) return prefix + "系统管理 · 当前 " + (vm.AllocatedMB / 1024.0).ToString("0.0", inv) + " GB";
            if (vm.MaximumMB > 0)
            {
                string range = vm.InitialMB > 0 && vm.InitialMB != vm.MaximumMB
                    ? (vm.InitialMB / 1024.0).ToString("0.#", inv) + "–" + (vm.MaximumMB / 1024.0).ToString("0.#", inv) + " GB"
                    : (vm.MaximumMB / 1024.0).ToString("0.#", inv) + " GB";
                return prefix + range;
            }
            return prefix + "未设置";
        }

        private void DrawHero(Graphics g, RectangleF hero, GuardSnapshot snap, MemorySnapshot mem, PressureLevel pressure, bool gameMode, bool autoOn)
        {
            float pad = 18f;
            // The ring itself is painted by the RingView child control above this card; the parent only draws text/buttons area.
            float rx = hero.X + pad + _ringD + 22f;
            float rw = hero.Right - pad - rx;
            float top = hero.Y + 16f;
            bool critical = pressure == PressureLevel.Critical;
            bool high = pressure == PressureLevel.High;
            string title, sub;
            Color titleColor = Theme.Text;
            if (gameMode)
            {
                title = critical ? "内存有点紧张，先暂停一下～" : "正在游戏，放心玩";
                if (critical) titleColor = Theme.DangerText;
                string gname = snap != null ? snap.ActiveGameName : null;
                if (snap != null && snap.GameDetected && !string.IsNullOrEmpty(gname)) sub = "检测到 " + gname + "，已自动保护";
                else if (snap != null && snap.ManualGameMode) sub = "游戏模式已手动开启，已自动保护";
                else sub = "已进入游戏模式，已自动保护";
            }
            else if (critical) { title = "内存有点紧张，让我来帮你"; titleColor = Theme.DangerText; sub = "点一下“一键轻松”，我会尽量腾出可回收内存"; }
            else if (high) { title = "有点挤，我来整理"; titleColor = Theme.WarningSoft; sub = "内存快到设定阈值啦，点一下“一键轻松”松口气"; }
            else { title = "内存很轻松"; sub = "状态不错，保持轻松～"; }

            Theme.DrawEllipsis(g, title, Theme.F(24f, FontStyle.Bold), titleColor, new RectangleF(rx, top, rw, 34f), StringAlignment.Near);
            Theme.DrawEllipsis(g, sub, Theme.F(11.6f, FontStyle.Regular), Theme.Muted, new RectangleF(rx, top + 36f, rw, 17f), StringAlignment.Near);
            string memLine = "已用 " + Theme.Gb1(mem.UsedBytes) + " / 共 " + Theme.Gb1(mem.TotalBytes) + " · 可用 " + Theme.Gb1(mem.AvailableBytes);
            Theme.DrawEllipsis(g, memLine, Theme.F(12.2f, FontStyle.Bold), Theme.TextSoft, new RectangleF(rx, top + 58f, rw, 18f), StringAlignment.Near);

            // reminders (friendly, honest)
            List<string> reminders = new List<string>();
            if (mem.CommitPercent >= 90) reminders.Add("提交内存偏高啦：整理没法降低已提交内存，建议关掉一些大应用或检查页面文件");
            long gameWs = 0;
            if (snap != null && snap.TopProcesses != null)
            {
                for (int i = 0; i < snap.TopProcesses.Length; i++)
                {
                    ProcessRow pr = snap.TopProcesses[i];
                    if (pr != null && pr.IsGame && pr.WorkingSetBytes > 0) gameWs += pr.WorkingSetBytes;
                }
            }
            if (gameWs >= 4L * 1024L * 1024L * 1024L && (gameWs >= 10L * 1024L * 1024L * 1024L || (double)gameWs >= 0.65 * (double)mem.UsedBytes))
            {
                reminders.Add("游戏自己已经占了约 " + Theme.Bytes(gameWs) + " 内存；如果越来越卡，可以调低画质/模组或重启游戏");
            }
            if (snap != null && !string.IsNullOrEmpty(snap.JvmNotice)) reminders.Add(snap.JvmNotice);

            float btnTop = _btnMain.Top / Theme.S;
            float lineY = top + 82f;
            float limit = btnTop - 6f;
            float afterY = lineY + 18f;
            if (reminders.Count == 0)
            {
                string last = "还没有整理过，点一下“一键轻松”试试～";
                if (snap != null && snap.LastClean != null) last = "上次整理 " + Theme.Clock(snap.LastClean.FinishedAt) + " · 已释放约 " + Theme.Bytes(snap.LastClean.ReleasedBytes);
                if (lineY + 16f <= limit) Theme.DrawEllipsis(g, last, Theme.F(10.8f, FontStyle.Regular), Theme.Muted, new RectangleF(rx, lineY, rw, 16f), StringAlignment.Near);
            }
            else
            {
                Font rf = Theme.F(10.8f, FontStyle.Regular);
                float ly = lineY;
                for (int i = 0; i < reminders.Count && ly + 16f <= limit; i++)
                {
                    if (i == 0) IconArtist.Draw(g, IconKind.Warning, new RectangleF(rx, ly + 2f, 12f, 12f), Theme.Warning, 1.8f);
                    Theme.DrawEllipsis(g, reminders[i], rf, Theme.WarningSoft, new RectangleF(rx + 18f, ly, rw - 18f, 16f), StringAlignment.Near);
                    ly += 18f;
                }
                afterY = ly + 2f;
            }
            // Virtual memory line: sits directly under the last-clean/reminder line.
            string vmLine = BuildVmCompact(Host.VmInfo);
            if (!string.IsNullOrEmpty(vmLine) && afterY + 16f <= limit)
                Theme.DrawEllipsis(g, vmLine, Theme.F(10.8f, FontStyle.Regular), Theme.Muted, new RectangleF(rx, afterY, rw, 16f), StringAlignment.Near);
        }

        private void DrawTile(Graphics g, RectangleF r, IconKind icon, string title, string sub, bool on)
        {
            Theme.DrawCard(g, r, 18f);
            float ix = r.X + 14f, iy = r.Y + 13f;
            Theme.Circle(g, ix + 15f, iy + 15f, 15f, Theme.Mix(Theme.Card, on ? Theme.Accent : Theme.Muted, 0.17f));
            IconArtist.Draw(g, icon, new RectangleF(ix + 8f, iy + 8f, 14f, 14f), on ? Theme.AccentText : Theme.Muted, 1.8f);
            Theme.DrawEllipsis(g, title, Theme.F(13.4f, FontStyle.Bold), Theme.Text, new RectangleF(r.X + 14f, r.Y + 47f, r.Width - 28f, 18f), StringAlignment.Near);
            Theme.DrawEllipsis(g, sub, Theme.F(10.6f, FontStyle.Regular), Theme.Muted, new RectangleF(r.X + 14f, r.Y + 65f, r.Width - 28f, 15f), StringAlignment.Near);
        }

        private void DrawConfetti(Graphics g, float w, float h)
        {
            if (_confetti == null || _confettiT >= 1f) return;
            float bx = _x0 + _cw / 2f;
            float by = h - 64f - 21f;
            for (int i = 0; i < _confetti.Count; i++)
            {
                Confetti c = _confetti[i];
                float t = _confettiT - c.Delay;
                if (t <= 0f) continue;
                float x = bx + c.Vx * t;
                float y = by + c.Vy * t + 320f * t * t;
                float alpha = Math.Max(0f, 1f - t * 1.05f);
                if (alpha <= 0.02f) continue;
                Color col = Color.FromArgb((int)(225 * alpha), c.Color);
                if (c.Shape == 0) Theme.Circle(g, x, y, c.Size * 0.5f, col);
                else
                {
                    GraphicsState st = g.Save();
                    g.TranslateTransform(x, y);
                    g.RotateTransform(c.Spin * t * 160f);
                    if (c.Shape == 1)
                    {
                        using (SolidBrush b = new SolidBrush(col)) g.FillRectangle(b, -c.Size / 2f, -c.Size / 3f, c.Size, c.Size * 0.66f);
                    }
                    else
                    {
                        PointF[] star = new PointF[] { new PointF(0, -c.Size), new PointF(c.Size * 0.28f, -c.Size * 0.28f), new PointF(c.Size, 0), new PointF(c.Size * 0.28f, c.Size * 0.28f), new PointF(0, c.Size), new PointF(-c.Size * 0.28f, c.Size * 0.28f), new PointF(-c.Size, 0), new PointF(-c.Size * 0.28f, -c.Size * 0.28f) };
                        using (SolidBrush b = new SolidBrush(col)) g.FillPolygon(b, star);
                    }
                    g.Restore(st);
                }
            }
        }
    }
}
