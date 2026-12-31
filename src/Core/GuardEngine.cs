using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading;

namespace MemGuard.Core
{
    /// <summary>
    /// Public facade used by both UI and CLI. Monitoring/cleaning is serialized by _cleanLock;
    /// immutable GuardSnapshot objects are published under _stateLock for cheap, non-blocking UI reads.
    /// </summary>
    public sealed class GuardEngine : IDisposable
    {
        private const int MonitorPeriodMs = 1500;
        private readonly object _stateLock = new object();
        private readonly object _cleanLock = new object();
        private readonly Logger _log;
        private readonly MemoryCleaner _cleaner;
        private readonly TriggerPolicy _policy = new TriggerPolicy();
        private readonly LeakMonitor _leakMonitor = new LeakMonitor();
        private readonly Process _selfProcess = Process.GetCurrentProcess();
        private readonly DateTime _engineStartedUtc = DateTime.UtcNow;
        private DateTime _lastSelfTrimUtc = DateTime.MinValue;
        private readonly JvmWatch _jvmWatch = new JvmWatch();
        private readonly int _ownPid;
        private readonly DateTime _startedAtLocal;
        private AppConfig _config;
        private GuardSnapshot _snapshot;
        private StatsData _stats;
        private Timer _timer;
        private bool _started;
        private bool _disposed;
        private int _ticking;
        private DateTime _lastCommitWarningUtc = DateTime.MinValue;
        private DateTime _lastGameFootprintWarningUtc = DateTime.MinValue;
        private string _lastNightreignLogName;
        private string _lastFocusLogKey;
        private string _jvmNotice;
        private bool _modeLogInit;
        private bool _lastGameModeLogged;

        public GuardEngine()
        {
            AppPaths.Initialize();
            _ownPid = _selfProcess.Id;
            _startedAtLocal = DateTime.Now;
            _log = new Logger(AppPaths.LogFile);
            string notice;
            AppConfig cfg = ConfigStore.LoadOrCreate(out notice);
            cfg.Normalize();
            _config = cfg;
            _stats = StatsStore.Load();
            _cleaner = new MemoryCleaner(_log);

            MemorySnapshot mem = MemoryProbe.GetMemory();
            List<ProcessEntry> procs = ProcessCatalog.Snapshot();
            int fg = ProcessCatalog.GetForegroundProcessId();
            bool detected;
            bool gameMode;
            string active;
            ClassifyGames(procs, cfg, out detected, out gameMode, out active);

            _log.Info(string.Format(CultureInfo.InvariantCulture, "内存小憩（MemGuard）引擎就绪 | {0} | 物理内存 {1} | 管理员权限={2} | 数据目录={3}",
                OsInfo.GetFriendly(), TriggerPolicy.FormatGB(mem.TotalBytes), SystemIntegration.IsElevated ? "是" : "否", AppPaths.DataDir));
            if (!string.IsNullOrEmpty(notice)) _log.Warn(notice);
            _log.Info("当前策略：" + DescribeConfig(cfg));
            CheckCommitWarning(mem, DateTime.UtcNow);
            _snapshot = BuildSnapshot(DateTime.UtcNow, cfg, mem, procs, fg, detected, gameMode, active, false, null);
        }

        public GuardSnapshot Snapshot
        {
            get { lock (_stateLock) { return _snapshot; } }
        }

        public bool IsElevated { get { return SystemIntegration.IsElevated; } }
        public string DataDir { get { return AppPaths.DataDir; } }

        public void Start()
        {
            // Never run the first evaluation synchronously on the caller thread: UI startup must stay responsive even
            // when a cleanup is immediately due. The first tick fires on the timer thread after a short delay.
            lock (_stateLock)
            {
                if (_disposed || _started) return;
                _started = true;
                _timer = new Timer(TimerCallback, null, 80, MonitorPeriodMs);
            }
        }

        public void Stop()
        {
            lock (_stateLock)
            {
                _started = false;
                if (_timer != null)
                {
                    try { _timer.Dispose(); } catch { }
                    _timer = null;
                }
                if (_snapshot != null)
                {
                    GuardSnapshot copy = CopySnapshot(_snapshot);
                    copy.NextScheduledCheck = null;
                    _snapshot = copy;
                }
            }
        }

        public AppConfig GetConfig()
        {
            lock (_stateLock) { return _config.Clone(); }
        }

