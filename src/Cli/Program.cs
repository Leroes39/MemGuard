using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using MemGuard.Core;

namespace MemGuard.Cli
{
    internal static class Program
    {
        private const string Version = UpdateChecker.CurrentVersion;

        private static int Main(string[] args)
        {
            try { Console.OutputEncoding = new UTF8Encoding(false); } catch { }
            try
            {
                return Run(args);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("出错：" + ex.Message);
                return 1;
            }
        }

        private static int Run(string[] rawArgs)
        {
            List<string> args = new List<string>();
            string dataDir = null;
            for (int i = 0; i < rawArgs.Length; i++)
            {
                string a = rawArgs[i];
                if (string.Equals(a, "--data-dir", StringComparison.OrdinalIgnoreCase))
                {
                    if (i + 1 >= rawArgs.Length) { Console.Error.WriteLine("--data-dir 需要一个目录参数"); return 2; }
                    dataDir = rawArgs[++i];
                }
                else args.Add(a);
            }

            if (args.Count == 0 || IsHelp(args[0]))
            {
                PrintHelp();
                return args.Count == 0 ? 2 : 0;
            }

            string cmd = args[0].ToLowerInvariant();
            if (cmd == "--version" || cmd == "-v") { Console.WriteLine("内存小憩（MemGuard）v" + Version); return 0; }
            if (cmd == "--check-update")
            {
                return RunUpdateCheck();
            }

            if (cmd == "--selftest")
            {
                string temp = null;
                if (string.IsNullOrEmpty(dataDir))
                {
                    temp = Path.Combine(Path.GetTempPath(), "MemGuardSelfTestCli-" + Guid.NewGuid().ToString("N"));
                    dataDir = temp;
                }
                AppPaths.Initialize(dataDir);
                SelfTestReport report = SelfTest.Run();
                try
                {
                    Console.WriteLine("== 内存小憩 自测（不修改真实系统设置、不整理真实进程）==");
                    foreach (string line in report.Lines) Console.WriteLine(line);
                    Console.WriteLine();
                    Console.WriteLine(string.Format("结果：通过 {0} 项，失败 {1} 项", report.Passed, report.Failed));
                }
                finally
                {
                    if (temp != null) { try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch { } }
                }
                return report.Success ? 0 : 1;
            }

            AppPaths.Initialize(dataDir);

            if (cmd == "--startup-status")
            {
                bool installed = SystemIntegration.IsStartupInstalled();
                Console.WriteLine("管理员权限：" + (SystemIntegration.IsElevated ? "是" : "否（受限模式）"));
                Console.WriteLine("开机自启：" + (installed ? "已设置" : "未设置"));
                Console.WriteLine("计划任务名：" + SystemIntegration.StartupTaskName);
                Console.WriteLine("启动快捷方式路径：" + SystemIntegration.GetShortcutPath());
                return 0;
            }
            if (cmd == "--install-startup" || cmd == "--uninstall-startup")
            {
                StartupResult r;
                if (cmd == "--install-startup")
                {
                    string gui = Path.Combine(AppPaths.ExeDir, "MemGuard.exe");
                    if (!File.Exists(gui))
                    {
                        Console.Error.WriteLine("找不到界面程序 " + gui + "，无法安装开机自启");
                        return 1;
                    }
                    r = SystemIntegration.InstallStartup(gui);
                }
                else r = SystemIntegration.UninstallStartup();
                Console.WriteLine((r.Success ? "成功：" : "失败：") + r.Message);
                return r.Success ? 0 : 1;
            }

            if (cmd == "--show-vmem")
            {
                PrintVirtualMemory(VirtualMemoryManager.GetInfo(true));
                return 0;
            }
            if (cmd == "--jvm-status")
            {
                return PrintJvmStatus();
            }
            if (cmd == "--jvm-gc")
            {
                return RunJvmGc(args);
            }
            if (cmd == "--set-pagefile")
            {
                if (args.Count < 2) { Console.Error.WriteLine("用法：--set-pagefile auto | <大小> | <初始大小>:<最大大小> [--drive D:]"); Console.Error.WriteLine("  例：--set-pagefile 16GB --drive D:  或  --set-pagefile 8GB:16GB --drive D:"); return 2; }
                string spec = args[1];
                string driveArg = null;
                for (int i = 2; i < args.Count; i++) { if (args[i] == "--drive" && i + 1 < args.Count) driveArg = args[++i]; }
                if (string.Equals(spec, "auto", StringComparison.OrdinalIgnoreCase) || spec == "自动" || spec == "系统管理")
                {
                    if (!string.IsNullOrEmpty(driveArg)) { Console.Error.WriteLine("系统管理模式下盘符由 Windows 决定，不能同时指定 --drive"); return 2; }
                    VirtualMemoryApplyResult ra = VirtualMemoryManager.ApplySystemManaged();
                    Console.WriteLine((ra.Success ? "成功：" : "失败：") + ra.Message);
                    return ra.Success ? 0 : 1;
                }
                int initMB = 0, maxMB = 0;
                int colon = spec.IndexOf(':');
                bool parsed;
                if (colon > 0)
                {
                    parsed = TryParseSizeMB(spec.Substring(0, colon), out initMB);
                    if (parsed) parsed = TryParseSizeMB(spec.Substring(colon + 1), out maxMB);
                }
                else { parsed = TryParseSizeMB(spec, out initMB); maxMB = initMB; }
                if (!parsed) { Console.Error.WriteLine("虚拟内存大小无效：请输入 auto，或 1–64 GB（如 16GB、8GB:16GB、16384MB）"); return 2; }
                string drive = driveArg;
                if (string.IsNullOrEmpty(drive))
                {
                    VirtualMemoryInfo vi = VirtualMemoryManager.GetInfo(true);
                    drive = !string.IsNullOrEmpty(vi.DriveRoot) ? vi.DriveRoot : VirtualMemoryManager.GetSystemDriveRoot();
                }
                VirtualMemoryApplyResult r = VirtualMemoryManager.ApplyCustom(initMB, maxMB, drive);
                Console.WriteLine((r.Success ? "成功：" : "失败：") + r.Message);
                if (r.Success) Console.WriteLine(r.RebootRequired ? "提示：需要重启电脑后生效；本程序不会自动重启。" : "提示：无需重启（配置未变化或立即生效）。");
                return r.Success ? 0 : 1;
            }

            using (GuardEngine engine = new GuardEngine())
            {
                if (cmd == "--show-config")
                {
                    string text;
                    try { text = File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8); } catch (Exception ex) { text = "(读取失败：" + ex.Message + ")"; }
                    Console.WriteLine("数据目录：" + AppPaths.DataDir + (AppPaths.IsPortable ? "（便携）" : "（回退目录）"));
                    Console.WriteLine("配置文件：" + AppPaths.ConfigFile);
                    Console.WriteLine(text);
                    return 0;
                }
                if (cmd == "--status")
                {
                    PrintStatus(engine);
                    return 0;
                }
                if (cmd == "--dry-run")
                {
                    if (args.Count < 2) { Console.Error.WriteLine("用法：--dry-run <light|deep>"); return 2; }
                    CleanLevel level;
                    if (!TryParseLevel(args[1], out level)) { Console.Error.WriteLine("级别只能是 light 或 deep"); return 2; }
                    return DryRun(engine, level);
                }
                if (cmd == "--clean")
                {
                    if (args.Count < 2) { Console.Error.WriteLine("用法：--clean <light|deep> [--reason 文本]"); return 2; }
                    CleanLevel level;
                    if (!TryParseLevel(args[1], out level)) { Console.Error.WriteLine("级别只能是 light 或 deep"); return 2; }
                    string reason = null;
                    for (int i = 2; i < args.Count; i++)
                    {
                        if (args[i] == "--reason" && i + 1 < args.Count) reason = args[++i];
                    }
                    CleanResult result = engine.CleanNow(level, reason);
                    PrintCleanResult(result);
                    bool failed = (result.Summary != null && result.Summary.StartsWith("整理未完成")) || (result.Errors != null && result.Errors.Length > 0);
                    return failed ? 1 : 0;
                }
            }

