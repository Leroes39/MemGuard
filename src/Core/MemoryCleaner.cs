using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading;

namespace MemGuard.Core
{
    /// <summary>Performs actual memory trimming. Never kills processes. Safe to call with limited rights.</summary>
    internal sealed class MemoryCleaner
    {
        private readonly Logger _log;
        internal const long SelfTrimWorkingSetThresholdBytes = 56L * 1024L * 1024L;

        /// <summary>Trims MemGuard's own working set when it grows large; keeps the tray utility near its old ~20 MB footprint after startup/cleans.</summary>
        public static bool TrimOwnWorkingSet()
        {
            try
            {
                using (Process self = Process.GetCurrentProcess())
                {
                    return Native.EmptyWorkingSet(self.Handle);
                }
            }
            catch { return false; }
        }

        private bool _privilegesChecked;

        public MemoryCleaner(Logger log)
        {
            _log = log;
        }

        public CleanResult Execute(CleanLevel level, CleanTrigger trigger, string reason, AppConfig cfg, bool gameMode,
            IList<ProcessEntry> processes, int foregroundPid, int ownPid)
        {
            Stopwatch sw = Stopwatch.StartNew();
            CleanResult result = new CleanResult();
            result.Level = level;
            result.Trigger = trigger;
            result.Reason = reason ?? string.Empty;
            result.StartedAt = DateTime.Now;
            result.Errors = new string[0];
            result.ProcessesTrimmed = 0;
            result.ProcessesSkipped = 0;
            result.ProcessesFailed = 0;
            result.WorkingSetReducedBytes = 0;
            result.StandbyPurged = false;
            result.ModifiedListFlushed = false;
            result.SystemCacheTrimmed = false;
            bool elevated = SystemIntegration.IsElevated;
            result.Elevated = elevated;
            List<string> errors = new List<string>();
            MemorySnapshot before = MemoryProbe.GetMemory();
            result.Before = before;

            string levelName = level == CleanLevel.Deep ? "深度整理" : "轻量整理";
            _log.Info(string.Format("{0}开始（{1}）：{2}", levelName, TriggerName(trigger), result.Reason));

            try
            {
                EnsurePrivileges(elevated);
                ProcessPlan plan = ProcessSelector.BuildPlan(processes, cfg, level, gameMode, foregroundPid, ownPid);
                result.ProcessesSkipped = plan.Skipped;
                List<int> trimmedIds = new List<int>();
                List<string> failedNames = new List<string>();
                Dictionary<int, long> beforeWs = new Dictionary<int, long>();
                foreach (ProcessEntry target in plan.Targets)
                {
                    beforeWs[target.Id] = target.WorkingSetBytes;
                    int trimError;
                    if (TrimProcess(target, out trimError))
                    {
                        result.ProcessesTrimmed++;
                        trimmedIds.Add(target.Id);
                    }
                    else
                    {
                        result.ProcessesFailed++;
                        if (failedNames.Count < 10) failedNames.Add(target.Name + "(" + target.Id + ")");
                    }
                }
                if (failedNames.Count > 0)
                {
                    _log.Info("部分进程无法整理（权限不足或系统保护）：" + string.Join("、", failedNames.ToArray()));
                }

                if (trimmedIds.Count > 0)
                {
                    try
                    {
                        List<ProcessEntry> afterProcs = ProcessCatalog.Snapshot();
                        for (int i = 0; i < afterProcs.Count; i++)
                        {
                            ProcessEntry p = afterProcs[i];
                            long prev;
                            if (beforeWs.TryGetValue(p.Id, out prev))
                            {
                                long diff = prev - p.WorkingSetBytes;
                                if (diff > 0) result.WorkingSetReducedBytes += diff;
                            }
                        }
                    }
                    catch { }
                }

                if (level == CleanLevel.Deep)
                {
                    // Deep is the only level that touches system lists/caches. Light only trims process working sets.
                    if (elevated && cfg.TrimSystemCache)
                    {
                        string cacheError;
                        result.SystemCacheTrimmed = TryTrimSystemFileCache(out cacheError);
                        if (!result.SystemCacheTrimmed) AddError(errors, cacheError);
                    }

                    // FlushModifiedList is not privilege-gated on every Windows build (observed on Win10 19045);
                    // attempt it as a best effort in limited mode too. Failure is harmless and only fatal (logged as error) when elevated.
                    string flushError;
                    result.ModifiedListFlushed = TryMemoryListCommand(Native.MemoryFlushModifiedList, out flushError);
                    if (!result.ModifiedListFlushed)
                    {
                        if (elevated) AddError(errors, flushError);
                        else _log.Info("受限模式：刷新修改页列表不可用（" + flushError + "）");
                    }

                    if (elevated)
                    {
                        string purgeError;
                        result.StandbyPurged = TryMemoryListCommand(Native.MemoryPurgeStandbyList, out purgeError);
                        if (!result.StandbyPurged) AddError(errors, purgeError);
                    }
                    else
                    {
                        _log.Warn("受限模式：跳过系统文件缓存与待机列表整理（需要管理员权限），已整理进程工作集" + (result.ModifiedListFlushed ? "并刷新修改页" : string.Empty));
                    }
                }

                // Give the memory manager a moment to settle counters.
                Thread.Sleep(250);
            }
            catch (Exception ex)
            {
                AddError(errors, "整理过程出现异常：" + ex.Message);
                _log.Error("整理异常：" + ex);
            }

            MemorySnapshot after = MemoryProbe.GetMemory();
            if (after == null || after.TotalBytes <= 0) after = before ?? new MemorySnapshot();
            result.After = after;
            if (before == null) before = after;
            result.AvailableDeltaBytes = after.AvailableBytes - before.AvailableBytes;
            result.ReleasedBytes = result.AvailableDeltaBytes > 0 ? result.AvailableDeltaBytes : 0;

            sw.Stop();
            result.DurationMs = (int)sw.ElapsedMilliseconds;
            result.FinishedAt = DateTime.Now;
            result.Errors = errors.ToArray();

            string releasePart;
            if (result.ReleasedBytes > 0)
            {
                releasePart = "释放约 " + (result.ReleasedBytes / 1048576L).ToString(CultureInfo.InvariantCulture) + " MB";
            }
            else if (result.AvailableDeltaBytes < 0)
            {
                releasePart = "可用内存变化 " + (result.AvailableDeltaBytes / 1048576L).ToString(CultureInfo.InvariantCulture) + " MB（系统繁忙或可回收空间有限）";
            }
            else
            {
                releasePart = "可用内存未明显增加（可回收空间有限）";
            }

            string summary = string.Format(CultureInfo.InvariantCulture, "{0}完成：{1}，整理 {2} 个进程，耗时 {3:0.0} 秒",
                levelName, releasePart, result.ProcessesTrimmed, sw.Elapsed.TotalSeconds);
            if (!elevated) summary += "（受限模式）";
            if (result.ProcessesFailed > 0) summary += string.Format(CultureInfo.InvariantCulture, "；{0} 个进程无法访问", result.ProcessesFailed);
            if (errors.Count > 0) summary += string.Format(CultureInfo.InvariantCulture, "；{0} 项系统操作未成功", errors.Count);
            result.Summary = summary;

            _log.Info(summary);
            _log.Info(string.Format(CultureInfo.InvariantCulture,
                "明细：进程 成功{0}/失败{1}/跳过{2}，工作集减少约 {3} MB；待机列表={4}，修改页列表={5}，系统缓存={6}；可用内存 {7} → {8}；提交内存 {9}%",
                result.ProcessesTrimmed, result.ProcessesFailed, result.ProcessesSkipped,
                result.WorkingSetReducedBytes / 1048576L,
                StandbyFlagText(result.StandbyPurged, elevated, level), ModifiedFlagText(result.ModifiedListFlushed, elevated, level), CacheFlagText(result.SystemCacheTrimmed, elevated, level, cfg.TrimSystemCache),
                TriggerPolicy.FormatGB(before.AvailableBytes), TriggerPolicy.FormatGB(after.AvailableBytes), after.CommitPercent));
            for (int i = 0; i < errors.Count; i++) _log.Warn(errors[i]);
            return result;
        }