        /// <summary>Recommended defaults for this machine's RAM tier. UI "restore defaults" should use this.</summary>
        public AppConfig GetDefaultConfig()
        {
            AppConfig c = ConfigStore.CreateDefaultsForMachine(MemoryProbe.GetTotalPhysicalBytes());
            c.Normalize();
            return c;
        }

        public void ApplyConfig(AppConfig config)
        {
            if (config == null) throw new ArgumentNullException("config");
            AppConfig normalized = config.Clone();
            normalized.Normalize();
            string saveError = null;
            Timer timerToKick = null;
            lock (_stateLock)
            {
                if (_disposed) return;
                _config = normalized;
                try { ConfigStore.Save(normalized); }
                catch (Exception ex) { saveError = ex.Message; }
                if (_snapshot != null)
                {
                    GuardSnapshot s = CopySnapshot(_snapshot);
                    s.AutoGuard = normalized.AutoGuard;
                    s.ManualGameMode = normalized.ManualGameMode;
                    s.TriggerMode = normalized.TriggerMode;
                    s.IsGameMode = normalized.ManualGameMode || s.GameDetected;
                    if (!normalized.AutoGuard) s.NextScheduledCheck = null;
                    _snapshot = s;
                }
                timerToKick = _timer;
                if (timerToKick != null)
                {
                    try { timerToKick.Change(150, MonitorPeriodMs); } catch { }
                }
            }
            if (saveError != null) _log.Error("保存配置失败（本次设置仅在当前运行中生效）：" + saveError);
            _log.Info("设置已保存并生效：" + DescribeConfig(normalized));
        }

        public void SetAutoGuard(bool enabled)
        {
            AppConfig cfg = GetConfig();
            cfg.AutoGuard = enabled;
            ApplyConfig(cfg);
            _log.Info(enabled ? "自动守护已开启" : "自动守护已暂停（手动整理仍可使用）");
        }

        public void SetManualGameMode(bool enabled)
        {
            AppConfig cfg = GetConfig();
            cfg.ManualGameMode = enabled;
            ApplyConfig(cfg);
            _log.Info(enabled ? "手动游戏模式已开启" : "手动游戏模式已关闭");
        }

        /// <summary>Persists the startup auto-check preference. It only affects the next app launch; manual checks remain available.</summary>
        public void SetAutoUpdateCheck(bool enabled)
        {
            AppConfig cfg = GetConfig();
            if (cfg.AutoUpdateCheck == enabled) return;
            cfg.AutoUpdateCheck = enabled;
            ApplyConfig(cfg);
            _log.Info(enabled ? "已开启启动时自动检测更新（每次启动检测一次）" : "已关闭启动时自动检测更新（仍可手动检测）");
        }

        public string[] GetLogTail(int maxLines)
        {
            return _log.GetTail(maxLines);
        }

        /// <summary>Synchronous, thread-safe clean. Never throws; safe to call from a worker thread (not the UI thread).</summary>
        public CleanResult CleanNow(CleanLevel level, string reason)
        {
            string effectiveReason = string.IsNullOrEmpty(reason)
                ? (level == CleanLevel.Deep ? "手动优化" : "手动轻量整理")
                : reason;
            try
            {
                lock (_cleanLock)
                {
                    if (_disposed)
                    {
                        return MakeFailureResult(level, CleanTrigger.Manual, effectiveReason, MemoryProbe.GetMemory(), "引擎已关闭，无法整理");
                    }
                    AppConfig cfg;
                    lock (_stateLock) { cfg = _config; }
                    DateTime nowUtc = DateTime.UtcNow;
                    MemorySnapshot mem = MemoryProbe.GetMemory();
                    List<ProcessEntry> procs = ProcessCatalog.Snapshot();
                    int fg = ProcessCatalog.GetForegroundProcessId();
                    bool detected;
                    bool gameMode;
                    string active;
                    ClassifyGames(procs, cfg, out detected, out gameMode, out active);
                    return RunCleanLocked(cfg, level, CleanTrigger.Manual, effectiveReason, gameMode, active, mem, procs, fg, detected, nowUtc);
                }
            }
            catch (Exception ex)
            {
                try { _log.Error("手动整理异常：" + ex.Message); } catch { }
                try { ClearCleaningFlag(); } catch { }
                return MakeFailureResult(level, CleanTrigger.Manual, effectiveReason, MemoryProbe.GetMemory(), "手动整理异常：" + ex.Message);
            }
        }

