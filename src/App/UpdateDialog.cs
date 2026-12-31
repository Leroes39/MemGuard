using System;
using System.Drawing;
using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    /// <summary>
    /// Themed modal update prompt. When the release ships an installer, the dialog automatically downloads it into
    /// %TEMP%\MemGuardUpdate, verifies the GitHub asset SHA-256 when available, and then offers “立即安装” (run the
    /// installer and exit so it can upgrade this copy). Legacy ZIP-only releases keep the browser download fallback.
    /// </summary>
    internal sealed class UpdateDialog : Form
    {
        private const string ExitTitle = "发现新版本 — 内存小憩";
        private const string UpdateDirName = "MemGuardUpdate";
        private const string DefaultSetupName = "MemGuard_Setup.exe";

        private readonly UpdateCheckResult _result;
        private readonly bool _installerMode;
        private readonly PillButton _btnLater;
        private readonly PillButton _btnNow;
        private readonly MiniCheckBox _chkAutoCheck;
        private readonly Action<bool> _autoCheckChanged;
        private static bool _showing;
        private readonly object _sync = new object();

        private Thread _downloadThread;
        private volatile HttpWebRequest _request;
        private volatile bool _cancel;
        private bool _downloading;
        private bool _downloadDone;
        private bool _downloadFailed;
        private string _downloadError = "";
        private string _downloadPath = "";
        private string _downloadedPath = "";
        private long _received;
        private long _total = -1;
        private bool _installerLaunched;

        private UpdateDialog(UpdateCheckResult result, bool autoCheckEnabled, Action<bool> autoCheckChanged)
        {
            _result = result ?? new UpdateCheckResult();
            _autoCheckChanged = autoCheckChanged;
            _installerMode = _result.IsInstaller && IsSafeInstallerUrl(_result.DownloadUrl);
            Text = ExitTitle;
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
            ClientSize = Theme.R(560, 520);
            AccessibleName = "发现新版本 v" + _result.LatestVersion;
            string desc = "更新内容：" + (string.IsNullOrEmpty(_result.ReleaseSummary) ? "未能读取简洁更新日志" : _result.ReleaseSummary.Replace("\n", " "));
            if (_installerMode) desc += " 检测到新版本后会自动下载安装包，点击立即安装后退出当前程序并升级。";
            else desc += " 点击立即更新将在浏览器中打开下载页。";
            AccessibleDescription = desc;

            _btnLater = new PillButton();
            _btnLater.Kind = ButtonKind.Secondary;
            _btnLater.Surface = SurfaceKind.Card;
            _btnLater.Text = "稍后";
            _btnLater.FontSize = 12.5f;
            _btnLater.Radius = 12f;
            _btnLater.AccessibleName = "稍后";
            _btnLater.AccessibleDescription = "关闭提示并取消本次下载，稍后再更新";
            _btnLater.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
            _btnLater.Bounds = Theme.R(258, 430, 110, 38);
            _btnLater.TabIndex = 1;
            Controls.Add(_btnLater);

            _btnNow = new PillButton();
            _btnNow.Kind = ButtonKind.Primary;
            _btnNow.Surface = SurfaceKind.Card;
            _btnNow.FontSize = 12.5f;
            _btnNow.Radius = 12f;
            _btnNow.Click += OnUpdateNow;
            _btnNow.Bounds = Theme.R(376, 430, 150, 38);
            _btnNow.TabIndex = 2;
            Controls.Add(_btnNow);

            _chkAutoCheck = new MiniCheckBox();
            _chkAutoCheck.Text = "自动检测更新";
            _chkAutoCheck.Hint = "下次启动生效；可在设置 → 项目与更新中修改";
            _chkAutoCheck.AccessibleName = "自动检测更新";
            _chkAutoCheck.AccessibleDescription = "勾选后，启动软件时自动检测更新（每次启动一次）；取消勾选则下次启动起不再自动检测，仍可手动点击「检测更新」按钮；可在设置 → 项目与更新中修改";
            _chkAutoCheck.Checked = autoCheckEnabled;
            _chkAutoCheck.CheckedChanged += OnAutoCheckChanged;
            _chkAutoCheck.Bounds = Theme.R(34, 394, 492, 22);
            _chkAutoCheck.TabIndex = 0;
            Controls.Add(_chkAutoCheck);
            UpdateActionButton();

            CancelButton = _btnLater;
        }

        /// <summary>True after the installer process was started; the caller closes the main window so it can upgrade.</summary>
        internal bool InstallerLaunched { get { return _installerLaunched; } }

        private static bool IsSafeInstallerUrl(string url)
        {
            if (string.IsNullOrEmpty(url)) return false;
            try
            {
                Uri u = new Uri(url);
                if (!u.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
                if (!u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)) return false;
                string prefix = "/Leroes39/MemGuard/releases/download/";
                return u.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        private string ResolveSetupName()
        {
            string name = (_result.DownloadName ?? "").Trim();
            bool ok = name.Length > 0 &&
                      name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                      name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                      name.IndexOf('/') < 0 && name.IndexOf('\\') < 0 &&
                      name.IndexOf(':') < 0 &&
                      string.Equals(name, Path.GetFileName(name), StringComparison.Ordinal);
            if (!ok)
            {
                string ver = string.IsNullOrEmpty(_result.LatestVersion) ? "" : "_v" + _result.LatestVersion;
                name = "MemGuard" + ver + "_Setup.exe";
            }
            return name;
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
                _cancel = true;
                HttpWebRequest req = _request;
                if (req != null) { try { req.Abort(); } catch (Exception) { } }
                if (!_installerLaunched) CleanupTempFiles();
                // Dispose the window Region explicitly: Control.Dispose does not guarantee releasing it here.
                Region r = Region;
                Region = null;
                if (r != null) { try { r.Dispose(); } catch (Exception) { } }
            }
            base.Dispose(disposing);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _cancel = true;
            HttpWebRequest req = _request;
            if (req != null) { try { req.Abort(); } catch (Exception) { } }
            if (!_installerLaunched) CleanupTempFiles();
            base.OnFormClosing(e);
        }

        private void CleanupTempFiles()
        {
            string done;
            string path;
            lock (_sync) { done = _downloadedPath; path = _downloadPath; }
            DeleteQuiet(done);
            DeleteQuiet(path);
            CleanupEmptyUpdateDir(done);
            CleanupEmptyUpdateDir(path);
        }

        private static void DeleteQuiet(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try { if (File.Exists(path)) File.Delete(path); } catch (Exception) { }
        }

        private static void CleanupEmptyUpdateDir(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath)) return;
                string dir = Path.GetDirectoryName(filePath);
                if (string.IsNullOrEmpty(dir)) return;
                if (!string.Equals(Path.GetFileName(dir), UpdateDirName, StringComparison.OrdinalIgnoreCase)) return;
                if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir, false);
            }
            catch (Exception) { }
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
            if (_installerMode) StartDownload();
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

        private void UpdateActionButton()
        {
            if (_btnNow == null) return;
            bool downloading, done, failed;
            lock (_sync) { downloading = _downloading; done = _downloadDone; failed = _downloadFailed; }
            if (!_installerMode)
            {
                _btnNow.Loading = false;
                _btnNow.Enabled = true;
                _btnNow.Text = "立即更新";
                _btnNow.AccessibleName = "立即更新";
                _btnNow.AccessibleDescription = "在默认浏览器中打开最新版下载页";
                return;
            }
            if (downloading)
            {
                _btnNow.Loading = true;
                _btnNow.Enabled = false;
                _btnNow.Text = "下载中…";
                _btnNow.AccessibleName = "正在下载安装包";
                _btnNow.AccessibleDescription = "安装包正在自动下载，请稍候";
            }
            else if (done)
            {
                _btnNow.Loading = false;
                _btnNow.Enabled = true;
                _btnNow.Text = "立即安装";
                _btnNow.AccessibleName = "立即安装";
                _btnNow.AccessibleDescription = "退出当前程序并运行已下载的安装包完成升级";
            }
            else if (failed)
            {
                _btnNow.Loading = false;
                _btnNow.Enabled = true;
                _btnNow.Text = "浏览器下载";
                _btnNow.AccessibleName = "浏览器下载";
                _btnNow.AccessibleDescription = "在默认浏览器中打开安装包下载页";
            }
            else
            {
                _btnNow.Loading = false;
                _btnNow.Enabled = false;
                _btnNow.Text = "准备下载…";
                _btnNow.AccessibleName = "准备下载安装包";
                _btnNow.AccessibleDescription = "正在准备自动下载安装包";
            }
        }

        private void PostUi(MethodInvoker action)
        {
            try
            {
                if (IsDisposed || !IsHandleCreated) return;
                BeginInvoke(action);
            }
            catch (Exception) { }
        }

        private void StartDownload()
        {
            if (!_installerMode || _downloadThread != null) return;
            string dir = Path.Combine(Path.GetTempPath(), UpdateDirName);
            string path = "";
            try
            {
                Directory.CreateDirectory(dir);
                path = Path.Combine(dir, ResolveSetupName());
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    _downloadFailed = true;
                    _downloadError = "无法准备临时目录：" + ex.Message;
                    _downloading = false;
                }
                UpdateActionButton();
                Invalidate();
                return;
            }
            lock (_sync)
            {
                _downloadPath = path;
                _downloadedPath = "";
                _received = 0;
                _total = -1;
                _downloadDone = false;
                _downloadFailed = false;
                _downloadError = "";
                _downloading = true;
            }
            UpdateActionButton();
            Invalidate();
            Thread t = new Thread(delegate() { DownloadLoop(path); });
            t.IsBackground = true;
            t.Name = "MemGuardUpdateDownload";
            _downloadThread = t;
            t.Start();
        }

        private void DownloadLoop(string path)
        {
            bool ok = false;
            string error = "";
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception) { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(_result.DownloadUrl);
                _request = req;
                req.Method = "GET";
                req.AllowAutoRedirect = true;
                req.Timeout = 20000;
                req.ReadWriteTimeout = 30000;
                req.UserAgent = "MemGuard/" + UpdateChecker.CurrentVersion + " (manual update)";
                req.Accept = "application/octet-stream";
                long total = -1;
                long received = 0;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    total = resp.ContentLength;
                    lock (_sync) { _total = total; _received = 0; }
                    using (Stream input = resp.GetResponseStream())
                    using (FileStream output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (input == null) throw new IOException("下载连接未返回内容");
                        byte[] buffer = new byte[65536];
                        long lastPost = 0;
                        while (true)
                        {
                            if (_cancel) throw new OperationCanceledException();
                            int n = input.Read(buffer, 0, buffer.Length);
                            if (n <= 0) break;
                            if (_cancel) throw new OperationCanceledException();
                            output.Write(buffer, 0, n);
                            received += n;
                            lock (_sync) { _received = received; }
                            long now = Environment.TickCount;
                            if (now - lastPost >= 120 || now < lastPost)
                            {
                                lastPost = now;
                                PostUi(delegate()
                                {
                                    if (!IsDisposed) { UpdateActionButton(); Invalidate(); }
                                });
                            }
                        }
                    }
                    if (_cancel) throw new OperationCanceledException();
                    if (received <= 0) throw new IOException("下载内容为空");
                    if (total > 0 && received != total) throw new IOException("下载未完成，请重试");
                }
                if (_cancel) throw new OperationCanceledException();

                string sha = (_result.DownloadSha256 ?? "").Trim().ToLowerInvariant();
                if (sha.Length > 0)
                {
                    string actual;
                    using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (SHA256 hasher = SHA256.Create())
                    {
                        byte[] hash = hasher.ComputeHash(fs);
                        StringBuilder sb = new StringBuilder(hash.Length * 2);
                        for (int i = 0; i < hash.Length; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
                        actual = sb.ToString();
                    }
                    if (!string.Equals(actual, sha, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("安装包 SHA-256 校验失败");
                }
                ok = true;
            }
            catch (OperationCanceledException) { error = ""; }
            catch (Exception ex)
            {
                if (!_cancel) error = DescribeError(ex);
            }
            finally
            {
                _request = null;
                bool cancelled = _cancel;
                if (ok && !cancelled)
                {
                    lock (_sync)
                    {
                        _downloading = false;
                        _downloadDone = true;
                        _downloadedPath = path;
                        _received = Math.Max(_received, 0);
                    }
                }
                else
                {
                    DeleteQuiet(path);
                    CleanupEmptyUpdateDir(path);
                    lock (_sync)
                    {
                        _downloading = false;
                        if (!cancelled)
                        {
                            _downloadFailed = true;
                            _downloadError = string.IsNullOrEmpty(error) ? "下载安装包失败" : error;
                            _downloadedPath = "";
                        }
                    }
                }
                PostUi(delegate()
                {
                    if (!IsDisposed) { UpdateActionButton(); Invalidate(); }
                });
            }
        }

        private static string DescribeError(Exception ex)
        {
            if (ex is WebException)
            {
                WebException we = (WebException)ex;
                if (we.Status == WebExceptionStatus.Timeout) return "连接超时";
                if (we.Status == WebExceptionStatus.NameResolutionFailure) return "无法解析下载地址";
                if (we.Status == WebExceptionStatus.ConnectFailure) return "无法连接下载服务器";
                HttpWebResponse r = we.Response as HttpWebResponse;
                if (r != null) return "下载服务器返回 HTTP " + (int)r.StatusCode;
            }
            string msg = (ex.Message ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
            if (msg.Length == 0) msg = "下载安装包失败";
            if (msg.Length > 80) msg = msg.Substring(0, 79) + "…";
            return msg;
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

                RectangleF notes = new RectangleF(34f, 124f, w - 68f, 174f);
                Theme.FillRound(g, notes, 12f, Theme.Input);
                Theme.StrokeRound(g, new RectangleF(notes.X + 0.5f, notes.Y + 0.5f, notes.Width - 1f, notes.Height - 1f), 12f, Theme.Border, 1f);

                string summary = _result.ReleaseSummary ?? "";
                if (summary.Length == 0) summary = "未能从 GitHub 读取简洁更新日志。";
                if (_installerMode) summary += "\n检测到新版本后会自动下载安装包；点击「立即安装」将退出当前程序并升级。";
                else summary += "\n点「立即更新」将在浏览器打开下载页；解压覆盖程序即可（data 目录可保留）。";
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

                bool downloading, done, failed;
                string err;
                long received, totalBytes;
                string donePath;
                lock (_sync)
                {
                    downloading = _downloading;
                    done = _downloadDone;
                    failed = _downloadFailed;
                    err = _downloadError;
                    received = _received;
                    totalBytes = _total;
                    donePath = _downloadedPath;
                }

                if (_installerMode)
                {
                    float progress = 0f;
                    if (totalBytes > 0) progress = Math.Max(0f, Math.Min(1f, (float)received / totalBytes));
                    if (done) progress = 1f;
                    RectangleF track = new RectangleF(34f, 306f, w - 68f, 8f);
                    Theme.FillRound(g, track, 4f, Theme.Mix(Theme.Input, Theme.Border, 0.55f));
                    if (progress > 0f)
                    {
                        float fw = Math.Max(8f, track.Width * progress);
                        if (fw > track.Width) fw = track.Width;
                        RectangleF fill = new RectangleF(track.X, track.Y, fw, track.Height);
                        if (failed && !done) Theme.FillRound(g, fill, 4f, Theme.Danger);
                        else if (fw >= track.Width - 0.5f) Theme.FillRoundGradient(g, fill, 4f, Theme.PrimaryFrom, Theme.PrimaryTo, 0f);
                        else Theme.FillRoundGradient(g, fill, 4f, Theme.PrimaryFrom, Theme.PrimaryTo, 0f);
                    }

                    if (downloading)
                    {
                        string pct = totalBytes > 0 ? ((int)Math.Min(100, received * 100 / totalBytes)).ToString(CultureInfo.InvariantCulture) + "%" : "";
                        string line1 = "正在自动下载安装包…" + (pct.Length > 0 ? "  " + pct : "");
                        string line2;
                        if (totalBytes > 0) line2 = FormatSize(received) + " / " + FormatSize(totalBytes) + " · 保存到临时目录";
                        else line2 = "已下载 " + FormatSize(received) + " · 保存到临时目录";
                        Theme.DrawEllipsis(g, line1, Theme.F(11.4f, FontStyle.Bold), Theme.AccentText, new RectangleF(34f, 322f, w - 68f, 20f), StringAlignment.Near);
                        Theme.DrawEllipsis(g, line2, Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 343f, w - 68f, 18f), StringAlignment.Near);
                    }
                    else if (done)
                    {
                        Theme.DrawEllipsis(g, "安装包下载完成，点击「立即安装」退出并升级。", Theme.F(11.4f, FontStyle.Bold), Theme.AccentText, new RectangleF(34f, 322f, w - 68f, 20f), StringAlignment.Near);
                        Theme.DrawEllipsis(g, "安装完成后，安装包会自动移入回收站。", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 343f, w - 68f, 18f), StringAlignment.Near);
                    }
                    else if (failed)
                    {
                        Theme.DrawEllipsis(g, "自动下载失败：" + (err ?? ""), Theme.F(11.2f, FontStyle.Bold), Theme.DangerText, new RectangleF(34f, 322f, w - 68f, 20f), StringAlignment.Near);
                        Theme.DrawEllipsis(g, "点击「浏览器下载」打开下载页手动下载安装包。", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 343f, w - 68f, 18f), StringAlignment.Near);
                    }
                    else
                    {
                        Theme.DrawEllipsis(g, "准备自动下载安装包…", Theme.F(11.4f, FontStyle.Bold), Theme.Muted, new RectangleF(34f, 322f, w - 68f, 20f), StringAlignment.Near);
                        Theme.DrawEllipsis(g, "下载完成后即可点击「立即安装」。", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 343f, w - 68f, 18f), StringAlignment.Near);
                    }

                    string fileName = string.IsNullOrEmpty(donePath) ? ResolveSetupName() : Path.GetFileName(donePath);
                    Theme.DrawEllipsis(g, "安装包：" + fileName + " · 来源：GitHub Releases", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 374f, w - 68f, 18f), StringAlignment.Near);
                    Theme.DrawEllipsis(g, "下载到临时目录 · 安装完成后自动移入回收站", Theme.F(9.8f, FontStyle.Regular), Theme.Dim, new RectangleF(34f, 449f, 214f, 18f), StringAlignment.Near);
                }
                else
                {
                    string fileName = string.IsNullOrEmpty(_result.DownloadName) ? "MemGuard 新版便携包" : _result.DownloadName;
                    Theme.DrawEllipsis(g, "此版本尚未提供安装包，点击「立即更新」将在浏览器打开下载页。", Theme.F(11.2f, FontStyle.Bold), Theme.Muted, new RectangleF(34f, 318f, w - 68f, 20f), StringAlignment.Near);
                    Theme.DrawEllipsis(g, "解压覆盖程序即可（data 目录可保留）。", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 342f, w - 68f, 18f), StringAlignment.Near);
                    Theme.DrawEllipsis(g, "下载文件：" + fileName + " · 浏览器打开", Theme.F(10.4f, FontStyle.Regular), Theme.Muted, new RectangleF(34f, 374f, w - 68f, 18f), StringAlignment.Near);
                    Theme.DrawEllipsis(g, "旧版发布暂无安装包 · 使用浏览器下载", Theme.F(9.8f, FontStyle.Regular), Theme.Dim, new RectangleF(34f, 449f, 214f, 18f), StringAlignment.Near);
                }
            }
            catch (Exception)
            {
                try { e.Graphics.Clear(Theme.Bg); } catch (Exception) { }
            }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 0) bytes = 0;
            if (bytes >= 1024L * 1024L) return (bytes / (1024.0 * 1024.0)).ToString("0.00", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024L) return (bytes / 1024.0).ToString("0", CultureInfo.InvariantCulture) + " KB";
            return bytes.ToString(CultureInfo.InvariantCulture) + " B";
        }

        private void OnAutoCheckChanged(object sender, EventArgs e)
        {
            if (_autoCheckChanged == null) return;
            try { _autoCheckChanged(_chkAutoCheck.Checked); } catch (Exception) { }
        }

        private void OnUpdateNow(object sender, EventArgs e)
        {
            if (_btnNow.Loading) return;
            if (_installerMode)
            {
                bool done, failed;
                lock (_sync) { done = _downloadDone; failed = _downloadFailed; }
                if (done) { InstallDownloaded(); return; }
                if (failed) { OpenBrowserFallback(); return; }
                return;
            }
            OpenBrowserFallback();
        }

        private void OpenBrowserFallback()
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

        private void InstallDownloaded()
        {
            string path;
            lock (_sync) { path = _downloadedPath; }
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                lock (_sync)
                {
                    _downloadDone = false;
                    _downloadedPath = "";
                    _downloadFailed = true;
                    _downloadError = "安装包文件不存在";
                    _downloading = false;
                }
                UpdateActionButton();
                Invalidate();
                return;
            }

            string exeDir = "";
            try
            {
                exeDir = Path.GetDirectoryName(Application.ExecutablePath);
                if (string.IsNullOrEmpty(exeDir) || !Directory.Exists(exeDir)) throw new IOException("找不到当前程序目录");
                // The installer must replace files in the current program folder. Check early so a read-only/unusual
                // location produces a clear message instead of a half-started silent installer.
                string probe = Path.Combine(exeDir, ".memguard-update-test-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream fs = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] b = new byte[] { 1 };
                    fs.Write(b, 0, 1);
                }
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    _downloadDone = false;
                    _downloadFailed = true;
                    _downloadError = "当前程序目录不可写";
                }
                UpdateActionButton();
                Invalidate();
                try
                {
                    MessageBox.Show(this, "当前程序目录不可写，无法自动升级。\r\n" + ex.Message + "\r\n\r\n已切换为「浏览器下载」：点击即可在浏览器打开安装包下载页。请选择当前用户有写权限的目录安装，或先退出程序后再手动升级。", "立即安装", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch (Exception) { }
                return;
            }

            try
            {
                string log = Path.Combine(Path.GetTempPath(), "MemGuardSetup.log");
                string args = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /DIR=\"" + exeDir.TrimEnd('\\') + "\" /LOG=\"" + log + "\"";
                ProcessStartInfo psi = new ProcessStartInfo(path, args);
                psi.UseShellExecute = true;
                psi.WorkingDirectory = exeDir;
                Process.Start(psi);
                _installerLaunched = true;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                lock (_sync)
                {
                    _downloadDone = false;
                    _downloadFailed = true;
                    _downloadError = "无法启动安装包";
                }
                UpdateActionButton();
                Invalidate();
                try
                {
                    MessageBox.Show(this, "无法启动安装包：" + ex.Message + "\r\n\r\n已切换为「浏览器下载」：请检查杀毒软件是否拦截，或点击该按钮在浏览器中手动下载。", "立即安装", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch (Exception) { }
            }
        }

        internal static void Show(Form owner, UpdateCheckResult result)
        {
            if (_showing) return;
            _showing = true;
            bool launchInstaller = false;
            try
            {
                MainForm main = owner as MainForm;
                bool autoCheckEnabled = main == null ? true : main.IsStartupUpdateCheckEnabled();
                Action<bool> autoCheckChanged = main == null ? null : new Action<bool>(main.SetStartupUpdateCheckEnabled);
                using (UpdateDialog dlg = new UpdateDialog(result, autoCheckEnabled, autoCheckChanged))
                {
                    dlg.ShowDialog(owner);
                    launchInstaller = dlg.InstallerLaunched;
                }
            }
            catch (Exception ex)
            {
                try { MessageBox.Show((IWin32Window)owner, "打开更新提示失败：" + ex.Message, "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception) { }
            }
            finally { _showing = false; }
            if (launchInstaller)
            {
                try
                {
                    MainForm main = owner as MainForm;
                    if (main != null && !main.IsDisposed) main.RequestExit();
                }
                catch (Exception) { }
            }
        }
    }
}
