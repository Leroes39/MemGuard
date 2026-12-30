using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class ProcessesPage : PageBase, IWheelScrollable
    {
        private const float RowH = 48f;
        private const float ListHeaderH = 34f;

        private float _x0, _cw, _cardY, _cardH, _listTop, _viewH, _viewBottom;
        private bool _banner;
        private ProcessRow[] _rows = new ProcessRow[0];
        private string _sig = "";
        private long _totalBytes;
        private long _maxWs;
        private int _hover = -1;
        private float _scroll;
        private bool _dragThumb;
        private float _dragGrab;

        public ProcessesPage(MainForm host) : base(host)
        {
        }

        private float MaxScroll()
        {
            float content = _rows.Length * RowH;
            float m = content - _viewH;
            return m > 0f ? m : 0f;
        }

        private void ClampScroll()
        {
            float m = MaxScroll();
            if (_scroll > m) _scroll = m;
            if (_scroll < 0f) _scroll = 0f;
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
            float y = top + 54f + (_banner ? 6f + 30f + 10f : 12f);
            float hintY = h - 12f - 18f;
            _cardY = y;
            _cardH = Math.Max(120f, hintY - 10f - y);
            _listTop = _cardY + ListHeaderH;
            _viewBottom = _cardY + _cardH - 6f;
            _viewH = Math.Max(30f, _viewBottom - _listTop);
            ClampScroll();
            AdjustHover();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ComputeLayout();
        }

        private void Columns(out float nameX, out float nameW, out float wsX, out float wsW, out float privX, out float privW)
        {
            float padL = 16f, padR = 18f;
            float rankW = 30f;
            nameX = _x0 + padL + rankW;
            privW = Math.Max(72f, Math.Min(112f, _cw * 0.15f));
            wsW = Math.Max(112f, Math.Min(190f, _cw * 0.25f));
            privX = _x0 + _cw - padR - privW;
            wsX = privX - 16f - wsW;
            nameW = Math.Max(60f, wsX - 12f - nameX);
        }

        private void ThumbGeom(out float trackX, out float trackTop, out float trackH, out float thumbY, out float thumbH)
        {
            trackX = _x0 + _cw - 13f;
            trackTop = _listTop + 6f;
            float trackBottom = _viewBottom - 6f;
            trackH = Math.Max(20f, trackBottom - trackTop);
            float content = _rows.Length * RowH;
            if (content <= 0f) { thumbY = trackTop; thumbH = trackH; return; }
            thumbH = Math.Max(28f, trackH * Math.Min(1f, _viewH / content));
            float max = MaxScroll();
            float ratio = max > 0f ? _scroll / max : 0f;
            if (ratio < 0f) ratio = 0f; if (ratio > 1f) ratio = 1f;
            thumbY = trackTop + (trackH - thumbH) * ratio;
        }

        private void AdjustHover()
        {
            if (_hover >= _rows.Length) _hover = -1;
        }

        private void SetScroll(float value)
        {
            float m = MaxScroll();
            if (value < 0f) value = 0f;
            if (value > m) value = m;
            if (Math.Abs(value - _scroll) < 0.01f) return;
            _scroll = value;
            UpdateHoverFromPoint(PointToClient(Cursor.Position));
            Invalidate();
        }

        public bool HandleWheel(int delta)
        {
            if (MaxScroll() <= 0f) return false;
            SetScroll(_scroll - (delta / 120f) * RowH * 2.2f);
            return true;
        }

        private bool InListArea(Point clientPt)
        {
            float x = clientPt.X / Theme.S;
            float y = clientPt.Y / Theme.S;
            return x >= _x0 && x <= _x0 + _cw && y >= _listTop && y <= _viewBottom;
        }

        private void UpdateHoverFromPoint(Point clientPt)
        {
            int idx = -1;
            if (InListArea(clientPt))
            {
                float y = clientPt.Y / Theme.S;
                float local = y - _listTop + _scroll;
                int i = (int)Math.Floor(local / RowH);
                if (i >= 0 && i < _rows.Length) idx = i;
            }
            if (idx != _hover) { _hover = idx; Invalidate(); }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragThumb && e.Button == MouseButtons.Left)
            {
                float tx, tt, th, ty, thh;
                ThumbGeom(out tx, out tt, out th, out ty, out thh);
                float lx, ly; lx = e.X / Theme.S; ly = e.Y / Theme.S;
                float max = MaxScroll();
                if (max > 0f && th - thh > 0.5f)
                {
                    SetScroll((ly - _dragGrab - tt) / (th - thh) * max);
                }
                return;
            }
            UpdateHoverFromPoint(e.Location);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!_dragThumb && _hover != -1) { _hover = -1; Invalidate(); }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (MaxScroll() <= 0f) return;
            float tx, tt, th, ty, thh;
            ThumbGeom(out tx, out tt, out th, out ty, out thh);
            float lx = e.X / Theme.S, ly = e.Y / Theme.S;
            if (lx >= tx - 6f && lx <= tx + 12f && ly >= tt && ly <= tt + th)
            {
                if (ly >= ty && ly <= ty + thh)
                {
                    _dragThumb = true;
                    _dragGrab = ly - ty;
                }
                else
                {
                    _dragThumb = true;
                    _dragGrab = thh / 2f;
                    float max = MaxScroll();
                    if (th - thh > 0.5f) SetScroll((ly - _dragGrab - tt) / (th - thh) * max);
                }
                Capture = true;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragThumb)
            {
                _dragThumb = false;
                Capture = false;
                Invalidate();
            }
        }

        public override void RefreshData(GuardSnapshot snap, bool force)
        {
            if (snap == null) return;
            ProcessRow[] rows = snap.TopProcesses ?? new ProcessRow[0];
            long total = snap.Memory != null ? snap.Memory.TotalBytes : 0L;
            StringBuilder sb = new StringBuilder(512);
            sb.Append(snap.IsElevated ? "1" : "0").Append('|').Append(total).Append('|').Append(snap.ActiveGameName ?? "").Append('|').Append(rows.Length);
            long maxWs = 0;
            for (int i = 0; i < rows.Length; i++)
            {
                ProcessRow r = rows[i];
                if (r == null) { sb.Append("|null"); continue; }
                if (r.WorkingSetBytes > maxWs) maxWs = r.WorkingSetBytes;
                sb.Append('|').Append(r.Id).Append(':').Append(r.WorkingSetBytes).Append(':').Append(r.PrivateBytes).Append(':').Append(r.Name ?? "").Append(':').Append(r.IsGame ? 'g' : '-').Append(r.IsProtected ? 'p' : '-').Append(r.IsForeground ? 'f' : '-');
            }
            string sig = sb.ToString();
            if (!force && sig == _sig && _cw > 0f) return;
            _sig = sig;
            _rows = rows;
            _totalBytes = total;
            _maxWs = maxWs;
            if (_cw <= 0f) ComputeLayout();
            ClampScroll();
            AdjustHover();
            Invalidate();
        }

        private static string SafeName(ProcessRow r)
        {
            if (r == null) return "(未知进程)";
            if (string.IsNullOrEmpty(r.Name)) return "(未知进程)";
            return r.Name;
        }

        private struct Badge
        {
            public string Text;
            public Color Color;
        }

        private static List<Badge> BuildBadges(ProcessRow r, out Color nameColor)
        {
            List<Badge> list = new List<Badge>(3);
            nameColor = Theme.Text;
            if (r == null) { nameColor = Theme.Muted; return list; }
            if (r.IsGame) { Badge b; b.Text = "游戏"; b.Color = Theme.Accent; list.Add(b); nameColor = Theme.AccentText; }
            else if (r.IsProtected) { Badge b; b.Text = "受保护"; b.Color = Theme.Muted; list.Add(b); nameColor = Theme.TextSoft; }
            if (r.IsForeground) { Badge b; b.Text = "前台"; b.Color = Theme.Sky; list.Add(b); }
            if (!r.IsGame && !r.IsProtected) { Badge b; b.Text = "可整理"; b.Color = Theme.Success; list.Add(b); }
            if (r.IsGame && r.IsProtected) { Badge b; b.Text = "受保护"; b.Color = Theme.Muted; list.Add(b); }
            return list;
        }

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
            GuardSnapshot snap = Snap;
            float top = 14f;
            float pr = _x0 + _cw;
            if (snap != null && !string.IsNullOrEmpty(snap.ActiveGameName))
            {
                string gameText = "检测到 " + snap.ActiveGameName;
                DrawPill(g, ref pr, top + 2f, gameText, Theme.Accent);
            }
            else if (snap != null && snap.IsGameMode)
            {
                DrawPill(g, ref pr, top + 2f, "游戏模式", Theme.Accent);
            }
            DrawTitle(g, _x0, top, "高占用进程", "按工作集占用排序；游戏和关键系统进程默认受保护", _cw - 8f);
            if (_banner) DrawBanner(g, new RectangleF(_x0, top + 60f, _cw, 30f), BannerText);

            // Card
            RectangleF card = new RectangleF(_x0, _cardY, _cw, _cardH);
            Theme.DrawCard(g, card, 16f);
            float nameX, nameW, wsX, wsW, privX, privW;
            Columns(out nameX, out nameW, out wsX, out wsW, out privX, out privW);
            Font hf = Theme.F(10.8f, FontStyle.Regular);
            float hy = _cardY + 11f;
            Theme.DrawRight(g, "序号", hf, Theme.Dim, nameX - 10f, hy);
            Theme.Draw(g, "进程 / PID", hf, Theme.Dim, nameX, hy);
            Theme.Draw(g, "工作集占用", hf, Theme.Dim, wsX, hy);
            Theme.Draw(g, "私有内存", hf, Theme.Dim, privX, hy);
            Theme.HLine(g, _x0 + 14f, _x0 + _cw - 14f, _cardY + ListHeaderH - 0.5f, Theme.Divider);

            if (_rows.Length == 0)
            {
                Theme.DrawCentered(g, "暂无进程数据，正在等待引擎采样…", Theme.F(12.5f, FontStyle.Regular), Theme.Muted, _x0 + _cw / 2f, _cardY + _cardH / 2f - 10f);
            }
            else
            {
                float maxScroll = MaxScroll();
                if (_scroll > maxScroll) _scroll = maxScroll;
                int first = (int)Math.Floor(_scroll / RowH);
                if (first < 0) first = 0;
                int last = (int)Math.Ceiling((_scroll + _viewH) / RowH);
                if (last > _rows.Length) last = _rows.Length;
                GraphicsState clipState = g.Save();
                g.SetClip(new RectangleF(_x0 + 1f, _listTop, _cw - 2f, _viewH));
                Font rankFont = Theme.F(11.2f, FontStyle.Regular);
                Font nameFont = Theme.F(13f, FontStyle.Regular);
                Font pidFont = Theme.F(10.6f, FontStyle.Regular);
                Font valFont = Theme.F(12.8f, FontStyle.Bold);
                Font shareFont = Theme.F(10.4f, FontStyle.Regular);
                Font badgeFont = Theme.F(10f, FontStyle.Bold);
                Font privFont = Theme.F(12.3f, FontStyle.Regular);
                for (int i = first; i < last; i++)
                {
                    ProcessRow r = _rows[i];
                    float ry = _listTop + i * RowH - _scroll;
                    if (ry + RowH < _listTop - 2f || ry > _viewBottom + 2f) continue;
                    bool hover = i == _hover;
                    if (hover) Theme.FillRound(g, new RectangleF(_x0 + 7f, ry + 2f, _cw - 14f, RowH - 4f), 10f, Theme.RowHover);
                    // rank
                    Theme.DrawRight(g, (i + 1).ToString(CultureInfo.InvariantCulture), rankFont, hover ? Theme.Text : Theme.Dim, nameX - 10f, ry + 9f);
                    // badges (right aligned within the process column)
                    Color nameColor;
                    List<Badge> badges = BuildBadges(r, out nameColor);
                    float badgesRight = wsX - 14f;
                    float usedBadges = 0f;
                    float[] bw = new float[badges.Count];
                    for (int b = 0; b < badges.Count; b++)
                    {
                        SizeF bs = Theme.Measure(g, badges[b].Text, badgeFont);
                        bw[b] = bs.Width + 13f;
                        usedBadges += bw[b] + (b > 0 ? 5f : 0f);
                    }
                    float badgeX = badgesRight - usedBadges;
                    float nameMax = badges.Count > 0 ? badgeX - nameX - 8f : nameW;
                    if (nameMax < 40f) nameMax = 40f;
                    string nm = Theme.Ellipsize(g, SafeName(r), nameFont, nameMax);
                    Theme.Draw(g, nm, nameFont, nameColor, nameX, ry + 6f);
                    float bx2 = badgeX;
                    for (int b = 0; b < badges.Count; b++)
                    {
                        RectangleF br = new RectangleF(bx2, ry + 7f, bw[b], 18f);
                        Color bc = badges[b].Color;
                        Theme.FillRound(g, br, 9f, Theme.Alpha(bc, 30));
                        Theme.StrokeRound(g, new RectangleF(br.X + 0.5f, br.Y + 0.5f, br.Width - 1f, br.Height - 1f), 9f, Theme.Alpha(bc, 86), 1f);
                        SizeF bs = Theme.Measure(g, badges[b].Text, badgeFont);
                        Theme.Draw(g, badges[b].Text, badgeFont, Theme.Mix(bc, Color.White, 0.38f), bx2 + (bw[b] - bs.Width) / 2f, ry + 7f + (18f - bs.Height) / 2f);
                        bx2 += bw[b] + 5f;
                    }
                    // PID
                    string pid = "PID " + (r != null ? r.Id : 0).ToString(CultureInfo.InvariantCulture);
                    Theme.Draw(g, pid, pidFont, Theme.Dim, nameX, ry + 26f);
                    // working set + share
                    long ws = r != null ? r.WorkingSetBytes : 0L;
                    if (ws < 0) ws = 0;
                    string wsText = Theme.Bytes(ws);
                    SizeF wss = Theme.Measure(g, wsText, valFont);
                    Color wsColor = r != null && r.IsGame ? Theme.AccentText : (r != null && r.IsProtected ? Theme.TextSoft : Theme.Text);
                    Theme.Draw(g, wsText, valFont, wsColor, wsX, ry + 8f);
                    string share = "";
                    if (_totalBytes > 0)
                    {
                        double sp = ws * 100.0 / _totalBytes;
                        share = (sp >= 10.0 ? sp.ToString("0", CultureInfo.InvariantCulture) : sp.ToString("0.0", CultureInfo.InvariantCulture)) + "%";
                        Theme.Draw(g, "· " + share, shareFont, Theme.Dim, wsX + wss.Width + 6f, ry + 12f);
                    }
                    float barW = Math.Max(40f, wsW - 14f);
                    Theme.FillRound(g, new RectangleF(wsX, ry + 30f, barW, 4f), 2f, Theme.Track);
                    if (_maxWs > 0 && ws > 0)
                    {
                        float fw = (float)(ws / (double)_maxWs) * barW;
                        if (fw < 3f) fw = 3f;
                        Color fill = r != null && r.IsGame ? Theme.Accent : (r != null && r.IsProtected ? Theme.TrackOff : Theme.Mix(Theme.Accent, Theme.Accent2, 0.35f));
                        Theme.FillRound(g, new RectangleF(wsX, ry + 30f, fw, 4f), 2f, fill);
                    }
                    // private bytes
                    long pv = r != null ? r.PrivateBytes : 0L;
                    if (pv < 0) pv = 0;
                    Theme.Draw(g, Theme.Bytes(pv), privFont, Theme.TextSoft, privX, ry + 14f);
                    // separator
                    if (i < _rows.Length - 1) Theme.HLine(g, nameX, _x0 + _cw - 18f, ry + RowH - 0.5f, Theme.RowSep);
                }
                g.Restore(clipState);

                // scrollbar
                if (maxScroll > 0f)
                {
                    float tx, tt, th, ty, thh;
                    ThumbGeom(out tx, out tt, out th, out ty, out thh);
                    Theme.FillRound(g, new RectangleF(tx, tt, 6f, th), 3f, Theme.Track);
                    bool active = _dragThumb || (_hover < 0 && PointInRect(PointToClient(Cursor.Position), tx, ty, 6f, thh));
                    Theme.FillRound(g, new RectangleF(tx, ty, 6f, thh), 3f, active ? Theme.Accent : Theme.Mix(Theme.TrackOff, Theme.Accent, 0.45f));
                }
            }

            // Footer hint
            float hintY = ClientSize.Height / Theme.S - 12f - 18f;
            IconArtist.Draw(g, IconKind.Info, new RectangleF(_x0 + 1f, hintY + 2f, 13f, 13f), Theme.Dim, 1.7f);
            string hint = "保护名单与游戏进程名单可在「设置 → 游戏与保护」中调整";
            Theme.Draw(g, hint, Theme.F(11f, FontStyle.Regular), Theme.Muted, _x0 + 20f, hintY);
            if (MaxScroll() > 0f)
            {
                string scrollHint = "滚轮或拖动滚动条查看全部 " + _rows.Length.ToString(CultureInfo.InvariantCulture) + " 个进程";
                Theme.DrawRight(g, scrollHint, Theme.F(10.8f, FontStyle.Regular), Theme.Dim, _x0 + _cw, hintY + 1f);
            }
            PaintPageOverlay(g, pw, ph);
        }

        private static bool PointInRect(Point clientPt, float x, float y, float w, float h)
        {
            float lx = clientPt.X / Theme.S, ly = clientPt.Y / Theme.S;
            return lx >= x - 6f && lx <= x + w + 6f && ly >= y - 2f && ly <= y + h + 2f;
        }
    }
}