        public void Dispose()
        {
            lock (_stateLock)
            {
                if (_disposed) return;
                _disposed = true;
                _started = false;
                if (_timer != null)
                {
                    try { _timer.Dispose(); } catch { }
                    _timer = null;
                }
            }
            // Wait for an in-flight clean to finish using our logger/state.
            try { lock (_cleanLock) { } } catch { }
            try { _selfProcess.Dispose(); } catch { }
        }

        private void TimerCallback(object state)
        {
            if (_disposed) return;
            if (Interlocked.Exchange(ref _ticking, 1) != 0) return;
            try
            {
                if (_disposed) return;
                Tick();
            }
            catch (Exception ex)
            {
                try { _log.Error("后台监测/整理异常：" + ex.Message); } catch { }
            }
            finally
            {
                Interlocked.Exchange(ref _ticking, 0);
            }
        }

        /// <summary>
        /// Keeps MemGuard\x27s own resident working set bounded (task-manager “Memory” column): after startup/clean spikes or
        /// when it exceeds ~56 MB (full working set), page our own private pages out. This does not trim other processes or
        /// change committed memory; it only avoids showing 70–90 MB for the tray utility right after launch/clean.
        /// </summary>
        private void TrimOwnWorkingSetIfNeeded(DateTime nowUtc, bool force)
        {
            try
            {
                double age = (nowUtc - _engineStartedUtc).TotalSeconds;
                double since = _lastSelfTrimUtc == DateTime.MinValue ? 9999.0 : (nowUtc - _lastSelfTrimUtc).TotalSeconds;
                double minInterval = age < 20.0 ? 2.0 : 12.0;
                if (!force && since < minInterval) return;
                try { _selfProcess.Refresh(); } catch (Exception) { }
                long ws = _selfProcess.WorkingSet64;
                if (ws < MemoryCleaner.SelfTrimWorkingSetThresholdBytes) return;
                if (MemoryCleaner.TrimOwnWorkingSet()) _lastSelfTrimUtc = nowUtc;
            }
            catch (Exception) { }
        }

        private void Tick()
        {
            lock (_cleanLock)
            {
                if (_disposed) return;
                AppConfig cfg;
                lock (_stateLock) { cfg = _config; }
                DateTime nowUtc = DateTime.UtcNow;
                MemorySnapshot mem = MemoryProbe.GetMemory();
                CheckCommitWarning(mem, nowUtc);
                List<ProcessEntry> procs = ProcessCatalog.Snapshot();
                int fg = ProcessCatalog.GetForegroundProcessId();
                bool detected;
                bool gameMode;
                string active;
                ClassifyGames(procs, cfg, out detected, out gameMode, out active);
                bool focusRunning = false;
                string focusAppName = null;
                for (int fi = 0; fi < procs.Count; fi++)
                {
                    if (procs[fi] != null && ProcessPolicy.IsFocusApp(procs[fi].Name, cfg)) { focusRunning = true; if (focusAppName == null) focusAppName = procs[fi].Name; }
                }
                if (!_modeLogInit)
                {
                    _modeLogInit = true;
                    _lastGameModeLogged = gameMode;
                }
                else if (gameMode != _lastGameModeLogged)
                {
                    _lastGameModeLogged = gameMode;
                    if (gameMode) _log.Info(active != null ? "自动识别到游戏 " + active + "：进入游戏模式（无需手动设置）" : "已手动开启游戏模式");
                    else _log.Info("未检测到游戏：自动回到办公模式");
                }
                if (focusRunning && !gameMode)
                {
                    string fkey = (focusAppName ?? "focus").ToLowerInvariant();
                    if (!string.Equals(_lastFocusLogKey, fkey, StringComparison.OrdinalIgnoreCase))
                    {
                        _lastFocusLogKey = fkey;
                        _log.Info("自动识别到办公重点应用 " + focusAppName + "：启用办公维护（每 10 分钟周期复查到点做深度整理，同一键轻松；工作集 ≥50MB 即纳入；无需手动切换模式）");
                    }
                }
                else _lastFocusLogKey = null;
                bool special = AppProfileRules.IsSpecial(active);
                LogGameProfile(cfg, active, special);
                string[] leakWarnings = _leakMonitor.Observe(procs, cfg, nowUtc);
                for (int li = 0; li < leakWarnings.Length; li++) _log.Warn(leakWarnings[li]);
                CheckGameFootprint(mem, procs, cfg, gameMode, active, nowUtc);
                try { _jvmNotice = _jvmWatch.Observe(procs, mem.TotalBytes, nowUtc, _log); }
                catch (Exception ex) { try { _log.Error("JVM 监测异常：" + ex.Message); } catch { } }
                AppConfig policyCfg = AppProfileRules.PolicyConfig(cfg, active);

                TriggerDecision decision = _policy.Evaluate(nowUtc, mem, policyCfg, gameMode, active, focusRunning && !gameMode);
                if (decision != null && special)
                {
                    if (decision.Trigger == CleanTrigger.PreGame) decision.Level = CleanLevel.Deep;
                    decision.Reason = AppProfileRules.PrefixReason(active, decision.Reason);
                }
                if (decision == null)
                {
                    CleanResult last = null;
                    lock (_stateLock) { last = _snapshot != null ? _snapshot.LastClean : null; }
                    GuardSnapshot next = BuildSnapshot(nowUtc, cfg, mem, procs, fg, detected, gameMode, active, false, last);
                    lock (_stateLock) { _snapshot = next; }
                    TrimOwnWorkingSetIfNeeded(nowUtc, false);
                    return;
                }

                RunCleanLocked(cfg, decision.Level, decision.Trigger, decision.Reason, gameMode, active, mem, procs, fg, detected, nowUtc);
                TrimOwnWorkingSetIfNeeded(DateTime.UtcNow, true);
            }
        }

