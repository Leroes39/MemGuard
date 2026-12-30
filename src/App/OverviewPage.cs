using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class OverviewPage : PageBase
    {
        private struct Lyt
        {
            public float W, H, X, CW;
            public bool Banner;
            public float MainY, MainH, LeftX, LeftW, RightX, RightW, StatsY, StatsH;
        }

        private readonly PillButton _btnDeep;
        private readonly PillButton _btnLight;
        private readonly ToggleSwitch _toggleAuto;
        private Lyt _lyt;
        private bool _syncingToggle;
        private bool _busyShown;
        private GuardSnapshot _lastSnap;
        private readonly RingView _ring;
        private readonly FlowBarView _bar;
        private LeftGeom _lg;

        private struct LeftGeom
        {
            public float Pad, X, Y, IW, Right, AreaTop, AreaH, RingD, RingX, RingY, MetricsX, MetricsW, BlockH, MetricsTop, ValueSize;
            public float BarX, BarY, BarW, BarH, LegY, WarnY;
            public bool CommitHigh;
            public Color CommitCol;
        }
        private System.Windows.Forms.Timer _toastTimer;
        private string _toastText = "";
        private bool _toastWarn;
        private DateTime _toastUntil = DateTime.MinValue;
        private string _pendingToast;
        private bool _pendingToastWarn;
        private DateTime _pendingAt;
        private string _lastCountdown = "";

        public OverviewPage(MainForm host) : base(host)
        {
            _btnDeep = new PillButton();
            _btnDeep.Kind = ButtonKind.Primary;
            _btnDeep.Icon = IconKind.Bolt;
            _btnDeep.Text = "立即优化";
            _btnDeep.Surface = SurfaceKind.Card;
            _btnDeep.AccessibleName = "立即优化（深度整理）";
            _btnDeep.AccessibleDescription = "在后台执行一次深度整理，释放可回收内存";
            _btnDeep.Click += delegate { Host.StartClean(CleanLevel.Deep, "手动优化"); };
            Controls.Add(_btnDeep);

            _btnLight = new PillButton();
            _btnLight.Kind = ButtonKind.Secondary;
            _btnLight.Icon = IconKind.Leaf;
            _btnLight.Text = "轻量整理";
            _btnLight.Surface = SurfaceKind.Card;
            _btnLight.AccessibleName = "轻量整理";
            _btnLight.AccessibleDescription = "在后台执行一次轻量整理，只整理后台进程工作集";
            _btnLight.Click += delegate { Host.StartClean(CleanLevel.Light, "手动轻量整理"); };
            Controls.Add(_btnLight);

            _toggleAuto = new ToggleSwitch();
            _toggleAuto.Text = "自动守护";
            _toggleAuto.AccessibleName = "自动守护";
            _toggleAuto.AccessibleDescription = "开启后按阈值与周期自动整理内存；关闭后仍可手动整理";
            _toggleAuto.Surface = SurfaceKind.Card;
            _toggleAuto.CheckedChanged += OnAutoToggleChanged;
            Controls.Add(_toggleAuto);
            // Ring + composition bar are isolated child controls: 60fps spring frames repaint only these tiny regions.
            _ring = new RingView();
            _ring.Label = "内存占用";
            Controls.Add(_ring);
            _bar = new FlowBarView();
            Controls.Add(_bar);
        }

        protected override void OnActivated()
        {
            try { Host.EnsureVmInfo(false); } catch (Exception) { }
            if (_pendingToast != null && (DateTime.Now - _pendingAt).TotalSeconds < 6.0)
            {
                string t = _pendingToast; bool w = _pendingToastWarn;
                _pendingToast = null;
                ShowToast(t, w);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_toastTimer != null) { try { _toastTimer.Stop(); _toastTimer.Dispose(); } catch (Exception) { } _toastTimer = null; }
            }
            base.Dispose(disposing);
        }

        // ---- Layout ----
        private void ComputeLayout()
        {
            if (Width <= 0 || Height <= 0) return;
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            Lyt l = new Lyt();
            l.W = w; l.H = h;
            float padX = 22f;
            float cw = Math.Min(w - padX * 2f, 1320f);
            if (cw < 320f) cw = Math.Max(200f, w - padX * 2f);
            l.CW = cw;
            l.X = (w - cw) / 2f;
            l.Banner = !Host.IsElevatedUi;
            float top = 14f;
            float after = top + 54f;
            if (l.Banner) after += 6f + 30f + 10f; else after += 12f;
            l.StatsH = 86f;
            l.StatsY = h - 12f - l.StatsH;
            l.MainY = after;
            l.MainH = l.StatsY - 12f - l.MainY;
            if (l.MainH < 180f) l.MainH = 180f;
            float gap = 14f;
            float inner = cw - gap;
            l.LeftW = (float)Math.Round(inner * 0.585f);
            l.LeftX = l.X;
            l.RightX = l.X + l.LeftW + gap;
            l.RightW = inner - l.LeftW;
            _lyt = l;
            LayoutChildren();
            PositionLeftChildren();
        }

        private LeftGeom ComputeLeftLayout()
        {
            LeftGeom l = new LeftGeom();
            l.Pad = 18f;
            if (_lyt.LeftW <= 2f || _lyt.MainH <= 2f) { l.BarW = 10f; l.BarH = 7f; l.RingD = 72f; l.MetricsW = 132f; l.ValueSize = 15.5f; return l; }
            float cardX = _lyt.LeftX, cardY = _lyt.MainY, cardW = _lyt.LeftW, cardH = _lyt.MainH;
            GuardSnapshot snap = Snap;
            MemorySnapshot mem = snap != null && snap.Memory != null ? snap.Memory : new MemorySnapshot();
            float pad = 18f;
            l.X = cardX + pad; l.Y = cardY + pad; l.IW = cardW - pad * 2f; l.Right = cardX + cardW - pad;
            l.LegY = cardY + cardH - pad - 14f;
            l.BarH = 7f; l.BarY = l.LegY - 6f - l.BarH; l.BarX = l.X; l.BarW = l.IW;
            l.CommitHigh = mem.CommitPercent >= 90;
            l.CommitCol = mem.CommitPercent >= 96 ? Theme.Danger : Theme.Warning;
            float warnH = l.CommitHigh ? 24f : 0f;
            l.WarnY = l.BarY - 8f - 16f;
            l.AreaTop = l.Y + 24f;
            float areaBottom = l.BarY - 14f - warnH;
            l.AreaH = Math.Max(60f, areaBottom - l.AreaTop);
            float metricsW = innerWidth(l.IW);
            float ringD = Math.Min(l.AreaH, Math.Min(240f, l.IW - 24f - metricsW));
            if (ringD < 96f)
            {
                metricsW = 118f;
                ringD = Math.Max(72f, Math.Min(l.AreaH, l.IW - 24f - metricsW));
            }
            l.MetricsW = metricsW; l.RingD = ringD;
            float totalW = ringD + 24f + metricsW;
            float groupX = cardX + pad + Math.Max(0f, (l.IW - totalW) / 2f);
            l.RingX = groupX; l.RingY = l.AreaTop + Math.Max(0f, (l.AreaH - ringD) / 2f);
            l.MetricsX = groupX + ringD + 24f;
            l.BlockH = Math.Min(66f, l.AreaH / 3f);
            l.MetricsTop = l.AreaTop + Math.Max(0f, (l.AreaH - l.BlockH * 3f) / 2f);
            l.ValueSize = metricsW >= 150f ? 17f : 15.5f;
            return l;
        }

        private void PositionLeftChildren()
        {
            if (_ring == null || _bar == null) return;
            if (_lyt.CW <= 0f) return;
            _lg = ComputeLeftLayout();
            if (_lg.RingD >= 40f) _ring.Bounds = Theme.R(_lg.RingX, _lg.RingY, _lg.RingD, _lg.RingD);
            _bar.Bounds = Theme.R(_lg.BarX, _lg.BarY, _lg.BarW, _lg.BarH);
            _ring.Invalidate();
            _bar.Invalidate();
        }

        private bool HasErrors(GuardSnapshot s)
        {
            return s != null && s.LastClean != null && s.LastClean.Errors != null && s.LastClean.Errors.Length > 0;
        }

        private float RightPad() { return _lyt.RightW < 262f ? 16f : 18f; }

        private void GetRightMetrics(out float btnX, out float btnY, out float btnW1, out float btnW2, out float errY, out float errH, out float infoY)
        {
            float pad = RightPad();
            float innerW = Math.Max(60f, _lyt.RightW - pad * 2f);
            float bottom = _lyt.MainY + _lyt.MainH;
            bool err = HasErrors(Snap);
            errH = err ? 26f : 0f;
            infoY = bottom - pad - 63f;
            errY = infoY - (err ? 8f : 0f) - errH;
            btnY = errY - 12f - 40f;
            btnX = _lyt.RightX + pad;
            btnW1 = (float)Math.Floor(innerW * 0.53f);
            if (btnW1 < 86f) btnW1 = Math.Min(86f, innerW - 8f);
            btnW2 = innerW - btnW1 - 8f;
        }

        private void LayoutChildren()
        {
            if (_btnDeep == null) return;
            if (_lyt.RightW <= 0f) return;
            float bx, by, w1, w2, ey, eh, iy;
            GetRightMetrics(out bx, out by, out w1, out w2, out ey, out eh, out iy);
            float pad = RightPad();
            _btnDeep.Bounds = Theme.R(bx, by, w1, 40f);
            _btnLight.Bounds = Theme.R(bx + w1 + 8f, by, w2, 40f);
            _toggleAuto.Bounds = Theme.R(_lyt.RightX + _lyt.RightW - pad - 46f, _lyt.MainY + pad + 7f, 46f, 26f);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Width <= 0 || Height <= 0) return;
            ComputeLayout();
        }

        // ---- Data binding ----
        private void OnAutoToggleChanged(object sender, EventArgs e)
        {
            if (_syncingToggle) return;
            bool want = _toggleAuto.Checked;
            bool ok = Host.SetAutoGuard(want);
            if (!ok)
            {
                _syncingToggle = true;
                _toggleAuto.Checked = !want;
                _syncingToggle = false;
                ShowToast("切换自动守护失败，请查看运行日志", true);
            }
        }

        private void SyncControls(GuardSnapshot snap, bool busy)
        {
            bool auto = snap != null && snap.AutoGuard;
            if (_toggleAuto.Checked != auto)
            {
                _syncingToggle = true;
                _toggleAuto.Checked = auto;
                _syncingToggle = false;
            }
            string deepText = busy ? "正在整理…" : "立即优化";
            if (_btnDeep.Text != deepText) _btnDeep.Text = deepText;
            if (_btnDeep.Enabled == busy) _btnDeep.Enabled = !busy;
            if (_btnLight.Enabled == busy) _btnLight.Enabled = !busy;
            _busyShown = busy;
        }

        public override void RefreshData(GuardSnapshot snap, bool force)
        {
            if (snap == null) return;
            int load = snap.Memory != null ? snap.Memory.LoadPercent : 0;
            if (load < 0) load = 0; if (load > 100) load = 100;
            bool wasBusy = _busyShown;
            bool busy = Host.IsCleaningUi;
            SyncControls(snap, busy);
            bool need = force || !ReferenceEquals(snap, _lastSnap) || wasBusy != busy;
            _lastSnap = snap;
            PositionLeftChildren();
            // Ring and composition bar are animated child controls: every change (including ±1%) flows via their own critically damped springs.
            _ring.Pressure = snap.Pressure;
            _bar.Pressure = snap.Pressure;
            _ring.SetTarget(load);
            _bar.SetTarget(load);
            if (!Active || !Visible) return;
            string cd = BuildNextCheckText(snap);
            if (cd != _lastCountdown) { _lastCountdown = cd; need = true; }
            if (need) Invalidate();
        }
        internal void NotifyCleanFinished(CleanResult res)
        {
            string text;
            bool warn;
            if (res == null)
            {
                text = "整理未完成，请查看运行日志";
                warn = true;
            }
            else
            {
                warn = res.Errors != null && res.Errors.Length > 0;
                text = string.IsNullOrEmpty(res.Summary) ? (warn ? "整理完成，但部分操作未执行" : "整理完成") : res.Summary;
                if (warn)
                {
                    string first = res.Errors[0] ?? "";
                    if (first.Length > 46) first = first.Substring(0, 46) + "…";
                    text = text + "；" + res.Errors.Length + " 项受限：" + first;
                }
            }
            if (Active && Visible) ShowToast(text, warn);
            else
            {
                _pendingToast = text;
                _pendingToastWarn = warn;
                _pendingAt = DateTime.Now;
            }
        }

        private void ShowToast(string text, bool warn)
        {
            _toastText = text ?? "";
            _toastWarn = warn;
            _toastUntil = DateTime.Now.AddSeconds(5.2);
            if (_toastTimer == null)
            {
                _toastTimer = new System.Windows.Forms.Timer();
                _toastTimer.Interval = 5300;
                _toastTimer.Tick += delegate { _toastTimer.Stop(); _toastText = ""; Invalidate(); };
            }
            _toastTimer.Stop();
            _toastTimer.Start();
            Invalidate();
        }

        private static string BuildNextCheckText(GuardSnapshot snap)
        {
            if (snap == null) return "—";
            if (!snap.AutoGuard) return "已暂停";
            if (!snap.NextScheduledCheck.HasValue) return snap.TriggerMode == "interval" ? "固定周期模式" : "等待下一次检查";
            return Theme.Countdown(snap.NextScheduledCheck);
        }

        private static string BuildVmShort(VirtualMemoryInfo vm)
        {
            if (vm == null) return "读取中…";
            if (!vm.QueryOk) return "读取失败";
            string drive = (vm.DriveRoot ?? "").TrimEnd('\\');
            string d = drive.Length > 0 ? drive + " · " : "";
            CultureInfo inv = CultureInfo.InvariantCulture;
            if (vm.AutomaticManaged) return d + "系统管理 · " + (vm.AllocatedMB / 1024.0).ToString("0.0", inv) + " GB";
            if (vm.MaximumMB > 0)
            {
                string range = vm.InitialMB > 0 && vm.InitialMB != vm.MaximumMB
                    ? (vm.InitialMB / 1024.0).ToString("0.#", inv) + "–" + (vm.MaximumMB / 1024.0).ToString("0.#", inv) + " GB"
                    : (vm.MaximumMB / 1024.0).ToString("0.#", inv) + " GB";
                return d + range;
            }
            return d + "未设置";
        }


        private static string BuildLastCleanText(GuardSnapshot snap)
        {
            if (snap == null || snap.LastClean == null) return "暂无记录";
            CleanResult lc = snap.LastClean;
            return Theme.Clock(lc.FinishedAt) + " · 释放 " + Theme.Bytes(lc.ReleasedBytes);
        }

        // ---- Painting ----
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Theme.Prepare(g);
            g.Clear(Theme.Bg);
            g.ScaleTransform(Theme.S, Theme.S);
            float pw = ClientSize.Width / Theme.S, ph = ClientSize.Height / Theme.S;
            if (pw <= 4f || ph <= 4f) return;
            PaintPageBackground(g, pw, ph);
            g.TranslateTransform(0f, EnterOffset);
            if (_lyt.CW <= 0f) ComputeLayout();
            if (_lyt.CW <= 0f) return;
            GuardSnapshot snap = Snap;
            MemorySnapshot mem = snap != null ? snap.Memory : null;
            float x0 = _lyt.X, cw = _lyt.CW;
            float top = 14f;
            PressureLevel pressure = snap != null ? snap.Pressure : PressureLevel.Normal;

            // Header pills (right aligned)
            float pr = x0 + cw;
            DrawPill(g, ref pr, top + 2f, Theme.PressureLabel(pressure), Theme.PressureTextColor(pressure));
            bool game = snap != null && snap.IsGameMode;
            DrawPill(g, ref pr, top + 2f, game ? "游戏模式" : "办公模式", game ? Theme.Accent : Theme.Sky);

            // Header text
            DrawTitle(g, x0, top, "总览", "实时守护你的内存，让办公常开与游戏高负载都更从容", cw - 8f);

            // Restricted-mode banner
            if (_lyt.Banner) DrawBanner(g, new RectangleF(x0, top + 60f, cw, 30f), BannerText);

            // Main cards
            RectangleF left = new RectangleF(_lyt.LeftX, _lyt.MainY, _lyt.LeftW, _lyt.MainH);
            RectangleF right = new RectangleF(_lyt.RightX, _lyt.MainY, _lyt.RightW, _lyt.MainH);
            Theme.DrawCard(g, left, 16f);
            Theme.DrawCard(g, right, 16f);
            DrawLeftCard(g, left, snap, mem, pressure);
            DrawRightCard(g, right, snap, pressure);

            // Bottom stats
            float gap = 10f;
            float sw = (cw - gap * 3f) / 4f;
            CleanResult lc = snap != null ? snap.LastClean : null;
            float sx = x0;
            string v1 = Theme.Bytes(snap != null ? snap.ReleasedTodayBytes : 0);
            DrawStatCard(g, new RectangleF(sx, _lyt.StatsY, sw, _lyt.StatsH), IconKind.Drop, Theme.Accent, "今日已释放", v1, "自动与手动累计", false);
            sx += sw + gap;
            string v2 = (snap != null ? snap.CleanCountToday : 0).ToString(CultureInfo.InvariantCulture) + " 次";
            DrawStatCard(g, new RectangleF(sx, _lyt.StatsY, sw, _lyt.StatsH), IconKind.Refresh, Theme.Sky, "今日整理次数", v2, "包含手动整理", false);
            sx += sw + gap;
            string v3 = lc != null ? Theme.DurationMs(lc.DurationMs) : "—";
            string s3 = lc != null ? (lc.Level == CleanLevel.Deep ? "上次：深度整理" : "上次：轻量整理") : "暂无整理记录";
            DrawStatCard(g, new RectangleF(sx, _lyt.StatsY, sw, _lyt.StatsH), IconKind.Clock, Theme.Warning, "最近整理耗时", v3, s3, lc == null);
            sx += sw + gap;
            string v4 = lc != null ? lc.ProcessesTrimmed.ToString(CultureInfo.InvariantCulture) + " 个" : "—";
            string s4 = lc != null ? "跳过 " + lc.ProcessesSkipped.ToString(CultureInfo.InvariantCulture) + " 个" : "暂无整理记录";
            DrawStatCard(g, new RectangleF(sx, _lyt.StatsY, sw, _lyt.StatsH), IconKind.Chip, Theme.Success, "最近整理进程数", v4, s4, lc == null);

            // Transient toast (never blocks input; auto hides)
            DrawToast(g);
            PaintPageOverlay(g, pw, ph);
        }

        private void DrawLeftCard(Graphics g, RectangleF card, GuardSnapshot snap, MemorySnapshot mem, PressureLevel pressure)
        {
            if (mem == null) mem = new MemorySnapshot();
            LeftGeom l = ComputeLeftLayout();
            _lg = l;
            float x = l.X, y = l.Y, iw = l.IW, right = l.Right;
            Theme.Draw(g, "物理内存", Theme.F(13f, FontStyle.Bold), Theme.TextSoft, x, y + 1f);
            DateTime ts = snap != null ? snap.Timestamp.ToLocalTime() : DateTime.Now;
            string upd = ts.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " 更新";
            Font uf = Theme.F(10.8f, FontStyle.Regular);
            float uw = Theme.Measure(g, upd, uf).Width;
            Theme.DrawRight(g, upd, uf, Theme.Dim, right, y + 3f);
            Theme.Circle(g, right - uw - 9f, y + 10.5f, 3f, snap != null ? Theme.PressureColor(pressure) : Theme.Dim);

            // Ring and composition bar are painted by their own child controls (RingView / FlowBarView) on top of this card.
            // Metrics column
            double total = mem.TotalBytes > 0 ? mem.TotalBytes : 1.0;
            int availPct = (int)Math.Round(mem.AvailableBytes / total * 100.0);
            DrawMetric(g, l.MetricsX, l.MetricsTop, "可用内存", Theme.Gb1(mem.AvailableBytes), "占总内存 " + availPct.ToString(CultureInfo.InvariantCulture) + "%", l.ValueSize, Color.Empty);
            string commitSub = "提交率 " + mem.CommitPercent.ToString(CultureInfo.InvariantCulture) + "%" + (l.CommitHigh ? " · 偏高" : "");
            DrawMetric(g, l.MetricsX, l.MetricsTop + l.BlockH, "提交内存", Theme.Gb1(mem.CommitUsedBytes) + " / " + Theme.Gb1(mem.CommitLimitBytes), commitSub, l.ValueSize, l.CommitHigh ? l.CommitCol : Color.Empty);
            DrawMetric(g, l.MetricsX, l.MetricsTop + l.BlockH * 2f, "系统缓存", Theme.Gb1(mem.SystemCacheBytes), "含待机缓存与系统工作集", l.ValueSize, Color.Empty);

            if (l.CommitHigh)
            {
                Font wf = Theme.F(10.8f, FontStyle.Regular);
                Color wc = Theme.Mix(l.CommitCol, Theme.Text, 0.32f);
                IconArtist.Draw(g, IconKind.Warning, new RectangleF(x, l.WarnY + 1.5f, 12f, 12f), l.CommitCol, 1.8f);
                string fullTxt = "提交内存偏高：整理无法降低已提交内存，建议关闭部分应用或检查页面文件";
                string shortTxt = "提交内存偏高：整理无法降低已提交内存，建议关闭部分应用";
                float availW = iw - 18f;
                string wtxt = Theme.Measure(g, fullTxt, wf).Width <= availW ? fullTxt : shortTxt;
                Theme.DrawEllipsis(g, wtxt, wf, wc, new RectangleF(x + 18f, l.WarnY, Math.Max(40f, availW), 16f), StringAlignment.Near);
            }

            // Composition legend (the animated bar fill itself is FlowBarView)
            float usedRatio = mem.TotalBytes > 0 ? (float)Math.Max(0.0, Math.Min(1.0, (double)mem.UsedBytes / mem.TotalBytes)) : 0f;
            Color pc = Theme.PressureColor(pressure);
            Font lf = Theme.F(10.8f, FontStyle.Regular);
            float lx = x;
            Theme.Circle(g, lx + 3.5f, l.LegY + 8f, 3.5f, pc);
            string t1 = "已用 " + Theme.Gb1(mem.UsedBytes) + " · " + ((int)Math.Round(usedRatio * 100f)).ToString(CultureInfo.InvariantCulture) + "%";
            Theme.Draw(g, t1, lf, Theme.Muted, lx + 12f, l.LegY + 1f);
            lx += 12f + Theme.Measure(g, t1, lf).Width + 18f;
            Theme.Circle(g, lx + 3.5f, l.LegY + 8f, 3.5f, Theme.TrackOff);
            string t2 = "可用 " + Theme.Gb1(mem.AvailableBytes) + " · " + Math.Max(0, 100 - (int)Math.Round(usedRatio * 100f)).ToString(CultureInfo.InvariantCulture) + "%";
            Theme.Draw(g, t2, lf, Theme.Muted, lx + 12f, l.LegY + 1f);
        }
        private static float innerWidth(float innerW)
        {
            float metricsW = innerW * 0.40f;
            if (metricsW > 250f) metricsW = 250f;
            if (metricsW < 132f) metricsW = 132f;
            return metricsW;
        }

        private void DrawMetric(Graphics g, float x, float y, string label, string value, string sub, float valueSize, Color hi)
        {
            bool hot = hi.A > 0;
            Color lc = hot ? hi : Theme.Muted;
            Color vc = hot ? hi : Theme.Text;
            Color sc = hot ? Theme.Mix(hi, Theme.Text, 0.12f) : Theme.Dim;
            Theme.Draw(g, label, Theme.F(11.3f, FontStyle.Regular), lc, x, y + 0.5f);
            Theme.Draw(g, value, Theme.F(valueSize, FontStyle.Bold), vc, x, y + 16f);
            Theme.DrawEllipsis(g, sub, Theme.F(10.6f, FontStyle.Regular), sc, new RectangleF(x, y + 39f, 260f, 15f), StringAlignment.Near);
        }

        private void DrawStatCard(Graphics g, RectangleF r, IconKind icon, Color accent, string label, string value, string sub, bool dimValue)
        {
            Theme.DrawCard(g, r, 14f);
            float ix = r.X + 13f;
            float iy = r.Y + 14f;
            Theme.Circle(g, ix + 14f, iy + 14f, 14f, Theme.Alpha(accent, 34));
            IconArtist.Draw(g, icon, new RectangleF(ix + 7f, iy + 7f, 14f, 14f), Theme.Ink(accent), 1.9f);
            float tx = ix + 38f;
            float tw = r.Right - tx - 8f;
            Theme.DrawEllipsis(g, label, Theme.F(11.2f, FontStyle.Regular), Theme.Muted, new RectangleF(tx, r.Y + 10f, tw, 16f), StringAlignment.Near);
            Font vf = Theme.F(18.5f, FontStyle.Bold);
            Theme.DrawEllipsis(g, value, vf, dimValue ? Theme.Dim : Theme.Text, new RectangleF(tx, r.Y + 27f, tw, 27f), StringAlignment.Near);
            Theme.DrawEllipsis(g, sub, Theme.F(10.4f, FontStyle.Regular), Theme.Dim, new RectangleF(tx, r.Y + 57f, tw, 15f), StringAlignment.Near);
        }

        private void DrawRightCard(Graphics g, RectangleF card, GuardSnapshot snap, PressureLevel pressure)
        {
            float pad = RightPad();
            float x = card.X + pad;
            float iw = card.Width - pad * 2f;
            float right = card.Right - pad;
            float y = card.Y + pad;
            bool autoOn = snap == null || snap.AutoGuard;
            bool game = snap != null && snap.IsGameMode;

            // Auto-guard row
            float autoH = 40f;
            Font tl = Theme.F(14f, FontStyle.Bold);
            Theme.Draw(g, "自动守护", tl, Theme.Text, x, y + 1f);
            float tw = Theme.Measure(g, "自动守护", tl).Width;
            Theme.Circle(g, x + tw + 14f, y + 11f, 3f, autoOn ? Theme.Success : Theme.Warning);
            Theme.Draw(g, autoOn ? "守护中" : "已暂停", Theme.F(10.8f, FontStyle.Regular), autoOn ? Theme.SuccessText : Theme.WarningSoft, x + tw + 22f, y + 4f);
            Theme.Draw(g, autoOn ? "按阈值与周期自动整理" : "已暂停自动整理，仍可手动整理", Theme.F(10.8f, FontStyle.Regular), Theme.Dim, x, y + 22f);
            float divY = y + autoH + 2f;
            Theme.HLine(g, x, right, divY, Theme.Divider);

            // Mode block
            float modeY = divY + 10f;
            float iconD = 34f;
            Color mc = game ? Theme.Accent : Theme.Sky;
            Theme.Circle(g, x + iconD / 2f, modeY + iconD / 2f, iconD / 2f, Theme.Alpha(mc, 28));
            IconArtist.Draw(g, game ? IconKind.Gamepad : IconKind.Briefcase, new RectangleF(x + (iconD - 17f) / 2f, modeY + (iconD - 17f) / 2f, 17f, 17f), Theme.Ink(mc), 1.9f);
            float mx = x + iconD + 10f;
            Theme.Draw(g, game ? "游戏模式" : "办公模式", Theme.F(15f, FontStyle.Bold), Theme.Text, mx, modeY - 1f);
            string reason;
            if (game)
            {
                string gname = snap != null ? snap.ActiveGameName : null;
                bool manual = snap != null && snap.ManualGameMode;
                bool detected = snap != null && snap.GameDetected && !string.IsNullOrEmpty(gname);
                if (manual && detected) reason = "已手动开启 · 检测到 " + gname;
                else if (manual) reason = "已手动开启游戏模式";
                else if (detected) reason = "检测到 " + gname + "，自动进入";
                else reason = "已进入游戏模式";
            }
            else
            {
                reason = "长期开机 · 自动整理后台应用内存";
            }
            Theme.DrawEllipsis(g, reason, Theme.F(10.9f, FontStyle.Regular), Theme.Muted, new RectangleF(mx, modeY + 20f, right - mx, 16f), StringAlignment.Near);

            // Buttons are child controls; info rows & error strip are laid out from the bottom.
            float bx, by, w1, w2, ey, eh, infoY;
            GetRightMetrics(out bx, out by, out w1, out w2, out ey, out eh, out infoY);

            // §7.5 Game self-memory warning: the game's own working set is large and cannot be reclaimed by trimming.
            if (snap != null && snap.Memory != null && snap.TopProcesses != null)
            {
                long gameWs = 0;
                for (int gi = 0; gi < snap.TopProcesses.Length; gi++)
                {
                    ProcessRow gr = snap.TopProcesses[gi];
                    if (gr != null && gr.IsGame && gr.WorkingSetBytes > 0) gameWs += gr.WorkingSetBytes;
                }
                const long fourGb = 4L * 1024L * 1024L * 1024L;
                const long tenGb = 10L * 1024L * 1024L * 1024L;
                if (gameWs >= fourGb && (gameWs >= tenGb || (double)gameWs >= 0.65 * (double)snap.Memory.UsedBytes))
                {
                    float availH = by - (modeY + 44f + 8f);
                    float lineH = 14.6f;
                    int canLines = (int)Math.Floor((availH - 12f) / lineH);
                    if (canLines >= 1)
                    {
                        Font gf = Theme.F(10.6f, FontStyle.Regular);
                        string gt = "游戏自身占用约 " + Theme.Bytes(gameWs) + "；若持续上涨，整理无法回收其已提交内存，建议降低画质/模组或重启游戏。";
                        List<string> glines = Theme.Wrap(g, gt, gf, right - mx - 18f);
                        if (glines.Count > canLines)
                        {
                            glines = glines.GetRange(0, canLines);
                            glines[glines.Count - 1] = Theme.Ellipsize(g, glines[glines.Count - 1] + "…", gf, right - mx - 18f);
                        }
                        float boxH = glines.Count * lineH + 12f;
                        RectangleF gbox = new RectangleF(x, modeY + 44f, iw, boxH);
                        Theme.FillRound(g, gbox, 8f, Theme.BannerBg);
                        Theme.StrokeRound(g, new RectangleF(gbox.X + 0.5f, gbox.Y + 0.5f, gbox.Width - 1f, gbox.Height - 1f), 8f, Theme.BannerBorder, 1f);
                        IconArtist.Draw(g, IconKind.Warning, new RectangleF(gbox.X + 8f, gbox.Y + 7f, 11f, 11f), Theme.WarningSoft, 1.8f);
                        for (int li = 0; li < glines.Count; li++) Theme.Draw(g, glines[li], gf, Theme.BannerText, gbox.X + 24f, gbox.Y + 6f + li * lineH);
                    }
                }
            }

            if (eh > 0f && snap != null && snap.LastClean != null && snap.LastClean.Errors != null && snap.LastClean.Errors.Length > 0)
            {
                RectangleF er = new RectangleF(x, ey, iw, eh);
                Theme.FillRound(g, er, 8f, Theme.BannerBg);
                Theme.StrokeRound(g, new RectangleF(er.X + 0.5f, er.Y + 0.5f, er.Width - 1f, er.Height - 1f), 8f, Theme.BannerBorder, 1f);
                IconArtist.Draw(g, IconKind.Warning, new RectangleF(er.X + 8f, er.Y + (er.Height - 13f) / 2f, 13f, 13f), Theme.WarningSoft, 1.8f);
                string firstErr = snap.LastClean.Errors[0] ?? "";
                string et = "上次整理有 " + snap.LastClean.Errors.Length.ToString(CultureInfo.InvariantCulture) + " 项受限：" + firstErr;
                Theme.DrawEllipsis(g, et, Theme.F(10.6f, FontStyle.Regular), Theme.BannerText, new RectangleF(er.X + 27f, er.Y, er.Width - 36f, er.Height), StringAlignment.Near);
            }

            DrawInfoRow(g, x, iw, infoY, "下次周期检查", BuildNextCheckText(snap), true);
            DrawInfoRow(g, x, iw, infoY + 21f, "最近整理", BuildLastCleanText(snap), false);
            DrawInfoRow(g, x, iw, infoY + 42f, "虚拟内存", BuildVmShort(Host.VmInfo), false);
        }

        private void DrawInfoRow(Graphics g, float x, float iw, float y, string label, string value, bool accentValue)
        {
            Theme.Draw(g, label, Theme.F(11.2f, FontStyle.Regular), Theme.Muted, x, y + 2.5f);
            float labelW = Theme.Measure(g, label, Theme.F(11.2f, FontStyle.Regular)).Width;
            Theme.DrawEllipsis(g, value, Theme.F(11.3f, FontStyle.Regular), accentValue ? Theme.TextSoft : Theme.TextSoft, new RectangleF(x + labelW + 8f, y, Math.Max(20f, iw - labelW - 8f), 18f), StringAlignment.Far);
        }

        private void DrawToast(Graphics g)
        {
            if (string.IsNullOrEmpty(_toastText) || DateTime.Now >= _toastUntil) return;
            Color c = _toastWarn ? Theme.Warning : Theme.Success;
            Font tf = Theme.F(12f, FontStyle.Regular);
            string shown = Theme.Ellipsize(g, _toastText, tf, Math.Max(80f, _lyt.CW - 110f));
            SizeF ts = Theme.Measure(g, shown, tf);
            float w = Math.Min(_lyt.CW - 24f, ts.Width + 64f);
            float h = 36f;
            float x = _lyt.X + (_lyt.CW - w) / 2f;
            float y = _lyt.MainY + 10f;
            Theme.FillRound(g, new RectangleF(x + 1f, y + 3f, w, h), 12f, Theme.Alpha(Theme.ShadowColor, 36));
            Theme.FillRound(g, new RectangleF(x, y, w, h), 12f, Theme.Card);
            Theme.StrokeRound(g, new RectangleF(x + 0.5f, y + 0.5f, w - 1f, h - 1f), 12f, Theme.Alpha(c, 170), 1.3f);
            Theme.Circle(g, x + 22f, y + h / 2f, 9f, Theme.Alpha(c, 38));
            IconArtist.Draw(g, _toastWarn ? IconKind.Warning : IconKind.Check, new RectangleF(x + 16f, y + (h - 12f) / 2f, 12f, 12f), c, 2f);
            Theme.Draw(g, shown, tf, Theme.Text, x + 40f, y + (h - ts.Height) / 2f);
        }
    }

    internal static class SnapshotExt
    {
        public static int LoadPercentSafe(this GuardSnapshot s)
        {
            if (s == null || s.Memory == null) return 0;
            int v = s.Memory.LoadPercent;
            if (v < 0) v = 0; if (v > 100) v = 100;
            return v;
        }
    }
}
