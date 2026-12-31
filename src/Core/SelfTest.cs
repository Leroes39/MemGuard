using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace MemGuard.Core
{
    internal sealed class SelfTestReport
    {
        public int Passed;
        public int Failed;
        public List<string> Lines = new List<string>();
        public bool Success { get { return Failed == 0; } }
    }

    /// <summary>Side-effect-free checks for config, scheduling, selection, logging, startup XML and stats.
    /// Uses a private temp root and always cleans it up.</summary>
    internal static class SelfTest
    {
        public static SelfTestReport Run()
        {
            SelfTestReport report = new SelfTestReport();
            string tempRoot = Path.Combine(Path.GetTempPath(), "MemGuardSelfTest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempRoot);
            try
            {
                RunCase(report, "配置归一化：范围/顺序/名单", TestConfigNormalize);
                RunCase(report, "按内存档位的推荐默认值", TestAdaptiveDefaults);
                RunCase(report, "配置文件保存/读取往返", delegate { TestConfigRoundTrip(tempRoot); });
                RunCase(report, "首次运行/损坏恢复/部分字段合并", delegate { TestConfigFirstRunAndCorrupt(tempRoot); });
                RunCase(report, "策略：smart 阈值、冷却、退避", TestSmartThresholdAndCooldown);
                RunCase(report, "策略：critical 深度整理与退避上限", TestCriticalBackoff);
                RunCase(report, "策略：interval 固定周期 + 临界即时处理", TestIntervalMode);
                RunCase(report, "策略：游戏启动/手动游戏模式预清理", TestPreGame);
                RunCase(report, "策略：周期复查、暂停恢复、配置变更", TestScheduleAndPause);
                RunCase(report, "进程选择：保护/前台/Shell/分级", TestProcessSelector);
                RunCase(report, "进程名单与反作弊保护", TestProcessPolicy);
                RunCase(report, "黑夜君临专项：家族识别/阈值/只读保护", TestNightreignProfile);
                RunCase(report, "重点应用/多游戏专项/泄漏监测/动态保护", TestAppWideOptimization);
                RunCase(report, "自启计划任务 XML", TestTaskXml);
                RunCase(report, "日志环形缓存与轮转", delegate { TestLogger(tempRoot); });
                RunCase(report, "今日统计读写与跨日重置", delegate { TestStats(tempRoot); });
                RunCase(report, "数据目录可写与路径", delegate { TestAppPaths(tempRoot); });
            }
            catch (Exception ex)
            {
                report.Failed++;
                report.Lines.Add("[FAIL] 自测异常：" + ex.Message);
            }
            finally
            {
                try { if (Directory.Exists(tempRoot)) Directory.Delete(tempRoot, true); } catch { }
            }
            return report;
        }

        private static void RunCase(SelfTestReport report, string name, Action test)
        {
            int before = report.Failed;
            try
            {
                test();
                if (report.Failed == before)
                {
                    report.Passed++;
                    report.Lines.Add("[PASS] " + name);
                }
            }
            catch (Exception ex)
            {
                report.Failed++;
                report.Lines.Add("[FAIL] " + name + "：" + ex.Message);
            }
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception(message ?? "断言失败");
        }

        private static void TestConfigNormalize()
        {
            AppConfig c = AppConfig.CreateDefault();
            c.TriggerMode = "weird";
            c.ThemeId = "not-a-theme";
            c.OfficeIntervalMinutes = 0;
            c.GameIntervalMinutes = 999;
            c.OfficeThresholdPercent = 99;
            c.GameThresholdPercent = 40;
            c.CriticalThresholdPercent = 50;
            c.MinAvailableMB = 100;
            c.CriticalMinAvailableMB = 9999;
            c.ThresholdCooldownSeconds = 5;
            c.LightMinWorkingSetMB = 10;
            c.DeepMinWorkingSetMB = 999;
            c.GameProcesses = new string[] { "NightReign.exe", " r5apex ", "nightreign", "My Game", "", null };
            c.ExtraExcluded = null;
            c.Normalize();
            Assert(c.TriggerMode == "smart", "未知触发模式应回退 smart");
            Assert(c.ThemeId == "dopamine", "未知主题应回退 dopamine");
            Assert(AppConfig.IsKnownTheme("glass") && AppConfig.IsKnownTheme("DOPAMINE"), "主题列表应包含 glass 且大小写兼容");
            Assert(c.SimpleMode == true, "默认应开启简洁模式");
            Assert(c.OfficeIntervalMinutes == 1 && c.GameIntervalMinutes == 180, "周期范围错误");
            Assert(c.OfficeThresholdPercent == 95 && c.GameThresholdPercent == 50, "阈值范围错误");
            Assert(c.CriticalThresholdPercent > c.OfficeThresholdPercent && c.CriticalThresholdPercent > c.GameThresholdPercent, "临界阈值必须大于普通阈值");
            Assert(c.MinAvailableMB == 300, "最低可用下限错误");
            Assert(c.CriticalMinAvailableMB <= c.MinAvailableMB, "临界可用下限不能高于普通下限");
            Assert(c.ThresholdCooldownSeconds == 30, "冷却范围错误");
            Assert(c.LightMinWorkingSetMB == 40 && c.DeepMinWorkingSetMB <= c.LightMinWorkingSetMB, "工作集阈值错误");
            Assert(c.GameProcesses.Length == 3, "进程名去重/去 .exe 失败，实际 " + c.GameProcesses.Length);
            Assert(c.GameProcesses[0] == "nightreign" && c.GameProcesses[1] == "r5apex" && c.GameProcesses[2] == "my game", "进程名归一化错误");
            Assert(c.ExtraExcluded != null && c.ExtraExcluded.Length == 0, "null 名单应变为空数组");

            AppConfig d = AppConfig.CreateDefault();
            d.Normalize();
            Assert(d.OfficeThresholdPercent == 78 && d.GameThresholdPercent == 84 && d.CriticalThresholdPercent == 92, "16GB 默认阈值错误");
            Assert(d.MinAvailableMB == 1800 && d.CriticalMinAvailableMB == 800, "16GB 默认可用内存阈值错误");
            Assert(d.GameProcesses.Length >= 4 && Array.IndexOf(d.GameProcesses, "nightreign") >= 0 && Array.IndexOf(d.GameProcesses, "r5apex") >= 0, "默认游戏名单错误");
        }

        private static void TestAdaptiveDefaults()
        {
            AppConfig low = ConfigStore.CreateDefaultsForMachine(8L * 1024 * 1024 * 1024);
            Assert(low.OfficeThresholdPercent == 72 && low.GameThresholdPercent == 78 && low.CriticalThresholdPercent == 88, "8GB 档阈值错误");
            Assert(low.MinAvailableMB == 1024 && low.CriticalMinAvailableMB == 400, "8GB 档可用阈值错误");
            AppConfig mid = ConfigStore.CreateDefaultsForMachine(16L * 1024 * 1024 * 1024);
            Assert(mid.OfficeThresholdPercent == 78 && mid.GameThresholdPercent == 84 && mid.CriticalThresholdPercent == 92, "16GB 档阈值错误");
            Assert(mid.MinAvailableMB == 1800 && mid.CriticalMinAvailableMB == 800, "16GB 档可用阈值错误");
            AppConfig high = ConfigStore.CreateDefaultsForMachine(32L * 1024 * 1024 * 1024);
            Assert(high.OfficeThresholdPercent == 82 && high.GameThresholdPercent == 86 && high.CriticalThresholdPercent == 94, "32GB 档阈值错误");
            Assert(high.MinAvailableMB == 3072 && high.CriticalMinAvailableMB == 1200, "32GB 档可用阈值错误");
        }

        private static void TestConfigRoundTrip(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "roundtrip");
            AppPaths.Initialize(dir);
            AppConfig c = AppConfig.CreateDefault();
            c.AutoGuard = false;
            c.AutoDetectGames = false;
            c.ManualGameMode = true;
            c.TriggerMode = "interval";
            c.SimpleMode = false;
            c.RunAsAdmin = false;
            c.ThemeId = "macaron";
            c.OfficeIntervalMinutes = 25;
            c.GameIntervalMinutes = 3;
            c.OfficeThresholdPercent = 71;
            c.GameThresholdPercent = 83;
            c.CriticalThresholdPercent = 95;
            c.MinAvailableMB = 1234;
            c.CriticalMinAvailableMB = 567;
            c.ThresholdCooldownSeconds = 77;
            c.PreGameClean = false;
            c.TrimSystemCache = false;
            c.AllowTrimGameProcesses = true;
            c.StartMinimized = true;
            c.AutoUpdateCheck = false;
            c.LightMinWorkingSetMB = 200;
            c.DeepMinWorkingSetMB = 80;
            c.GameProcesses = new string[] { "nightreign", "my game", "r5apex" };
            c.ExtraExcluded = new string[] { "special app" };
            ConfigStore.Save(c);
            string notice;
            AppConfig loaded = ConfigStore.LoadOrCreate(out notice);
            Assert(notice == null, "正常读取不应产生提示：" + notice);
            Assert(!loaded.AutoGuard && !loaded.AutoDetectGames && loaded.ManualGameMode, "布尔字段往返失败");
            Assert(loaded.TriggerMode == "interval" && loaded.OfficeIntervalMinutes == 25 && loaded.GameIntervalMinutes == 3, "模式/周期往返失败");
            Assert(loaded.SimpleMode == false && loaded.ThemeId == "macaron", "简洁模式/主题字段往返失败");
            Assert(loaded.RunAsAdmin == false && ConfigStore.PeekRunAsAdmin() == false, "管理员模式字段/启动偏好读取失败");
            Assert(loaded.OfficeThresholdPercent == 71 && loaded.GameThresholdPercent == 83 && loaded.CriticalThresholdPercent == 95, "阈值往返失败");
            Assert(loaded.MinAvailableMB == 1234 && loaded.CriticalMinAvailableMB == 567 && loaded.ThresholdCooldownSeconds == 77, "可用阈值/冷却往返失败");
            Assert(!loaded.PreGameClean && !loaded.TrimSystemCache && loaded.AllowTrimGameProcesses && loaded.StartMinimized && !loaded.AutoUpdateCheck, "高级开关往返失败");
            Assert(loaded.LightMinWorkingSetMB == 200 && loaded.DeepMinWorkingSetMB == 80, "工作集阈值往返失败");
            Assert(loaded.GameProcesses.Length == 3 && loaded.GameProcesses[1] == "my game", "游戏名单往返失败");
            Assert(loaded.ExtraExcluded.Length == 1 && loaded.ExtraExcluded[0] == "special app", "排除名单往返失败");
            string raw = File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8);
            Assert(raw.Contains("AutoUpdateCheck"), "启动自动检测开关应写入配置文件");
            Assert(raw.Contains("\n") && raw.Contains("TriggerMode") && raw.Contains("nightreign"), "配置文件格式不符合预期");
        }

        private static void TestConfigFirstRunAndCorrupt(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "firstrun");
            AppPaths.Initialize(dir);
            string notice;
            AppConfig a = ConfigStore.LoadOrCreate(out notice);
            Assert(notice != null && notice.Contains("首次运行"), "首次运行应有提示");
            Assert(File.Exists(AppPaths.ConfigFile), "首次运行应写出 config.json");
            Assert(a.AutoGuard, "默认应开启自动守护");
            Assert(a.RunAsAdmin, "首次运行应默认管理员模式开启");

            File.WriteAllText(AppPaths.ConfigFile, "{ this is not json", Encoding.UTF8);
            AppConfig b = ConfigStore.LoadOrCreate(out notice);
            Assert(notice != null && (notice.Contains("损坏") || notice.Contains("恢复")), "损坏配置应有恢复提示");
            Assert(b.AutoGuard && b.OfficeThresholdPercent >= 50, "损坏后应恢复默认");
            string[] backups = Directory.GetFiles(dir, "config.json.bad-*");
            Assert(backups.Length >= 1, "损坏配置应备份");

            File.WriteAllText(AppPaths.ConfigFile, "{\"OfficeThresholdPercent\": 88, \"GameProcesses\": [\"Foo.exe\", \"foo\"], \"ExtraExcluded\": \"bar.exe\"}", Encoding.UTF8);
            AppConfig c = ConfigStore.LoadOrCreate(out notice);
            Assert(notice == null, "部分字段配置应正常读取");
            Assert(c.OfficeThresholdPercent == 88, "部分字段合并失败");
            Assert(c.GameProcesses.Length == 1 && c.GameProcesses[0] == "foo", "单字段游戏名单归一化失败");
            Assert(c.ExtraExcluded.Length == 1 && c.ExtraExcluded[0] == "bar", "单字符串排除名单归一化失败");
            Assert(c.AutoGuard && c.OfficeIntervalMinutes == 10, "缺省字段应保留默认");
        }

        private static MemorySnapshot Mem(int load, long availMb)
        {
            MemorySnapshot m = new MemorySnapshot();
            m.TotalBytes = 16L * 1024 * 1024 * 1024;
            m.AvailableBytes = availMb * 1024L * 1024L;
            m.UsedBytes = m.TotalBytes - m.AvailableBytes;
            m.LoadPercent = load;
            m.CommitUsedBytes = 8L * 1024 * 1024 * 1024;
            m.CommitLimitBytes = 22L * 1024 * 1024 * 1024;
            m.CommitPercent = 36;
            m.SystemCacheBytes = 1L * 1024 * 1024 * 1024;
            return m;
        }

        private static CleanResult Result(CleanTrigger trigger, CleanLevel level, MemorySnapshot before, MemorySnapshot after)
        {
            CleanResult r = new CleanResult();
            r.Trigger = trigger;
            r.Level = level;
            r.Before = before;
            r.After = after;
            r.Errors = new string[0];
            r.Errors = new string[0];
            return r;
        }

        private static AppConfig BaseCfg()
        {
            AppConfig c = AppConfig.CreateDefault();
            c.Normalize();
            return c;
        }

        private static void TestSmartThresholdAndCooldown()
        {
            AppConfig cfg = BaseCfg();
            TriggerPolicy p = new TriggerPolicy();
            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot normal = Mem(60, 6000);
            MemorySnapshot high = Mem(80, 3200);
            TriggerDecision d = p.Evaluate(t0, normal, cfg, false, null);
            Assert(d == null, "正常内存不应触发");
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == t0.AddMinutes(10), "首次应安排 10 分钟后周期检查");
            d = p.Evaluate(t0.AddSeconds(1), high, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold && d.Level == CleanLevel.Deep && d.Pressure == PressureLevel.High, "80% 应触发深度阈值整理（自动=一键轻松同级）");
            Assert(!string.IsNullOrEmpty(d.Reason) && d.Reason.Contains("80"), "阈值原因应包含占用值");
            DateTime t1 = t0.AddSeconds(2);
            p.RecordClean(t1, Result(CleanTrigger.Threshold, CleanLevel.Light, high, Mem(82, 3000)), cfg, false);
            Assert(p.BackoffLevel == 1, "整理后仍高应进入退避 1");
            Assert(p.Evaluate(t1.AddSeconds(100), high, cfg, false, null) == null, "冷却内不应重复触发");
            d = p.Evaluate(t1.AddSeconds(240), high, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold && d.Level == CleanLevel.Deep, "退避 240 秒后应再次触发深度整理");
            DateTime t2 = t1.AddSeconds(240);
            p.RecordClean(t2, Result(CleanTrigger.Threshold, CleanLevel.Light, high, normal), cfg, false);
            Assert(p.BackoffLevel == 0, "整理后恢复应重置退避");
            Assert(p.Evaluate(t2.AddSeconds(1), high, cfg, false, null) == null, "恢复正常后的基础冷却内不应再次触发");
            d = p.Evaluate(t2.AddSeconds(121), high, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold, "基础冷却 120 秒后应再次触发");
            Assert(d.Reason.Contains("阈值"), "原因文案缺少阈值说明");
        }

        private static void TestCriticalBackoff()
        {
            AppConfig cfg = BaseCfg();
            TriggerPolicy p = new TriggerPolicy();
            DateTime t = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot crit = Mem(93, 900);
            MemorySnapshot normal = Mem(50, 7000);
            p.Evaluate(t, normal, cfg, false, null);
            TriggerDecision d = p.Evaluate(t.AddSeconds(1), crit, cfg, false, null);
            Assert(d != null && d.Level == CleanLevel.Deep && d.Pressure == PressureLevel.Critical, "临界应触发深度整理");
            Assert(d.Reason.StartsWith("临界："), "临界原因应有前缀");
            DateTime t1 = t.AddSeconds(2);
            p.RecordClean(t1, Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, crit), cfg, false);
            Assert(p.BackoffLevel == 1, "临界未缓解应退避 1");
            Assert(p.Evaluate(t1.AddSeconds(119), crit, cfg, false, null) == null, "临界冷却 120 秒内不应触发");
            d = p.Evaluate(t1.AddSeconds(120), crit, cfg, false, null);
            Assert(d != null && d.Level == CleanLevel.Deep, "临界 120 秒后应重试");
            DateTime t2 = t1.AddSeconds(120);
            p.RecordClean(t2, Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, crit), cfg, false);
            Assert(p.BackoffLevel == 2, "临界未缓解应退避 2");
            Assert(p.Evaluate(t2.AddSeconds(239), crit, cfg, false, null) == null, "临界退避 240 秒内不应触发");
            d = p.Evaluate(t2.AddSeconds(240), crit, cfg, false, null);
            Assert(d != null, "临界 240 秒后应重试");
            DateTime t3 = t2.AddSeconds(240);
            p.RecordClean(t3, Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, crit), cfg, false);
            Assert(p.BackoffLevel == 3, "退避应升到 3");
            Assert(p.Evaluate(t3.AddSeconds(479), crit, cfg, false, null) == null, "退避 480 秒内不应触发");
            d = p.Evaluate(t3.AddSeconds(480), crit, cfg, false, null);
            Assert(d != null, "退避 480 秒后应重试");
            DateTime t4 = t3.AddSeconds(480);
            p.RecordClean(t4, Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, crit), cfg, false);
            Assert(p.BackoffLevel == 3, "退避级别应封顶为 3");
            Assert(p.Evaluate(t4.AddSeconds(479), crit, cfg, false, null) == null, "封顶后仍在 480 秒冷却内");
            d = p.Evaluate(t4.AddSeconds(480), crit, cfg, false, null);
            Assert(d != null, "封顶冷却结束后应重试");
            p.RecordClean(t4.AddSeconds(481), Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, normal), cfg, false);
            Assert(p.BackoffLevel == 0, "临界解除后退避应归零");
        }

        private static void TestIntervalMode()
        {
            AppConfig cfg = BaseCfg();
            cfg.TriggerMode = "interval";
            cfg.OfficeIntervalMinutes = 10;
            TriggerPolicy p = new TriggerPolicy();
            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot normal = Mem(60, 6000);
            MemorySnapshot high = Mem(86, 2200);
            MemorySnapshot crit = Mem(93, 900);
            Assert(p.Evaluate(t0, normal, cfg, false, null) == null, "初始化时不应触发");
            Assert(p.Evaluate(t0.AddSeconds(5), high, cfg, false, null) == null, "固定周期模式普通高占用不应立刻触发");
            TriggerDecision d = p.Evaluate(t0.AddMinutes(10), normal, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Schedule && d.Level == CleanLevel.Deep, "固定周期到点应触发深度整理");
            Assert(d.Reason.Contains("10 分钟"), "固定周期原因应包含周期");
            DateTime due = t0.AddMinutes(10);
            p.RecordClean(due, Result(CleanTrigger.Schedule, CleanLevel.Light, normal, normal), cfg, false);
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == due.AddMinutes(10), "下一次周期应为 10 分钟后");
            d = p.Evaluate(due.AddSeconds(10), crit, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold && d.Level == CleanLevel.Deep, "固定周期模式下临界仍应立即深度处理");
            p.RecordClean(due.AddSeconds(11), Result(CleanTrigger.Threshold, CleanLevel.Deep, crit, normal), cfg, false);
            d = p.Evaluate(due.AddSeconds(20), high, cfg, false, null);
            Assert(d == null, "固定周期模式下整理后的普通高占用不应立刻触发");
        }

        private static void TestPreGame()
        {
            AppConfig cfg = BaseCfg();
            TriggerPolicy p = new TriggerPolicy();
            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot normal = Mem(55, 6000);
            MemorySnapshot crit = Mem(93, 900);
            Assert(p.Evaluate(t0, normal, cfg, false, null) == null, "办公模式初始化");
            TriggerDecision d = p.Evaluate(t0.AddSeconds(10), normal, cfg, true, "nightreign");
            Assert(d != null && d.Trigger == CleanTrigger.PreGame && d.Level == CleanLevel.Deep, "游戏启动应触发深度预清理");
            Assert(d.Reason.Contains("nightreign"), "预清理原因应包含游戏名");
            DateTime tg = t0.AddSeconds(10);
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == tg.AddMinutes(5), "游戏模式应安排 5 分钟后周期检查");
            p.RecordClean(tg.AddSeconds(1), Result(CleanTrigger.PreGame, CleanLevel.Deep, normal, normal), cfg, true);
            Assert(p.Evaluate(tg.AddSeconds(2), normal, cfg, true, "nightreign") == null, "预清理后不应重复预清理");
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == tg.AddSeconds(1).AddMinutes(5), "预清理后周期应重排");

            AppConfig noPre = BaseCfg();
            noPre.PreGameClean = false;
            TriggerPolicy p2 = new TriggerPolicy();
            p2.Evaluate(t0, normal, noPre, false, null);
            Assert(p2.Evaluate(t0.AddSeconds(10), normal, noPre, true, "nightreign") == null, "关闭预清理后不应触发预清理");
            Assert(p2.NextScheduledCheckUtc.HasValue && p2.NextScheduledCheckUtc.Value == t0.AddSeconds(10).AddMinutes(5), "游戏模式切换后仍应重排周期");

            AppConfig manualCfg = BaseCfg();
            TriggerPolicy p3 = new TriggerPolicy();
            p3.Evaluate(t0, normal, manualCfg, false, null);
            TriggerDecision dm = p3.Evaluate(t0.AddSeconds(5), normal, manualCfg, true, null);
            Assert(dm != null && dm.Trigger == CleanTrigger.PreGame && dm.Reason.Contains("已开启游戏模式"), "手动游戏模式应触发预清理");
            TriggerPolicy p4 = new TriggerPolicy();
            p4.Evaluate(t0, normal, manualCfg, true, "nightreign");
            TriggerDecision dc = p4.Evaluate(t0.AddSeconds(5), crit, manualCfg, true, "r5apex");
            Assert(dc != null && dc.Trigger == CleanTrigger.PreGame && dc.Level == CleanLevel.Deep, "游戏切换且临界时应深度预清理");
            Assert(dc.Reason.Contains("r5apex"), "游戏切换原因应包含新游戏名");
        }

        private static void TestScheduleAndPause()
        {
            AppConfig cfg = BaseCfg();
            cfg.OfficeIntervalMinutes = 10;
            TriggerPolicy p = new TriggerPolicy();
            DateTime t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot normal = Mem(55, 6500);
            MemorySnapshot high = Mem(82, 3000);
            MemorySnapshot crit = Mem(93, 900);
            p.Evaluate(t0, normal, cfg, false, null);
            Assert(p.Evaluate(t0.AddMinutes(10), normal, cfg, false, null) == null, "smart 周期复查在正常时不应整理");
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == t0.AddMinutes(20), "跳过后周期应顺延 10 分钟");
            TriggerDecision d = p.Evaluate(t0.AddMinutes(20), high, cfg, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold, "高占用时阈值应优先于周期");

            // Change interval dynamically.
            AppConfig cfg20 = cfg.Clone();
            cfg20.OfficeIntervalMinutes = 20;
            TriggerPolicy p2 = new TriggerPolicy();
            p2.Evaluate(t0, normal, cfg, false, null);
            Assert(p2.Evaluate(t0.AddMinutes(1), normal, cfg20, false, null) == null, "修改周期时不应立即整理");
            Assert(p2.NextScheduledCheckUtc.HasValue && p2.NextScheduledCheckUtc.Value == t0.AddMinutes(21), "周期修改后应重排为 20 分钟");

            // Pause and resume.
            AppConfig paused = cfg.Clone();
            paused.AutoGuard = false;
            Assert(p.Evaluate(t0.AddMinutes(21), high, paused, false, null) == null, "暂停时不应自动触发");
            Assert(!p.NextScheduledCheckUtc.HasValue, "暂停时下一次周期应为空");
            Assert(p.Evaluate(t0.AddMinutes(22), high, paused, false, null) == null, "暂停期间即使高占用也不应触发");
            AppConfig resumed = cfg.Clone();
            Assert(p.Evaluate(t0.AddMinutes(23), normal, resumed, false, null) == null, "恢复后正常内存不应立刻整理");
            Assert(p.NextScheduledCheckUtc.HasValue && p.NextScheduledCheckUtc.Value == t0.AddMinutes(33), "恢复后应重新安排周期");
            d = p.Evaluate(t0.AddMinutes(23).AddSeconds(1), crit, resumed, false, null);
            Assert(d != null && d.Trigger == CleanTrigger.Threshold && d.Level == CleanLevel.Deep, "恢复后临界应立即触发");

            // Schedule due while threshold cooldown active should wait for cooldown.
            AppConfig c1 = BaseCfg();
            c1.OfficeIntervalMinutes = 1;
            c1.ThresholdCooldownSeconds = 120;
            TriggerPolicy p3 = new TriggerPolicy();
            DateTime x = new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc);
            p3.Evaluate(x, normal, c1, false, null);
            TriggerDecision d3 = p3.Evaluate(x.AddSeconds(1), high, c1, false, null);
            Assert(d3 != null && d3.Trigger == CleanTrigger.Threshold, "高占用阈值触发");
            DateTime tc = x.AddSeconds(2);
            p3.RecordClean(tc, Result(CleanTrigger.Threshold, CleanLevel.Light, high, high), c1, false);
            // next scheduled = tc + 1 min; threshold cooldown = 240 s (backoff 1).
            DateTime due = tc.AddSeconds(60);
            Assert(p3.Evaluate(due, high, c1, false, null) == null, "冷却期间到点的周期复查应等待冷却");
            Assert(p3.NextScheduledCheckUtc.HasValue && p3.NextScheduledCheckUtc.Value == tc.AddSeconds(240), "周期复查应推迟到冷却结束");
            TriggerDecision d4 = p3.Evaluate(tc.AddSeconds(240), high, c1, false, null);
            Assert(d4 != null && d4.Trigger == CleanTrigger.Threshold, "冷却结束后应由阈值逻辑触发");
        }

        private static ProcessEntry Proc(int id, string name, long wsMb)
        {
            ProcessEntry p = new ProcessEntry();
            p.Id = id;
            p.Name = name;
            p.WorkingSetBytes = wsMb * 1024L * 1024L;
            p.PrivateBytes = wsMb * 1024L * 1024L / 2;
            return p;
        }

        private static string Ids(ProcessPlan plan)
        {
            List<string> ids = new List<string>();
            foreach (ProcessEntry p in plan.Targets) ids.Add(p.Id.ToString(CultureInfo.InvariantCulture));
            return string.Join(",", ids.ToArray());
        }

        private static void TestProcessSelector()
        {
            AppConfig cfg = BaseCfg();
            List<ProcessEntry> procs = new List<ProcessEntry>();
            procs.Add(Proc(10, "System", 50));
            procs.Add(Proc(100, "MemGuard", 30));
            procs.Add(Proc(200, "nightreign", 5000));
            procs.Add(Proc(300, "explorer", 400));
            procs.Add(Proc(400, "chrome", 600));
            procs.Add(Proc(500, "QQ", 200));
            procs.Add(Proc(600, "tiny", 30));
            procs.Add(Proc(700, "docapp", 250));
            procs.Add(Proc(800, "foo", 300));
            procs.Add(Proc(900, "helper", 150));
            cfg.ExtraExcluded = new string[] { "foo" };

            // Light office, chrome is foreground.
            ProcessPlan light = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Light, false, 400, 100);
            Assert(Ids(light) == "700,500,900", "轻量办公候选错误：" + Ids(light));
            // Deep office, allow games? default false, chrome foreground, explorer shell allowed in deep office.
            ProcessPlan deepOffice = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Deep, false, 400, 100);
            Assert(Ids(deepOffice) == "400,300,700,500,900", "深度办公候选错误：" + Ids(deepOffice));
            // Deep office with game trimming enabled (foreground is game in game mode).
            AppConfig allow = cfg.Clone();
            allow.AllowTrimGameProcesses = true;
            ProcessPlan deepGame = ProcessSelector.BuildPlan(procs, allow, CleanLevel.Deep, true, 200, 100);
            Assert(Ids(deepGame) == "200,400,700,500,900", "深度游戏模式（允许整理游戏）候选错误：" + Ids(deepGame));
            // Deep game default: game protected, foreground anything else skipped, shell skipped.
            ProcessPlan deepGameDefault = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Deep, true, 400, 100);
            Assert(Ids(deepGameDefault) == "700,500,900", "深度游戏模式默认候选错误：" + Ids(deepGameDefault));
            // Light game mode: game is foreground, shell skipped, game skipped, background 600 qualifies because it is not foreground.
            ProcessPlan lightGame = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Light, true, 200, 100);
            Assert(Ids(lightGame) == "400,700,500,900", "轻量游戏模式候选错误：" + Ids(lightGame));
            // Foreground non-game in deep game mode must be skipped.
            ProcessPlan deepGameFg = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Deep, true, 400, 100);
            Assert(Ids(deepGameFg) == "700,500,900", "游戏模式深度整理应跳过前台非游戏进程：" + Ids(deepGameFg));
            // Own pid excluded regardless.
            ProcessPlan own = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Deep, false, 0, 700);
            Assert(Ids(own).IndexOf("700") < 0, "自身进程必须排除");
            // Deep min working set 50 excludes tiny (30MB).
            Assert(Ids(deepOffice).IndexOf("600") < 0, "小于深度工作集阈值的进程不应整理");
        }

        private static void TestProcessPolicy()
        {
            AppConfig cfg = BaseCfg();
            Assert(ProcessPolicy.IsGameName("NightReign", cfg), "NightReign 识别失败");
            Assert(ProcessPolicy.IsGameName("nightreign.exe", cfg), "带 .exe 的游戏名识别失败");
            Assert(ProcessPolicy.IsGameName("r5apex_dx12", cfg), "Apex DX12 识别失败");
            Assert(!ProcessPolicy.IsGameName("notnightreign", cfg), "游戏名不应子串误匹配");
            Assert(ProcessPolicy.IsAlwaysProtected("System", cfg) && ProcessPolicy.IsAlwaysProtected("csrss", cfg) && ProcessPolicy.IsAlwaysProtected("audiodg", cfg), "关键系统/音频进程必须保护");
            Assert(ProcessPolicy.IsAlwaysProtected("EasyAntiCheat", cfg) && ProcessPolicy.IsAlwaysProtected("EasyAntiCheat_EOS", cfg) && ProcessPolicy.IsAlwaysProtected("BEService", cfg) && ProcessPolicy.IsAlwaysProtected("vgc", cfg), "反作弊进程必须保护");
            Assert(ProcessPolicy.IsAlwaysProtected("MemGuard", cfg) && ProcessPolicy.IsAlwaysProtected("memguardcli", cfg), "自身进程必须保护");
            Assert(ProcessPolicy.IsAlwaysProtected("ctfmon", cfg) && ProcessPolicy.IsAlwaysProtected("TextInputHost", cfg), "输入法/输入体验进程应保护");
            Assert(ProcessPolicy.IsAlwaysProtected("HipsDaemon", cfg) && ProcessPolicy.IsAlwaysProtected("GameMon64.des", cfg) && ProcessPolicy.IsAlwaysProtected("BEService_x64", cfg), "安全软件/反作弊新名单应保护");
            Assert(ProcessPolicy.IsAlwaysProtected("GameBar", cfg) && ProcessPolicy.IsAlwaysProtected("Steam", cfg), "GameBar/游戏平台主进程应保护");
            Assert(ProcessPolicy.IsAlwaysProtected("ModEngine3", cfg) && ProcessPolicy.IsAlwaysProtected("me3", cfg), "黑夜君临模组辅助进程应保护");
            Assert(!ProcessPolicy.IsAlwaysProtected("chrome", cfg) && !ProcessPolicy.IsAlwaysProtected("QQ", cfg), "浏览器/聊天大户不应固定保护");
            Assert(!ProcessPolicy.IsAlwaysProtected("explorer", cfg) && ProcessPolicy.IsShellProcess("explorer"), "explorer 应为 shell 而非永久保护");
            Assert(ProcessPolicy.IsShellProcess("StartMenuExperienceHost") && !ProcessPolicy.IsShellProcess("chrome"), "Shell 名单错误");
            Assert(ProcessPolicy.IsProtectedForDisplay("nightreign", cfg, true), "默认游戏应显示为受保护");
            cfg.AllowTrimGameProcesses = true;
            Assert(!ProcessPolicy.IsProtectedForDisplay("nightreign", cfg, true), "允许整理游戏时不再标记受保护");
            Assert(ProcessPolicy.IsProtectedForDisplay("csrss", cfg, false), "系统关键进程仍受保护");
            cfg.ExtraExcluded = new string[] { "My App" };
            Assert(ProcessPolicy.IsAlwaysProtected("my app", cfg), "自定义排除名单（含空格）失败");
        }


        private static void TestNightreignProfile()
        {
            Assert(NightreignProfile.IsFamily("nightreign") && NightreignProfile.IsFamily("NightReign.exe"), "nightreign 家族识别失败");
            Assert(NightreignProfile.IsFamily("nightreign_hajimi") && NightreignProfile.IsFamily("hajimi-loader") && NightreignProfile.IsFamily("MyHajimiMod"), "hajimi/nightreign 变体识别失败");
            Assert(!NightreignProfile.IsFamily("eldenring") && !NightreignProfile.IsFamily("r5apex") && !NightreignProfile.IsFamily("notnightreign"), "非夜之君临进程不应误判");
            AppConfig cfg = BaseCfg();
            Assert(cfg.GameThresholdPercent == 84, "16GB 默认游戏阈值应为 84");
            AppConfig p = NightreignProfile.PolicyConfig(cfg, "nightreign");
            Assert(p.GameThresholdPercent == 80, "夜之君临专项应把 84% 下调到 80%");
            Assert(cfg.GameThresholdPercent == 84, "专项不得修改基础配置");
            Assert(NightreignProfile.PolicyConfig(cfg, "hajimi-mod").GameThresholdPercent == 80, "hajimi 变体应套用专项");
            Assert(object.ReferenceEquals(NightreignProfile.PolicyConfig(cfg, "r5apex"), cfg), "Apex 不应套用夜之君临阈值");
            AppConfig low = BaseCfg();
            low.GameThresholdPercent = 78;
            Assert(NightreignProfile.PolicyConfig(low, "nightreign").GameThresholdPercent == 74, "8GB 档 78% 应下调到 74%");
            AppConfig floor = BaseCfg();
            floor.GameThresholdPercent = 50;
            Assert(NightreignProfile.PolicyConfig(floor, "nightreign").GameThresholdPercent == 50, "专项阈值不得低于 50%");
            Assert(ProcessPolicy.IsGameName("hajimi_loader", cfg) && ProcessPolicy.IsGameName("nightreign_modded", cfg), "hajimi/nightreign 变体应自动作为游戏保护");
            Assert(ProcessPolicy.IsProtectedForDisplay("hajimi_loader", cfg, true), "hajimi 辅助进程默认应显示受保护");
            Assert(ProcessPolicy.IsAlwaysProtected("hajimi_helper", cfg), "hajimi 辅助进程应永不整理（即使允许整理游戏）");
            Assert(NightreignProfile.Prefix("检测到游戏").StartsWith("黑夜君临专项："), "专项日志前缀错误");
            Assert(NightreignProfile.Prefix(NightreignProfile.Prefix("x")) == "黑夜君临专项：x", "专项前缀不应重复");
        }


        private static void TestAppWideOptimization()
        {
            AppConfig cfg = BaseCfg();
            Assert(AppProfileRules.ProfileId("r5apex_dx12") == "apex" && AppProfileRules.ProfileId("minecraft") == "minecraft" && AppProfileRules.ProfileId("nightreign") == "nightreign", "多游戏专项识别失败");
            Assert(AppProfileRules.PolicyConfig(cfg, "r5apex").GameThresholdPercent == 81, "Apex 专项阈值应为 84-3=81");
            Assert(AppProfileRules.PolicyConfig(cfg, "minecraft").GameThresholdPercent == 81, "我的世界专项阈值应为 84-3=81");
            Assert(AppProfileRules.PolicyConfig(cfg, "nightreign").GameThresholdPercent == 80, "黑夜君临专项阈值应为 84-4=80");
            AppConfig cs2Cfg = AppProfileRules.PolicyConfig(cfg, "cs2");
            Assert(object.ReferenceEquals(cs2Cfg, cfg), "未支持游戏不应改阈值");
            Assert(AppProfileRules.PregameDeep("r5apex") && AppProfileRules.PregameDeep("minecraft") && !AppProfileRules.PregameDeep("cs2"), "预清理升级规则错误");
            Assert(AppProfileRules.PrefixReason("r5apex", "x").StartsWith("Apex 专项：") && AppProfileRules.PrefixReason("minecraft", "x").StartsWith("我的世界专项："), "专项日志前缀错误");
            Assert(ProcessPolicy.IsFocusApp("wps", cfg) && ProcessPolicy.IsFocusApp("et", cfg) && ProcessPolicy.IsFocusApp("acad", cfg), "WPS/AutoCAD 应默认属于重点应用");
            Assert(!ProcessPolicy.IsFocusApp("chrome", cfg) && !ProcessPolicy.IsFocusApp("QQ", cfg), "浏览器/聊天不应默认重点整理");

            // Focus apps >=50MB qualify for Light even when below the generic 120MB threshold; other small apps still skip.
            List<ProcessEntry> procs = new List<ProcessEntry>();
            procs.Add(Proc(11, "et", 60));
            procs.Add(Proc(12, "chrome", 60));
            procs.Add(Proc(13, "acad", 150));
            ProcessPlan focusPlan = ProcessSelector.BuildPlan(procs, cfg, CleanLevel.Light, false, 0, 1);
            Assert(Ids(focusPlan) == "13,11", "重点应用轻量候选错误：" + Ids(focusPlan));

            // Scheduled focus maintenance: smart mode, Normal memory, due time, focus app running -> Light schedule.
            TriggerPolicy fp = new TriggerPolicy();
            DateTime t0 = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc);
            MemorySnapshot normal = Mem(55, 6500);
            fp.Evaluate(t0, normal, cfg, false, null);
            Assert(fp.Evaluate(t0.AddMinutes(9), normal, cfg, false, null, true) == null, "未到周期不应因重点应用触发");
            TriggerDecision fd = fp.Evaluate(t0.AddMinutes(10), normal, cfg, false, null, true);
            Assert(fd != null && fd.Trigger == CleanTrigger.Schedule && fd.Level == CleanLevel.Deep, "到周期且重点应用运行应触发深度维护（自动=一键轻松同级）");
            Assert(fd.Reason.Contains("重点应用"), "重点应用维护原因缺失");
            TriggerPolicy fn = new TriggerPolicy();
            fn.Evaluate(t0, normal, cfg, false, null);
            Assert(fn.Evaluate(t0.AddMinutes(10), normal, cfg, false, null, false) == null, "无重点应用且内存正常时仍应跳过");

            // Dynamic protection (Minecraft Java PID) blocks cleanup and is cleared properly.
            DynamicProtection.Set(new int[] { 4242 });
            Assert(DynamicProtection.IsProtected(4242) && !DynamicProtection.IsProtected(4243), "动态保护集合错误");
            List<ProcessEntry> dyn = new List<ProcessEntry>();
            dyn.Add(Proc(4242, "javaw", 900));
            ProcessPlan dp = ProcessSelector.BuildPlan(dyn, cfg, CleanLevel.Deep, false, 0, 1);
            Assert(dp.Targets.Count == 0, "动态保护的 Java 游戏进程不得被整理");
            DynamicProtection.Set(null);
            Assert(!DynamicProtection.IsProtected(4242), "动态保护应可清空");

            // LeakMonitor synthetic growth test.
            LeakMonitor lm = new LeakMonitor();
            DateTime l0 = new DateTime(2026, 3, 1, 1, 0, 0, DateTimeKind.Utc);
            List<ProcessEntry> p1 = new List<ProcessEntry>();
            ProcessEntry w = Proc(77, "wps", 100);
            w.PrivateBytes = 400L * 1024 * 1024;
            p1.Add(w);
            Assert(lm.Observe(p1, cfg, l0).Length == 0, "首次采样不应告警");
            w.PrivateBytes = 600L * 1024 * 1024;
            Assert(lm.Observe(p1, cfg, l0.AddMinutes(1)).Length == 0, "时间不足不应告警");
            w.PrivateBytes = 780L * 1024 * 1024;
            string[] warns = lm.Observe(p1, cfg, l0.AddMinutes(4));
            Assert(warns.Length == 1 && warns[0].Contains("WPS") || (warns.Length == 1 && warns[0].Contains("wps")), "重点应用增长应产生泄漏告警");
            Assert(warns[0].Contains("无法释放") && warns[0].Contains("重启"), "泄漏告警应包含诚实建议");
            Assert(lm.Observe(p1, cfg, l0.AddMinutes(5)).Length == 0, "告警后不应每 tick 重复");
            w.PrivateBytes = 300L * 1024 * 1024;
            lm.Observe(p1, cfg, l0.AddMinutes(6));

            // JVM integration: command-line audit, heap-info parser and thread-growth warning.
            int jxmx, jxms; string jgc; bool jagent, jmc;
            JvmInspector.ParseJvmArgs("java -Xms1G -Xmx12G -XX:+UseZGC -javaagent:C:\\x\\MemGuardJvmAgent.jar -cp x net.minecraft.client.main.Main", out jxmx, out jxms, out jgc, out jagent, out jmc);
            Assert(jxmx == 12288 && jxms == 1024 && jgc == "ZGC" && jagent && jmc, "JVM 启动参数解析错误");
            Assert(JvmInspector.ParseSizeMB("8G") == 8192 && JvmInspector.ParseSizeMB("512M") == 512, "JVM 大小解析错误");
            JvmProcessInfo jinfo = new JvmProcessInfo();
            jinfo.XmxMB = 12288; jinfo.XmsMB = 12288; jinfo.GcName = "ZGC"; jinfo.IsMinecraft = true;
            JvmInspector.Audit(jinfo, 16L * 1024 * 1024 * 1024);
            Assert(jinfo.Notes.Count >= 1 && jinfo.Notes[0].Contains("最大堆") && jinfo.Notes[0].Contains("建议"), "JVM 过大堆应给出建议");
            JvmProcessInfo jok = new JvmProcessInfo();
            jok.XmxMB = 8192; JvmInspector.Audit(jok, 16L * 1024 * 1024 * 1024);
            Assert(jok.Notes.Count == 0, "合理 -Xmx 不应误报");
            long hu, hc, hm;
            Assert(JvmInspector.ParseHeapInfo("garbage-first heap   total 144384K, used 62786K [0x0, 0x1)", 256, out hu, out hc, out hm) && hu == 61 && hc == 141 && hm == 256, "G1 堆信息解析错误");
            Assert(JvmInspector.ParseHeapInfo("ZHeap           used 70M, capacity 464M, max capacity 512M", 512, out hu, out hc, out hm) && hu == 70 && hc == 464 && hm == 512, "ZGC 堆信息解析错误");
            LeakMonitor tm = new LeakMonitor();
            List<ProcessEntry> tp = new List<ProcessEntry>();
            ProcessEntry tw = Proc(88, "someapp", 100);
            tw.PrivateBytes = 60L * 1024 * 1024; tw.ThreadCount = 20; tp.Add(tw);
            Assert(tm.Observe(tp, cfg, l0).Length == 0, "线程首次采样不应告警");
            tw.ThreadCount = 24;
            Assert(tm.Observe(tp, cfg, l0.AddMinutes(1)).Length == 0, "线程小幅波动不应告警");
            tw.ThreadCount = 48;
            string[] twarns = tm.Observe(tp, cfg, l0.AddMinutes(4));
            Assert(twarns.Length == 1 && twarns[0].Contains("线程持续增长") && twarns[0].Contains("重启"), "线程持续增长应告警");

            // v1.4.0: update checker pure functions + manual update semantics, and creator/streaming protection.
            Assert(UpdateChecker.IsNewerVersion("v1.5.0", "1.4.0"), "较新版本应可识别（v1.5.0 > 1.4.0）");
            Assert(!UpdateChecker.IsNewerVersion("v1.4.0", "1.4.0") && !UpdateChecker.IsNewerVersion("1.4", "1.4.0"), "相同版本不应提示更新");
            Assert(UpdateChecker.IsNewerVersion("v1.10.0", "1.9.9"), "版本号应按数字比较（1.10.0 > 1.9.9）");
            Assert(UpdateChecker.NormalizeVersion("v1.4.0-rc1") == "1.4.0" && UpdateChecker.CompareVersions("1.4.0", "v1.4.0") == 0, "版本规范化错误");
            UpdateCheckResult ur = new UpdateCheckResult(); ur.Success = true; ur.HasUpdate = true; ur.CurrentVersion = "1.4.0"; ur.LatestVersion = "1.5.0"; ur.ReleaseUrl = "https://github.com/Leroes39/MemGuard/releases/tag/v1.5.0";
            Assert(UpdateChecker.FormatStatus(ur).Contains("发现新版本 v1.5.0") && UpdateChecker.FormatStatus(ur).Contains(ur.ReleaseUrl), "有新版本提示应包含版本号和下载页");
            ur.HasUpdate = false; Assert(UpdateChecker.FormatStatus(ur).Contains("已是最新版本"), "无更新应提示已是最新版本");
            UpdateCheckResult uf = new UpdateCheckResult(); uf.Success = false; uf.Error = "连接 GitHub 超时";
            Assert(UpdateChecker.FormatStatus(uf).Contains("检测更新失败") && UpdateChecker.FormatStatus(uf).Contains("项目地址"), "检测失败应提示原因与手动入口");
            Assert(UpdateChecker.ProjectUrl == "https://github.com/Leroes39/MemGuard", "项目地址常量错误");
            string sampleBody = "intro\n\n### v9.9.9 更新内容\n\n- **新增更新弹窗**：展示简洁日志\n- 修复 --check-update 问题\n\n### 下载\n- MemGuard_v9.9.9_portable.zip";
            string sampleSummary = UpdateChecker.BuildReleaseSummary(sampleBody);
            Assert(sampleSummary.StartsWith("• ") && sampleSummary.Contains("新增更新弹窗") && sampleSummary.Contains("修复 --check-update 问题") && !sampleSummary.Contains("MemGuard_v9.9.9"), "更新摘要应提取简洁更新内容");
            Assert(UpdateChecker.BuildReleaseSummary("").Length == 0, "空 Release 说明应返回空摘要");
            var payload = new Dictionary<string, object>();
            payload["tag_name"] = "v9.9.9";
            payload["name"] = "v9.9.9";
            payload["html_url"] = "https://github.com/Leroes39/MemGuard/releases/tag/v9.9.9";
            payload["body"] = sampleBody;
            var asset = new Dictionary<string, object>();
            asset["name"] = "MemGuard_v9.9.9_portable.zip";
            asset["browser_download_url"] = "https://github.com/Leroes39/MemGuard/releases/download/v9.9.9/MemGuard_v9.9.9_portable.zip";
            var setupAsset = new Dictionary<string, object>();
            setupAsset["name"] = "MemGuard_v9.9.9_Setup.exe";
            setupAsset["browser_download_url"] = "https://github.com/Leroes39/MemGuard/releases/download/v9.9.9/MemGuard_v9.9.9_Setup.exe";
            setupAsset["digest"] = "sha256:0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
            payload["assets"] = new object[] { asset, setupAsset };
            string sampleJson = new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(payload);
            UpdateCheckResult parsed = UpdateChecker.ParseReleaseJson(sampleJson, "1.4.2");
            Assert(parsed.Success && parsed.HasUpdate && parsed.LatestVersion == "9.9.9", "Release JSON 解析版本失败");
            Assert(parsed.DownloadUrl == "https://github.com/Leroes39/MemGuard/releases/download/v9.9.9/MemGuard_v9.9.9_Setup.exe" && parsed.DownloadName == "MemGuard_v9.9.9_Setup.exe" && parsed.IsInstaller, "Release JSON 应优先选择安装包资产");
            Assert(parsed.DownloadSha256 == "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef", "Release JSON 应解析安装包 SHA256");
            Assert(parsed.ReleaseSummary.Contains("新增更新弹窗") && parsed.ReleaseSummary.Contains("修复 --check-update 问题"), "Release JSON 应携带简洁更新日志");
            payload["assets"] = new object[] { asset };
            UpdateCheckResult legacy = UpdateChecker.ParseReleaseJson(new System.Web.Script.Serialization.JavaScriptSerializer().Serialize(payload), "1.4.2");
            Assert(legacy.DownloadName == "MemGuard_v9.9.9_portable.zip" && !legacy.IsInstaller, "旧版仅有便携 ZIP 时应回退到 ZIP");
            Assert(UpdateChecker.BuildDirectDownloadUrl("v9.9.9") == "https://github.com/Leroes39/MemGuard/releases/download/v9.9.9/MemGuard_v9.9.9_Setup.exe", "直链构造规则错误");
            Assert(UpdateChecker.BuildDirectDownloadUrl("bad/tag") == UpdateChecker.ReleasesUrl, "非法 tag 不应拼接直链");

            Assert(ProcessPolicy.IsAlwaysProtected("obs64", cfg) && ProcessPolicy.IsAlwaysProtected("Livehime", cfg) && ProcessPolicy.IsAlwaysProtected("Unity.exe", cfg) && ProcessPolicy.IsAlwaysProtected("UE4Editor", cfg) && ProcessPolicy.IsAlwaysProtected("JianyingPro", cfg) && ProcessPolicy.IsAlwaysProtected("blender", cfg), "直播/创作软件应默认不被整理");
            Assert(!ProcessPolicy.IsAlwaysProtected("notepad", cfg), "普通应用不应被误保护");
            Assert(ProcessPolicy.IsAlwaysProtected("ChatGPT", cfg) && ProcessPolicy.IsAlwaysProtected("Ollama", cfg) && ProcessPolicy.IsAlwaysProtected("Cursor.exe", cfg) && ProcessPolicy.IsAlwaysProtected("Doubao", cfg) && ProcessPolicy.IsAlwaysProtected("ComfyUI", cfg), "AI 客户端/本地模型工具应默认不被整理");
            Assert(ProcessPolicy.IsAlwaysProtected("LM Studio.exe", cfg) && ProcessPolicy.IsAlwaysProtected("Cherry Studio.exe", cfg) && ProcessPolicy.IsAlwaysProtected("Open WebUI.exe", cfg) && ProcessPolicy.IsAlwaysProtected("RPG Maker MV.exe", cfg), "带空格的 AI/创作应用名也应命中保护");
            Assert(!ProcessPolicy.IsAiToolApp("ImageGlass") && !ProcessPolicy.IsAiToolApp("Janus") && !ProcessPolicy.IsAiToolApp("vllmbench"), "短 AI 前缀不应误伤无关应用");
            Assert(ProcessPolicy.IsAiToolApp("cherry-studio") && !ProcessPolicy.IsAiToolApp("chrome") && !ProcessPolicy.IsCreatorOrStreamingApp("notepad"), "AI/创作保护匹配不应泛化到浏览器或普通应用");
        }

        private static void TestTaskXml()
        {
            string exe = @"C:\Program Files\Mem & Guard\MemGuard.exe";
            string xml = SystemIntegration.BuildTaskXml(exe);
            Assert(xml.Contains("<RunLevel>HighestAvailable</RunLevel>"), "任务未设置最高权限");
            Assert(xml.Contains("<LogonType>InteractiveToken</LogonType>"), "任务登录类型错误");
            Assert(xml.Contains("<Arguments>--minimized --elevated</Arguments>"), "任务参数错误");
            Assert(xml.Contains("--minimized --elevated"), "任务参数缺失");
            Assert(xml.Contains("&amp;"), "XML 特殊字符未转义");
            Assert(xml.Contains("<Command>C:\\Program Files\\Mem &amp; Guard\\MemGuard.exe</Command>"), "命令路径应无引号并完成 XML 转义");
            Assert(xml.Contains("<WorkingDirectory>C:\\Program Files\\Mem &amp; Guard</WorkingDirectory>"), "缺少工作目录");
            Assert(xml.Contains("<UserId>S-1-") || xml.Contains("<UserId>" + System.Security.Principal.WindowsIdentity.GetCurrent().User.Value + "</UserId>"), "UserId 应使用当前用户 SID");
            Assert(xml.Contains("<LogonTrigger>") && xml.Contains("PT20S"), "缺少登录触发器/延迟");
            Assert(xml.Contains("<ExecutionTimeLimit>PT0S</ExecutionTimeLimit>"), "任务不应被超时终止");
        }

        private static void TestLogger(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "logger");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, "test.log");
            Logger log = new Logger(path, 5000);
            for (int i = 0; i < 80; i++) log.Info("line-" + i.ToString(CultureInfo.InvariantCulture) + "-" + new string('x', 80));
            string[] tail = log.GetTail(5);
            Assert(tail.Length == 5 && tail[4].Contains("line-79-"), "日志尾部顺序错误");
            Assert(File.Exists(path), "日志文件未写出");
            Assert(File.Exists(path + ".old"), "超过大小后应轮转 .old");
            string[] all = log.GetTail(500);
            Assert(all.Length == 80, "环形缓存条数错误：" + all.Length);

            Logger reload = new Logger(path, 5000);
            string[] after = reload.GetTail(200);
            Assert(after.Length > 0 && after[after.Length - 1].Contains("line-"), "重新加载日志失败");
            Logger trim = new Logger(Path.Combine(dir, "trim.log"), 5000);
            trim.Info("a\r\nb");
            string[] one = trim.GetTail(1);
            Assert(one.Length == 1 && one[0].IndexOf('\n') < 0 && one[0].IndexOf('\r') < 0, "日志消息应压成单行");
        }

        private static void TestStats(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "stats");
            AppPaths.Initialize(dir);
            try { if (File.Exists(AppPaths.StatsFile)) File.Delete(AppPaths.StatsFile); } catch { }
            StatsData empty = StatsStore.Load();
            Assert(empty.ReleasedBytes == 0 && empty.CleanCount == 0 && empty.Date == StatsStore.TodayKey(), "初始统计错误");
            empty.ReleasedBytes = 123456789;
            empty.CleanCount = 7;
            StatsStore.Save(empty);
            StatsData loaded = StatsStore.Load();
            Assert(loaded.ReleasedBytes == 123456789 && loaded.CleanCount == 7 && loaded.Date == StatsStore.TodayKey(), "统计往返失败");
            File.WriteAllText(AppPaths.StatsFile, "{\"Date\":\"2000-01-01\",\"ReleasedBytes\":999,\"CleanCount\":99}", Encoding.UTF8);
            StatsData reset = StatsStore.Load();
            Assert(reset.Date == StatsStore.TodayKey() && reset.ReleasedBytes == 0 && reset.CleanCount == 0, "跨日统计应重置");
        }

        private static void TestAppPaths(string tempRoot)
        {
            string dir = Path.Combine(tempRoot, "paths", "nested");
            AppPaths.Initialize(dir);
            Assert(Path.GetFullPath(dir) == AppPaths.DataDir, "数据目录覆盖失败");
            Assert(AppPaths.ConfigFile.EndsWith("config.json") && AppPaths.LogFile.EndsWith("memguard.log"), "路径拼接错误");
            Assert(Directory.Exists(dir), "数据目录未创建");
            Assert(File.Exists(Path.Combine(dir, ".write-test-" + "x")) == false, "探测文件残留");
        }
    }
}
