using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace MemGuard.Core
{
    /// <summary>JVM heap/GC/thread facts read from the optional MemGuard agent stats file or jcmd GC.heap_info.</summary>
    internal sealed class JvmAgentStats
    {
        public long UpdatedMs;
        public long UptimeMs;
        public long HeapUsedMB;
        public long HeapCommittedMB;
        public long HeapMaxMB;
        public long GcCount;
        public long GcTimeMs;
        public int ThreadCount;
        public int PeakThreadCount;
        public int DaemonThreadCount;
        public long GcRequests;
        public int AutoGc;
        public long AutoGcRuns;
        public long LastGcAtMs;
        public long LastAutoGcAtMs;
    }

    internal sealed class JvmProcessInfo
    {
        public int Pid;
        public string Name;
        public string CommandLine;
        public string ExecutablePath;
        public int XmxMB;
        public int XmsMB;
        public string GcName = "";
        public bool IsMinecraft;
        public bool HasMemGuardAgent;
        public string JcmdPath;
        public bool HasStats;
        public string StatsSource = "";
        public long HeapUsedMB;
        public long HeapCommittedMB;
        public long HeapMaxMB;
        public long GcCount;
        public long GcTimeMs;
        public int ThreadCount;
        public int PeakThreadCount;
        public long GcRequests;
        public int AutoGc;
        public DateTime StatsUpdatedUtc;
        public List<string> Notes = new List<string>();
    }

    internal sealed class JvmScanResult
    {
        public List<JvmProcessInfo> Processes = new List<JvmProcessInfo>();
    }

    internal sealed class JvmGcResult
    {
        public bool Success;
        public string Message = "";
        public string Channel = "";
    }

    internal static class JvmInspector
    {
        private sealed class RawJava
        {
            public int Pid;
            public string Name;
            public string CommandLine;
            public string ExecutablePath;
        }

        private static readonly object CacheLock = new object();
        private static List<RawJava> _rawCache = new List<RawJava>();
        private static DateTime _rawCacheAtUtc = DateTime.MinValue;

        private static List<RawJava> GetRawJava()
        {
            lock (CacheLock)
            {
                if ((DateTime.UtcNow - _rawCacheAtUtc).TotalSeconds < 8.0) return _rawCache;
            }
            List<RawJava> list = new List<RawJava>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ProcessId, Name, CommandLine, ExecutablePath FROM Win32_Process WHERE Name='java.exe' OR Name='javaw.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        using (o)
                        {
                            RawJava r = new RawJava();
                            try { r.Pid = Convert.ToInt32(o["ProcessId"], CultureInfo.InvariantCulture); } catch { r.Pid = 0; }
                            r.Name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? "java";
                            r.CommandLine = Convert.ToString(o["CommandLine"], CultureInfo.InvariantCulture) ?? "";
                            r.ExecutablePath = Convert.ToString(o["ExecutablePath"], CultureInfo.InvariantCulture) ?? "";
                            if (r.Pid > 0) list.Add(r);
                        }
                    }
                }
            }
            catch { }
            lock (CacheLock) { _rawCache = list; _rawCacheAtUtc = DateTime.UtcNow; }
            return list;
        }

        public static string AgentStatsPath(int pid)
        {
            return Path.Combine(Path.GetTempPath(), "MemGuardJvmAgent-" + pid.ToString(CultureInfo.InvariantCulture) + ".stats");
        }

        private static string AgentGcRequestPath(int pid)
        {
            return Path.Combine(Path.GetTempPath(), "MemGuardJvmAgent-" + pid.ToString(CultureInfo.InvariantCulture) + ".gc");
        }

        internal static int ParseSizeMB(string text)
        {
            if (string.IsNullOrEmpty(text)) return 0;
            string s = text.Trim();
            if (s.Length == 0) return 0;
            char last = char.ToLowerInvariant(s[s.Length - 1]);
            long mult = 1;
            if (last == 'k') mult = 1024L;
            else if (last == 'm') mult = 1024L * 1024L;
            else if (last == 'g') mult = 1024L * 1024L * 1024L;
            else if (last == 't') mult = 1024L * 1024L * 1024L * 1024L;
            string num = (mult == 1 || last == 'b') ? s : s.Substring(0, s.Length - 1);
            if (num.EndsWith("b", StringComparison.OrdinalIgnoreCase)) num = num.Substring(0, num.Length - 1);
            long v;
            if (!long.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out v) || v <= 0) return 0;
            long bytes = v * mult;
            long mb = bytes / (1024L * 1024L);
            if (mb < 0) return 0;
            if (mb > int.MaxValue) mb = int.MaxValue;
            return (int)mb;
        }

        private static string[] Tokenize(string cmdLine)
        {
            List<string> tokens = new List<string>();
            if (string.IsNullOrEmpty(cmdLine)) return tokens.ToArray();
            StringBuilder cur = new StringBuilder();
            bool inQuote = false;
            for (int i = 0; i < cmdLine.Length; i++)
            {
                char c = cmdLine[i];
                if (c == '"') { inQuote = !inQuote; continue; }
                if (!inQuote && char.IsWhiteSpace(c))
                {
                    if (cur.Length > 0) { tokens.Add(cur.ToString()); cur.Length = 0; }
                    continue;
                }
                cur.Append(c);
            }
            if (cur.Length > 0) tokens.Add(cur.ToString());
            return tokens.ToArray();
        }

        /// <summary>Pure parser for the JVM launch arguments (used by the audit and self-tests).</summary>
        internal static void ParseJvmArgs(string cmdLine, out int xmxMB, out int xmsMB, out string gcName, out bool hasMemGuardAgent, out bool isMinecraft)
        {
            xmxMB = 0; xmsMB = 0; gcName = ""; hasMemGuardAgent = false;
            string lower = (cmdLine ?? "").ToLowerInvariant();
            isMinecraft = lower.Contains("minecraft") || lower.Contains("net.fabricmc") || lower.Contains("fabricmc")
                || lower.Contains("minecraftforge") || lower.Contains("neoforge") || lower.Contains("quiltmc") || lower.Contains("mojang") || lower.Contains("fml");
            string[] tokens = Tokenize(cmdLine ?? "");
            for (int i = 0; i < tokens.Length; i++)
            {
                string t = tokens[i];
                if (t.StartsWith("-Xmx", StringComparison.OrdinalIgnoreCase)) { int mb = ParseSizeMB(t.Substring(4)); if (mb > 0) xmxMB = mb; }
                else if (t.StartsWith("-Xms", StringComparison.OrdinalIgnoreCase)) { int mb = ParseSizeMB(t.Substring(4)); if (mb > 0) xmsMB = mb; }
                else if (t.Equals("-XX:+UseZGC", StringComparison.OrdinalIgnoreCase) || t.StartsWith("-XX:+UseZGC", StringComparison.OrdinalIgnoreCase)) gcName = "ZGC";
                else if (t.Equals("-XX:+UseG1GC", StringComparison.OrdinalIgnoreCase)) gcName = "G1GC";
                else if (t.Equals("-XX:+UseShenandoahGC", StringComparison.OrdinalIgnoreCase)) gcName = "Shenandoah";
                else if (t.Equals("-XX:+UseParallelGC", StringComparison.OrdinalIgnoreCase)) gcName = "Parallel";
                else if (t.Equals("-XX:+UseSerialGC", StringComparison.OrdinalIgnoreCase)) gcName = "Serial";
                else if (t.StartsWith("-javaagent:", StringComparison.OrdinalIgnoreCase) && t.IndexOf("MemGuardJvmAgent", StringComparison.OrdinalIgnoreCase) >= 0) hasMemGuardAgent = true;
            }
        }

        private static string FindJcmd(string exePath)
        {
            try
            {
                if (!string.IsNullOrEmpty(exePath))
                {
                    string dir = Path.GetDirectoryName(exePath);
                    if (!string.IsNullOrEmpty(dir))
                    {
                        string same = Path.Combine(dir, "jcmd.exe");
                        if (File.Exists(same)) return same;
                    }
                }
            }
            catch { }
            try
            {
                string jh = Environment.GetEnvironmentVariable("JAVA_HOME");
                if (!string.IsNullOrEmpty(jh))
                {
                    string p = Path.Combine(jh, "bin", "jcmd.exe");
                    if (File.Exists(p)) return p;
                }
                string path = Environment.GetEnvironmentVariable("PATH") ?? "";
                string[] parts = path.Split(Path.PathSeparator);
                for (int i = 0; i < parts.Length; i++)
                {
                    if (string.IsNullOrEmpty(parts[i])) continue;
                    string p = Path.Combine(parts[i].Trim(), "jcmd.exe");
                    if (File.Exists(p)) return p;
                }
            }
            catch { }
            return null;
        }

        internal static JvmAgentStats ReadAgentStats(int pid)
        {
            try
            {
                string p = AgentStatsPath(pid);
                if (!File.Exists(p)) return null;
                DateTime wt = File.GetLastWriteTimeUtc(p);
                if ((DateTime.UtcNow - wt).TotalSeconds > 20.0) return null;
                string[] lines = File.ReadAllLines(p, Encoding.UTF8);
                Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < lines.Length; i++)
                {
                    int eq = lines[i].IndexOf('=');
                    if (eq > 0) d[lines[i].Substring(0, eq).Trim()] = lines[i].Substring(eq + 1).Trim();
                }
                JvmAgentStats a = new JvmAgentStats();
                a.UpdatedMs = ParseLong(d, "updatedMs", 0);
                a.UptimeMs = ParseLong(d, "uptimeMs", 0);
                if (a.UpdatedMs <= 0) return null;
                if (Math.Abs(UnixMsNow() - a.UpdatedMs) > 20000) return null;
                a.HeapUsedMB = ParseLong(d, "heapUsed", 0) / 1048576L;
                a.HeapCommittedMB = ParseLong(d, "heapCommitted", 0) / 1048576L;
                a.HeapMaxMB = ParseLong(d, "heapMax", 0) / 1048576L;
                a.GcCount = ParseLong(d, "gcCount", 0);
                a.GcTimeMs = ParseLong(d, "gcTimeMs", 0);
                a.ThreadCount = (int)ParseLong(d, "threadCount", 0);
                a.PeakThreadCount = (int)ParseLong(d, "peakThreadCount", 0);
                a.DaemonThreadCount = (int)ParseLong(d, "daemonThreadCount", 0);
                a.GcRequests = ParseLong(d, "gcRequests", 0);
                a.AutoGc = (int)ParseLong(d, "autoGc", 0);
                a.AutoGcRuns = ParseLong(d, "autoGcRuns", 0);
                a.LastGcAtMs = ParseLong(d, "lastGcAt", 0);
                a.LastAutoGcAtMs = ParseLong(d, "lastAutoGcAt", 0);
                return a;
            }
            catch { return null; }
        }

        private static long ParseLong(Dictionary<string, string> d, string key, long fallback)
        {
            string v;
            long n;
            if (d.TryGetValue(key, out v) && long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return fallback;
        }

        private static long UnixMsNow()
        {
            return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalMilliseconds;
        }

        internal static JvmScanResult Scan(IList<ProcessEntry> procs, long totalPhysicalBytes)
        {
            JvmScanResult result = new JvmScanResult();
            if (procs == null || procs.Count == 0) return result;
            bool hasJava = false;
            for (int i = 0; i < procs.Count; i++)
            {
                ProcessEntry p = procs[i];
                if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                string n = NightreignProfile.Normalize(p.Name);
                if (n == "java" || n == "javaw") { hasJava = true; break; }
            }
            if (!hasJava) return result;
            List<RawJava> raw = GetRawJava();
            for (int i = 0; i < raw.Count; i++)
            {
                RawJava r = raw[i];
                if (r == null || r.Pid <= 0) continue;
                JvmProcessInfo j = new JvmProcessInfo();
                j.Pid = r.Pid; j.Name = r.Name; j.CommandLine = r.CommandLine; j.ExecutablePath = r.ExecutablePath;
                string gc; bool agent; bool mc;
                int xmx, xms;
                ParseJvmArgs(j.CommandLine, out xmx, out xms, out gc, out agent, out mc);
                j.XmxMB = xmx; j.XmsMB = xms; j.GcName = gc; j.HasMemGuardAgent = agent; j.IsMinecraft = mc;
                j.JcmdPath = FindJcmd(j.ExecutablePath);
                JvmAgentStats a = ReadAgentStats(j.Pid);
                if (a != null)
                {
                    j.HasStats = true;
                    j.StatsSource = "agent";
                    j.HeapUsedMB = a.HeapUsedMB;
                    j.HeapCommittedMB = a.HeapCommittedMB;
                    j.HeapMaxMB = a.HeapMaxMB > 0 ? a.HeapMaxMB : (long)j.XmxMB;
                    j.GcCount = a.GcCount; j.GcTimeMs = a.GcTimeMs;
                    j.ThreadCount = a.ThreadCount; j.PeakThreadCount = a.PeakThreadCount;
                    j.GcRequests = a.GcRequests; j.AutoGc = a.AutoGc;
                    j.StatsUpdatedUtc = DateTime.UtcNow;
                }
                Audit(j, totalPhysicalBytes);
                result.Processes.Add(j);
            }
            return result;
        }

        internal static void Audit(JvmProcessInfo j, long totalPhysicalBytes)
        {
            if (j == null) return;
            j.Notes.Clear();
            double totalMB = totalPhysicalBytes > 0 ? totalPhysicalBytes / 1048576.0 : 0;
            double totalGB = totalMB / 1024.0;
            double xmxGB = j.XmxMB / 1024.0;
            if (j.XmxMB > 0 && totalMB > 0)
            {
                double pct = j.XmxMB * 100.0 / totalMB;
                if (pct >= 62.0)
                {
                    double recGB = Math.Round(totalGB * 0.60 * 2.0) / 2.0;
                    if (recGB < 1.0) recGB = 1.0;
                    j.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                        "JVM 最大堆 {0:0.##} GB 约占物理内存 {1:0}%（本机 {2:0.#} GB，建议不超过约 {3:0.#} GB / 16GB 机器优先 8–10GB）。过大的堆会挤压系统、显存与其他程序；即使堆很大，真实泄漏/线程泄漏最终仍会 OOM，主要靠合理 -Xmx + 监测泄漏 + 及时重启。",
                        xmxGB, pct, totalGB, recGB));
                }
                if (j.XmsMB >= j.XmxMB && j.XmsMB >= 4096)
                {
                    j.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                        "JVM 初始堆与最大堆相同（-Xms=Xmx≈{0:0.##} GB），启动即提交大块内存；可把 -Xms 降到 1–2 GB 让堆按需增长，减少常驻 committed（是预留不是泄漏）。", xmsGB(j.XmsMB)));
                }
            }
            if (j.HasStats)
            {
                if (j.HeapMaxMB > 0 && j.HeapUsedMB > 0)
                {
                    double usedPct = j.HeapUsedMB * 100.0 / j.HeapMaxMB;
                    double committedPct = j.HeapCommittedMB * 100.0 / j.HeapMaxMB;
                    if (committedPct >= 85.0 && usedPct <= 45.0)
                    {
                        j.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                            "JVM 已提交堆 {0:0.0} GB（占最大堆 {1:0}%），已用仅 {2:0.0} GB：已提交≠已用/泄漏，多为 GC 尚未归还（ZGC 等会延迟 uncommit）；可降低 -Xmx/-Xms 并关注 GC uncommit 参数。",
                            j.HeapCommittedMB / 1024.0, committedPct, j.HeapUsedMB / 1024.0));
                    }
                    if (usedPct >= 90.0)
                    {
                        j.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                            "JVM 堆已用 {0:0.0}/{1:0.0} GB（{2:0}%），接近上限；若刚 GC 后仍高或持续上涨，可能是真实内存保留/泄漏；请结合 GC 日志/spark 排查 Mod，并保存后重启。",
                            j.HeapUsedMB / 1024.0, j.HeapMaxMB / 1024.0, usedPct));
                    }
                }
                if (j.AutoGc > 0)
                {
                    j.Notes.Add(string.Format(CultureInfo.InvariantCulture,
                        "JVM Agent 自动 GC 已开启（堆使用率 ≥{0}% 且冷却 60 秒时触发）；GC 只能回收垃圾对象，无法回收仍被引用的对象和线程，不能修复真正的泄漏。", j.AutoGc));
                }
            }
        }

        private static double xmsGB(int mb) { return mb / 1024.0; }

        private static long UnitToBytes(string num, string unit)
        {
            double v;
            if (!double.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return 0;
            string u = (unit ?? "").ToUpperInvariant();
            double mult = 1;
            if (u == "K") mult = 1024.0;
            else if (u == "M") mult = 1024.0 * 1024.0;
            else if (u == "G") mult = 1024.0 * 1024.0 * 1024.0;
            else if (u == "T") mult = 1024.0 * 1024.0 * 1024.0 * 1024.0;
            return (long)(v * mult);
        }

        /// <summary>Parses jcmd GC.heap_info output (G1, ZGC, Shenandoah and generational collectors).</summary>
        internal static bool ParseHeapInfo(string text, int xmxMB, out long usedMB, out long committedMB, out long maxMB)
        {
            usedMB = 0; committedMB = 0; maxMB = xmxMB > 0 ? xmxMB : 0;
            if (string.IsNullOrEmpty(text)) return false;
            Match zm = Regex.Match(text, "ZHeap\\s+used\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)\\s*,\\s*capacity\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)\\s*,\\s*max\\s+capacity\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)", RegexOptions.IgnoreCase);
            if (zm.Success)
            {
                long usedB = UnitToBytes(zm.Groups[1].Value, zm.Groups[2].Value);
                long capB = UnitToBytes(zm.Groups[3].Value, zm.Groups[4].Value);
                long maxB = UnitToBytes(zm.Groups[5].Value, zm.Groups[6].Value);
                usedMB = usedB / 1048576L; committedMB = capB / 1048576L;
                maxMB = maxB > 0 ? maxB / 1048576L : (xmxMB > 0 ? xmxMB : committedMB);
                return usedMB > 0 || committedMB > 0;
            }
            Match g1 = Regex.Match(text, "(?:garbage-first heap|Shenandoah Heap|heap)[^\\n]*?total\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)\\s*,\\s*used\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)", RegexOptions.IgnoreCase);
            if (g1.Success)
            {
                long totalB = UnitToBytes(g1.Groups[1].Value, g1.Groups[2].Value);
                long usedB = UnitToBytes(g1.Groups[3].Value, g1.Groups[4].Value);
                usedMB = usedB / 1048576L; committedMB = totalB / 1048576L;
                if (maxMB <= 0) maxMB = committedMB;
                return true;
            }
            Match sh = Regex.Match(text, "committed\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)\\s*,\\s*used\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)", RegexOptions.IgnoreCase);
            if (sh.Success)
            {
                long capB = UnitToBytes(sh.Groups[1].Value, sh.Groups[2].Value);
                long usedB = UnitToBytes(sh.Groups[3].Value, sh.Groups[4].Value);
                usedMB = usedB / 1048576L; committedMB = capB / 1048576L;
                if (maxMB <= 0) maxMB = committedMB;
                return true;
            }
            long sumTotal = 0, sumUsed = 0;
            string[] lines = text.Split(new char[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (ln.IndexOf("Metaspace", StringComparison.OrdinalIgnoreCase) >= 0 || ln.IndexOf("class space", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                Match m = Regex.Match(ln, "total\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)\\s*,\\s*used\\s+([0-9]+(?:\\.[0-9]+)?)\\s*([KMG]?)", RegexOptions.IgnoreCase);
                if (m.Success)
                {
                    sumTotal += UnitToBytes(m.Groups[1].Value, m.Groups[2].Value);
                    sumUsed += UnitToBytes(m.Groups[3].Value, m.Groups[4].Value);
                }
            }
            if (sumTotal > 0)
            {
                committedMB = sumTotal / 1048576L; usedMB = sumUsed / 1048576L;
                if (maxMB <= 0) maxMB = committedMB;
                return true;
            }
            return false;
        }

        private static bool RunProcess(string exe, string args, int timeoutMs, out string stdout, out string stderr)
        {
            stdout = ""; stderr = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    System.Threading.Tasks.Task<string> outTask = p.StandardOutput.ReadToEndAsync();
                    System.Threading.Tasks.Task<string> errTask = p.StandardError.ReadToEndAsync();
                    if (!p.WaitForExit(timeoutMs))
                    {
                        try { p.Kill(); } catch { }
                        stderr = "jcmd 超时";
                        return false;
                    }
                    try { stdout = outTask.Result; } catch { }
                    try { stderr = errTask.Result; } catch { }
                    return p.ExitCode == 0;
                }
            }
            catch (Exception ex)
            {
                stderr = ex.Message;
                return false;
            }
        }

        internal static bool QueryTelemetry(JvmProcessInfo j)
        {
            if (j == null) return false;
            if (j.HasStats) return true;
            if (string.IsNullOrEmpty(j.JcmdPath)) return false;
            string stdout, stderr;
            if (!RunProcess(j.JcmdPath, j.Pid.ToString(CultureInfo.InvariantCulture) + " GC.heap_info", 3000, out stdout, out stderr)) return false;
            long used, comm, max;
            if (!ParseHeapInfo(stdout, j.XmxMB, out used, out comm, out max)) return false;
            j.HeapUsedMB = used; j.HeapCommittedMB = comm; j.HeapMaxMB = max; j.StatsSource = "jcmd"; j.HasStats = true; j.StatsUpdatedUtc = DateTime.UtcNow;
            return true;
        }

        /// <summary>Explicit user-requested GC only (CLI --jvm-gc). Never called automatically.</summary>
        internal static JvmGcResult TriggerGc(JvmProcessInfo j)
        {
            JvmGcResult r = new JvmGcResult();
            if (j == null) { r.Message = "没有目标 JVM 进程"; return r; }
            if (j.HasStats && j.StatsSource == "agent")
            {
                try
                {
                    string req = AgentGcRequestPath(j.Pid);
                    long before = j.GcRequests;
                    File.WriteAllText(req, "memguard-" + Guid.NewGuid().ToString("N"), Encoding.ASCII);
                    DateTime deadline = DateTime.UtcNow.AddSeconds(5.0);
                    while (DateTime.UtcNow < deadline)
                    {
                        Thread.Sleep(350);
                        JvmAgentStats a = ReadAgentStats(j.Pid);
                        if (a != null && a.GcRequests > before)
                        {
                            j.HeapUsedMB = a.HeapUsedMB; j.HeapCommittedMB = a.HeapCommittedMB; j.HeapMaxMB = a.HeapMaxMB > 0 ? a.HeapMaxMB : j.HeapMaxMB;
                            j.GcCount = a.GcCount; j.GcTimeMs = a.GcTimeMs; j.ThreadCount = a.ThreadCount; j.GcRequests = a.GcRequests;
                            r.Success = true; r.Channel = "agent";
                            r.Message = string.Format(CultureInfo.InvariantCulture, "已通过 MemGuard JVM Agent 触发一次 GC（PID {0}）。当前堆：已用 {1} / 已提交 {2} / 最大 {3}。GC 只能回收垃圾对象；已提交堆未必立即归还，仍被引用的对象和存活线程不会被回收。", j.Pid, MbText(j.HeapUsedMB), MbText(j.HeapCommittedMB), MbText(j.HeapMaxMB));
                            return r;
                        }
                    }
                    try { File.Delete(req); } catch { }
                    r.Message = "已向 Agent 发送 GC 请求，但等待 5 秒未收到确认（可能游戏卡顿或 Agent 已停止）。请稍后查看日志/重试。";
                    return r;
                }
                catch (Exception ex)
                {
                    r.Message = "向 Agent 发送 GC 请求失败：" + ex.Message;
                    return r;
                }
            }
            if (!string.IsNullOrEmpty(j.JcmdPath))
            {
                long beforeUsed = 0, beforeComm = 0, beforeMax = 0;
                bool hadBefore = QueryTelemetry(j);
                if (hadBefore) { beforeUsed = j.HeapUsedMB; beforeComm = j.HeapCommittedMB; beforeMax = j.HeapMaxMB; }
                string stdout, stderr;
                bool ok = RunProcess(j.JcmdPath, j.Pid.ToString(CultureInfo.InvariantCulture) + " GC.run", 5000, out stdout, out stderr);
                if (!ok)
                {
                    r.Message = "jcmd GC.run 执行失败：" + (string.IsNullOrWhiteSpace(stderr) ? (string.IsNullOrWhiteSpace(stdout) ? "未知错误（目标可能已退出/权限不足）" : stdout.Trim()) : stderr.Trim());
                    return r;
                }
                Thread.Sleep(400);
                long afterUsed = 0, afterComm = 0, afterMax = 0;
                string so2, se2;
                if (RunProcess(j.JcmdPath, j.Pid.ToString(CultureInfo.InvariantCulture) + " GC.heap_info", 3000, out so2, out se2))
                {
                    long u, c, m;
                    if (ParseHeapInfo(so2, j.XmxMB, out u, out c, out m)) { afterUsed = u; afterComm = c; afterMax = m; j.HeapUsedMB = u; j.HeapCommittedMB = c; j.HeapMaxMB = m; j.StatsSource = "jcmd"; j.HasStats = true; }
                }
                r.Success = true; r.Channel = "jcmd";
                if (afterUsed > 0) r.Message = string.Format(CultureInfo.InvariantCulture, "jcmd GC.run 已执行成功（PID {0}）。堆：已用 {1:0} → {2:0} MB，已提交 {3:0} → {4:0} MB，最大 {5:0} MB。GC 只能回收垃圾对象；已提交堆未必立即归还，真正被引用的对象/线程不会被回收。", j.Pid, beforeUsed, afterUsed, beforeComm, afterComm, afterMax);
                else r.Message = string.Format(CultureInfo.InvariantCulture, "jcmd GC.run 已执行成功（PID {0}）。当前无法读到执行后的堆数据；GC 只能回收垃圾对象，不保证已提交堆立即归还。", j.Pid);
                return r;
            }
            r.Message = "未找到可用的 JVM 通道：既没有 MemGuard JVM Agent 统计，也没有 jcmd.exe。请给 Minecraft/Java 启动参数加上 -javaagent:\"<程序目录>\\tools\\jvm\\MemGuardJvmAgent.jar\" 后重启游戏（推荐，无需 JDK）；或安装 JDK（让 jcmd 在 Java 同目录或 PATH 中）后重试。";
            return r;
        }
        internal static string MbText(long mb)
        {
            if (mb >= 1024) return (mb / 1024.0).ToString("0.0#", CultureInfo.InvariantCulture) + " GB";
            return mb.ToString(CultureInfo.InvariantCulture) + " MB";
        }
    }

    /// <summary>
    /// Engine-side JVM observer: command-line audit for every Java process, optional agent telemetry,
    /// and leak/thread-growth warnings. It never runs jcmd automatically and never injects/attaches.
    /// </summary>
    internal sealed class JvmWatch
    {
        private sealed class ThreadTrack
        {
            public int Baseline;
            public DateTime SinceUtc;
            public DateTime LastWarnUtc;
        }
        private sealed class HeapSample
        {
            public DateTime AtUtc;
            public long UsedMB;
        }
        private sealed class HeapTrack
        {
            public List<HeapSample> Samples = new List<HeapSample>();
            public DateTime LastLeakWarnUtc = DateTime.MinValue;
            public DateTime LastHighWarnUtc = DateTime.MinValue;
        }
        private readonly Dictionary<int, ThreadTrack> _threads = new Dictionary<int, ThreadTrack>();
        private readonly Dictionary<int, HeapTrack> _heaps = new Dictionary<int, HeapTrack>();
        private readonly HashSet<string> _auditLogged = new HashSet<string>();

        public string Observe(IList<ProcessEntry> procs, long totalPhysicalBytes, DateTime nowUtc, Logger log)
        {
            JvmScanResult scan = JvmInspector.Scan(procs, totalPhysicalBytes);
            if (scan.Processes.Count == 0)
            {
                _threads.Clear(); _heaps.Clear(); _auditLogged.Clear();
                return null;
            }
            string notice = null;
            HashSet<int> alive = new HashSet<int>();
            for (int i = 0; i < scan.Processes.Count; i++)
            {
                JvmProcessInfo j = scan.Processes[i];
                if (j == null) continue;
                alive.Add(j.Pid);
                string tag = "[JVM] " + j.Name + "（PID " + j.Pid.ToString(CultureInfo.InvariantCulture) + "）";
                // Audit notes: log once per (pid, note); surface the first serious one as the UI notice.
                for (int n = 0; n < j.Notes.Count; n++)
                {
                    string note = j.Notes[n];
                    string key = j.Pid.ToString(CultureInfo.InvariantCulture) + "|" + note;
                    if (_auditLogged.Add(key))
                    {
                        try { log.Warn(tag + "：" + note); } catch { }
                    }
                    if (notice == null && !note.StartsWith("JVM Agent 自动 GC", StringComparison.Ordinal))
                    {
                        if (j.XmxMB > 0 && note.StartsWith("JVM 最大堆", StringComparison.Ordinal))
                        {
                            double totalGB = totalPhysicalBytes > 0 ? totalPhysicalBytes / 1073741824.0 : 0;
                            notice = string.Format(CultureInfo.InvariantCulture, "JVM 最大堆 {0:0.#} GB 占物理内存约 {1:0}%，建议降低 -Xmx（{2:0.#} GB 机器优先 ≤约 {3:0.#} GB；详见日志）", j.XmxMB / 1024.0, totalPhysicalBytes > 0 ? j.XmxMB * 100.0 / (totalPhysicalBytes / 1048576.0) : 0, totalGB, Math.Max(1.0, Math.Round(totalGB * 0.60 * 2.0) / 2.0));
                        }
                        else notice = ShortNotice(note);
                    }
                }
                int threads = 0;
                if (j.HasStats && j.ThreadCount > 0) threads = j.ThreadCount;
                else if (procs != null)
                {
                    for (int p = 0; p < procs.Count; p++) { if (procs[p] != null && procs[p].Id == j.Pid) { threads = procs[p].ThreadCount; break; } }
                }
                if (threads > 0)
                {
                    ThreadTrack tt;
                    if (!_threads.TryGetValue(j.Pid, out tt))
                    {
                        tt = new ThreadTrack(); tt.Baseline = threads; tt.SinceUtc = nowUtc; tt.LastWarnUtc = DateTime.MinValue;
                        _threads[j.Pid] = tt;
                    }
                    else
                    {
                        if (threads < tt.Baseline - Math.Max(8, tt.Baseline / 5))
                        {
                            tt.Baseline = threads; tt.SinceUtc = nowUtc;
                        }
                        else
                        {
                            int growth = threads - tt.Baseline;
                            double mins = (nowUtc - tt.SinceUtc).TotalMinutes;
                            double ratio = tt.Baseline > 0 ? (double)growth / tt.Baseline : 0;
                            if (growth >= 20 && ratio >= 0.20 && mins >= 3.0 && (nowUtc - tt.LastWarnUtc).TotalMinutes >= 15.0)
                            {
                                tt.LastWarnUtc = nowUtc;
                                try
                                {
                                    log.Warn(string.Format(CultureInfo.InvariantCulture,
                                        "疑似线程持续增长/线程泄漏：{0}（PID {1}）线程数约 {2:0} 分钟内从 {3} 增至 {4}（+{5}，+{6:0}%）。GC/内存整理无法回收仍在运行的线程；建议保存工作后重启该应用/游戏，并检查最近安装的模组或软件。",
                                        j.Name, j.Pid, mins, tt.Baseline, threads, growth, ratio * 100.0));
                                }
                                catch { }
                                if (notice == null) notice = string.Format(CultureInfo.InvariantCulture, "JVM 线程持续增长（{0}→{1}）：GC 清不掉存活线程，建议保存后重启（详见日志）", tt.Baseline, threads);
                                tt.Baseline = threads; tt.SinceUtc = nowUtc;
                            }
                        }
                    }
                }
                if (j.HasStats && j.HeapMaxMB > 0 && j.HeapUsedMB > 0)
                {
                    HeapTrack ht;
                    if (!_heaps.TryGetValue(j.Pid, out ht)) { ht = new HeapTrack(); _heaps[j.Pid] = ht; }
                    ht.Samples.Add(new HeapSample { AtUtc = nowUtc, UsedMB = j.HeapUsedMB });
                    if (ht.Samples.Count > 800) ht.Samples.RemoveRange(0, ht.Samples.Count - 800);
                    DateTime oldEnd = nowUtc.AddMinutes(-1.0);
                    DateTime oldStart = nowUtc.AddMinutes(-6.0);
                    long recentMin = long.MaxValue, oldMin = long.MaxValue;
                    for (int s = 0; s < ht.Samples.Count; s++)
                    {
                        HeapSample hs = ht.Samples[s];
                        if ((nowUtc - hs.AtUtc).TotalMinutes <= 1.0) { if (hs.UsedMB < recentMin) recentMin = hs.UsedMB; }
                        else if (hs.AtUtc <= oldEnd && hs.AtUtc >= oldStart) { if (hs.UsedMB < oldMin) oldMin = hs.UsedMB; }
                    }
                    double spanMin = ht.Samples.Count > 0 ? (nowUtc - ht.Samples[0].AtUtc).TotalMinutes : 0;
                    if (oldMin != long.MaxValue && recentMin != long.MaxValue && spanMin >= 3.0 && (nowUtc - ht.LastLeakWarnUtc).TotalMinutes >= 15.0)
                    {
                        long diff = recentMin - oldMin;
                        double ratio = oldMin > 0 ? (double)diff / oldMin : 0;
                        if (diff >= 256 && ratio >= 0.20)
                        {
                            ht.LastLeakWarnUtc = nowUtc;
                            try
                            {
                                log.Warn(string.Format(CultureInfo.InvariantCulture,
                                    "疑似 JVM 堆存活对象持续上涨：{0}（PID {1}）近 1 分钟堆使用最低点 {2:0} MB，较 2–6 分钟前的最低点 {3:0} MB 高 {4:0} MB（+{5:0}%）。GC 只能回收垃圾；若多次 GC 后低点仍单调上升，可能是对象/静态集合泄漏或大缓存常驻；请用 JVM GC 日志/spark 排查，减少模组并在保存后重启。",
                                    j.Name, j.Pid, recentMin, oldMin, diff, ratio * 100.0));
                            }
                            catch { }
                            if (notice == null) notice = string.Format(CultureInfo.InvariantCulture, "JVM 堆低点持续上涨（{0:0}→{1:0} MB）：疑似对象泄漏，建议检查 Mod 并重启（详见日志）", oldMin, recentMin);
                        }
                    }
                    double usedPct = j.HeapUsedMB * 100.0 / j.HeapMaxMB;
                    if (usedPct >= 92.0 && (nowUtc - ht.LastHighWarnUtc).TotalMinutes >= 15.0)
                    {
                        ht.LastHighWarnUtc = nowUtc;
                        try
                        {
                            log.Warn(string.Format(CultureInfo.InvariantCulture,
                                "JVM 堆已用 {0:0.0}/{1:0.0} GB（{2:0}%），接近上限；JVM 会频繁 GC，若使用率始终很高并伴随线程/堆低点上涨，请保存后重启游戏；单纯增大 -Xmx 只能延后 OOM，不能修复泄漏。",
                                j.HeapUsedMB / 1024.0, j.HeapMaxMB / 1024.0, usedPct));
                        }
                        catch { }
                        if (notice == null) notice = string.Format(CultureInfo.InvariantCulture, "JVM 堆已用 {0:0}%（{1:0.0}/{2:0.0} GB），接近上限；详见日志", usedPct, j.HeapUsedMB / 1024.0, j.HeapMaxMB / 1024.0);
                    }
                }
            }
            List<int> deadT = new List<int>();
            foreach (KeyValuePair<int, ThreadTrack> kv in _threads) if (!alive.Contains(kv.Key)) deadT.Add(kv.Key);
            for (int i = 0; i < deadT.Count; i++) _threads.Remove(deadT[i]);
            List<int> deadH = new List<int>();
            foreach (KeyValuePair<int, HeapTrack> kv in _heaps) if (!alive.Contains(kv.Key)) deadH.Add(kv.Key);
            for (int i = 0; i < deadH.Count; i++) _heaps.Remove(deadH[i]);
            return notice;
        }

        private static string ShortNotice(string note)
        {
            if (string.IsNullOrEmpty(note)) return "";
            int max = 64;
            if (note.Length <= max) return note;
            return note.Substring(0, max - 1) + "…";
        }
    }
}
