using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class LogsPage : PageBase, IWheelScrollable
    {
        private struct WLine
        {
            public string Text;
            public string Time;
            public string Level;
            public int RestStart;
            public bool First;
            public bool HasPrefix;
        }

        private const float LineH = 21f;
        private const float TextPadTop = 8f;

        private readonly PillButton _btnRefresh;
        private readonly PillButton _btnOpen;
        private readonly PillButton _btnCopy;
        private readonly List<WLine> _wrapped = new List<WLine>();
        private readonly Font _mono = Theme.Mono(12f, FontStyle.Regular);
        private string _raw = "";
        private string _rawLoaded = "\u0000";
        private bool _banner;
        private float _x0, _cw, _cardY, _cardH, _viewTop, _viewH, _viewBottom, _textX, _textW;
        private float _scroll;
        private float _lastWrapW = -1f;
        private bool _atBottom = true;
        private bool _dragThumb;
        private float _dragGrab;
        private DateTime _lastAuto = DateTime.MinValue;
        private string _notice = "";
        private bool _noticeError;
        private System.Windows.Forms.Timer _noticeTimer;
        private System.Windows.Forms.Timer _copyTimer;

        public LogsPage(MainForm host) : base(host)
        {
            _btnRefresh = new PillButton();
            _btnRefresh.Kind = ButtonKind.Secondary;
            _btnRefresh.Icon = IconKind.Refresh;
            _btnRefresh.Text = "刷新";
            _btnRefresh.FontSize = 12f;
            _btnRefresh.Surface = SurfaceKind.Bg;
            _btnRefresh.AccessibleName = "刷新日志";
            _btnRefresh.Click += delegate { Reload(true); };
            Controls.Add(_btnRefresh);
            AttachHeaderBackdrop(_btnRefresh);

            _btnOpen = new PillButton();
            _btnOpen.Kind = ButtonKind.Secondary;
            _btnOpen.Icon = IconKind.Folder;
            _btnOpen.Text = "打开日志文件";
            _btnOpen.FontSize = 12f;
            _btnOpen.Surface = SurfaceKind.Bg;
            _btnOpen.AccessibleName = "打开日志文件";
            _btnOpen.Click += delegate { OpenLogFile(); };
            Controls.Add(_btnOpen);
            AttachHeaderBackdrop(_btnOpen);

            _btnCopy = new PillButton();
            _btnCopy.Kind = ButtonKind.Secondary;
            _btnCopy.Icon = IconKind.Copy;
            _btnCopy.Text = "复制全部";
            _btnCopy.FontSize = 12f;
            _btnCopy.Surface = SurfaceKind.Bg;
            _btnCopy.AccessibleName = "复制全部日志";
            _btnCopy.Click += delegate { CopyAll(); };
            Controls.Add(_btnCopy);
            AttachHeaderBackdrop(_btnCopy);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_noticeTimer != null) { try { _noticeTimer.Stop(); _noticeTimer.Dispose(); } catch (Exception) { } _noticeTimer = null; }
                if (_copyTimer != null) { try { _copyTimer.Stop(); _copyTimer.Dispose(); } catch (Exception) { } _copyTimer = null; }
            }
            base.Dispose(disposing);
        }

        protected override void OnActivated()
        {
            _lastAuto = DateTime.MinValue;
        }

        protected override void OnHostShown()
        {
            _lastAuto = DateTime.MinValue;
        }

        private float MaxScroll()
        {
            float total = _wrapped.Count * LineH + TextPadTop * 2f;
            float m = total - _viewH;
            return m > 0f ? m : 0f;
        }

        private void ClampScroll()
        {
            float m = MaxScroll();
            if (_scroll > m) _scroll = m;
            if (_scroll < 0f) _scroll = 0f;
            _atBottom = _scroll >= m - 1f;
        }

        private void ScrollToBottom()
        {
            _scroll = MaxScroll();
            _atBottom = true;
        }

        private void ComputeLayout()
        {
            if (Width <= 0 || Height <= 0) return;
            float w = ClientSize.Width / Theme.S;
            float h = ClientSize.Height / Theme.S;
            float padX = 22f;
            float cw = Math.Min(w - padX * 2f, 1320f);
            if (cw < 320f) cw = Math.Max(200f, w - padX * 2f);
            _cw = cw;
            _x0 = (w - cw) / 2f;
            _banner = !Host.IsElevatedUi;
            float top = 14f;
            float headerH = 62f;
            float y = top + headerH + 12f;
            if (_banner) y = top + headerH + 6f + 30f + 10f;
            _cardY = y;
            _cardH = Math.Max(100f, h - 12f - y);
            _viewTop = _cardY + 12f;
            _viewBottom = _cardY + _cardH - 10f;
            _viewH = Math.Max(30f, _viewBottom - _viewTop);
            _textX = _x0 + 18f;
            _textW = Math.Max(120f, _cw - 18f - 26f - 12f);

            // Buttons on the title row (right aligned)
            int btnY = Theme.Px(top + 1f);
            int bh = Theme.Px(34f);
            int gap = Theme.Px(8f);
            int bw3 = Theme.Px(104f);
            int bw2 = Theme.Px(126f);
            int bw1 = Theme.Px(82f);
            int rx = Theme.Px(_x0 + _cw);
            _btnCopy.Bounds = new Rectangle(rx - bw3, btnY, bw3, bh); rx -= bw3 + gap;
            _btnOpen.Bounds = new Rectangle(rx - bw2, btnY, bw2, bh); rx -= bw2 + gap;
            _btnRefresh.Bounds = new Rectangle(rx - bw1, btnY, bw1, bh);

            if (_raw != null && Math.Abs(_textW - _lastWrapW) > 0.5f)
            {
                bool stick = _atBottom;
                RebuildWrapped();
                if (stick) ScrollToBottom(); else ClampScroll();
            }
            else ClampScroll();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ComputeLayout();
        }

        // ---- Loading / wrapping ----
        private void Reload(bool jumpBottom)
        {
            string raw = "";
            try
            {
                string[] lines = Host.Engine.GetLogTail(400);
                if (lines != null && lines.Length > 0) raw = string.Join("\n", lines);
            }
            catch (Exception) { raw = _raw; }
            _lastAuto = DateTime.UtcNow;
            float textW = _textW;
            if (raw == _rawLoaded && Math.Abs(textW - _lastWrapW) <= 0.5f && !jumpBottom) return;
            bool stick = _atBottom || jumpBottom;
            bool changed = raw != _rawLoaded || Math.Abs(textW - _lastWrapW) > 0.5f;
            _raw = raw;
            _rawLoaded = raw;
            if (changed) RebuildWrapped();
            if (stick) ScrollToBottom(); else ClampScroll();
            Invalidate();
        }

        private void RebuildWrapped()
        {
            _wrapped.Clear();
            _lastWrapW = _textW;
            if (string.IsNullOrEmpty(_raw)) return;
            string[] rawLines = _raw.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            using (Graphics g = CreateGraphics())
            {
                for (int li = 0; li < rawLines.Length; li++)
                {
                    string line = rawLines[li];
                    if (line == null) continue;
                    line = line.TrimEnd();
                    if (line.Length == 0) continue;
                    List<string> pieces = Theme.Wrap(g, line, _mono, _textW);
                    for (int k = 0; k < pieces.Count; k++)
                    {
                        WLine wl = new WLine();
                        wl.Text = pieces[k];
                        wl.First = k == 0;
                        wl.HasPrefix = false;
                        wl.Time = "";
                        wl.Level = "";
                        wl.RestStart = 0;
                        if (k == 0) TryParsePrefix(ref wl);
                        _wrapped.Add(wl);
                    }
                }
            }
        }

        private static void TryParsePrefix(ref WLine wl)
        {
            string s = wl.Text;
            if (s.Length < 6 || s[0] != '[') return;
            int i1 = s.IndexOf(']', 1);
            if (i1 < 2) return;
            int j = i1 + 1;
            while (j < s.Length && s[j] == ' ') j++;
            if (j >= s.Length || s[j] != '[') return;
            int i2 = s.IndexOf(']', j + 1);
            if (i2 < j + 1) return;
            int k = i2 + 1;
            while (k < s.Length && s[k] == ' ') k++;
            wl.Time = s.Substring(0, i1 + 1);
            wl.Level = s.Substring(j, i2 - j + 1);
            wl.RestStart = k;
            wl.HasPrefix = true;
        }

        private static Color LevelColor(string level)
        {
            if (level == "[ERROR]" || level == "[FATAL]") return Theme.DangerText;
            if (level == "[WARN]" || level == "[WARNING]") return Theme.WarningSoft;
            if (level == "[INFO]") return Theme.Ink(Theme.Accent3);
            if (level == "[DEBUG]") return Theme.Dim;
            return Theme.Muted;
        }

        public override void RefreshData(GuardSnapshot snap, bool force)
        {
            if (!Active || !Visible) return;
            if (force) { Reload(false); return; }
            if ((DateTime.UtcNow - _lastAuto).TotalMilliseconds >= 1600.0) Reload(false);
        }

        // ---- Wheel & scrollbar ----
        public bool HandleWheel(int delta)
        {
            if (MaxScroll() <= 0f) return false;
            ScrollBy(-(delta / 120f) * LineH * 3f);
            return true;
        }

        private void ScrollBy(float dy)
        {
            float m = MaxScroll();
            float v = _scroll + dy;
            if (v < 0f) v = 0f;
            if (v > m) v = m;
            _scroll = v;
            _atBottom = _scroll >= m - 1f;
            Invalidate();
        }

        private void ThumbGeom(out float tx, out float tt, out float th, out float ty, out float thh)
        {
            tx = _x0 + _cw - 18f;
            tt = _viewTop + 4f;
            th = Math.Max(20f, _viewBottom - 6f - tt);
            float total = _wrapped.Count * LineH + TextPadTop * 2f;
            if (total <= _viewH || total <= 0f) { ty = tt; thh = th; return; }
            thh = Math.Max(28f, th * (_viewH / total));
            float m = MaxScroll();
            float r = m > 0f ? _scroll / m : 0f;
            if (r < 0f) r = 0f; if (r > 1f) r = 1f;
            ty = tt + (th - thh) * r;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragThumb && e.Button == MouseButtons.Left)
            {
                float tx, tt, th, ty, thh;
                ThumbGeom(out tx, out tt, out th, out ty, out thh);
                float ly = e.Y / Theme.S;
                float max = MaxScroll();
                if (max > 0f && th - thh > 0.5f)
                {
                    float v = (ly - _dragGrab - tt) / (th - thh) * max;
                    if (v < 0f) v = 0f; if (v > max) v = max;
                    _scroll = v;
                    _atBottom = _scroll >= max - 1f;
                    Invalidate();
                }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || MaxScroll() <= 0f) return;
            float tx, tt, th, ty, thh;
            ThumbGeom(out tx, out tt, out th, out ty, out thh);
            float lx = e.X / Theme.S, ly = e.Y / Theme.S;
            if (lx >= tx - 8f && lx <= tx + 14f && ly >= tt && ly <= tt + th)
            {
                _dragThumb = true;
                if (ly >= ty && ly <= ty + thh) _dragGrab = ly - ty;
                else
                {
                    _dragGrab = thh / 2f;
                    float max = MaxScroll();
                    if (th - thh > 0.5f)
                    {
                        float v = (ly - _dragGrab - tt) / (th - thh) * max;
                        if (v < 0f) v = 0f; if (v > max) v = max;
                        _scroll = v;
                        _atBottom = _scroll >= max - 1f;
                    }
                }
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragThumb) { _dragThumb = false; Capture = false; Invalidate(); }
        }

        // ---- Header background (page gradient) ----
        /// <summary>Paints the page-backdrop slice behind a header button so its pill never shows a flat-colored square.</summary>
        private void AttachHeaderBackdrop(PillButton button)
        {
            button.PaintBackdrop = delegate(Graphics g, Rectangle bounds)
            {
                try
                {
                    float pw = ClientSize.Width / Theme.S;
                    float ph = ClientSize.Height / Theme.S;
                    Theme.PaintBackdropForChild(g, pw, ph, button.Left, button.Top);
                }
                catch (Exception)
                {
                    try { g.Clear(Theme.Bg); } catch (Exception) { }
                }
            };
        }

        /// <summary>Keep the header buttons in sync while the theme-switch pulse / ambient drift repaints the page backdrop.</summary>
        public override void OnBackdropRefreshed()
        {
            if (_btnRefresh != null && _btnRefresh.Visible) _btnRefresh.Invalidate();
            if (_btnOpen != null && _btnOpen.Visible) _btnOpen.Invalidate();
            if (_btnCopy != null && _btnCopy.Visible) _btnCopy.Invalidate();
        }

        // ---- Header actions ----
        private void OpenLogFile()
        {
            try
            {
                string path = AppPaths.LogFile;
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    ShowNotice("日志文件尚未生成，产生日志后即可打开", true);
                    return;
                }
                Process.Start(path);
            }
            catch (Exception ex)
            {
                ShowNotice("无法打开日志文件：" + ex.Message, true);
            }
        }

        private void CopyAll()
        {
            string text = "";
            try
            {
                string[] lines = Host.Engine.GetLogTail(400);
                if (lines != null && lines.Length > 0) text = string.Join("\r\n", lines);
            }
            catch (Exception) { text = _raw; }
            if (string.IsNullOrEmpty(text))
            {
                ShowNotice("暂无可复制的日志", false);
                FlashCopyButton("暂无日志", false);
                return;
            }
            bool ok = false;
            try
            {
                Clipboard.SetDataObject(text, true, 3, 80);
                ok = true;
            }
            catch (Exception)
            {
                ok = false;
            }
            if (ok) { FlashCopyButton("已复制", true); ShowNotice("已复制 " + text.Split('\n').Length + " 行日志到剪贴板", false); }
            else { FlashCopyButton("复制失败", false); ShowNotice("复制失败，请稍后重试", true); }
        }

        private void FlashCopyButton(string text, bool ok)
        {
            _btnCopy.Text = text;
            if (_copyTimer == null)
            {
                _copyTimer = new System.Windows.Forms.Timer();
                _copyTimer.Interval = 1800;
                _copyTimer.Tick += delegate { _copyTimer.Stop(); if (_btnCopy != null && !_btnCopy.IsDisposed) _btnCopy.Text = "复制全部"; };
            }
            _copyTimer.Stop();
            _copyTimer.Start();
        }

        private void ShowNotice(string text, bool error)
        {
            _notice = text ?? "";
            _noticeError = error;
            if (_noticeTimer == null)
            {
                _noticeTimer = new System.Windows.Forms.Timer();
                _noticeTimer.Interval = 4200;
                _noticeTimer.Tick += delegate { _noticeTimer.Stop(); _notice = ""; Invalidate(); };
            }
            _noticeTimer.Stop();
            _noticeTimer.Start();
            Invalidate();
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
            if (_cw <= 0f) ComputeLayout();
            if (_cw <= 0f) return;
            float top = 14f;
            DrawTitle(g, _x0, top, "运行日志", null, _cw);
            // Subtitle / notice
            float subY = top + 39f;
            if (!string.IsNullOrEmpty(_notice))
            {
                Theme.DrawEllipsis(g, _notice, Theme.F(11.4f, FontStyle.Regular), _noticeError ? Theme.WarningSoft : Theme.Success, new RectangleF(_x0, subY, _cw, 18f), StringAlignment.Near);
            }
            else
            {
                string path = "";
                try { path = AppPaths.LogFile; } catch (Exception) { }
                string sub = "最近 400 行 · 日志文件：" + path;
                Theme.DrawEllipsis(g, sub, Theme.F(11.4f, FontStyle.Regular), Theme.Muted, new RectangleF(_x0, subY, _cw, 18f), StringAlignment.Near);
            }
            if (_banner) DrawBanner(g, new RectangleF(_x0, top + 62f + 6f, _cw, 30f), BannerText);

            RectangleF card = new RectangleF(_x0, _cardY, _cw, _cardH);
            Theme.DrawCard(g, card, 16f);

            if (_wrapped.Count == 0)
            {
                Theme.DrawCentered(g, "暂无日志记录", Theme.F(12.5f, FontStyle.Regular), Theme.Muted, _x0 + _cw / 2f, _cardY + _cardH / 2f - 10f);
                PaintPageOverlay(g, pw, ph);
                return;
            }

            float maxScroll = MaxScroll();
            if (_scroll > maxScroll) _scroll = maxScroll;
            int first = (int)Math.Floor((_scroll - TextPadTop) / LineH);
            if (first < 0) first = 0;
            int last = (int)Math.Ceiling((_scroll + _viewH) / LineH) + 1;
            if (last > _wrapped.Count) last = _wrapped.Count;

            GraphicsState clipState = g.Save();
            g.SetClip(new RectangleF(_x0 + 1f, _viewTop, _cw - 2f, _viewH));
            Font mf = _mono;
            for (int i = first; i < last; i++)
            {
                WLine wl = _wrapped[i];
                float y = _viewTop + TextPadTop + i * LineH - _scroll;
                if (y + LineH < _viewTop || y > _viewBottom) continue;
                float ty = y + (LineH - 17f) / 2f;
                if (wl.First && wl.HasPrefix)
                {
                    float x = _textX;
                    Color tc = Theme.Dim;
                    Theme.Draw(g, wl.Time, mf, tc, x, ty);
                    x += Theme.Measure(g, wl.Time, mf).Width + 4f;
                    Theme.Draw(g, wl.Level, mf, LevelColor(wl.Level), x, ty);
                    x += Theme.Measure(g, wl.Level, mf).Width + 4f;
                    string rest = wl.RestStart < wl.Text.Length ? wl.Text.Substring(wl.RestStart) : "";
                    if (rest.Length > 0) Theme.Draw(g, rest, mf, Theme.TextSoft, x, ty);
                }
                else
                {
                    Theme.Draw(g, wl.Text, mf, Theme.TextSoft, _textX, ty);
                }
            }
            g.Restore(clipState);

            if (maxScroll > 0f)
            {
                float tx, tt, th, ty2, thh;
                ThumbGeom(out tx, out tt, out th, out ty2, out thh);
                Theme.FillRound(g, new RectangleF(tx, tt, 6f, th), 3f, Theme.Track);
                Theme.FillRound(g, new RectangleF(tx, ty2, 6f, thh), 3f, (_dragThumb || _atBottom) ? Theme.Accent : Theme.Mix(Theme.TrackOff, Theme.Accent, 0.42f));
            }
            PaintPageOverlay(g, pw, ph);
        }
    }
}