        private static string TriggerName(CleanTrigger trigger)
        {
            switch (trigger)
            {
                case CleanTrigger.Manual: return "手动";
                case CleanTrigger.Threshold: return "阈值触发";
                case CleanTrigger.Schedule: return "周期触发";
                case CleanTrigger.PreGame: return "游戏预清理";
                default: return "自动";
            }
        }

        private static string StandbyFlagText(bool done, bool elevated, CleanLevel level)
        {
            if (level != CleanLevel.Deep) return "未执行";
            if (!elevated) return "受限跳过";
            return done ? "完成" : "失败";
        }

        private static string ModifiedFlagText(bool done, bool elevated, CleanLevel level)
        {
            if (done) return "完成";
            if (level != CleanLevel.Deep) return "未执行";
            if (elevated) return "失败";
            return "受限未执行";
        }

        private static string CacheFlagText(bool done, bool elevated, CleanLevel level, bool enabled)
        {
            if (level != CleanLevel.Deep) return "未执行";
            if (!elevated) return "受限跳过";
            if (!enabled) return "未启用";
            return done ? "完成" : "失败";
        }

        private static void AddError(List<string> errors, string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (errors.Count >= 10) return;
            errors.Add(message);
        }

        private void EnsurePrivileges(bool elevated)
        {
            if (_privilegesChecked) return;
            _privilegesChecked = true;
            int e2, e3;
            // Minimal privileges only: SeDebugPrivilege is deliberately NOT requested. Same-user processes can be opened
            // with PROCESS_QUERY_LIMITED_INFORMATION | PROCESS_SET_QUOTA; protected/system processes are skipped by policy.
            bool profile = Native.EnablePrivilege("SeProfileSingleProcessPrivilege", out e2);
            bool quota = Native.EnablePrivilege("SeIncreaseQuotaPrivilege", out e3);
            if (elevated)
            {
                _log.Info(string.Format("权限准备：SeProfileSingleProcessPrivilege={0}，SeIncreaseQuotaPrivilege={1}（不启用 SeDebugPrivilege）",
                    profile ? "已启用" : "不可用(" + e2 + ")", quota ? "已启用" : "不可用(" + e3 + ")"));
            }
            else
            {
                _log.Info("当前为受限模式（非管理员）：仅整理用户进程工作集，系统级缓存整理不可用");
            }
        }