        private CleanResult RunCleanLocked(AppConfig cfg, CleanLevel level, CleanTrigger trigger, string reason, bool gameMode,
            string activeGame, MemorySnapshot preMem, List<ProcessEntry> procs, int fgPid, bool detected, DateTime nowUtc)
        {
            CleanResult previousClean;
            lock (_stateLock) { previousClean = _snapshot != null ? _snapshot.LastClean : null; }
            GuardSnapshot cleaning = BuildSnapshot(nowUtc, cfg, preMem, procs, fgPid, detected, gameMode, activeGame, true, previousClean);
            lock (_stateLock) { _snapshot = cleaning; }

            CleanResult result = null;
            bool executed = false;
            try
            {
                result = _cleaner.Execute(level, trigger, reason, cfg, gameMode, procs, fgPid, _ownPid);
                executed = true;
            }
            catch (Exception ex)
            {
                try { _log.Error("整理执行异常：" + ex.Message); } catch { }
                result = MakeFailureResult(level, trigger, reason, preMem, "整理执行异常：" + ex.Message);
            }

            DateTime endUtc = DateTime.UtcNow;
            try { _policy.RecordClean(endUtc, result, AppProfileRules.PolicyConfig(cfg, activeGame), gameMode); }
            catch (Exception ex) { try { _log.Error("更新调度状态异常：" + ex.Message); } catch { } }
            if (executed)
            {
                try { UpdateStats(result); } catch { }
            }
            try
            {
                PostCleanRefresh(cfg, result, DateTime.UtcNow);
            }
            catch (Exception ex)
            {
                try { _log.Error("刷新整理后状态异常：" + ex.Message); } catch { }
                ClearCleaningFlag();
            }
            return result;
        }

        private void PostCleanRefresh(AppConfig cfg, CleanResult result, DateTime endUtc)
        {
            List<ProcessEntry> procsAfter = ProcessCatalog.Snapshot();
            int fgAfter = ProcessCatalog.GetForegroundProcessId();
            MemorySnapshot memAfter = result.After ?? MemoryProbe.GetMemory();
            CheckCommitWarning(memAfter, DateTime.UtcNow);
            bool detectedAfter;
            bool gameAfter;
            string activeAfter;
            ClassifyGames(procsAfter, cfg, out detectedAfter, out gameAfter, out activeAfter);
            GuardSnapshot next = BuildSnapshot(endUtc, cfg, memAfter, procsAfter, fgAfter, detectedAfter, gameAfter, activeAfter, false, result);
            lock (_stateLock) { _snapshot = next; }
        }

        private void ClearCleaningFlag()
        {
            lock (_stateLock)
            {
                if (_snapshot != null && _snapshot.IsCleaning)
                {
                    GuardSnapshot copy = CopySnapshot(_snapshot);
                    copy.IsCleaning = false;
                    _snapshot = copy;
                }
            }
        }

