using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace MemGuard.Core
{
    /// <summary>Result of a manual GitHub Releases update check. No user data is sent; only the public release feed is read.</summary>
    internal sealed class UpdateCheckResult
    {
        public bool Success;
        public bool HasUpdate;
        public string CurrentVersion = "";
        public string LatestVersion = "";
        public string LatestTag = "";
        public string ReleaseName = "";
        public string ReleaseUrl = "";
        public string ReleaseSummary = "";
        public string DownloadUrl = "";
        public string DownloadName = "";
        /// <summary>True when the download target is the installer (auto-download + upgrade); false for legacy portable ZIP releases.</summary>
        public bool IsInstaller;
        /// <summary>Optional SHA-256 digest of the installer, supplied by the GitHub release asset digest.</summary>
        public string DownloadSha256 = "";
        public string Error = "";
    }

    /// <summary>
    /// Manual update check against the public GitHub Releases API. It runs only when the user clicks “检测更新” or runs
    /// MemGuardCli --check-update; it never runs automatically. Only the latest release metadata is requested.
    /// </summary>
    internal static class UpdateChecker
    {
        public const string CurrentVersion = "1.5.1";
        public const string ProjectUrl = "https://github.com/Leroes39/MemGuard";
        public const string ReleasesUrl = ProjectUrl + "/releases";
        public const string LatestReleaseApi = "https://api.github.com/repos/Leroes39/MemGuard/releases/latest";
        private const int TimeoutMs = 10000;

        public static int[] ParseVersion(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string s = text.Trim();
            if (s.Length > 0 && (s[0] == 'v' || s[0] == 'V')) s = s.Substring(1);
            int cut = s.IndexOfAny(new char[] { '-', '+', ' ', '\t' });
            if (cut >= 0) s = s.Substring(0, cut);
            if (s.Length == 0) return null;
            string[] parts = s.Split('.');
            if (parts.Length < 1 || parts.Length > 4) return null;
            int[] nums = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                string p = parts[i];
                if (p.Length == 0) return null;
                int value;
                if (!int.TryParse(p, NumberStyles.None, CultureInfo.InvariantCulture, out value)) return null;
                nums[i] = value;
            }
            return nums;
        }

        public static string NormalizeVersion(string text)
        {
            int[] p = ParseVersion(text);
            if (p == null) return "";
            return p[0].ToString(CultureInfo.InvariantCulture) + "." + p[1].ToString(CultureInfo.InvariantCulture) + "." + p[2].ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>Numeric version comparison; returns 0 when either side is not a valid version.</summary>
        public static int CompareVersions(string a, string b)
        {
            int[] pa = ParseVersion(a);
            int[] pb = ParseVersion(b);
            if (pa == null || pb == null) return 0;
            for (int i = 0; i < 4; i++)
            {
                if (pa[i] < pb[i]) return -1;
                if (pa[i] > pb[i]) return 1;
            }
            return 0;
        }

        public static bool IsNewerVersion(string latest, string current)
        {
            int[] pa = ParseVersion(latest);
            int[] pb = ParseVersion(current);
            if (pa == null || pb == null) return false;
            return CompareVersions(latest, current) > 0;
        }

        public static string FormatStatus(UpdateCheckResult r)
        {
            if (r == null) return "检测更新失败：未知错误。请稍后再试，或点击「项目地址」手动查看。";
            if (!r.Success)
            {
                string err = string.IsNullOrEmpty(r.Error) ? "未知错误" : r.Error;
                return "检测更新失败：" + err + "。请稍后再试，或点击「项目地址」手动查看。";
            }
            if (r.HasUpdate)
            {
                string hint = r.IsInstaller ? "检测到更新后会自动下载安装包；下载页：" : "此版本暂未提供安装包；下载页：";
                return "发现新版本 v" + r.LatestVersion + "（当前 v" + r.CurrentVersion + "）。" + hint + (string.IsNullOrEmpty(r.ReleaseUrl) ? ReleasesUrl : r.ReleaseUrl);
            }
            return "已是最新版本（v" + r.CurrentVersion + "）。";
        }

        /// <summary>Constructs the conventional direct release-asset URL (used as a fallback when the API cannot be read).</summary>
        public static string BuildDirectDownloadUrl(string tag)
        {
            if (string.IsNullOrEmpty(tag)) return ReleasesUrl;
            string t = tag.Trim();
            if (t.Length == 0 || t.Length > 64) return ReleasesUrl;
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (!(char.IsLetterOrDigit(c) || c == '.' || c == '-' || c == '_')) return ReleasesUrl;
            }
            return ProjectUrl + "/releases/download/" + Uri.EscapeDataString(t) + "/MemGuard_" + Uri.EscapeDataString(t) + "_Setup.exe";
        }

        /// <summary>Parses a GitHub release JSON payload into a check result. Pure function; covered by self-tests.</summary>
        public static UpdateCheckResult ParseReleaseJson(string json, string currentVersion)
        {
            UpdateCheckResult result = new UpdateCheckResult();
            result.CurrentVersion = NormalizeVersion(currentVersion);
            if (result.CurrentVersion.Length == 0) result.CurrentVersion = currentVersion ?? "";
            result.Error = "GitHub 返回的数据无法解析";
            if (string.IsNullOrEmpty(json)) return result;
            Dictionary<string, object> data = null;
            try
            {
                JavaScriptSerializer js = new JavaScriptSerializer();
                data = js.DeserializeObject(json) as Dictionary<string, object>;
            }
            catch (Exception) { data = null; }
            if (data == null) return result;
            string tag = GetString(data, "tag_name");
            if (string.IsNullOrEmpty(tag))
            {
                result.Error = "GitHub 返回的数据缺少版本标签";
                return result;
            }
            string latest = NormalizeVersion(tag);
            if (latest.Length == 0)
            {
                result.Error = "无法识别最新版本号（" + Shorten(tag, 30) + "）";
                return result;
            }
            result.LatestTag = tag;
            result.LatestVersion = latest;
            result.ReleaseName = GetString(data, "name");
            result.ReleaseSummary = BuildReleaseSummary(GetString(data, "body"));
            string url = GetString(data, "html_url");
            if (!string.IsNullOrEmpty(url) && url.StartsWith(ProjectUrl + "/releases/", StringComparison.OrdinalIgnoreCase)) result.ReleaseUrl = url;
            else result.ReleaseUrl = ReleasesUrl;
            result.DownloadUrl = "";
            result.DownloadName = "";
            result.IsInstaller = false;
            result.DownloadSha256 = "";
            string installerUrl = "";
            string installerName = "";
            string installerSha = "";
            string legacyZipUrl = "";
            string legacyZipName = "";
            object assetsObj;
            if (data.TryGetValue("assets", out assetsObj) && assetsObj is object[])
            {
                object[] assets = (object[])assetsObj;
                for (int i = 0; i < assets.Length; i++)
                {
                    Dictionary<string, object> ad = assets[i] as Dictionary<string, object>;
                    if (ad == null) continue;
                    string nm = GetString(ad, "name");
                    string du = GetString(ad, "browser_download_url");
                    if (string.IsNullOrEmpty(nm) || string.IsNullOrEmpty(du)) continue;
                    if (!du.StartsWith(ProjectUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase)) continue;
                    bool isSetup = nm.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                        && (nm.IndexOf("setup", StringComparison.OrdinalIgnoreCase) >= 0 || nm.IndexOf("installer", StringComparison.OrdinalIgnoreCase) >= 0);
                    bool isPortableZip = nm.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                        && nm.IndexOf("portable", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (isSetup && (installerUrl.Length == 0 || nm.IndexOf("MemGuard", StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        installerUrl = du;
                        installerName = nm;
                        installerSha = ParseSha256Digest(GetString(ad, "digest"));
                    }
                    else if (isPortableZip && legacyZipUrl.Length == 0)
                    {
                        legacyZipUrl = du;
                        legacyZipName = nm;
                    }
                }
            }
            if (installerUrl.Length > 0)
            {
                // v1.5.0+: prefer the installer so the app can auto-download and launch the upgrade.
                result.DownloadUrl = installerUrl;
                result.DownloadName = installerName;
                result.IsInstaller = true;
                result.DownloadSha256 = installerSha;
            }
            else if (legacyZipUrl.Length > 0)
            {
                // Older releases only shipped a portable ZIP; keep the legacy browser-download path working.
                result.DownloadUrl = legacyZipUrl;
                result.DownloadName = legacyZipName;
                result.IsInstaller = false;
            }
            else
            {
                string dl = BuildDirectDownloadUrl(tag);
                result.DownloadUrl = dl;
                if (dl.StartsWith(ProjectUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                {
                    result.DownloadName = "MemGuard_" + tag + "_Setup.exe";
                    result.IsInstaller = true;
                }
                else
                    result.DownloadName = "";
            }
            result.Success = true;
            result.HasUpdate = IsNewerVersion(latest, currentVersion);
            result.Error = "";
            return result;
        }

        /// <summary>
        /// Extracts a concise plain-text changelog from a release body (prefers a heading containing 更新内容/更新日志,
        /// otherwise falls back to the first readable bullet/paragraph lines). Pure; returns lines prefixed with "• ".
        /// </summary>
        public static string BuildReleaseSummary(string body, int maxLines = 5, int maxChars = 460)
        {
            if (string.IsNullOrEmpty(body) || maxLines <= 0 || maxChars <= 0) return "";
            string norm = body.Replace("\r\n", "\n").Replace("\r", "\n");
            string[] lines = norm.Split('\n');
            List<string> chosen = new List<string>();
            bool foundSection = false;
            bool inSection = false;
            for (int i = 0; i < lines.Length; i++)
            {
                string t = lines[i].Trim();
                if (t.StartsWith("```")) continue;
                bool heading = t.StartsWith("#");
                if (!foundSection)
                {
                    string low = t.ToLowerInvariant();
                    if (heading && (t.IndexOf("更新内容", StringComparison.Ordinal) >= 0 || t.IndexOf("更新日志", StringComparison.Ordinal) >= 0 || low.IndexOf("what's changed", StringComparison.Ordinal) >= 0 || low.IndexOf("changelog", StringComparison.Ordinal) >= 0))
                    {
                        foundSection = true;
                        inSection = true;
                    }
                    continue;
                }
                if (heading)
                {
                    break;
                }
                if (!inSection) continue;
                if (!IsSummaryBullet(t)) continue;
                string clean = CleanSummaryLine(t);
                if (clean.Length == 0 || IsSummaryNoise(clean)) continue;
                chosen.Add(clean);
                if (chosen.Count >= maxLines) break;
            }
            if (chosen.Count == 0)
            {
                for (int i = 0; i < lines.Length; i++)
                {
                    string t = lines[i].Trim();
                    if (t.Length == 0 || t.StartsWith("#") || t.StartsWith("```") || t.StartsWith("|") || t.StartsWith("---") || t.StartsWith("===")) continue;
                    if (t.StartsWith(">")) continue;
                    if (t.StartsWith("![") || t.IndexOf("shields.io", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string clean = CleanSummaryLine(t);
                    if (clean.Length == 0 || IsSummaryNoise(clean)) continue;
                    chosen.Add(clean);
                    if (chosen.Count >= maxLines) break;
                }
            }
            if (chosen.Count == 0) return "";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < chosen.Count; i++)
            {
                string line = "• " + chosen[i];
                if (sb.Length > 0 && sb.Length + 1 + line.Length > maxChars)
                {
                    if (sb.Length + 2 <= maxChars && i > 0) sb.Append("\n…");
                    break;
                }
                if (sb.Length > 0) sb.Append('\n');
                if (line.Length > maxChars) line = line.Substring(0, Math.Max(1, maxChars - 1)) + "…";
                sb.Append(line);
            }
            return sb.ToString();
        }

        private static bool IsSummaryBullet(string t)
        {
            if (t.Length == 0) return false;
            if (t.StartsWith("- ") || t.StartsWith("* ") || t.StartsWith("+ ") || t.StartsWith("• ")) return true;
            int i = 0;
            while (i < t.Length && char.IsDigit(t[i])) i++;
            return i > 0 && i + 1 < t.Length && (t[i] == '.' || t[i] == ')') && t[i + 1] == ' ';
        }

        private static bool IsSummaryNoise(string clean)
        {
            if (clean.Length == 0) return true;
            if (clean.StartsWith("MemGuard_v", StringComparison.OrdinalIgnoreCase)) return true;
            if (clean.StartsWith("MemGuard-", StringComparison.OrdinalIgnoreCase)) return true;
            if (clean.StartsWith("SHA256", StringComparison.OrdinalIgnoreCase)) return true;
            if (clean.StartsWith("下载", StringComparison.Ordinal)) return true;
            if (clean.StartsWith("包内 ", StringComparison.Ordinal)) return true;
            if (clean.IndexOf("releases/download", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        private static string CleanSummaryLine(string t)
        {
            string s = (t ?? "").Trim();
            if (s.StartsWith("- ") || s.StartsWith("* ") || s.StartsWith("+ ") || s.StartsWith("• ")) s = s.Substring(2);
            else
            {
                int i = 0;
                while (i < s.Length && char.IsDigit(s[i])) i++;
                if (i > 0 && i + 1 < s.Length && (s[i] == '.' || s[i] == ')') && s[i + 1] == ' ') s = s.Substring(i + 2);
            }
            while (s.StartsWith("#") || s.StartsWith(">")) s = s.Substring(1).Trim();
            s = Regex.Replace(s, @"!\[[^\]]*\]\([^)]*\)", "");
            s = Regex.Replace(s, @"\[([^\]]+)\]\([^)]*\)", "$1");
            s = s.Replace("**", "").Replace("__", "").Replace("`", "");
            s = Regex.Replace(s, @"<[^>]+>", "");
            s = s.Replace("|", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        /// <summary>Performs a synchronous manual check (call from a background thread in the UI). Never throws for network errors.</summary>
        public static UpdateCheckResult Check(string currentVersion)
        {
            if (string.IsNullOrEmpty(currentVersion)) currentVersion = CurrentVersion;
            UpdateCheckResult result = new UpdateCheckResult();
            result.CurrentVersion = NormalizeVersion(currentVersion);
            if (result.CurrentVersion.Length == 0) result.CurrentVersion = currentVersion;
            if (ParseVersion(currentVersion) == null)
            {
                result.Error = "当前版本号格式无效";
                return result;
            }
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception) { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(LatestReleaseApi);
                req.Method = "GET";
                req.UserAgent = "MemGuard/" + currentVersion + " (manual update check)";
                req.Accept = "application/vnd.github+json";
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                req.AllowAutoRedirect = true;
                try { req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate; } catch (Exception) { }
                string json;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream stream = resp.GetResponseStream())
                using (StreamReader reader = new StreamReader(stream, Encoding.UTF8))
                {
                    json = reader.ReadToEnd();
                }
                UpdateCheckResult parsed = ParseReleaseJson(json, currentVersion);
                if (parsed.Success) return parsed;
                result.Error = parsed.Error;
            }
            catch (WebException ex)
            {
                result.Error = DescribeWebError(ex);
            }
            catch (Exception ex)
            {
                result.Error = string.IsNullOrEmpty(ex.Message) ? ex.GetType().Name : ex.Message;
            }
            UpdateCheckResult fallback = TryLatestRedirect(currentVersion);
            if (fallback.Success) return fallback;
            return result;
        }

        /// <summary>Fallback when the GitHub API is rate-limited/blocked: follow /releases/latest and read the tag from the final URL.</summary>
        private static UpdateCheckResult TryLatestRedirect(string currentVersion)
        {
            UpdateCheckResult r = new UpdateCheckResult();
            r.CurrentVersion = NormalizeVersion(currentVersion);
            if (r.CurrentVersion.Length == 0) r.CurrentVersion = currentVersion;
            try
            {
                try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch (Exception) { }
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(ProjectUrl + "/releases/latest");
                req.Method = "GET";
                req.UserAgent = "MemGuard/" + currentVersion + " (manual update check)";
                req.Accept = "text/html";
                req.Timeout = TimeoutMs;
                req.ReadWriteTimeout = TimeoutMs;
                req.AllowAutoRedirect = true;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    string finalUrl = resp.ResponseUri == null ? "" : resp.ResponseUri.AbsoluteUri;
                    const string marker = "/releases/tag/";
                    int i = finalUrl.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                    if (i < 0)
                    {
                        r.Error = "未能从 GitHub Releases 页面识别版本";
                        return r;
                    }
                    string rawTag = finalUrl.Substring(i + marker.Length);
                    int cut = rawTag.IndexOfAny(new char[] { '?', '#' });
                    if (cut >= 0) rawTag = rawTag.Substring(0, cut);
                    string tag = Uri.UnescapeDataString(rawTag);
                    string latest = NormalizeVersion(tag);
                    if (latest.Length == 0)
                    {
                        r.Error = "无法识别最新版本号（" + Shorten(tag, 30) + "）";
                        return r;
                    }
                    r.LatestTag = tag;
                    r.LatestVersion = latest;
                    r.ReleaseUrl = ProjectUrl + "/releases/tag/" + rawTag;
                    r.ReleaseSummary = "";
                    r.DownloadUrl = BuildDirectDownloadUrl(tag);
                    if (r.DownloadUrl.StartsWith(ProjectUrl + "/releases/download/", StringComparison.OrdinalIgnoreCase))
                    {
                        r.DownloadName = "MemGuard_" + tag + "_Setup.exe";
                        r.IsInstaller = true;
                    }
                    r.Success = true;
                    r.HasUpdate = IsNewerVersion(latest, currentVersion);
                    if (r.HasUpdate && (string.IsNullOrEmpty(r.DownloadUrl) || r.DownloadUrl == ReleasesUrl)) r.DownloadUrl = r.ReleaseUrl;
                    return r;
                }
            }
            catch (Exception ex)
            {
                r.Error = string.IsNullOrEmpty(ex.Message) ? ex.GetType().Name : ex.Message;
                return r;
            }
        }

        public static bool TryOpenUrl(string url, out string error)
        {
            error = "";
            try
            {
                if (string.IsNullOrEmpty(url) || !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                {
                    error = "只允许打开 https 链接";
                    return false;
                }
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                return true;
            }
            catch (Exception ex)
            {
                error = string.IsNullOrEmpty(ex.Message) ? ex.GetType().Name : ex.Message;
                return false;
            }
        }

        private static string ParseSha256Digest(string digest)
        {
            if (string.IsNullOrEmpty(digest)) return "";
            string s = digest.Trim();
            if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) s = s.Substring(7);
            if (s.Length != 64) return "";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return "";
            }
            return s.ToLowerInvariant();
        }

        private static string GetString(Dictionary<string, object> data, string key)
        {
            object value;
            if (!data.TryGetValue(key, out value) || value == null) return "";
            return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        }

        private static string Shorten(string text, int max)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Length <= max ? text : text.Substring(0, max) + "…";
        }

        private static string DescribeWebError(WebException ex)
        {
            HttpWebResponse resp = ex.Response as HttpWebResponse;
            if (resp != null)
            {
                int code = (int)resp.StatusCode;
                if (code == 403 || code == 429) return "GitHub 接口暂时限流（HTTP " + code.ToString(CultureInfo.InvariantCulture) + "），请稍后再试";
                if (code == 404) return "暂时没有找到公开的 Release（HTTP 404）";
                return "GitHub 返回 HTTP " + code.ToString(CultureInfo.InvariantCulture);
            }
            switch (ex.Status)
            {
                case WebExceptionStatus.Timeout: return "连接 GitHub 超时（" + (TimeoutMs / 1000).ToString(CultureInfo.InvariantCulture) + " 秒），请检查网络或稍后再试";
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure:
                    return "无法解析 GitHub 域名，请检查网络/代理";
                case WebExceptionStatus.ConnectFailure: return "无法连接 GitHub，请检查网络/代理";
                case WebExceptionStatus.SecureChannelFailure: return "与 GitHub 建立安全连接失败（TLS），请检查系统时间/代理";
                case WebExceptionStatus.TrustFailure: return "GitHub 证书校验失败，请检查系统时间/代理";
                case WebExceptionStatus.RequestCanceled: return "请求超时或被取消，请稍后再试";
                default: return string.IsNullOrEmpty(ex.Message) ? "网络错误" : ex.Message;
            }
        }
    }
}