        private static bool TrimProcess(ProcessEntry p, out int errorCode)
        {
            errorCode = 0;
            IntPtr handle = IntPtr.Zero;
            try
            {
                uint access = Native.PROCESS_QUERY_INFORMATION | Native.PROCESS_SET_QUOTA;
                handle = Native.OpenProcess(access, false, p.Id);
                if (handle == IntPtr.Zero)
                {
                    // Some same-user processes only expose a limited-query handle; try it as a fallback.
                    handle = Native.OpenProcess(0x1000 | Native.PROCESS_SET_QUOTA, false, p.Id);
                }
                if (handle == IntPtr.Zero)
                {
                    errorCode = Marshal.GetLastWin32Error();
                    return false;
                }
                bool ok = Native.EmptyWorkingSet(handle);
                if (!ok) errorCode = Marshal.GetLastWin32Error();
                return ok;
            }
            catch
            {
                return false;
            }
            finally
            {
                if (handle != IntPtr.Zero) { try { Native.CloseHandle(handle); } catch { } }
            }
        }

        private static bool TryMemoryListCommand(int command, out string error)
        {
            error = null;
            try
            {
                int cmd = command;
                int status = Native.NtSetSystemInformation(Native.SystemMemoryListInformation, ref cmd, sizeof(int));
                if (status == 0) return true;
                string action = command == Native.MemoryFlushModifiedList ? "刷新修改页列表" : "清空待机列表";
                error = string.Format(CultureInfo.InvariantCulture, "{0}失败（NTSTATUS 0x{1:X8}）", action, unchecked((uint)status));
                return false;
            }
            catch (Exception ex)
            {
                error = "系统内存列表操作异常：" + ex.Message;
                return false;
            }
        }

        private static bool TryTrimSystemFileCache(out string error)
        {
            error = null;
            try
            {
                UIntPtr negOne = IntPtr.Size == 8 ? new UIntPtr(ulong.MaxValue) : new UIntPtr(uint.MaxValue);
                if (Native.SetSystemFileCacheSize(negOne, negOne, 0)) return true;
                int code = Marshal.GetLastWin32Error();
                string reason = code != 0 ? SafeWin32Message(code) : "未知错误";
                error = string.Format(CultureInfo.InvariantCulture, "裁剪系统文件缓存失败（Win32 错误 {0}：{1}）", code, reason);
                return false;
            }
            catch (Exception ex)
            {
                error = "裁剪系统文件缓存异常：" + ex.Message;
                return false;
            }
        }

        private static string SafeWin32Message(int code)
        {
            try { return new Win32Exception(code).Message; }
            catch { return "Win32 错误"; }
        }
    }
}
