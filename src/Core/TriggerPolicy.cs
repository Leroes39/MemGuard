using System;
using System.Globalization;

namespace MemGuard.Core
{
    internal sealed class TriggerDecision
    {
        public CleanLevel Level;
        public CleanTrigger Trigger;
        public string Reason;
        public PressureLevel Pressure;
    }

    /// <summary>
    /// Pure scheduling/decision state machine. All times are UTC. Thread affinity: engine clean lock.
    /// Rules:
    ///  - All AUTOMATIC cleanups (threshold, periodic check, focus-app maintenance, pre-game) use Deep,
    ///    i.e. the same strength as the manual 一键轻松 button. Manual 轻量整理 stays available as a lighter option.
    ///  - smart:    threshold (High/Critical) -> Deep immediately (cooldown); scheduled check only cleans when pressure != Normal or a focus app is running.
    ///  - interval: scheduled check always cleans Deep; Critical also triggers Deep immediately.
    ///  - game start / manual game mode: pre-game clean is always Deep.
    ///  - cooldown and exponential backoff protect against useless repeated cleans.
    /// </summary>
    internal sealed class TriggerPolicy
    {
        private bool _initialized;
        private bool _wasEnabled;
        private bool _lastGameMode;
        private string _lastActiveGame;
        private int _lastOfficeInterval;
        private int _lastGameInterval;
        private string _lastTriggerMode;
        private DateTime _nextScheduledUtc;
        private DateTime _cooldownUntilUtc;
        private int _backoffLevel;
        private bool _preGamePending;

        public DateTime? NextScheduledCheckUtc { get; private set; }
        public int BackoffLevel { get { return _backoffLevel; } }

        public static PressureLevel ComputePressure(MemorySnapshot mem, AppConfig cfg, bool gameMode)
        {
            if (mem == null || cfg == null) return PressureLevel.Normal;
            long criticalAvail = (long)cfg.CriticalMinAvailableMB * 1024L * 1024L;
            if (mem.LoadPercent >= cfg.CriticalThresholdPercent || mem.AvailableBytes <= criticalAvail)
                return PressureLevel.Critical;
            long minAvail = (long)cfg.MinAvailableMB * 1024L * 1024L;
            int threshold = gameMode ? cfg.GameThresholdPercent : cfg.OfficeThresholdPercent;
            if (mem.LoadPercent >= threshold || mem.AvailableBytes <= minAvail)
                return PressureLevel.High;
            return PressureLevel.Normal;
        }

        public TriggerDecision Evaluate(DateTime nowUtc, MemorySnapshot mem, AppConfig cfg, bool gameMode, string activeGameName, bool focusAppRunning = false)
        {
            if (cfg == null || mem == null) return null;

            if (!cfg.AutoGuard)
            {
                _wasEnabled = false;
                NextScheduledCheckUtc = null;
                return null;
            }

            if (!_wasEnabled || !_initialized)
            {
                _wasEnabled = true;
                _initialized = true;
                _lastGameMode = gameMode;
                _lastActiveGame = activeGameName;
                _lastOfficeInterval = cfg.OfficeIntervalMinutes;
                _lastGameInterval = cfg.GameIntervalMinutes;
                _lastTriggerMode = cfg.TriggerMode;
                _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
                _cooldownUntilUtc = nowUtc;
                _backoffLevel = 0;
                _preGamePending = false;
            }
            else
            {
                if (gameMode != _lastGameMode)
                {
                    _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
                    if (gameMode && cfg.PreGameClean) _preGamePending = true;
                    _lastGameMode = gameMode;
                }

                if (gameMode && !string.IsNullOrEmpty(activeGameName) && !string.IsNullOrEmpty(_lastActiveGame)
                    && !string.Equals(activeGameName, _lastActiveGame, StringComparison.OrdinalIgnoreCase))
                {
                    if (cfg.PreGameClean) _preGamePending = true;
                    _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
                }
                _lastActiveGame = activeGameName;

                if (cfg.OfficeIntervalMinutes != _lastOfficeInterval
                    || cfg.GameIntervalMinutes != _lastGameInterval
                    || cfg.TriggerMode != _lastTriggerMode)
                {
                    _lastOfficeInterval = cfg.OfficeIntervalMinutes;
                    _lastGameInterval = cfg.GameIntervalMinutes;
                    _lastTriggerMode = cfg.TriggerMode;
                    _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
                }
            }

            NextScheduledCheckUtc = _nextScheduledUtc;
            PressureLevel pressure = ComputePressure(mem, cfg, gameMode);
            if (pressure == PressureLevel.Normal) _backoffLevel = 0;

            if (_preGamePending)
            {
                _preGamePending = false;
                if (cfg.PreGameClean)
                {
                    TriggerDecision pre = new TriggerDecision();
                    pre.Trigger = CleanTrigger.PreGame;
                    pre.Level = CleanLevel.Deep; // automatic cleanups always use Deep (same as 一键轻松)
                    pre.Pressure = pressure;
                    pre.Reason = BuildPreGameReason(activeGameName);
                    return pre;
                }
            }

            bool thresholdDue = (cfg.TriggerMode == "smart" && pressure != PressureLevel.Normal)
                || (cfg.TriggerMode == "interval" && pressure == PressureLevel.Critical);
            if (thresholdDue && nowUtc >= _cooldownUntilUtc)
            {
                TriggerDecision d = new TriggerDecision();
                d.Trigger = CleanTrigger.Threshold;
                d.Level = CleanLevel.Deep; // automatic cleanups always use Deep (same as 一键轻松)
                d.Pressure = pressure;
                d.Reason = BuildThresholdReason(mem, cfg, gameMode, pressure);
                return d;
            }

            if (nowUtc >= _nextScheduledUtc)
            {
                bool dueClean = cfg.TriggerMode == "interval" || pressure != PressureLevel.Normal || focusAppRunning;
                if (dueClean)
                {
                    if (pressure != PressureLevel.Normal && nowUtc < _cooldownUntilUtc)
                    {
                        _nextScheduledUtc = _cooldownUntilUtc;
                        NextScheduledCheckUtc = _nextScheduledUtc;
                        return null;
                    }

                    TriggerDecision s = new TriggerDecision();
                    s.Trigger = CleanTrigger.Schedule;
                    s.Level = CleanLevel.Deep; // automatic cleanups always use Deep (same as 一键轻松)
                    s.Pressure = pressure;
                    if (cfg.TriggerMode == "interval")
                    {
                        s.Reason = string.Format(CultureInfo.InvariantCulture, "到达定时整理周期（{0}每 {1} 分钟）",
                            gameMode ? "游戏模式" : "办公模式", IntervalMinutes(cfg, gameMode));
                    }
                    else if (pressure == PressureLevel.Normal && focusAppRunning)
                    {
                        s.Reason = "周期复查：重点应用（WPS/AutoCAD 等）正在运行，执行深度维护整理";
                    }
                    else
                    {
                        s.Reason = "周期复查：" + BuildThresholdReason(mem, cfg, gameMode, pressure);
                    }
                    return s;
                }

                _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
                NextScheduledCheckUtc = _nextScheduledUtc;
            }

            return null;
        }