        private GuardSnapshot BuildSnapshot(DateTime nowUtc, AppConfig cfg, MemorySnapshot mem, IList<ProcessEntry> procs,
            int fgPid, bool detected, bool gameMode, string activeGame, bool isCleaning, CleanResult lastClean)
        {
            GuardSnapshot s = new GuardSnapshot();
            s.Timestamp = DateTime.Now;
            s.Memory = mem ?? new MemorySnapshot();
            s.Pressure = TriggerPolicy.ComputePressure(s.Memory, AppProfileRules.PolicyConfig(cfg, activeGame), gameMode);
            s.AutoGuard = cfg.AutoGuard;
            s.IsElevated = SystemIntegration.IsElevated;
            s.IsCleaning = isCleaning;
            s.ManualGameMode = cfg.ManualGameMode;
            s.GameDetected = detected;
            s.IsGameMode = gameMode;
            s.ActiveGameName = activeGame;
            s.JvmNotice = _jvmNotice;
            s.TopProcesses = BuildTopProcesses(procs, cfg, fgPid);
            s.NextScheduledCheck = (cfg.AutoGuard && _policy.NextScheduledCheckUtc.HasValue)
                ? (DateTime?)_policy.NextScheduledCheckUtc.Value.ToLocalTime()
                : (DateTime?)null;
            s.LastClean = lastClean;
            s.TriggerMode = cfg.TriggerMode;
            s.StartedAt = _startedAtLocal;
            lock (_stateLock)
            {
                EnsureStatsDateLocked();
                s.ReleasedTodayBytes = _stats.ReleasedBytes;
                s.CleanCountToday = _stats.CleanCount;
            }
            return s;
        }

        private ProcessRow[] BuildTopProcesses(IList<ProcessEntry> procs, AppConfig cfg, int fgPid)
        {
            if (procs == null) return new ProcessRow[0];
            List<ProcessEntry> sorted = new List<ProcessEntry>(procs);
            sorted.Sort(delegate(ProcessEntry a, ProcessEntry b)
            {
                int cmp = (b == null ? 0 : b.WorkingSetBytes).CompareTo(a == null ? 0 : a.WorkingSetBytes);
                if (cmp != 0) return cmp;
                return (a == null ? 0 : a.Id).CompareTo(b == null ? 0 : b.Id);
            });
            int count = Math.Min(25, sorted.Count);
            List<ProcessRow> rows = new List<ProcessRow>(count);
            for (int i = 0; i < count; i++)
            {
                ProcessEntry p = sorted[i];
                if (p == null || p.WorkingSetBytes <= 0) continue;
                ProcessRow row = new ProcessRow();
                row.Name = p.Name ?? string.Empty;
                row.Id = p.Id;
                row.WorkingSetBytes = p.WorkingSetBytes;
                row.PrivateBytes = p.PrivateBytes;
                bool dynamicProtected = DynamicProtection.IsProtected(p.Id);
                bool isGame = dynamicProtected || ProcessPolicy.IsGameName(p.Name, cfg);
                row.IsGame = isGame;
                row.IsProtected = dynamicProtected || ProcessPolicy.IsProtectedForDisplay(p.Name, cfg, isGame);
                row.IsForeground = p.Id == fgPid;
                rows.Add(row);
            }
            return rows.ToArray();
        }

        private void UpdateStats(CleanResult result)
        {
            lock (_stateLock)
            {
                EnsureStatsDateLocked();
                if (result.ReleasedBytes > 0) _stats.ReleasedBytes += result.ReleasedBytes;
                _stats.CleanCount += 1;
                StatsStore.Save(_stats);
            }
        }

        private void EnsureStatsDateLocked()
        {
            string today = StatsStore.TodayKey();
            if (_stats == null || _stats.Date != today)
            {
                _stats = new StatsData();
                _stats.Date = today;
                _stats.ReleasedBytes = 0;
                _stats.CleanCount = 0;
            }
        }