            Console.Error.WriteLine("未知命令：" + args[0]);
            Console.Error.WriteLine("运行 MemGuardCli.exe --help 查看用法");
            return 2;
        }

        private static bool IsHelp(string arg)
        {
            string a = arg.ToLowerInvariant();
            return a == "--help" || a == "-h" || a == "/?" || a == "help";
        }

        private static bool TryParseLevel(string text, out CleanLevel level)
        {
            string s = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (s == "light" || s == "lite" || s == "轻量") { level = CleanLevel.Light; return true; }
            if (s == "deep" || s == "full" || s == "深度") { level = CleanLevel.Deep; return true; }
            level = CleanLevel.Light;
            return false;
        }

        private static bool TryParseSizeMB(string text, out int sizeMB)
        {
            sizeMB = 0;
            string s = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (s.Length == 0) return false;
            bool mb = false;
            if (s.EndsWith("gb", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 2);
            else if (s.EndsWith("g", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            else if (s.EndsWith("mb", StringComparison.Ordinal)) { s = s.Substring(0, s.Length - 2); mb = true; }
            else if (s.EndsWith("m", StringComparison.Ordinal)) { s = s.Substring(0, s.Length - 1); mb = true; }
            double value;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            double mbValue = mb ? value : value * 1024.0;
            if (mbValue < VirtualMemoryManager.MinCustomMB || mbValue > VirtualMemoryManager.MaxCustomMB) return false;
            if (Math.Abs(mbValue - Math.Round(mbValue)) > 0.01) return false;
            sizeMB = (int)Math.Round(mbValue);
            return true;
        }

        private static bool TryParsePageFileSize(string text, out int sizeMB)
        {
            sizeMB = 0;
            string s = (text ?? string.Empty).Trim().ToLowerInvariant();
            if (s == "auto" || s == "system" || s == "自动" || s == "系统管理") { sizeMB = 0; return true; }
            bool mb = false;
            if (s.EndsWith("gb", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 2);
            else if (s.EndsWith("g", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            else if (s.EndsWith("mb", StringComparison.Ordinal)) { s = s.Substring(0, s.Length - 2); mb = true; }
            else if (s.EndsWith("m", StringComparison.Ordinal)) { s = s.Substring(0, s.Length - 1); mb = true; }
            double value;
            if (!double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) return false;
            double mbValue = mb ? value : value * 1024.0;
            if (mbValue < VirtualMemoryManager.MinCustomMB || mbValue > VirtualMemoryManager.MaxCustomMB) return false;
            if (Math.Abs(mbValue - Math.Round(mbValue)) > 0.01) return false;
            sizeMB = (int)Math.Round(mbValue);
            return true;
        }

        private static string VmGB(int mb)
        {
            if (mb <= 0) return "0 GB";
            return (mb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB（" + mb.ToString(CultureInfo.InvariantCulture) + " MB）";
        }

        private static void PrintVirtualMemory(VirtualMemoryInfo info)
        {
            Console.WriteLine("== 虚拟内存（页面文件）==");
            if (!info.QueryOk)
            {
                Console.WriteLine("读取失败：" + info.Error);
                return;
            }
            Console.WriteLine("模式：" + info.ModeText);
            Console.WriteLine("路径：" + (string.IsNullOrEmpty(info.PageFilePath) ? "（无）" : info.PageFilePath));
            Console.WriteLine("初始 / 最大：" + VmGB(info.InitialMB) + " / " + VmGB(info.MaximumMB));
            Console.WriteLine("已分配：" + VmGB(info.AllocatedMB) + "；当前已用：" + VmGB(info.CurrentUsageMB) + "；峰值：" + VmGB(info.PeakUsageMB));
            if (info.DriveFreeBytes > 0) Console.WriteLine("所在盘剩余：" + (info.DriveFreeBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB");
            Console.WriteLine("摘要：" + info.CompactText);
            if (info.PageFileCount > 1)
            {
                Console.WriteLine("页面文件数量：" + info.PageFileCount + "（" + string.Join("、", info.PageFilePaths) + "）");
            }
            Console.WriteLine("可用磁盘（用于选择页面文件盘符）：");
            if (info.Drives != null)
            {
                for (int i = 0; i < info.Drives.Length; i++) Console.WriteLine("  " + info.Drives[i].DisplayText);
            }
            Console.WriteLine("预设（可选）：系统管理(auto)、4GB、8GB、12GB、16GB、24GB、32GB；也支持自定义：<初始GB>:<最大GB> --drive D:");
            if (!SystemIntegration.IsElevated) Console.WriteLine("提示：当前为受限模式（非管理员）；查看可用，写入设置需管理员权限。");
        }

        private static string JvmMb(long mb)
        {
            if (mb >= 1024) return (mb / 1024.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            return mb.ToString(CultureInfo.InvariantCulture) + " MB";
        }

        private static int PrintJvmStatus()
        {
            Console.WriteLine("JVM / Java 进程监测（只读；不会注入、不会自动 GC、不会改游戏）");
            List<ProcessEntry> procs = ProcessCatalog.Snapshot();
            long total = MemoryProbe.GetMemory().TotalBytes;
            JvmScanResult scan = JvmInspector.Scan(procs, total);
            if (scan.Processes.Count == 0)
            {
                Console.WriteLine("未检测到 Java 进程（java.exe / javaw.exe）。");
                Console.WriteLine("提示：启动 Minecraft/其他 Java 程序后再运行本命令；JVM Agent/jcmd 不是必须的，但没有它们只能做命令行参数审计。");
                return 0;
            }
            Console.WriteLine("共发现 " + scan.Processes.Count + " 个 Java 进程；物理内存 " + JvmMb(total / 1048576L));
            for (int i = 0; i < scan.Processes.Count; i++)
            {
                JvmProcessInfo j = scan.Processes[i];
                if (j == null) continue;
                Console.WriteLine();
                Console.WriteLine("● " + j.Name + "（PID " + j.Pid + "）" + (j.IsMinecraft ? " · Minecraft / 模组加载器" : " · Java 应用"));
                Console.WriteLine("  -Xmx：" + (j.XmxMB > 0 ? JvmMb(j.XmxMB) : "未指定（JVM 默认/自动）") + " ｜ -Xms：" + (j.XmsMB > 0 ? JvmMb(j.XmsMB) : "未指定") + " ｜ GC：" + (string.IsNullOrEmpty(j.GcName) ? "默认" : j.GcName));
                Console.WriteLine("  MemGuard Agent：" + (j.HasMemGuardAgent ? "已写入启动参数" : "未安装") + " ｜ jcmd：" + (string.IsNullOrEmpty(j.JcmdPath) ? "未找到" : j.JcmdPath));
                if (!j.HasStats && !string.IsNullOrEmpty(j.JcmdPath))
                {
                    bool got = JvmInspector.QueryTelemetry(j);
                    JvmInspector.Audit(j, total);
                    if (!got) Console.WriteLine("  （已找到 jcmd，但 GC.heap_info 查询失败：目标可能不支持/已退出/权限不足）");
                }
                if (j.HasStats)
                {
                    Console.WriteLine("  数据来源：" + (j.StatsSource == "agent" ? "MemGuard JVM Agent" : "jcmd GC.heap_info") + "（" + j.StatsUpdatedUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "）");
                    Console.WriteLine("  JVM 堆：已用 " + JvmMb(j.HeapUsedMB) + " / 已提交 " + JvmMb(j.HeapCommittedMB) + " / 最大 " + JvmMb(j.HeapMaxMB) + (j.HeapMaxMB > 0 ? "（" + (j.HeapUsedMB * 100.0 / j.HeapMaxMB).ToString("0.0", CultureInfo.InvariantCulture) + "%）" : ""));
                    if (j.ThreadCount > 0) Console.WriteLine("  JVM 线程：" + j.ThreadCount + "（峰值 " + j.PeakThreadCount + "）；GC 次数 " + j.GcCount + "，GC 累计 " + j.GcTimeMs + " ms" + (j.GcRequests > 0 ? "；已响应 GC 请求 " + j.GcRequests + " 次" : "") + (j.AutoGc > 0 ? "；Agent 自动 GC 阈值 " + j.AutoGc + "%" : ""));
                }
                else if (string.IsNullOrEmpty(j.JcmdPath))
                {
                    Console.WriteLine("  JVM 堆/线程遥测：不可用（未加载 MemGuard JVM Agent，且未找到 jcmd.exe）；仅显示命令行审计。");
                }
                for (int n = 0; n < j.Notes.Count; n++) Console.WriteLine("  ⚠ " + j.Notes[n]);
                if (!j.HasStats && !j.HasMemGuardAgent)
                {
                    string jar = Path.Combine(AppPaths.ExeDir, "tools", "jvm", "MemGuardJvmAgent.jar");
                    Console.WriteLine("  启用 JVM 堆/线程遥测（推荐，不需要 JDK）：在启动参数加 -javaagent:\"" + jar + "\"，重启该 Java 程序后再运行 --jvm-status。");
                    Console.WriteLine("  可选托管 GC：在其后加 =autoGc=88（堆用到 88% 时由 Agent 最多每 60 秒触发一次 GC；只清垃圾，不能清存活线程/真泄漏）。");
                }
            }
            Console.WriteLine();
            Console.WriteLine("说明：GC 只能回收垃圾对象；已提交堆未必立即归还，存活线程与仍被引用的对象不会被 GC 回收。真正泄漏需修复/更新 Mod 或软件，配合合理 -Xmx 并保存后重启；本工具不会自动杀进程或重启游戏。");
            return 0;
        }

        private static int RunJvmGc(List<string> args)
        {
            int? wantPid = null;
            if (args.Count >= 2)
            {
                int parsed;
                if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) || parsed <= 0)
                {
                    Console.Error.WriteLine("PID 无效：" + args[1]);
                    return 2;
                }
                wantPid = parsed;
            }
            List<ProcessEntry> procs = ProcessCatalog.Snapshot();
            long total = MemoryProbe.GetMemory().TotalBytes;
            JvmScanResult scan = JvmInspector.Scan(procs, total);
            if (scan.Processes.Count == 0)
            {
                Console.Error.WriteLine("未检测到 Java 进程（java.exe / javaw.exe），无法执行 JVM GC。");
                return 1;
            }
            JvmProcessInfo target = null;
            if (wantPid.HasValue)
            {
                for (int i = 0; i < scan.Processes.Count; i++) if (scan.Processes[i].Pid == wantPid.Value) { target = scan.Processes[i]; break; }
                if (target == null)
                {
                    Console.Error.WriteLine("未找到 PID " + wantPid.Value + " 的 Java 进程。当前 Java 进程：");
                    for (int i = 0; i < scan.Processes.Count; i++) Console.Error.WriteLine("  PID " + scan.Processes[i].Pid + "  " + scan.Processes[i].Name + (scan.Processes[i].IsMinecraft ? "  [Minecraft]" : ""));
                    return 2;
                }
            }
            else
            {
                for (int i = 0; i < scan.Processes.Count; i++) { if (scan.Processes[i].IsMinecraft) { target = scan.Processes[i]; break; } }
                if (target == null && scan.Processes.Count == 1) target = scan.Processes[0];
                if (target == null)
                {
                    Console.Error.WriteLine("发现多个 Java 进程，请用 --jvm-gc <PID> 指定目标：");
                    for (int i = 0; i < scan.Processes.Count; i++) Console.Error.WriteLine("  PID " + scan.Processes[i].Pid + "  " + scan.Processes[i].Name + (scan.Processes[i].IsMinecraft ? "  [Minecraft]" : ""));
                    return 2;
                }
            }
            Console.WriteLine("目标 JVM：" + target.Name + "（PID " + target.Pid + "）" + (target.IsMinecraft ? " · Minecraft / 模组加载器" : ""));
            JvmGcResult r = JvmInspector.TriggerGc(target);
            Console.WriteLine((r.Success ? "成功：" : "失败：") + r.Message);
            if (r.Success)
            {
                Console.WriteLine("提示：本次 GC 由你显式要求执行，MemGuard 不会自动/定时触发；若线程持续增长或 GC 后堆低点仍不断上涨，通常是真实泄漏，请修复/更新 Mod 或软件，保存后重启。");
            }
            return r.Success ? 0 : 1;
        }

        private static int RunUpdateCheck()
        {
            Console.WriteLine("内存小憩（MemGuard）v" + Version + " — 检测更新");
            Console.WriteLine("项目地址：" + UpdateChecker.ProjectUrl);
            Console.WriteLine("正在访问 GitHub Releases（API；失败回退 releases/latest，最多约 10 秒）…");
            UpdateCheckResult r = UpdateChecker.Check(Version);
            if (r == null || !r.Success)
            {
                Console.WriteLine("检测更新失败：" + ((r == null || string.IsNullOrEmpty(r.Error)) ? "未知错误" : r.Error));
                Console.WriteLine("请检查网络后重试，或手动打开项目地址查看 Releases。");
                return 1;
            }
            Console.WriteLine("当前版本：v" + r.CurrentVersion + " ｜ 最新版本：v" + r.LatestVersion + (string.IsNullOrEmpty(r.LatestTag) ? "" : "（" + r.LatestTag + "）"));
            if (r.HasUpdate)
            {
                Console.WriteLine();
                Console.WriteLine("发现新版本：v" + r.LatestVersion + "（当前 v" + r.CurrentVersion + "）");
                if (!string.IsNullOrEmpty(r.ReleaseSummary))
                {
                    Console.WriteLine("更新摘要：");
                    Console.WriteLine(r.ReleaseSummary);
                }
                if (r.IsInstaller)
                {
                    Console.WriteLine("安装包直链：" + (string.IsNullOrEmpty(r.DownloadUrl) ? r.ReleaseUrl : r.DownloadUrl));
                    if (!string.IsNullOrEmpty(r.DownloadSha256)) Console.WriteLine("安装包 SHA256：" + r.DownloadSha256);
                    Console.WriteLine("发布页：" + r.ReleaseUrl);
                    Console.WriteLine("运行安装包即可安装或升级；应用内点击「立即安装」会自动下载安装包并退出旧版完成升级。");
                    Console.WriteLine("安装器会沿用旧安装目录并保留 data；安装完成后安装包自动移入回收站。");
                }
                else
                {
                    Console.WriteLine("下载直链：" + (string.IsNullOrEmpty(r.DownloadUrl) ? r.ReleaseUrl : r.DownloadUrl));
                    Console.WriteLine("发布页：" + r.ReleaseUrl);
                    Console.WriteLine("此版本暂未提供安装包：请解压新版后替换程序文件；原 data 目录可保留（不要覆盖）。");
                }
                }
            else
            {
                Console.WriteLine("已是最新版本。");
            }
            Console.WriteLine("仅手动执行 --check-update 时联网；不发送设备信息/遥测。");
            return 0;
        }

        private static void PrintHelp()
        {
            Console.WriteLine("内存小憩（MemGuard）v" + Version + " — 命令行工具");
            Console.WriteLine();
            Console.WriteLine("用法：MemGuardCli.exe [--data-dir <目录>] <命令> [选项]");
            Console.WriteLine();
            Console.WriteLine("命令：");
            Console.WriteLine("  --status                     查看当前内存、模式、配置摘要");
            Console.WriteLine("  --clean light|deep [--reason 文本]");
            Console.WriteLine("                               立即执行一次轻量/深度整理（不启动自动守护）");
            Console.WriteLine("  --dry-run light|deep         演练：只列出会整理的进程，不修改内存");
            Console.WriteLine("  --show-config                显示配置文件内容与路径");
            Console.WriteLine("  --show-vmem                  查看虚拟内存（页面文件）配置与使用（只读）");
            Console.WriteLine("  --jvm-status                 查看所有 Java/JVM 进程：-Xmx/-Xms/GC 参数审计、堆/GC/线程遥测（只读；需 Agent 或 jcmd 才能读堆）");
            Console.WriteLine("  --jvm-gc [PID]               显式请求某个 JVM 执行一次 GC（不写 PID 时优先 Minecraft；需 jcmd 或 MemGuard JVM Agent）");
            Console.WriteLine("  --set-pagefile auto|大小|初始:最大 [--drive D:]  设置虚拟内存（如 auto、16GB、8GB:16GB --drive D:；需管理员，通常重启后生效）");
            Console.WriteLine("  --selftest                   运行内置自测（隔离临时目录，不整理真实进程）");
            Console.WriteLine("  --startup-status             查看开机自启状态");
            Console.WriteLine("  --install-startup            安装开机自启（需管理员获得完整模式；受限模式为当前用户启动项）");
            Console.WriteLine("  --uninstall-startup          取消开机自启");
            Console.WriteLine("  --check-update               检测 GitHub 最新版本（手动；仅访问 GitHub Releases，不上传个人数据）");
            Console.WriteLine("  --version                    显示版本");
            Console.WriteLine("  --help                       显示帮助");
            Console.WriteLine();
            Console.WriteLine("说明：");
            Console.WriteLine("  * 深度整理的系统级操作（待机列表/修改页/系统缓存）需要管理员权限；非管理员自动降级为仅整理进程工作集。");
            Console.WriteLine("  * 不会结束任何进程，不会读写游戏内存。游戏默认不参与整理。");
            Console.WriteLine("  * 项目地址：" + UpdateChecker.ProjectUrl + "（--check-update 仅在你手动执行时访问 GitHub Releases；API 失败会回退 releases/latest；其他功能不联网、不遥测）");
            Console.WriteLine("  * JVM：不会自动注入 Agent、不会自动 GC；--jvm-gc 只在你手动执行时触发。可选 Agent 需你在启动参数中添加 -javaagent。");
            Console.WriteLine("  * 数据默认保存在程序目录 data\\；可用 --data-dir 或环境变量 MEMGUARD_DATA_DIR 改变。");
            Console.WriteLine("  * 界面版双击会自动请求管理员权限；建议日常使用 MemGuard.exe。");
        }

        private static string PressureText(PressureLevel p)
        {
            switch (p) { case PressureLevel.Critical: return "紧张（临界）"; case PressureLevel.High: return "接近上限"; default: return "正常"; }
        }

        private static string CleanLevelText(CleanLevel l) { return l == CleanLevel.Deep ? "深度" : "轻量"; }

        private static string ModeText(GuardSnapshot s)
        {
            if (s.IsGameMode)
                return "游戏模式" + (string.IsNullOrEmpty(s.ActiveGameName) ? "（手动开启）" : "（检测到 " + s.ActiveGameName + "）");
            return "办公模式（未检测到游戏）";
        }

        private static void PrintStatus(GuardEngine engine)
        {
            GuardSnapshot s = engine.Snapshot;
            AppConfig c = engine.GetConfig();
            Console.WriteLine("内存小憩（MemGuard）v" + Version + " — 状态");
            Console.WriteLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            Console.WriteLine("管理员权限：" + (s.IsElevated ? "是（完整模式）" : "否（受限模式：仅整理用户进程工作集）"));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "物理内存：已用 {0} / 共 {1}（{2}%）｜可用 {3}",
                FormatGB(s.Memory.UsedBytes), FormatGB(s.Memory.TotalBytes), s.Memory.LoadPercent, FormatGB(s.Memory.AvailableBytes)));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "提交内存：{0} / {1}（{2}%）｜系统缓存 {3}",
                FormatGB(s.Memory.CommitUsedBytes), FormatGB(s.Memory.CommitLimitBytes), s.Memory.CommitPercent, FormatGB(s.Memory.SystemCacheBytes)));
            try { Console.WriteLine(VirtualMemoryManager.GetInfo().CompactText); } catch { }
            Console.WriteLine("当前模式：" + ModeText(s));
            Console.WriteLine("内存压力：" + PressureText(s.Pressure));
            Console.WriteLine("自动守护：" + (c.AutoGuard ? "开启" : "已暂停"));
            Console.WriteLine("触发策略：" + (c.TriggerMode == "interval" ? "固定周期" : "智能阈值") + "；办公周期 " + c.OfficeIntervalMinutes + " 分钟；游戏周期 " + c.GameIntervalMinutes + " 分钟");
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "阈值：办公 {0}% / 游戏 {1}% / 临界 {2}%；最低可用 {3} MB / 临界 {4} MB；冷却 {5} 秒",
                c.OfficeThresholdPercent, c.GameThresholdPercent, c.CriticalThresholdPercent, c.MinAvailableMB, c.CriticalMinAvailableMB, c.ThresholdCooldownSeconds));
            Console.WriteLine("游戏自动识别：" + (c.AutoDetectGames ? "开" : "关") + "；游戏预清理：" + (c.PreGameClean ? "开" : "关") + "；深度整理包含游戏进程：" + (c.AllowTrimGameProcesses ? "是" : "否"));
            Console.WriteLine("今日已整理：" + s.CleanCountToday + " 次，累计释放约 " + FormatMB(s.ReleasedTodayBytes) + " MB");
            Console.WriteLine("数据目录：" + AppPaths.DataDir + (AppPaths.IsPortable ? "（便携）" : "（回退目录）"));
            if (s.TopProcesses != null && s.TopProcesses.Length > 0)
            {
                Console.WriteLine("工作集占用前 5 的进程：");
                int n = Math.Min(5, s.TopProcesses.Length);
                for (int i = 0; i < n; i++)
                {
                    ProcessRow p = s.TopProcesses[i];
                    string tags = (p.IsGame ? "游戏 " : "") + (p.IsProtected ? "受保护 " : "") + (p.IsForeground ? "前台" : "");
                    Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-22} PID {1,-6} 工作集 {2,8}  私有 {3,8}  {4}",
                        p.Name, p.Id, FormatMB(p.WorkingSetBytes) + " MB", FormatMB(p.PrivateBytes) + " MB", tags.Trim()));
                }
            }
        }

        private static int DryRun(GuardEngine engine, CleanLevel level)
        {
            AppConfig cfg = engine.GetConfig();
            List<ProcessEntry> procs = ProcessCatalog.Snapshot();
            int fg = ProcessCatalog.GetForegroundProcessId();
            GameDetection det = ProcessCatalog.DetectGame(procs, cfg);
            bool detected = cfg.AutoDetectGames && det.Detected;
            bool gameMode = cfg.ManualGameMode || detected;
            int own = Process.GetCurrentProcess().Id;
            ProcessPlan plan = ProcessSelector.BuildPlan(procs, cfg, level, gameMode, fg, own);
            Console.WriteLine("演练（不会修改内存）：" + CleanLevelText(level) + "整理");
            Console.WriteLine("管理员权限：" + (SystemIntegration.IsElevated ? "是" : "否（受限模式：仅会整理进程，不会执行系统级操作）"));
            Console.WriteLine("当前模式：" + (gameMode ? "游戏模式" + (detected ? "（检测到 " + det.Name + "）" : "（手动开启）") : "办公模式"));
            Console.WriteLine("游戏进程整理：" + (cfg.AllowTrimGameProcesses && level == CleanLevel.Deep ? "允许（深度）" : "禁止（受保护）"));
            Console.WriteLine("前台进程 PID：" + fg + "；最小工作集：" + (level == CleanLevel.Light ? cfg.LightMinWorkingSetMB : cfg.DeepMinWorkingSetMB) + " MB");
            Console.WriteLine("将整理 " + plan.Targets.Count + " 个进程" + (gameMode ? "（游戏模式：跳过前台与 Shell）" : (level == CleanLevel.Deep ? "（深度办公：包含前台/Shell）" : "（轻量：跳过前台与 Shell）")) + "：");
            foreach (ProcessEntry p in plan.Targets)
            {
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "  {0,-24} PID {1,-6} 工作集 {2,8}  私有 {3,8}",
                    p.Name, p.Id, FormatMB(p.WorkingSetBytes) + " MB", FormatMB(p.PrivateBytes) + " MB"));
            }
            Console.WriteLine("跳过/未选：" + plan.Skipped + " 个进程（受保护、游戏、前台/Shell 规则或低于工作集阈值）");
            return 0;
        }

        private static void PrintCleanResult(CleanResult r)
        {
            Console.WriteLine("== 内存小憩 整理结果 ==");
            Console.WriteLine("结果：" + (r.Summary ?? "(无摘要)"));
            Console.WriteLine("级别：" + CleanLevelText(r.Level) + "；触发：" + r.Trigger + "；原因：" + r.Reason);
            Console.WriteLine("耗时：" + r.DurationMs + " ms；管理员权限：" + (r.Elevated ? "是" : "否（受限模式）"));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "物理内存：可用 {0} → {1}（变化 {2:+#;-#;0} MB）；占用 {3}% → {4}%",
                FormatGB(r.Before.AvailableBytes), FormatGB(r.After.AvailableBytes), r.AvailableDeltaBytes / 1048576L, r.Before.LoadPercent, r.After.LoadPercent));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "提交内存：{0} / {1}（{2}%）；系统缓存 {3} → {4}",
                FormatGB(r.After.CommitUsedBytes), FormatGB(r.After.CommitLimitBytes), r.After.CommitPercent, FormatGB(r.Before.SystemCacheBytes), FormatGB(r.After.SystemCacheBytes)));
            Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "进程：成功 {0}，失败 {1}，跳过 {2}；工作集减少约 {3} MB；释放（可用内存增量）{4} MB",
                r.ProcessesTrimmed, r.ProcessesFailed, r.ProcessesSkipped, r.WorkingSetReducedBytes / 1048576L, r.ReleasedBytes / 1048576L));
            Console.WriteLine("系统级：待机列表=" + StandbyText(r.StandbyPurged, r.Elevated, r.Level) + "，修改页列表=" + ModifiedText(r.ModifiedListFlushed, r.Elevated, r.Level) + "，系统缓存=" + CacheText(r.SystemCacheTrimmed, r.Elevated, r.Level));
            if (r.Errors != null && r.Errors.Length > 0)
            {
                Console.WriteLine("错误/限制（" + r.Errors.Length + "）：");
                foreach (string e in r.Errors) Console.WriteLine("  - " + e);
            }
            else
            {
                Console.WriteLine("错误：无");
            }
        }

        private static string StandbyText(bool done, bool elevated, CleanLevel level)
        {
            if (level != CleanLevel.Deep) return "未执行";
            if (!elevated) return "受限跳过";
            return done ? "完成" : "失败";
        }

        private static string ModifiedText(bool done, bool elevated, CleanLevel level)
        {
            if (done) return elevated ? "完成" : "完成（受限模式尽力尝试）";
            if (level != CleanLevel.Deep) return "未执行";
            return elevated ? "失败" : "受限未执行";
        }

        private static string CacheText(bool done, bool elevated, CleanLevel level)
        {
            if (level != CleanLevel.Deep) return "未执行";
            if (!elevated) return "受限跳过";
            return done ? "完成" : "失败";
        }

        private static string FormatGB(long bytes)
        {
            if (bytes < 0) bytes = 0;
            return (bytes / 1073741824.0).ToString("0.00", CultureInfo.InvariantCulture) + " GB";
        }

        private static string FormatMB(long bytes)
        {
            if (bytes < 0) bytes = 0;
            return (bytes / 1048576L).ToString(CultureInfo.InvariantCulture);
        }
    }
}