        public void RecordClean(DateTime nowUtc, CleanResult result, AppConfig cfg, bool gameMode)
        {
            if (cfg == null || result == null) return;
            _nextScheduledUtc = nowUtc.AddMinutes(IntervalMinutes(cfg, gameMode));
            if (!cfg.AutoGuard)
            {
                NextScheduledCheckUtc = null;
                return;
            }

            MemorySnapshot after = result.After ?? result.Before;
            PressureLevel afterPressure = ComputePressure(after, cfg, gameMode);
            int baseSec = cfg.ThresholdCooldownSeconds;

            if (result.Trigger == CleanTrigger.PreGame)
            {
                _backoffLevel = 0;
                _cooldownUntilUtc = nowUtc.AddSeconds(20);
            }
            else if (result.Trigger == CleanTrigger.Schedule)
            {
                if (afterPressure == PressureLevel.Normal)
                {
                    _backoffLevel = 0;
                    _cooldownUntilUtc = nowUtc;
                }
                else
                {
                    _cooldownUntilUtc = nowUtc.AddSeconds(20);
                }
            }
            else
            {
                // Threshold or Manual.
                if (afterPressure == PressureLevel.Normal)
                {
                    _backoffLevel = 0;
                    _cooldownUntilUtc = nowUtc.AddSeconds(baseSec);
                }
                else
                {
                    _backoffLevel = Math.Min(3, _backoffLevel + 1);
                    int levelBase = afterPressure == PressureLevel.Critical ? Math.Max(45, baseSec / 2) : baseSec;
                    int sec = levelBase * (1 << _backoffLevel);
                    if (sec > 900) sec = 900;
                    _cooldownUntilUtc = nowUtc.AddSeconds(sec);
                }
            }
            NextScheduledCheckUtc = _nextScheduledUtc;
        }

        public static int IntervalMinutes(AppConfig cfg, bool gameMode)
        {
            int m = gameMode ? cfg.GameIntervalMinutes : cfg.OfficeIntervalMinutes;
            if (m < 1) m = 1;
            if (m > 180) m = 180;
            return m;
        }

        public static string BuildThresholdReason(MemorySnapshot mem, AppConfig cfg, bool gameMode, PressureLevel pressure)
        {
            int pct;
            int minMb;
            if (pressure == PressureLevel.Critical)
            {
                pct = cfg.CriticalThresholdPercent;
                minMb = cfg.CriticalMinAvailableMB;
            }
            else
            {
                pct = gameMode ? cfg.GameThresholdPercent : cfg.OfficeThresholdPercent;
                minMb = cfg.MinAvailableMB;
            }
            bool loadHit = mem.LoadPercent >= pct;
            bool availHit = mem.AvailableBytes <= (long)minMb * 1024L * 1024L;
            string prefix = pressure == PressureLevel.Critical ? "临界：" : string.Empty;
            string availText = FormatGB(mem.AvailableBytes);
            if (loadHit && availHit)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}内存占用 {1}%（阈值 {2}%），可用内存 {3}（下限 {4} MB）",
                    prefix, mem.LoadPercent, pct, availText, minMb);
            }
            if (loadHit)
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}内存占用 {1}% 达到阈值 {2}%", prefix, mem.LoadPercent, pct);
            }
            return string.Format(CultureInfo.InvariantCulture, "{0}可用内存 {1} 低于下限 {2} MB", prefix, availText, minMb);
        }

        public static string FormatGB(long bytes)
        {
            if (bytes < 0) bytes = 0;
            return (bytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        }

        private static string BuildPreGameReason(string activeGameName)
        {
            if (!string.IsNullOrEmpty(activeGameName))
                return "检测到游戏 " + activeGameName + "，先做一次预清理";
            return "已开启游戏模式，先做一次预清理";
        }
    }
}
