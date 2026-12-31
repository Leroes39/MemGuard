using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal enum PageId { Overview = 0, Processes = 1, Settings = 2, Logs = 3 }

    /// <summary>Borderless themed main window: custom chrome, simple/pro modes, page host, tray and clean orchestration.</summary>
    public sealed class MainForm : Form, IThemeAware
    {
        internal const string AppTitle = "内存小憩";
        private const int ResizeFrameLogical = 5;
        private static readonly string ExitRequestFlag = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "MemGuard.exit.request");

        private readonly GuardEngine _engine;
        private readonly Sidebar _sidebar;
        private readonly TitleBar _titleBar;
        private readonly BufferedPanel _pageHost;
        private readonly OverviewPage _overview;
        private readonly ProcessesPage _processes;
        private readonly SettingsPage _settings;
        private readonly LogsPage _logs;
        private readonly SimplePage _simplePage;
        private readonly System.Windows.Forms.Timer _timer;

        private PageBase _current;
        private PageId _lastProPage = PageId.Overview;
        private bool _simple;
        private GuardSnapshot _snap;
        private bool _cleaningRequested;
        private bool _exitRequested;
        private bool _trayHintShown;
        private bool _ready;
        private bool _elevatedUi;
        private DateTime _lastCriticalBalloon = DateTime.MinValue;
        private string _lastTrayText = "";
        private int _lastTrayIcon = -1;
        private OwnedIcon[] _trayIcons;
        private NotifyIcon _tray;
        private ContextMenuStrip _trayMenu;
        private ToolStripMenuItem _miOpen;
        private ToolStripMenuItem _miClean;
        private ToolStripMenuItem _miAuto;
        private ToolStripMenuItem _miGame;
        private ToolStripMenuItem _miExit;
        private Icon _appIcon;
        private VirtualMemoryInfo _vmInfo;
        private bool _vmFetching;
        private DateTime _vmFetchedAt = DateTime.MinValue;
        private System.Windows.Forms.Timer _vmTimer;
        private System.Windows.Forms.Timer _startupUpdateTimer;
        private bool _startupUpdateCheckScheduled;
        private bool _startupUpdateCheckStarted;
        private long _ambientUntilTicks;
        private float _ambientAccum;

        public MainForm(GuardEngine engine, bool startHidden)
        {
            if (engine == null) throw new ArgumentNullException("engine");
            _engine = engine;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            DoubleBuffered = true;
            Text = AppTitle;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            KeyPreview = true;
            BackColor = Theme.Bg;
            AutoScaleMode = AutoScaleMode.None;
            try
            {
                _appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                if (_appIcon != null) Icon = _appIcon;
            }
            catch (Exception) { }

            // Initial size: 1000x660 logical scaled by DPI and clamped to the primary working area.
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            int wantW = Theme.Px(1000), wantH = Theme.Px(660);
            int minW = Math.Min(Theme.Px(860), work.Width);
            int minH = Math.Min(Theme.Px(560), work.Height);
            MinimumSize = new Size(minW, minH);
            int w = Math.Max(minW, Math.Min(wantW, work.Width));
            int h = Math.Max(minH, Math.Min(wantH, work.Height));
            Size = new Size(w, h);
            Location = new Point(work.Left + Math.Max(0, (work.Width - w) / 2), work.Top + Math.Max(0, (work.Height - h) / 2));

            _sidebar = new Sidebar(this);
            _titleBar = new TitleBar(this);
            _pageHost = new BufferedPanel();
            _pageHost.BackColor = Theme.Bg;
            _overview = new OverviewPage(this);
            _processes = new ProcessesPage(this);
            _settings = new SettingsPage(this);
            _logs = new LogsPage(this);
            _simplePage = new SimplePage(this);
            _pageHost.Controls.Add(_overview);
            _pageHost.Controls.Add(_processes);
            _pageHost.Controls.Add(_settings);
            _pageHost.Controls.Add(_logs);
            _pageHost.Controls.Add(_simplePage);
            Controls.Add(_pageHost);
            Controls.Add(_titleBar);
            Controls.Add(_sidebar);
            AttachDrag(_titleBar, 1000f);
            AttachDrag(_sidebar, 76f);

            _timer = new System.Windows.Forms.Timer();
            _timer.Interval = 800;
            _timer.Tick += OnTick;

            try { _snap = _engine.Snapshot; } catch (Exception) { _snap = null; }
            _elevatedUi = _snap != null ? _snap.IsElevated : false;
            _sidebar.SetElevated(_elevatedUi);

            // Mode from persisted config (default: simple mode).
            bool simple = true;
            try { simple = _engine.GetConfig().SimpleMode; } catch (Exception) { simple = true; }
            _simple = simple;
            _sidebar.SetSimpleMode(_simple);
            _titleBar.SetSimpleMode(_simple, false);
            if (_simple)
            {
                _current = _simplePage;
                _sidebar.SetSelected(PageId.Overview);
                _simplePage.EnterPage();
            }
            else
            {
                _current = _overview;
                _sidebar.SetSelected(PageId.Overview);
                _overview.EnterPage();
            }
            UpdateSidebarState();

            BuildTray();
            UpdateTray(true);
            LayoutChrome();
            UpdateRegion();
            _titleBar.SetMaximized(false);

            // Test/QA hooks (inactive unless the env vars are set): open a pro page directly and optionally auto-run one-tap clean.
            try
            {
                string startPage = Environment.GetEnvironmentVariable("MEMGUARD_UI_PAGE");
                if (!_simple && !string.IsNullOrEmpty(startPage))
                {
                    PageId pid = PageId.Overview;
                    if (startPage == "processes") pid = PageId.Processes;
                    else if (startPage == "settings") pid = PageId.Settings;
                    else if (startPage == "logs") pid = PageId.Logs;
                    if (pid != PageId.Overview) ShowPage(pid);
                    string scroll = Environment.GetEnvironmentVariable("MEMGUARD_UI_SCROLL");
                    if (pid == PageId.Settings)
                    {
                        if (string.Equals(scroll, "bottom", StringComparison.OrdinalIgnoreCase)) _settings.ScrollToBottomForTest();
                        else if (string.Equals(scroll, "vm", StringComparison.OrdinalIgnoreCase)) _settings.ScrollToVmForTest();
                    }
                }
                if (string.Equals(Environment.GetEnvironmentVariable("MEMGUARD_UI_AUTOCLEAN"), "1", StringComparison.OrdinalIgnoreCase))
                {
                    System.Windows.Forms.Timer autoT = new System.Windows.Forms.Timer();
                    autoT.Interval = 2200;
                    autoT.Tick += delegate { autoT.Stop(); autoT.Dispose(); try { StartClean(CleanLevel.Deep, "一键轻松（深度整理）"); } catch (Exception) { } };
                    autoT.Start();
                }
            }
            catch (Exception) { }

            Animator.Frame += OnAnimatorFrame;
            _ready = true;
            _timer.Start();
            _vmTimer = new System.Windows.Forms.Timer();
            _vmTimer.Interval = 1600;
            _vmTimer.Tick += OnVmTimerTick;
            _vmTimer.Start();
            // Only check when the window is actually being opened; a minimized-to-tray login/start must not pop a dialog.
            if (!startHidden) ScheduleStartupUpdateCheck();

            if (startHidden)
            {
                // Create the window handle without showing it so wake-up calls via BeginInvoke work.
                IntPtr handle = Handle;
                if (handle == IntPtr.Zero) { }
            }
            else
            {
                StartAnimator();
                WakeAmbient(1.6f);
            }
        }

        // ---- Virtual memory cache (queried off the UI thread; never call WMI from OnPaint) ----
        internal VirtualMemoryInfo VmInfo { get { return _vmInfo; } }

        internal void EnsureVmInfo(bool force)
        {
            if (_vmFetching || IsDisposed) return;
            if (!force && _vmInfo != null && (DateTime.UtcNow - _vmFetchedAt).TotalSeconds < 6.0) return;
            _vmFetching = true;
            ThreadPool.QueueUserWorkItem(delegate(object state)
            {
                VirtualMemoryInfo info = null;
                try { info = VirtualMemoryManager.GetInfo(force); }
                catch (Exception ex) { UiLog.Error("读取虚拟内存信息失败", ex); }
                try { BeginInvoke(new MethodInvoker(delegate() { OnVmInfoFetched(info); })); }
                catch (Exception) { _vmFetching = false; }
            });
        }

        private void OnVmTimerTick(object sender, EventArgs e)
        {
            if (!Visible || WindowState == FormWindowState.Minimized || IsDisposed) return;
            EnsureVmInfo(false);
        }

        private void OnVmInfoFetched(VirtualMemoryInfo info)
        {
            _vmFetching = false;
            if (IsDisposed) return;
            if (info != null)
            {
                _vmInfo = info;
                _vmFetchedAt = DateTime.UtcNow;
                ApplyVmInfoChange();
            }
        }

        internal void SetVmInfo(VirtualMemoryInfo info)
        {
            if (info == null) return;
            _vmInfo = info;
            _vmFetchedAt = DateTime.UtcNow;
            ApplyVmInfoChange();
        }

        private void ApplyVmInfoChange()
        {
            if (!Visible || _current == null) return;
            if (ReferenceEquals(_current, _settings)) _settings.OnVmInfoUpdated();
            else _current.Invalidate();
        }

        // ---- Host API used by pages ----
        internal GuardEngine Engine { get { return _engine; } }
        internal GuardSnapshot Snap { get { return _snap; } }
        internal bool IsElevatedUi { get { return _elevatedUi; } }
        internal bool IsSimpleUi { get { return _simple; } }
        internal bool IsCleaningUi { get { return _cleaningRequested || (_snap != null && _snap.IsCleaning); } }

        private void StartAnimator()
        {
            if (!Animator.Reduced) Animator.Kick();
        }

        private void StopAnimator()
        {
            _ambientUntilTicks = 0;
            Animator.Stop();
        }

        /// <summary>Lets the background blobs drift for a short while after a visible interaction, then rest (keeps idle CPU ~0).</summary>
        private void WakeAmbient(float seconds)
        {
            if (Animator.Reduced) return;
            long until = DateTime.UtcNow.Ticks + (long)(seconds * 10000000.0);
            if (until > _ambientUntilTicks) _ambientUntilTicks = until;
            Animator.Kick();
        }

        private void OnAnimatorFrame(float dt)
        {
            if (!Visible || WindowState == FormWindowState.Minimized || IsDisposed) return;
            if (Theme.Pulse > 0f)
            {
                Animator.Kick();
                if (_current != null) { _current.Invalidate(); _current.OnBackdropRefreshed(); }
            }
            if (DateTime.UtcNow.Ticks < _ambientUntilTicks)
            {
                if (_current == null || !_current.SuppressAmbient)
                {
                    Animator.Kick();
                    _ambientAccum += dt;
                    if (_ambientAccum >= 0.14f)
                    {
                        _ambientAccum = 0f;
                        if (_current != null) { _current.Invalidate(); _current.OnBackdropRefreshed(); }
                    }
                }
                else
                {
                    _ambientAccum = 0f; // settings page is scrolling; skip backdrop repaints this frame
                }
            }
            else
            {
                _ambientAccum = 0.09f;
            }
            if (_current != null) _current.OnAnimFrame(dt);
        }

        private PageBase GetProPage(PageId id)
        {
            switch (id)
            {
                case PageId.Processes: return _processes;
                case PageId.Settings: return _settings;
                case PageId.Logs: return _logs;
                default: return _overview;
            }
        }

        internal void ShowPage(PageId id)
        {
            if (_simple) return;
            PageBase target = GetProPage(id);
            _sidebar.SetSelected(id);
            if (target == _current) { _lastProPage = id; if (target.Visible) target.RefreshData(_snap, true); return; }
            if (_current != null) _current.LeavePage();
            _current = target;
            _lastProPage = id;
            try { GuardSnapshot s = _engine.Snapshot; if (s != null) _snap = s; } catch (Exception) { }
            target.EnterPage();
            WakeAmbient(1.2f);
        }

        /// <summary>Jump from the simple-mode sidebar entry to 专业模式 → 设置 → 虚拟内存.</summary>
        internal void OpenVirtualMemorySettings()
        {
            try
            {
                if (_simple) SetSimpleModeFromUi(false);
                if (_simple) return;
                ShowPage(PageId.Settings);
                _settings.ScrollToVmCard();
                WakeAmbient(1.2f);
            }
            catch (Exception ex)
            {
                UiLog.Error("打开虚拟内存设置失败", ex);
            }
        }

        internal void SetSimpleModeFromUi(bool simple)
        {
            if (simple == _simple) { _titleBar.SetSimpleMode(_simple, false); return; }
            try
            {
                AppConfig cfg = _engine.GetConfig();
                cfg.SimpleMode = simple;
                _engine.ApplyConfig(cfg);
            }
            catch (Exception ex)
            {
                UiLog.Error("保存界面模式失败", ex);
                _titleBar.SetSimpleMode(_simple, true);
                return;
            }
            _simple = simple;
            _sidebar.SetSimpleMode(_simple);
            _titleBar.SetSimpleMode(_simple, true);
            _sidebar.SetSelected(PageId.Overview);
            _lastProPage = PageId.Overview;
            if (_simple)
            {
                if (_current != null) _current.LeavePage();
                _current = _simplePage;
                _simplePage.EnterPage();
            }
            else
            {
                if (_current != null) _current.LeavePage();
                _current = _overview;
                _overview.EnterPage();
            }
            UpdateSidebarState();
            WakeAmbient(1.4f);
        }

        internal void ApplyThemeFromUi(string themeId)
        {
            if (string.IsNullOrEmpty(themeId) || !AppConfig.IsKnownTheme(themeId)) return;
            if (themeId == Theme.ThemeId) return;
            try
            {
                AppConfig cfg = _engine.GetConfig();
                cfg.ThemeId = themeId;
                _engine.ApplyConfig(cfg);
            }
            catch (Exception ex)
            {
                UiLog.Error("保存主题失败", ex);
                return;
            }
            Theme.Apply(themeId);
            Theme.Pulse = Animator.Reduced ? 0f : 1f;
            ApplyThemeToUi();
            WakeAmbient(1.2f);
        }

        private void ApplyThemeToUi()
        {
            BackColor = Theme.Bg;
            Theme.RefreshTree(this);
            ApplyMenuTheme();
            RebuildTrayIcons();
            UpdateTray(true);
            Invalidate(true);
        }

        public void ApplyTheme()
        {
            BackColor = Theme.Bg;
            Invalidate(true);
        }

        // ---- Clean orchestration ----
        internal bool StartClean(CleanLevel level, string reason)
        {
            if (_exitRequested || IsDisposed) return false;
            if (_cleaningRequested || (_snap != null && _snap.IsCleaning)) return false;
            _cleaningRequested = true;
            if (_current != null && _current.Visible) _current.RefreshData(_snap, true);
            Thread t = new Thread(delegate()
            {
                CleanResult res = null;
                try { res = _engine.CleanNow(level, reason); }
                catch (Exception ex) { UiLog.Error("后台整理异常", ex); }
                try
                {
                    BeginInvoke(new MethodInvoker(delegate() { OnCleanCompleted(res, level); }));
                }
                catch (Exception)
                {
                    _cleaningRequested = false;
                }
            });
            t.IsBackground = true;
            t.Name = "MemGuard.UI.Clean";
            t.Start();
            return true;
        }

        private void OnCleanCompleted(CleanResult res, CleanLevel level)
        {
            _cleaningRequested = false;
            if (IsDisposed) return;
            try
            {
                GuardSnapshot s = _engine.Snapshot;
                if (s != null) _snap = s;
            }
            catch (Exception) { }
            UpdateTray(false);
            SyncElevated();
            if (_current != null && _current.Visible) _current.RefreshData(_snap, true);
            _overview.NotifyCleanFinished(res);
            _simplePage.NotifyCleanFinished(res);
            WakeAmbient(1.8f);
        }

        internal bool SetAutoGuard(bool enabled)
        {
            try
            {
                _engine.SetAutoGuard(enabled);
                GuardSnapshot s = _engine.Snapshot; if (s != null) _snap = s;
                UpdateTray(false);
                UpdateSidebarState();
                if (_current != null && _current.Visible) _current.RefreshData(_snap, true);
                return true;
            }
            catch (Exception ex)
            {
                UiLog.Error("切换自动守护失败", ex);
                return false;
            }
        }

        internal bool SetManualGameMode(bool enabled)
        {
            try
            {
                _engine.SetManualGameMode(enabled);
                GuardSnapshot s = _engine.Snapshot; if (s != null) _snap = s;
                UpdateTray(false);
                UpdateSidebarState();
                SyncTrayMenu();
                if (_current != null && _current.Visible) _current.RefreshData(_snap, true);
                return true;
            }
            catch (Exception ex)
            {
                UiLog.Error("切换游戏模式失败", ex);
                return false;
            }
        }

        internal bool SetRunAsAdmin(bool enabled)
        {
            try
            {
                AppConfig cfg = _engine.GetConfig();
                cfg.RunAsAdmin = enabled;
                _engine.ApplyConfig(cfg);
                return true;
            }
            catch (Exception ex)
            {
                UiLog.Error("保存管理员模式偏好失败", ex);
                return false;
            }
        }

        /// <summary>If auto-start is installed, re-apply it so the mechanism matches the new RunAsAdmin preference.</summary>
        internal void ReapplyStartupForAdminChange()
        {
            try
            {
                if (!SystemIntegration.IsStartupInstalled()) return;
                SystemIntegration.InstallStartup(Application.ExecutablePath);
            }
            catch (Exception ex) { UiLog.Error("更新开机自启方式失败", ex); }
        }

        /// <summary>Relaunch elevated (UAC). Returns false when the user cancels or the prompt fails; the caller rolls back the preference.</summary>
        internal bool RequestElevateRestart()
        {
            if (_exitRequested || IsDisposed) return false;
            if (IsCleaningUi) return false;
            try
            {
                string dir = AppPaths.DataDir;
                string args = "--elevated --data-dir \"" + dir + "\"";
                StartupResult r = SystemIntegration.LaunchElevated(Application.ExecutablePath, args);
                if (r == null || !r.Success) return false;
                _exitRequested = true;
                try { if (_tray != null) _tray.Visible = false; } catch (Exception) { }
                try { Hide(); } catch (Exception) { }
                try { Close(); } catch (Exception) { }
                return true;
            }
            catch (Exception ex)
            {
                UiLog.Error("请求管理员权限重启失败", ex);
                return false;
            }
        }
        // ---- Window chrome operations ----
        internal void BeginWindowDrag()
        {
            try
            {
                Native.ReleaseCapture();
                Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, (IntPtr)Native.HTCAPTION, IntPtr.Zero);
            }
            catch (Exception) { }
        }

        internal void ToggleMaximize()
        {
            if (WindowState == FormWindowState.Maximized) WindowState = FormWindowState.Normal;
            else WindowState = FormWindowState.Maximized;
        }

        internal void MinimizeWindow()
        {
            WindowState = FormWindowState.Minimized;
        }

        internal void CloseToTray()
        {
            Close();
        }

        // ---- One-shot startup update check (manual "检测更新" remains available) ----
        internal bool IsStartupUpdateCheckEnabled()
        {
            try { return _engine.GetConfig().AutoUpdateCheck; }
            catch (Exception) { return true; }
        }

        internal void SetStartupUpdateCheckEnabled(bool enabled)
        {
            try { _engine.SetAutoUpdateCheck(enabled); }
            catch (Exception ex) { UiLog.Error("保存启动自动检测更新设置失败", ex); }
            try { if (_settings != null) _settings.SyncAutoUpdateCheckFromEngine(); } catch (Exception) { }
        }

        private void ScheduleStartupUpdateCheck()
        {
            if (_startupUpdateCheckScheduled) return;
            _startupUpdateCheckScheduled = true;
            if (!IsStartupUpdateCheckEnabled()) return;
            System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            timer.Interval = 2200;
            timer.Tick += delegate(object sender, EventArgs e)
            {
                timer.Stop();
                try { timer.Dispose(); } catch (Exception) { }
                if (ReferenceEquals(_startupUpdateTimer, timer)) _startupUpdateTimer = null;
                StartStartupUpdateCheck();
            };
            _startupUpdateTimer = timer;
            timer.Start();
        }

        private void StartStartupUpdateCheck()
        {
            if (_startupUpdateCheckStarted || _exitRequested || IsDisposed) return;
            if (!IsStartupUpdateCheckEnabled()) return;
            _startupUpdateCheckStarted = true;
            try
            {
                ThreadPool.QueueUserWorkItem(delegate(object state)
                {
                    UpdateCheckResult res = null;
                    try { res = UpdateChecker.Check(UpdateChecker.CurrentVersion); }
                    catch (Exception) { res = null; }
                    if (res == null || !res.Success || !res.HasUpdate) return;
                    try
                    {
                        if (IsDisposed || !IsHandleCreated) return;
                        BeginInvoke(new MethodInvoker(delegate()
                        {
                            try
                            {
                                if (IsDisposed || _exitRequested) return;
                                if (!IsStartupUpdateCheckEnabled()) return;
                                UpdateDialog.Show(this, res);
                            }
                            catch (Exception ex) { UiLog.Error("显示启动更新提示失败", ex); }
                        }));
                    }
                    catch (Exception) { }
                });
            }
            catch (Exception ex) { UiLog.Error("启动自动检测更新失败", ex); }
        }

        internal void RequestExit()
        {
            _exitRequested = true;
            try
            {
                if (InvokeRequired) BeginInvoke(new MethodInvoker(delegate() { Close(); }));
                else Close();
            }
            catch (Exception) { }
        }

        internal void ShowFromTray()
        {
            if (_exitRequested || IsDisposed) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new MethodInvoker(delegate() { ShowFromTray(); })); } catch (Exception) { }
                return;
            }
            try
            {
                if (!Visible) Show();
                if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                Activate();
                BringToFront();
                Native.SetForegroundWindow(Handle);
            }
            catch (Exception ex) { UiLog.Error("显示主界面失败", ex); }
            RefreshNow(true);
            if (_current != null) _current.HostShown();
        }

        private void AttachDrag(Control target, float maxYLogical)
        {
            bool armed = false;
            Point down = Point.Empty;
            target.MouseDown += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.Clicks == 1 && e.Y <= Theme.Px(maxYLogical))
                {
                    armed = true;
                    down = e.Location;
                    target.Capture = true;
                }
            };
            target.MouseMove += delegate(object s, MouseEventArgs e)
            {
                if (armed && (e.Button & MouseButtons.Left) != 0)
                {
                    int dx = Math.Abs(e.X - down.X);
                    int dy = Math.Abs(e.Y - down.Y);
                    int th = Theme.Px(4);
                    if (dx > th || dy > th)
                    {
                        armed = false;
                        target.Capture = false;
                        BeginWindowDrag();
                    }
                }
            };
            target.MouseUp += delegate(object s, MouseEventArgs e)
            {
                if (armed) { armed = false; target.Capture = false; }
            };
            target.MouseDoubleClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left && e.Y <= Theme.Px(maxYLogical))
                {
                    armed = false;
                    target.Capture = false;
                    ToggleMaximize();
                }
            };
        }

        // ---- Tray ----
        private void BuildTray()
        {
            RebuildTrayIcons();

            _trayMenu = new ContextMenuStrip();
            _trayMenu.BackColor = Theme.Mix(Theme.Card, Theme.Bg, 0.25f);
            _trayMenu.ForeColor = Theme.Text;
            _trayMenu.Font = Theme.Native(12.5f, FontStyle.Regular);
            _trayMenu.Renderer = new DarkMenuRenderer();
            _trayMenu.ShowImageMargin = false;
            _trayMenu.ShowCheckMargin = true;
            _trayMenu.DropShadowEnabled = true;
            _trayMenu.Padding = new Padding(Theme.Px(5), Theme.Px(6), Theme.Px(5), Theme.Px(6));

            _miOpen = new ToolStripMenuItem("打开主界面");
            _miOpen.Font = Theme.Native(12.6f, FontStyle.Bold);
            _miOpen.Click += delegate { ShowFromTray(); };
            _miClean = new ToolStripMenuItem("立即优化");
            _miClean.Click += delegate { StartClean(CleanLevel.Deep, "托盘菜单手动优化"); };
            _miAuto = new ToolStripMenuItem("自动守护");
            _miAuto.Click += delegate
            {
                bool cur = _snap != null && _snap.AutoGuard;
                SetAutoGuard(!cur);
                SyncTrayMenu();
            };
            _miGame = new ToolStripMenuItem("游戏模式");
            _miGame.Click += delegate
            {
                bool cur = _snap != null && _snap.ManualGameMode;
                SetManualGameMode(!cur);
                SyncTrayMenu();
            };
            _miExit = new ToolStripMenuItem("退出");
            _miExit.Click += delegate { RequestExit(); };

            _trayMenu.Items.Add(_miOpen);
            _trayMenu.Items.Add(_miClean);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_miAuto);
            _trayMenu.Items.Add(_miGame);
            _trayMenu.Items.Add(new ToolStripSeparator());
            _trayMenu.Items.Add(_miExit);
            _trayMenu.Opening += delegate { SyncTrayMenu(); };

            _tray = new NotifyIcon();
            _tray.Icon = _trayIcons[0].Icon;
            _tray.Text = AppTitle;
            _tray.ContextMenuStrip = _trayMenu;
            _tray.Visible = true;
            _tray.DoubleClick += delegate { ShowFromTray(); };
            _lastTrayIcon = 0;
        }

        private void RebuildTrayIcons()
        {
            OwnedIcon[] old = _trayIcons;
            int iconSize = Math.Max(16, Theme.Px(16f));
            OwnedIcon[] made = new OwnedIcon[3];
            try
            {
                made[0] = OwnedIcon.CreateBrand(iconSize);
                made[1] = OwnedIcon.CreateBrand(iconSize);
                made[2] = OwnedIcon.CreateBrand(iconSize);
            }
            catch (Exception ex) { UiLog.Error("生成托盘图标失败", ex); }
            _trayIcons = made;
            if (_tray != null && _trayIcons[0] != null)
            {
                int ip = _lastTrayIcon < 0 || _lastTrayIcon > 2 ? 0 : _lastTrayIcon;
                _tray.Icon = _trayIcons[ip].Icon;
            }
            if (old != null)
            {
                for (int i = 0; i < old.Length; i++) { try { if (old[i] != null) old[i].Dispose(); } catch (Exception) { } }
            }
        }

        private void ApplyMenuTheme()
        {
            if (_trayMenu == null) return;
            try
            {
                _trayMenu.BackColor = Theme.Mix(Theme.Card, Theme.Bg, 0.25f);
                _trayMenu.ForeColor = Theme.Text;
                _trayMenu.Invalidate();
            }
            catch (Exception) { }
        }

        private void SyncTrayMenu()
        {
            if (_trayMenu == null) return;
            try
            {
                _miAuto.Checked = _snap != null && _snap.AutoGuard;
                _miGame.Checked = _snap != null && _snap.ManualGameMode;
                _miClean.Enabled = !IsCleaningUi;
            }
            catch (Exception) { }
        }

        private void UpdateTray(bool force)
        {
            if (_tray == null) return;
            try
            {
                PressureLevel p = _snap != null ? _snap.Pressure : PressureLevel.Normal;
                int ip = p == PressureLevel.Critical ? 2 : (p == PressureLevel.High ? 1 : 0);
                if (_trayIcons != null && _trayIcons[ip] != null && (force || ip != _lastTrayIcon))
                {
                    _tray.Icon = _trayIcons[ip].Icon;
                    _lastTrayIcon = ip;
                }
                int load = _snap != null && _snap.Memory != null ? _snap.Memory.LoadPercent : 0;
                string text = "内存小憩 · 内存 " + load + "%";
                if (text.Length > 63) text = text.Substring(0, 63);
                if (text != _lastTrayText)
                {
                    _tray.Text = text;
                    _lastTrayText = text;
                }
                DateTime now = DateTime.Now;
                if (p == PressureLevel.Critical && (now - _lastCriticalBalloon).TotalMinutes >= 5.0)
                {
                    _lastCriticalBalloon = now;
                    string tip = "内存有点紧张啦（" + load + "%）。已尝试自动整理；如仍卡顿，请关闭部分后台程序或降低游戏画质。";
                    try { _tray.ShowBalloonTip(5000, "内存紧张", tip, ToolTipIcon.Warning); } catch (Exception) { }
                }
                SyncTrayMenu();
            }
            catch (Exception ex) { UiLog.Error("更新托盘失败", ex); }
        }

        private void DisposeTray()
        {
            try { if (_tray != null) { _tray.Visible = false; _tray.Dispose(); _tray = null; } } catch (Exception) { }
            try { if (_trayMenu != null) { _trayMenu.Dispose(); _trayMenu = null; } } catch (Exception) { }
            if (_trayIcons != null)
            {
                for (int i = 0; i < _trayIcons.Length; i++)
                {
                    try { if (_trayIcons[i] != null) _trayIcons[i].Dispose(); } catch (Exception) { }
                }
                _trayIcons = null;
            }
        }

        // ---- Refresh loop ----
        private void SyncElevated()
        {
            bool e = _snap != null ? _snap.IsElevated : _engine.IsElevated;
            if (e != _elevatedUi)
            {
                _elevatedUi = e;
                _sidebar.SetElevated(e);
            }
        }

        private void UpdateSidebarState()
        {
            bool game = _snap != null && _snap.IsGameMode;
            string mode = game ? "游戏模式" : "办公模式";
            _sidebar.SetGuardState(_snap == null || _snap.AutoGuard, mode);
            _sidebar.SetGameModeState(_snap != null && _snap.ManualGameMode, game);
            _sidebar.SetStats(_snap);
        }

        private void RefreshNow(bool force)
        {
            try { GuardSnapshot s = _engine.Snapshot; if (s != null) _snap = s; } catch (Exception) { }
            SyncElevated();
            UpdateSidebarState();
            UpdateTray(false);
            if (_current != null && _current.Visible) _current.RefreshData(_snap, force);
        }

        private void OnTick(object sender, EventArgs e)
        {
            try
            {
                CheckExitRequest();
                try { GuardSnapshot s = _engine.Snapshot; if (s != null) _snap = s; } catch (Exception) { }
                SyncElevated();
                UpdateSidebarState();
                UpdateTray(false);
                if (!Visible || WindowState == FormWindowState.Minimized) return;
                if (_current != null) _current.RefreshData(_snap, false);
            }
            catch (Exception ex)
            {
                UiLog.Error("界面刷新异常", ex);
            }
        }

        /// <summary>
        /// The installer/uninstaller (which may run at a lower integrity level than an elevated app) asks a running
        /// copy to exit by writing its target folder into %TEMP%\MemGuard.exit.request. Only a request naming this
        /// executable's own folder is honored, so a test/other copy is never closed by accident.
        /// </summary>
        private void CheckExitRequest()
        {
            try
            {
                string flag = ExitRequestFlag;
                if (!System.IO.File.Exists(flag)) return;
                string target = "";
                try { target = System.IO.File.ReadAllText(flag).Trim().Trim('"'); } catch (Exception) { }
                string selfDir = "";
                try { selfDir = System.IO.Path.GetDirectoryName(Application.ExecutablePath) ?? ""; } catch (Exception) { }
                if (target.Length > 0 && selfDir.Length > 0
                    && !string.Equals(target.TrimEnd('\\'), selfDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return;
                try { System.IO.File.Delete(flag); } catch (Exception) { }
                RequestExit();
            }
            catch (Exception) { }
        }

        // ---- Window lifecycle ----
        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        private void LayoutChrome()
        {
            if (_sidebar == null || _titleBar == null || _pageHost == null) return;
            int w = ClientSize.Width;
            int h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            bool max = WindowState == FormWindowState.Maximized;
            int frame = max ? 0 : Theme.Px(ResizeFrameLogical);
            int sw = Theme.Px(196f);
            int tbH = Theme.Px(44f);
            _sidebar.Bounds = new Rectangle(frame, frame, sw, Math.Max(10, h - frame * 2));
            _titleBar.Bounds = new Rectangle(frame + sw, frame, Math.Max(10, w - frame * 2 - sw), tbH);
            _pageHost.Bounds = new Rectangle(frame + sw, frame + tbH, Math.Max(10, w - frame * 2 - sw), Math.Max(10, h - frame * 2 - tbH));
            UpdateContentCornerRegion(max);
        }

        /// <summary>Rounds only the content area's outer bottom-right corner concentrically with the outer window border (5px frame + 13px radius). The top edge stays flush with the title bar and the left edge stays flush with the sidebar, so no interior seam is cut out. Maximized windows stay edge-to-edge.</summary>
        private void UpdateContentCornerRegion(bool max)
        {
            try
            {
                if (_pageHost == null) return;
                Region old = _pageHost.Region;
                if (max || _pageHost.Width <= 2 || _pageHost.Height <= 2)
                {
                    _pageHost.Region = null;
                    if (old != null) old.Dispose();
                    return;
                }
                float radius = Theme.Px(13f);
                if (radius < 1f)
                {
                    _pageHost.Region = null;
                    if (old != null) old.Dispose();
                    return;
                }
                float w = _pageHost.Width, h = _pageHost.Height;
                if (radius * 2f > w) radius = w / 2f;
                if (radius * 2f > h) radius = h / 2f;
                using (GraphicsPath path = new GraphicsPath())
                {
                    path.AddLine(new PointF(0f, 0f), new PointF(w, 0f));
                    path.AddLine(new PointF(w, 0f), new PointF(w, h - radius));
                    path.AddArc(w - radius * 2f, h - radius * 2f, radius * 2f, radius * 2f, 0f, 90f);
                    path.AddLine(new PointF(w - radius, h), new PointF(0f, h));
                    path.CloseFigure();
                    _pageHost.Region = new Region(path);
                }
                if (old != null) old.Dispose();
            }
            catch (Exception) { }
        }

        private void UpdateRegion()
        {
            if (WindowState == FormWindowState.Maximized || WindowState == FormWindowState.Minimized || ClientSize.Width <= 0 || ClientSize.Height <= 0)
            {
                Region = null;
                return;
            }
            try
            {
                using (GraphicsPath p = Theme.Round(new RectangleF(0f, 0f, ClientSize.Width, ClientSize.Height), Theme.Px(18f)))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) old.Dispose();
                }
            }
            catch (Exception) { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (!_ready) return;
            if (WindowState == FormWindowState.Minimized) { StopAnimator(); return; }
            if (Visible && WindowState != FormWindowState.Minimized) StartAnimator();
            LayoutChrome();
            UpdateRegion();
            if (_titleBar != null) _titleBar.SetMaximized(WindowState == FormWindowState.Maximized);
            Invalidate();
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (Visible && _ready)
            {
                StartAnimator();
                WakeAmbient(1.4f);
                EnsureVmInfo(false);
                if (_current != null) _current.HostShown();
                RefreshNow(true);
            }
            else if (!Visible && _ready)
            {
                StopAnimator();
                try { if (_current != null) _current.OnHostHidden(); } catch (Exception) { }
                // Hidden tray state: drop large page caches, then release our own working set (self only, never other processes).
                try { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); } catch (Exception) { }
                try { MemoryCleaner.TrimOwnWorkingSet(); } catch (Exception) { }
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (!_simple && e.Control && e.KeyCode >= Keys.D1 && e.KeyCode <= Keys.D4)
            {
                ShowPage((PageId)(e.KeyCode - Keys.D1));
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_exitRequested && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                HideToTray();
                return;
            }
            if (e.CloseReason == CloseReason.WindowsShutDown || e.CloseReason == CloseReason.TaskManagerClosing) _exitRequested = true;
            base.OnFormClosing(e);
        }

        private void HideToTray()
        {
            if (!Visible) return;
            Hide();
            if (!_trayHintShown)
            {
                _trayHintShown = true;
                try
                {
                    if (_tray != null) _tray.ShowBalloonTip(4500, AppTitle, "已最小化到托盘，仍在后台守护；右键托盘图标可退出", ToolTipIcon.Info);
                }
                catch (Exception) { }
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _exitRequested = true;
            try { Animator.Frame -= OnAnimatorFrame; } catch (Exception) { }
            try { if (_timer != null) { _timer.Stop(); _timer.Dispose(); } } catch (Exception) { }
            try { if (_vmTimer != null) { _vmTimer.Stop(); _vmTimer.Dispose(); } } catch (Exception) { }
            try { if (_startupUpdateTimer != null) { _startupUpdateTimer.Stop(); _startupUpdateTimer.Dispose(); _startupUpdateTimer = null; } } catch (Exception) { }
            DisposeTray();
            base.OnFormClosed(e);
        }

        // ---- Native window messages ----
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_GETMINMAXINFO)
            {
                base.WndProc(ref m);
                try
                {
                    Native.MINMAXINFO mmi = (Native.MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(Native.MINMAXINFO));
                    IntPtr mon = Native.MonitorFromWindow(Handle, 2);
                    Native.MONITORINFO mi = new Native.MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(Native.MONITORINFO));
                    if (mon != IntPtr.Zero && Native.GetMonitorInfo(mon, ref mi))
                    {
                        Rectangle work = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
                        Rectangle monR = Rectangle.FromLTRB(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Right, mi.rcMonitor.Bottom);
                        mmi.ptMaxPosition.X = work.Left - monR.Left;
                        mmi.ptMaxPosition.Y = work.Top - monR.Top;
                        mmi.ptMaxSize.X = work.Width;
                        mmi.ptMaxSize.Y = work.Height;
                        mmi.ptMaxTrackSize.X = work.Width;
                        mmi.ptMaxTrackSize.Y = work.Height;
                        Size min = MinimumSize;
                        if (min.Width > 0) mmi.ptMinTrackSize.X = min.Width;
                        if (min.Height > 0) mmi.ptMinTrackSize.Y = min.Height;
                        Marshal.StructureToPtr(mmi, m.LParam, true);
                    }
                }
                catch (Exception) { }
                return;
            }
            if (m.Msg == Native.WM_NCHITTEST && WindowState != FormWindowState.Maximized)
            {
                base.WndProc(ref m);
                try
                {
                    if ((int)m.Result == Native.HTCLIENT)
                    {
                        long lp = m.LParam.ToInt64();
                        int sx = (short)(lp & 0xFFFF);
                        int sy = (short)((lp >> 16) & 0xFFFF);
                        Point p = PointToClient(new Point(sx, sy));
                        int edge = Theme.Px(ResizeFrameLogical) + 2;
                        bool left = p.X < edge, right = p.X >= ClientSize.Width - edge;
                        bool top = p.Y < edge, bottom = p.Y >= ClientSize.Height - edge;
                        if (left && top) m.Result = (IntPtr)Native.HTTOPLEFT;
                        else if (right && top) m.Result = (IntPtr)Native.HTTOPRIGHT;
                        else if (left && bottom) m.Result = (IntPtr)Native.HTBOTTOMLEFT;
                        else if (right && bottom) m.Result = (IntPtr)Native.HTBOTTOMRIGHT;
                        else if (left) m.Result = (IntPtr)Native.HTLEFT;
                        else if (right) m.Result = (IntPtr)Native.HTRIGHT;
                        else if (top) m.Result = (IntPtr)Native.HTTOP;
                        else if (bottom) m.Result = (IntPtr)Native.HTBOTTOM;
                    }
                }
                catch (Exception) { }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using (SolidBrush b = new SolidBrush(Theme.Bg)) e.Graphics.FillRectangle(b, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            if (WindowState != FormWindowState.Maximized)
            {
                g.ScaleTransform(Theme.S, Theme.S);
                float w = ClientSize.Width / Theme.S;
                float h = ClientSize.Height / Theme.S;
                if (w >= 2f && h >= 2f) Theme.StrokeRound(g, new RectangleF(0.5f, 0.5f, w - 1f, h - 1f), 18f, Theme.BorderHi, 1f);
            }
        }
    }
}