        private static GuardSnapshot CopySnapshot(GuardSnapshot source)
        {
            GuardSnapshot s = new GuardSnapshot();
            s.Timestamp = source.Timestamp;
            s.Memory = source.Memory;
            s.Pressure = source.Pressure;
            s.AutoGuard = source.AutoGuard;
            s.IsElevated = source.IsElevated;
            s.IsCleaning = source.IsCleaning;
            s.ManualGameMode = source.ManualGameMode;
            s.GameDetected = source.GameDetected;
            s.IsGameMode = source.IsGameMode;
            s.ActiveGameName = source.ActiveGameName;
            s.JvmNotice = source.JvmNotice;
            s.TopProcesses = source.TopProcesses;
            s.NextScheduledCheck = source.NextScheduledCheck;
            s.LastClean = source.LastClean;
            s.ReleasedTodayBytes = source.ReleasedTodayBytes;
            s.CleanCountToday = source.CleanCountToday;
            s.TriggerMode = source.TriggerMode;
            s.StartedAt = source.StartedAt;
            return s;
        }

        private static CleanResult MakeFailureResult(CleanLevel level, CleanTrigger trigger, string reason, MemorySnapshot before, string message)
        {
            DateTime now = DateTime.Now;
            CleanResult r = new CleanResult();
            r.Level = level;
            r.Trigger = trigger;
            r.Reason = reason ?? string.Empty;
            r.StartedAt = now;
            r.FinishedAt = now;
            r.Before = before ?? new MemorySnapshot();
            r.After = r.Before;
            r.AvailableDeltaBytes = 0;
            r.ReleasedBytes = 0;
            r.Errors = new string[] { message ?? "未知错误" };
            r.Summary = "整理未完成：" + (message ?? "未知错误");
            r.DurationMs = 0;
            r.Elevated = SystemIntegration.IsElevated;
            return r;
        }



        private void LogGameProfile(AppConfig cfg, string activeGame, bool special)
        {
            if (!special)
            {
                _lastNightreignLogName = null;
                return;
            }
            string key = (AppProfileRules.ProfileId(activeGame) ?? "") + "|" + (activeGame ?? "");
            if (string.Equals(_lastNightreignLogName, key, StringComparison.OrdinalIgnoreCase)) return;
            _lastNightreignLogName = key;
            string intro = AppProfileRules.BuildIntroLog(activeGame, cfg, AppProfileRules.PolicyConfig(cfg, activeGame));
            if (!string.IsNullOrEmpty(intro)) _log.Info(intro);
        }

        /// <summary>Combines configured/Nightreign-family detection with Minecraft (Bedrock + Java via command line) and updates dynamic PID protection.</summary>
        private void ClassifyGames(IList<ProcessEntry> procs, AppConfig cfg, out bool detected, out bool gameMode, out string active)
        {
            GameDetection det = ProcessCatalog.DetectGame(procs, cfg);
            MinecraftDetection mc = MinecraftDetector.Detect(procs);
            string name = det.Detected ? det.Name : (mc.Detected ? "minecraft" : null);
            detected = cfg.AutoDetectGames && !string.IsNullOrEmpty(name);
            gameMode = cfg.ManualGameMode || detected;
            active = detected ? name : null;
        }

