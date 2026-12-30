using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace MemGuard.Core
{
    /// <summary>UAC, single-machine startup registration. Never throws; returns Chinese messages.</summary>
    public static class SystemIntegration
    {
        public const string StartupTaskName = "MemGuard_AutoStart";
        private const string ShortcutFileName = "MemGuard.lnk";
        private static readonly object StartupSync = new object();

        public static bool IsElevated
        {
            get
            {
                try
                {
                    using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
                    {
                        WindowsPrincipal principal = new WindowsPrincipal(identity);
                        return principal.IsInRole(WindowsBuiltInRole.Administrator);
                    }
                }
                catch { return false; }
            }
        }

        /// <summary>True (default) = request admin at startup if not elevated and no --no-elevate/--elevated flag.</summary>
        public static bool ReadRunAsAdminPreference()
        {
            try { return ConfigStore.PeekRunAsAdmin(); } catch { return true; }
        }

        /// <summary>Persist the admin-mode preference without needing a running engine (used when UAC is cancelled at boot).</summary>
        public static void RememberRunAsAdminChoice(bool enabled)
        {
            try
            {
                string notice;
                AppConfig cfg = ConfigStore.LoadOrCreate(out notice);
                cfg.RunAsAdmin = enabled;
                cfg.Normalize();
                ConfigStore.Save(cfg);
            }
            catch { }
        }

        public static bool IsStartupInstalled()
        {
            lock (StartupSync)
            {
                if (QueryTask()) return true;
                return File.Exists(GetShortcutPath());
            }
        }

        public static StartupResult InstallStartup(string exePath)
        {
            lock (StartupSync)
            {
                try
                {
                    if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
                        return Fail("找不到程序文件，无法设置开机自启：" + (exePath ?? "(空)"));
                    exePath = Path.GetFullPath(exePath);
                    bool wantAdmin = ReadRunAsAdminPreference();
                    bool elevatedNow = IsElevated;

                    if (elevatedNow && wantAdmin)
                    {
                        StartupResult task = InstallTask(exePath);
                        if (task.Success)
                        {
                            TryDeleteShortcut();
                            task.Message = "已创建开机自启计划任务（登录时自动以管理员权限启动，无需再点 UAC）";
                            return task;
                        }

                        string taskError = task.Message;
                        StartupResult shortcut = InstallShortcut(exePath);
                        if (shortcut.Success)
                        {
                            shortcut.Message = "计划任务创建失败（" + taskError + "），已改为当前用户启动文件夹快捷方式（受限模式启动，开机不会提权）";
                            return shortcut;
                        }
                        return Fail("安装开机自启失败：" + taskError + "；备用启动快捷方式也失败：" + shortcut.Message);
                    }

                    // Admin preference is off, or we are currently limited: never leave an elevated task pointing to a different mode.
                    if (elevatedNow && !wantAdmin)
                    {
                        try { if (QueryTask()) RunSchtasks("/Delete /TN \"" + StartupTaskName + "\" /F", 10000); } catch { }
                    }

                    StartupResult limited = InstallShortcut(exePath);
                    if (limited.Success)
                    {
                        if (elevatedNow && !wantAdmin)
                            limited.Message = "已切换为当前用户启动项（管理员模式已关闭：开机以普通权限运行，不弹 UAC；如想管理员自启，请先开启管理员模式并重新勾选）";
                        else
                            limited.Message = "已创建当前用户开机启动项（受限模式：仅能整理用户后台内存；如需系统级整理，请以管理员身份运行后重新勾选）";
                        return limited;
                    }
                    return limited;
                }
                catch (Exception ex)
                {
                    return Fail("安装开机自启失败：" + ex.Message);
                }
            }
        }

        public static StartupResult UninstallStartup()
        {
            lock (StartupSync)
            {
                bool taskExists = QueryTask();
                bool shortcutExists = File.Exists(GetShortcutPath());
                if (!taskExists && !shortcutExists)
                {
                    StartupResult none = new StartupResult();
                    none.Success = true;
                    none.Message = "当前未设置开机自启";
                    return none;
                }

                bool taskRemoved = true;
                if (taskExists)
                {
                    RunSchtasks("/Delete /TN \"" + StartupTaskName + "\" /F", 10000);
                    taskRemoved = !QueryTask();
                }
                bool shortcutRemoved = true;
                if (shortcutExists)
                {
                    TryDeleteShortcut();
                    shortcutRemoved = !File.Exists(GetShortcutPath());
                }

                if (taskRemoved && shortcutRemoved)
                {
                    StartupResult ok = new StartupResult();
                    ok.Success = true;
                    ok.Message = "已取消开机自启";
                    return ok;
                }
                if (!taskRemoved && !IsElevated)
                    return Fail("取消开机自启失败：计划任务需要管理员权限才能删除，请以管理员身份运行本程序后再试");
                return Fail("取消开机自启未完全成功，请检查计划任务（" + StartupTaskName + "）或启动文件夹");
            }
        }

        /// <summary>Starts an elevated copy. Returns Success=false when UAC is cancelled or cannot be shown.</summary>
        public static StartupResult LaunchElevated(string exePath, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = exePath;
                psi.Arguments = arguments ?? string.Empty;
                psi.UseShellExecute = true;
                psi.Verb = "runas";
                string dir = Path.GetDirectoryName(exePath);
                if (!string.IsNullOrEmpty(dir)) psi.WorkingDirectory = dir;
                Process p = Process.Start(psi);
                if (p != null) p.Dispose();
                StartupResult ok = new StartupResult();
                ok.Success = true;
                ok.Message = "已请求管理员权限";
                return ok;
            }
            catch (Win32Exception ex)
            {
                StartupResult r = new StartupResult();
                r.Success = false;
                r.Message = ex.NativeErrorCode == 1223 ? "已取消管理员授权" : "无法以管理员身份启动：" + ex.Message;
                return r;
            }
            catch (Exception ex)
            {
                StartupResult r = new StartupResult();
                r.Success = false;
                r.Message = "无法以管理员身份启动：" + ex.Message;
                return r;
            }
        }

        /// <summary>Visible for QA/self-tests so startup shortcuts can be isolated via MEMGUARD_STARTUP_DIR.</summary>
        public static string GetShortcutPath()
        {
            string dir = Environment.GetEnvironmentVariable("MEMGUARD_STARTUP_DIR");
            if (string.IsNullOrEmpty(dir))
            {
                try { dir = Environment.GetFolderPath(Environment.SpecialFolder.Startup); } catch { dir = null; }
            }
            if (string.IsNullOrEmpty(dir))
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                dir = Path.Combine(appData, "Microsoft", "Windows", "Start Menu", "Programs", "Startup");
            }
            return Path.Combine(dir, ShortcutFileName);
        }

        private static StartupResult InstallTask(string exePath)
        {
            string xmlPath = Path.Combine(Path.GetTempPath(), "MemGuard_task_" + Guid.NewGuid().ToString("N") + ".xml");
            try
            {
                string xml = BuildTaskXml(exePath);
                File.WriteAllText(xmlPath, xml, Encoding.Unicode);
                SchtasksResult r = RunSchtasks("/Create /TN \"" + StartupTaskName + "\" /XML \"" + xmlPath + "\" /F", 15000);
                if (r.ExitCode != 0)
                {
                    string detail = (r.Output ?? string.Empty).Trim();
                    if (detail.Length > 220) detail = detail.Substring(0, 220) + "...";
                    return Fail("schtasks 返回错误 " + r.ExitCode + (detail.Length > 0 ? "：" + detail : string.Empty));
                }
                if (!QueryTask()) return Fail("任务已提交但查询不到 " + StartupTaskName);
                StartupResult ok = new StartupResult();
                ok.Success = true;
                return ok;
            }
            catch (Exception ex)
            {
                return Fail(ex.Message);
            }
            finally
            {
                try { if (File.Exists(xmlPath)) File.Delete(xmlPath); } catch { }
            }
        }

        internal static string BuildTaskXml(string exePath)
        {
            string user = WindowsIdentity.GetCurrent().Name;
            try
            {
                SecurityIdentifier sid = WindowsIdentity.GetCurrent().User;
                if (sid != null && !string.IsNullOrEmpty(sid.Value)) user = sid.Value;
            }
            catch { }
            string workingDir = Path.GetDirectoryName(exePath) ?? string.Empty;
            StringBuilder sb = new StringBuilder();
            sb.Append("<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n");
            sb.Append("<Task version=\"1.2\" xmlns=\"http://schemas.microsoft.com/windows/2004/02/mit/task\">\r\n");
            sb.Append("  <RegistrationInfo>\r\n");
            sb.Append("    <Description>内存小憩（MemGuard）- 开机自动守护内存</Description>\r\n");
            sb.Append("  </RegistrationInfo>\r\n");
            sb.Append("  <Triggers>\r\n");
            sb.Append("    <LogonTrigger>\r\n");
            sb.Append("      <Enabled>true</Enabled>\r\n");
            sb.Append("      <UserId>").Append(XmlEscape(user)).Append("</UserId>\r\n");
            sb.Append("      <Delay>PT20S</Delay>\r\n");
            sb.Append("    </LogonTrigger>\r\n");
            sb.Append("  </Triggers>\r\n");
            sb.Append("  <Principals>\r\n");
            sb.Append("    <Principal id=\"Author\">\r\n");
            sb.Append("      <UserId>").Append(XmlEscape(user)).Append("</UserId>\r\n");
            sb.Append("      <LogonType>InteractiveToken</LogonType>\r\n");
            sb.Append("      <RunLevel>HighestAvailable</RunLevel>\r\n");
            sb.Append("    </Principal>\r\n");
            sb.Append("  </Principals>\r\n");
            sb.Append("  <Settings>\r\n");
            sb.Append("    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>\r\n");
            sb.Append("    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>\r\n");
            sb.Append("    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>\r\n");
            sb.Append("    <AllowHardTerminate>true</AllowHardTerminate>\r\n");
            sb.Append("    <StartWhenAvailable>false</StartWhenAvailable>\r\n");
            sb.Append("    <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>\r\n");
            sb.Append("    <IdleSettings><StopOnIdleEnd>false</StopOnIdleEnd><RestartOnIdle>false</RestartOnIdle></IdleSettings>\r\n");
            sb.Append("    <AllowStartOnDemand>true</AllowStartOnDemand>\r\n");
            sb.Append("    <Enabled>true</Enabled>\r\n");
            sb.Append("    <Hidden>false</Hidden>\r\n");
            sb.Append("    <RunOnlyIfIdle>false</RunOnlyIfIdle>\r\n");
            sb.Append("    <WakeToRun>false</WakeToRun>\r\n");
            sb.Append("    <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>\r\n");
            sb.Append("    <Priority>7</Priority>\r\n");
            sb.Append("  </Settings>\r\n");
            sb.Append("  <Actions Context=\"Author\">\r\n");
            sb.Append("    <Exec>\r\n");
            sb.Append("      <Command>").Append(XmlEscape(exePath)).Append("</Command>\r\n");
            sb.Append("      <Arguments>--minimized --elevated</Arguments>\r\n");
            sb.Append("      <WorkingDirectory>").Append(XmlEscape(workingDir)).Append("</WorkingDirectory>\r\n");
            sb.Append("    </Exec>\r\n");
            sb.Append("  </Actions>\r\n");
            sb.Append("</Task>\r\n");
            return sb.ToString();
        }

        private static StartupResult InstallShortcut(string exePath)
        {
            try
            {
                string lnkPath = GetShortcutPath();
                string dir = Path.GetDirectoryName(lnkPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return Fail("系统未提供 WScript.Shell，无法创建启动快捷方式");
                object shell = Activator.CreateInstance(shellType);
                object shortcut = null;
                try
                {
                    shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                    Type scType = shortcut.GetType();
                    scType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { exePath });
                    scType.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, new object[] { "--no-elevate --minimized" });
                    scType.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, shortcut, new object[] { 7 });
                    scType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(exePath) ?? string.Empty });
                    scType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { "内存小憩（受限模式开机启动）" });
                    scType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { exePath + ",0" });
                    scType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                }
                finally
                {
                    if (shortcut != null) { try { Marshal.FinalReleaseComObject(shortcut); } catch { } }
                    if (shell != null) { try { Marshal.FinalReleaseComObject(shell); } catch { } }
                }
                if (!File.Exists(lnkPath)) return Fail("快捷方式未生成：" + lnkPath);
                StartupResult ok = new StartupResult();
                ok.Success = true;
                ok.Message = "已创建当前用户开机启动快捷方式";
                return ok;
            }
            catch (Exception ex)
            {
                return Fail("创建启动快捷方式失败：" + ex.Message);
            }
        }

        private static void TryDeleteShortcut()
        {
            try
            {
                string path = GetShortcutPath();
                if (File.Exists(path)) File.Delete(path);
            }
            catch { }
        }

        private static bool QueryTask()
        {
            try
            {
                SchtasksResult r = RunSchtasks("/Query /TN \"" + StartupTaskName + "\"", 8000);
                return r.ExitCode == 0;
            }
            catch { return false; }
        }

        private sealed class SchtasksResult
        {
            public int ExitCode;
            public string Output;
        }

        private static SchtasksResult RunSchtasks(string arguments, int timeoutMs)
        {
            SchtasksResult result = new SchtasksResult();
            result.ExitCode = -1;
            result.Output = string.Empty;
            Process p = null;
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "schtasks.exe";
                psi.Arguments = arguments;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.StandardOutputEncoding = Encoding.Default;
                psi.StandardErrorEncoding = Encoding.Default;
                p = Process.Start(psi);
                if (p == null) return result;
                string stdout = p.StandardOutput.ReadToEnd();
                string stderr = p.StandardError.ReadToEnd();
                if (!p.WaitForExit(timeoutMs))
                {
                    try { p.Kill(); } catch { }
                    result.Output = "schtasks 超时";
                    return result;
                }
                p.WaitForExit();
                result.ExitCode = p.ExitCode;
                result.Output = ((stdout ?? string.Empty) + " " + (stderr ?? string.Empty)).Trim();
                return result;
            }
            catch (Exception ex)
            {
                result.Output = ex.Message;
                return result;
            }
            finally
            {
                if (p != null) { try { p.Dispose(); } catch { } }
            }
        }

        private static string XmlEscape(string value)
        {
            if (value == null) return string.Empty;
            return value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;").Replace("'", "&apos;");
        }

        private static StartupResult Fail(string message)
        {
            StartupResult r = new StartupResult();
            r.Success = false;
            r.Message = message;
            return r;
        }
    }
}
