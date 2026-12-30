using System;
using System.Collections.Generic;
using System.Globalization;

namespace MemGuard.Core
{
    /// <summary>
    /// Growth monitor for user applications: focus apps / games at a lower threshold, other non-system apps above 500 MB,
    /// plus thread-count growth detection (GC and working-set trimming cannot reclaim live threads or referenced objects).
    /// It only logs truthful warnings/advice; the tool never kills/restarts an app automatically.
    /// </summary>
    internal sealed class LeakMonitor
    {
        private sealed class Entry
        {
            public string Name;
            public long Baseline;
            public DateTime SinceUtc;
            public DateTime LastWarnUtc;
            public bool MemInit;
            public int ThreadBaseline;
            public DateTime ThreadSinceUtc;
            public DateTime LastThreadWarnUtc;
        }

        private readonly Dictionary<int, Entry> _entries = new Dictionary<int, Entry>();
        private const long MinTrackBytes = 300L * 1024 * 1024;
        private const long MinGrowthBytes = 300L * 1024 * 1024;
        private const long GeneralTrackBytes = 500L * 1024 * 1024;

        public void Reset() { _entries.Clear(); }

        public string[] Observe(IList<ProcessEntry> procs, AppConfig cfg, DateTime nowUtc)
        {
            List<string> messages = new List<string>();
            if (procs == null || cfg == null) return messages.ToArray();
            HashSet<int> seen = new HashSet<int>();

            for (int i = 0; i < procs.Count; i++)
            {
                ProcessEntry p = procs[i];
                if (p == null || p.Id <= 0 || string.IsNullOrEmpty(p.Name)) continue;
                bool named = ProcessPolicy.IsFocusApp(p.Name, cfg) || ProcessPolicy.IsGameName(p.Name, cfg)
                    || NightreignProfile.IsFamily(p.Name) || DynamicProtection.IsProtected(p.Id);
                bool alwaysProtected = ProcessPolicy.IsAlwaysProtected(p.Name, cfg);
                bool memWatched = named ? (p.PrivateBytes >= MinTrackBytes) : (!alwaysProtected && p.PrivateBytes >= GeneralTrackBytes);
                bool threadWatched = (named || !alwaysProtected) && p.ThreadCount > 0;
                if (!memWatched && !threadWatched) continue;
                seen.Add(p.Id);

                Entry e;
                if (!_entries.TryGetValue(p.Id, out e))
                {
                    e = new Entry();
                    e.Name = p.Name;
                    e.Baseline = 0; e.SinceUtc = nowUtc; e.LastWarnUtc = DateTime.MinValue; e.MemInit = false;
                    e.ThreadBaseline = 0; e.ThreadSinceUtc = nowUtc; e.LastThreadWarnUtc = DateTime.MinValue;
                    _entries[p.Id] = e;
                }
                e.Name = p.Name;

                if (memWatched)
                {
                    if (!e.MemInit || e.Baseline < MinTrackBytes)
                    {
                        e.Baseline = p.PrivateBytes;
                        e.SinceUtc = nowUtc;
                        e.MemInit = true;
                    }
                    else if (p.PrivateBytes < e.Baseline - (e.Baseline / 8))
                    {
                        // Significant drop means the app released memory / was restarted: start a new baseline.
                        e.Baseline = p.PrivateBytes;
                        e.SinceUtc = nowUtc;
                    }
                    else
                    {
                        long growth = p.PrivateBytes - e.Baseline;
                        double minutes = (nowUtc - e.SinceUtc).TotalMinutes;
                        double ratio = e.Baseline > 0 ? (double)growth / e.Baseline : 0;
                        if (growth >= MinGrowthBytes && ratio >= 0.20 && minutes >= 3.0)
                        {
                            if ((nowUtc - e.LastWarnUtc).TotalMinutes >= 15.0)
                            {
                                e.LastWarnUtc = nowUtc;
                                string message = string.Format(CultureInfo.InvariantCulture,
                                    "疑似内存累积/泄漏：{0}（PID {1}）私有内存约 {2:0} 分钟内从 {3:0} MB 增至 {4:0} MB（+{5:0} MB，+{6:0}%）。整理只能回收工作集，无法释放已提交的私有内存；建议保存工作后重启该应用并关注其更新。若为游戏且持续上涨，可减少模组/降低画质，保存后重启游戏。",
                                    p.Name, p.Id, minutes, e.Baseline / 1048576.0, p.PrivateBytes / 1048576.0, growth / 1048576.0, ratio * 100.0);
                                messages.Add(message);
                            }
                            // Track the next window from the current level so ongoing leaks are reported (throttled).
                            e.Baseline = p.PrivateBytes;
                            e.SinceUtc = nowUtc;
                        }
                    }
                }

                if (threadWatched)
                {
                    if (e.ThreadBaseline <= 0)
                    {
                        e.ThreadBaseline = p.ThreadCount;
                        e.ThreadSinceUtc = nowUtc;
                    }
                    else if (p.ThreadCount < e.ThreadBaseline - Math.Max(8, e.ThreadBaseline / 5))
                    {
                        e.ThreadBaseline = p.ThreadCount;
                        e.ThreadSinceUtc = nowUtc;
                    }
                    else
                    {
                        int growth = p.ThreadCount - e.ThreadBaseline;
                        double mins = (nowUtc - e.ThreadSinceUtc).TotalMinutes;
                        double ratio = e.ThreadBaseline > 0 ? (double)growth / e.ThreadBaseline : 0;
                        if (growth >= 20 && ratio >= 0.20 && mins >= 3.0 && (nowUtc - e.LastThreadWarnUtc).TotalMinutes >= 15.0)
                        {
                            e.LastThreadWarnUtc = nowUtc;
                            messages.Add(string.Format(CultureInfo.InvariantCulture,
                                "疑似线程持续增长/线程泄漏：{0}（PID {1}）线程数约 {2:0} 分钟内从 {3} 增至 {4}（+{5}，+{6:0}%）。GC/内存整理无法回收仍在运行的线程；建议保存工作后重启该应用/游戏，并检查最近安装的模组或软件。",
                                p.Name, p.Id, mins, e.ThreadBaseline, p.ThreadCount, growth, ratio * 100.0));
                            e.ThreadBaseline = p.ThreadCount;
                            e.ThreadSinceUtc = nowUtc;
                        }
                    }
                }
            }

            if (_entries.Count > seen.Count + 32)
            {
                List<int> remove = new List<int>();
                foreach (KeyValuePair<int, Entry> kv in _entries) if (!seen.Contains(kv.Key)) remove.Add(kv.Key);
                for (int i = 0; i < remove.Count; i++) _entries.Remove(remove[i]);
            }
            return messages.ToArray();
        }
    }
}
