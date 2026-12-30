using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>
    /// Themed modal update prompt that matches the app: rounded borderless card on the themed backdrop,
    /// concise release notes, and “稍后” / “立即更新” pills (the latter opens the direct portable ZIP download).
    /// </summary>
    internal sealed class UpdateDialog : Form
    {
        private readonly UpdateCheckResult _result;
        private readonly PillButton _btnLater;
        private readonly PillButton _btnNow;

        private UpdateDialog(UpdateCheckResult result)
        {
            _result = result ?? new UpdateCheckResult();
            Text = "发现新版本 — 内存小憩";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            KeyPreview = true;
            BackColor = Theme.Bg;
            ForeColor = Theme.Text;
            Font = Theme.Native(11.5f, FontStyle.Regular);
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            ClientSize = Theme.R(540, 436);
            AccessibleName = "发现新版本 v" + _result.LatestVersion;
            AccessibleDescription = "更新内容：" + (string.IsNullOrEmpty(_result.ReleaseSummary) ? "未能读取简洁更新日志" : _result.ReleaseSummary.Replace("\n", " "));

            _btnLater = new PillButton();
            _btnLater.Kind = ButtonKind.Secondary;
            _btnLater.Surface = SurfaceKind.Card;
            _btnLater.Text = "稍后";
            _btnLater.FontSize = 12.5f;
            _btnLater.Radius = 12f;
            _btnLater.AccessibleName = "稍后";
            _btnLater.AccessibleDescription = "关闭提示，稍后再更新";
            _btnLater.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            _btnLater.Bounds = Theme.R(236, 372, 110, 38);
            _btnLater.TabIndex = 0;
            Controls.Add(_btnLater);

            _btnNow = new PillButton();
            _btnNow.Kind = ButtonKind.Primary;
            _btnNow.Surface = SurfaceKind.Card;
            _btnNow.Text = "立即更新";
            _btnNow.FontSize = 12.5f;
            _btnNow.Radius = 12f;
            _btnNow.AccessibleName = "立即更新";
            _btnNow.AccessibleDescription = "在默认浏览器中打开最新版便携包直链下载";
            _btnNow.Click += OnUpdateNow;
            _btnNow.Bounds = Theme.R(356, 372, 150, 38);
            _btnNow.TabIndex = 1;
            Controls.Add(_btnNow);

            CancelButton = _btnLater;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                try { cp.ClassStyle |= 0x20000; } catch (Exception) { } // CS_DROPSHADOW
                return cp;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Dispose the window Region explicitly: Control.Dispose does not guarantee releasing it here.
                Region r = Region;
                Region = null;
                if (r != null) { try { r.Dispose(); } catch (Exception) { } }
            }
            base.Dispose(disposing);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyRoundRegion();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            ApplyRoundRegion();
        }

        private void ApplyRoundRegion()
        {
            try
            {
                if (Width <= 2 || Height <= 2) return;
                using (GraphicsPath p = Theme.Round(new RectangleF(0f, 0f, Width, Height), Math.Max(8f, 17f * Theme.S)))
                {
                    Region old = Region;
                    Region = new Region(p);
                    if (old != null) { try { old.Dispose(); } catch (Exception) { } }
                }
            }
            catch (Exception) { }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            try { _btnLater.Focus(); } catch (Exception) { }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); e.Handled = true; return; }
            base.OnKeyDown(e);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Fully custom-painted (themed backdrop + rounded card) in OnPaint.
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            try
            {
                Theme.Prepare(g);
                g.Clear(Theme.Bg);
                float w = ClientSize.Width / Theme.S;
                float h = ClientSize.Height / Theme.S;
                Theme.PaintBackdrop(g, w, h);
                g.ScaleTransform(Theme.S, Theme.S);
                RectangleF card = new RectangleF(10f, 10f, w - 20f, h - 20f);
                Theme.DrawCard(g, card, 18f);

                // Header icon + title
                float ix = 48f, iy = 46f;
                Theme.Circle(g, ix, iy, 20f, Theme.Alpha(Theme.Accent, 42));
                IconArtist.Draw(g, IconKind.Refresh, new RectangleF(ix - 10f, iy - 10f, 20f, 20f), Theme.AccentText, 2.0f);
                Theme.Draw(g, "发现新版本 v" + _result.LatestVersion, Theme.F(18.5f, FontStyle.Bold), Theme.Text, 78f, 26f);
                Theme.DrawEllipsis(g, "内存小憩（MemGuard） · 当前 v" + _result.CurrentVersion + " → 最新 v" + _result.LatestVersion, Theme.F(11.2f, FontStyle.Regular), Theme.Muted, new RectangleF(78f, 55f, w - 78f - 34f, 20f), StringAlignment.Near);

                Theme.HLine(g, 32f, w - 32f, 88f, Theme.Alpha(Theme.Border, 200));

                Theme.Draw(g, "更新内容", Theme.F(12.5f, FontStyle.Bold), Theme.Text, 34f, 99f);
                Theme.DrawRight(g, "来自 GitHub Release 说明（简洁提取）", Theme.F(10.2f, FontStyle.Regular), Theme.Muted, w - 34f, 102f);

                RectangleF notes = new RectangleF(34f, 124f, w - 68f, 178f);
                Theme.FillRound(g, notes, 12f, Theme.Input);
                Theme.StrokeRound(g, new RectangleF(notes.X + 0.5f, notes.Y + 0.5f, notes.Width - 1f, notes.Height - 1f), 12f, Theme.Border, 1f);

                string summary = _result.ReleaseSummary ?? "";
                if (summary.Length == 0) summary = "未能从 GitHub 读取简洁更新日志。\n点「立即更新」可直接打开最新版便携包直链下载；也可以点「稍后」稍后再更新。";
                summary = summary + "\n下载后解压覆盖程序即可（data 目录可保留）。";
                Font nf = Theme.F(11.2f, FontStyle.Regular);
                float textW = notes.Width - 26f;
                var wrapped = Theme.Wrap(g, summary, nf, textW);
                int maxLines = Math.Max(1, (int)((notes.Height - 22f) / 17.4f));
                int total = wrapped == null ? 0 : wrapped.Count;
                int shown = Math.Min(total, maxLines);
                for (int i = 0; i < shown; i++)
                {
                    string line = wrapped[i];
                    if (i == shown - 1 && total > shown)
                    {
                        line = line.Length > 1 ? line.Substring(0, line.Length - 1) + "…" : "…";
                    }
                    Theme.DrawEllipsis(g, line, nf, Theme.TextSoft, new RectangleF(notes.X + 13f, notes.Y + 11f + i * 17.4f, textW + 2f, 17f), StringAlignment.Near);
                }

                string fileName = string.IsNullOrEmpty(_result.DownloadName) ? "MemGuard 新版便携包" : _result.DownloadName;
                Theme.DrawEllipsis(g, "下载文件：" + fileName + " · 立即更新 = 打开直链下载", Theme.F(10.6f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 317f, w - 68f, 20f), StringAlignment.Near);
                Theme.DrawEllipsis(g, "仅手动点击时联网 · 不会自动下载或安装", Theme.F(10f, FontStyle.Regular), Theme.Dim, new RectangleF(34f, 384f, 190f, 18f), StringAlignment.Near);
            }
            catch (Exception)
            {
                try { e.Graphics.Clear(Theme.Bg); } catch (Exception) { }
            }
        }

        private void OnUpdateNow(object sender, EventArgs e)
        {
            string url = _result.DownloadUrl;
            if (string.IsNullOrEmpty(url)) url = _result.ReleaseUrl;
            if (string.IsNullOrEmpty(url)) url = UpdateChecker.ReleasesUrl;
            string err;
            if (!UpdateChecker.TryOpenUrl(url, out err))
            {
                try
                {
                    MessageBox.Show(this, "无法打开浏览器：" + err + "\r\n请手动访问：" + url, "立即更新", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch (Exception) { }
                return;
            }
            DialogResult = DialogResult.OK;
            Close();
        }

        internal static void Show(Form owner, UpdateCheckResult result)
        {
            try
            {
                using (UpdateDialog dlg = new UpdateDialog(result))
                {
                    dlg.ShowDialog(owner);
                }
            }
            catch (Exception ex)
            {
                try { MessageBox.Show((IWin32Window)owner, "打开更新提示失败：" + ex.Message, "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception) { }
            }
        }
    }
}