        private void CheckGameFootprint(MemorySnapshot mem, IList<ProcessEntry> procs, AppConfig cfg, bool gameMode, string activeGame, DateTime nowUtc)
        {
            if (!gameMode || mem == null || procs == null || mem.UsedBytes <= 0) return;
            long gameWs = 0;
            string gameName = null;
            for (int i = 0; i < procs.Count; i++)
            {
                ProcessEntry p = procs[i];
                if (p == null || p.WorkingSetBytes <= 0) continue;
                bool match = ProcessPolicy.IsGameName(p.Name, cfg) || DynamicProtection.IsProtected(p.Id);
                if (!match) continue;
                gameWs += p.WorkingSetBytes;
                if (gameName == null) gameName = p.Name;
            }
            if (gameWs < 4L * 1024 * 1024 * 1024) return;
            string pid = AppProfileRules.ProfileId(activeGame);
            if (pid == null && gameName != null) pid = AppProfileRules.ProfileId(gameName);
            long warnBytes = AppProfileRules.WarnBytes(pid == "nightreign" ? "nightreign" : (pid == "apex" ? "r5apex" : (pid == "minecraft" ? "minecraft" : "")));
            double warnRatio = AppProfileRules.WarnRatio(pid == "nightreign" ? "nightreign" : (pid == "apex" ? "r5apex" : (pid == "minecraft" ? "minecraft" : "")));
            if (pid == null) { warnBytes = 10L * 1024 * 1024 * 1024; warnRatio = 0.65; }
            bool high = gameWs >= warnBytes || (double)gameWs / mem.UsedBytes >= warnRatio;
            if (!high) return;
            if (_lastGameFootprintWarningUtc != DateTime.MinValue && (nowUtc - _lastGameFootprintWarningUtc).TotalMinutes < 10) return;
            _lastGameFootprintWarningUtc = nowUtc;
            int pct = (int)Math.Round(gameWs * 100.0 / mem.UsedBytes);
            double gb = gameWs / 1073741824.0;
            if (pid == "nightreign")
            {
                _log.Warn(string.Format(CultureInfo.InvariantCulture,
                    "黑夜君临专项提醒：游戏/模组辅助进程（{0} 等）自身已占用约 {1:0.0} GB（占已用物理内存 {2}%）。深度整理不会回收游戏内已提交或泄漏的内存（包括哈基米等模组加载的部分）；建议减少模组、降低纹理/阴影/分辨率，或保存后重启游戏；若仍爆内存需增大页面文件或物理内存。",
                    gameName ?? activeGame ?? "nightreign", gb, pct));
            }
            else if (pid == "apex")
            {
                _log.Warn(string.Format(CultureInfo.InvariantCulture,
                    "Apex 专项提醒：游戏进程（{0} 等）自身已占用约 {1:0.0} GB（占已用物理内存 {2}%）。深度整理不会回收游戏内已提交或泄漏的内存；建议降低纹理/模型/阴影/分辨率，关闭录制/覆盖层，或保存后重启游戏；若仍爆内存需增大页面文件或物理内存。",
                    gameName ?? activeGame ?? "r5apex", gb, pct));
            }
            else if (pid == "minecraft")
            {
                _log.Warn(string.Format(CultureInfo.InvariantCulture,
                    "我的世界专项提醒：游戏/Java 进程（{0} 等）自身已占用约 {1:0.0} GB（占已用物理内存 {2}%）。深度整理不会回收 JVM 已提交/泄漏的内存；建议在启动器适当降低分配内存（Xmx）、减少模组、保存后退回主菜单或重启游戏；不要把 Xmx 调到超过物理内存承受范围。",
                    gameName ?? activeGame ?? "minecraft", gb, pct));
            }
            else
            {
                _log.Warn(string.Format(CultureInfo.InvariantCulture,
                    "游戏进程 {0} 自身已占用约 {1:0.0} GB（占已用物理内存 {2}%）。内存整理无法回收游戏内已提交或泄漏的内存；若帧数明显下降，建议降低纹理/阴影/模组负载，或保存后重启游戏/修复模组。",
                    gameName ?? "游戏", gb, pct));
            }
        }

        private void CheckCommitWarning(MemorySnapshot mem, DateTime nowUtc)
        {
            if (mem == null || mem.CommitPercent < 90) return;
            if (_lastCommitWarningUtc != DateTime.MinValue && (nowUtc - _lastCommitWarningUtc).TotalMinutes < 10) return;
            _lastCommitWarningUtc = nowUtc;
            _log.Warn(string.Format(CultureInfo.InvariantCulture,
                "提交内存已达 {0}%（{1} / {2}）。内存整理只能回收缓存与工作集，不能降低已提交内存；若持续升高，请关闭占用大的应用，或确认页面文件/提交上限足够。",
                mem.CommitPercent, TriggerPolicy.FormatGB(mem.CommitUsedBytes), TriggerPolicy.FormatGB(mem.CommitLimitBytes)));
        }


        private static string DescribeConfig(AppConfig c)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "自动守护={0}，触发模式={1}，阈值 办公{2}%/游戏{3}%/临界{4}%，最低可用 办公{5}MB/临界{6}MB，周期 办公{7}分钟/游戏{8}分钟，阈值冷却{9}秒，自动识别游戏={10}，游戏预清理={11}，深度整理包含游戏进程={12}，系统文件缓存={13}，启动最小化={14}",
                c.AutoGuard ? "开" : "关",
                c.TriggerMode == "interval" ? "固定周期" : "智能阈值",
                c.OfficeThresholdPercent, c.GameThresholdPercent, c.CriticalThresholdPercent,
                c.MinAvailableMB, c.CriticalMinAvailableMB, c.OfficeIntervalMinutes, c.GameIntervalMinutes, c.ThresholdCooldownSeconds,
                c.AutoDetectGames ? "开" : "关", c.PreGameClean ? "开" : "关", c.AllowTrimGameProcesses ? "是" : "否",
                c.TrimSystemCache ? "开" : "关", c.StartMinimized ? "是" : "否");
        }
    }
}
