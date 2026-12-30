using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using MemGuard.Core;

namespace MemGuard.UI
{
    internal sealed class LaunchOptions
    {
        public bool NoElevate;
        public bool Minimized;
        public bool Elevated;
        public string DataDir;

        public static LaunchOptions Parse(string[] args)
        {
            LaunchOptions o = new LaunchOptions();
            if (args == null) return o;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i] ?? "";
                if (a == "--no-elevate") o.NoElevate = true;
                else if (a == "--minimized") o.Minimized = true;
                else if (a == "--elevated") o.Elevated = true;
                else if (a == "--data-dir")
                {
                    if (i + 1 < args.Length) { o.DataDir = args[++i]; }
                }
                else if (a.StartsWith("--data-dir=", StringComparison.Ordinal))
                {
                    o.DataDir = a.Substring("--data-dir=".Length);
                }
            }
            return o;
        }
    }

    internal static class UiLog
    {
        private static readonly object Sync = new object();

        public static void Error(string context, Exception ex)
        {
            try
            {
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + "] [ERROR] UI " + (context ?? "异常") + "：" + (ex != null ? ex.ToString() : "(unknown)");
                string path = null;
                try { path = AppPaths.LogFile; } catch (Exception) { }
                if (string.IsNullOrEmpty(path))
                {
                    try
                    {
                        string env = Environment.GetEnvironmentVariable("MEMGUARD_DATA_DIR");
                        if (!string.IsNullOrEmpty(env)) path = Path.Combine(env, "memguard.log");
                    }
                    catch (Exception) { }
                }
                if (string.IsNullOrEmpty(path))
                {
                    try { path = Path.Combine(Path.GetTempPath(), "MemGuard-ui-error.log"); } catch (Exception) { }
                }
                if (string.IsNullOrEmpty(path)) return;
                lock (Sync)
                {
                    try
                    {
                        string dir = Path.GetDirectoryName(path);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
                    }
                    catch (Exception)
                    {
                        try { File.AppendAllText(Path.Combine(Path.GetTempPath(), "MemGuard-ui-error.log"), line + Environment.NewLine, Encoding.UTF8); } catch (Exception) { }
                    }
                }
            }
            catch (Exception) { }
        }
    }

    internal sealed class MemGuardContext : ApplicationContext
    {
        // Keep the form rooted for the lifetime of the message loop; otherwise the GC may collect it
        // while hidden (the message loop only holds this context).
        private readonly MainForm _form;

        public MemGuardContext(MainForm form)
        {
            _form = form;
            form.FormClosed += delegate { try { ExitThread(); } catch (Exception) { } };
        }
    }

    internal static class Program
    {
        private const string MutexName = "Local\\MemGuard.SingleInstance.v1";
        private const string ShowEventName = "Local\\MemGuard.ShowWindow.v1";
        private static int _errorDialogOpen;

        [STAThread]
        private static int Main(string[] args)
        {
            LaunchOptions opts = LaunchOptions.Parse(args);
            try
            {
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            }
            catch (Exception) { }
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;

            try { Native.SetProcessDPIAware(); } catch (Exception) { }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            try { Application.AddMessageFilter(new WheelRouter()); } catch (Exception) { }

            // Data directory must be resolved before any engine/tray work so --data-dir acts as an isolation switch.
            try
            {
                AppPaths.Initialize(string.IsNullOrEmpty(opts.DataDir) ? null : opts.DataDir);
            }
            catch (Exception ex)
            {
                UiLog.Error("初始化数据目录失败", ex);
            }

            // 1) Single-instance check first: signal an already running instance and leave.
            if (SignalExistingInstance()) return 0;

            // 2) Elevation: try UAC relaunch unless --no-elevate / already --elevated. Failure or cancel => continue in limited mode (v1.1).
            bool elevated = false;
            try { elevated = SystemIntegration.IsElevated; } catch (Exception) { elevated = false; }
            // User preference (default true): when disabled, start directly in limited mode without prompting UAC.
            bool wantAdmin = true;
            try { wantAdmin = SystemIntegration.ReadRunAsAdminPreference(); } catch (Exception) { wantAdmin = true; }
            if (!elevated && !opts.NoElevate && !opts.Elevated && wantAdmin)
            {
                string childArgs = BuildElevatedArgs(args);
                StartupResult r = null;
                try { r = SystemIntegration.LaunchElevated(Application.ExecutablePath, childArgs); }
                catch (Exception ex)
                {
                    UiLog.Error("请求管理员权限失败", ex);
                    r = null;
                }
                if (r != null && r.Success) return 0;
                // Cancelled UAC or launch failure: remember the choice so the next launch goes straight to limited mode, then keep running limited.
                try { SystemIntegration.RememberRunAsAdminChoice(false); } catch (Exception) { }
                // keep running as limited mode; the UI shows the restricted-mode banner.
            }

            // 3) Acquire the single-instance mutex; when relaunched elevated, allow the old instance up to ~3s to exit.
            Mutex mutex = null;
            bool created = false;
            int attempts = opts.Elevated ? 40 : 1;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    Mutex m = new Mutex(true, MutexName, out created);
                    if (created) { mutex = m; break; }
                    m.Dispose();
                }
                catch (AbandonedMutexException)
                {
                    try { mutex = new Mutex(true, MutexName, out created); } catch (Exception) { }
                    if (mutex != null) { created = true; break; }
                }
                catch (Exception) { }
                if (i == 0 && SignalExistingInstance()) return 0;
                Thread.Sleep(200);
            }
            if (!created || mutex == null)
            {
                SignalExistingInstance();
                return 0;
            }

            EventWaitHandle showEvent = null;
            try { showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName); }
            catch (Exception ex) { UiLog.Error("创建唤出事件失败", ex); }

            GuardEngine engine = null;
            MainForm form = null;
            Thread wakeThread = null;
            bool themeInited = false;
            try
            {
                Animator.Init();
                Theme.Init();
                themeInited = true;
                try { engine = new GuardEngine(); }
                catch (Exception ex)
                {
                    UiLog.Error("创建引擎失败", ex);
                    MessageBox.Show("内存小憩无法启动引擎：\n" + ex.Message + "\n\n请检查数据目录权限后重试。", "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }

                // Apply the persisted colour theme before any window is created.
                try { Theme.Apply(engine.GetConfig().ThemeId); } catch (Exception ex) { UiLog.Error("应用主题失败", ex); }

                bool startHidden = opts.Minimized;
                if (!startHidden)
                {
                    try { startHidden = engine.GetConfig().StartMinimized; } catch (Exception) { startHidden = false; }
                }

                try
                {
                    form = new MainForm(engine, startHidden);
                }
                catch (Exception ex)
                {
                    UiLog.Error("创建主窗口失败", ex);
                    MessageBox.Show("内存小憩无法创建主界面：\n" + ex.Message, "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return 1;
                }

                try { engine.Start(); } catch (Exception ex) { UiLog.Error("启动引擎失败", ex); }

                // Make sure the handle exists before the wake-up thread posts messages to it.
                IntPtr handle = form.Handle;
                if (showEvent != null)
                {
                    EventWaitHandle ev = showEvent;
                    MainForm f = form;
                    wakeThread = new Thread(delegate()
                    {
                        while (true)
                        {
                            try
                            {
                                if (!ev.WaitOne()) break;
                            }
                            catch (Exception) { break; }
                            try
                            {
                                if (f.IsDisposed) break;
                                f.BeginInvoke(new MethodInvoker(delegate() { f.ShowFromTray(); }));
                            }
                            catch (Exception) { try { if (f.IsDisposed) break; } catch (Exception) { break; } }
                        }
                    });
                    wakeThread.IsBackground = true;
                    wakeThread.Name = "MemGuard.UI.Wake";
                    wakeThread.Start();
                }

                MemGuardContext ctx = new MemGuardContext(form);
                if (!startHidden)
                {
                    form.Show();
                }
                Application.Run(ctx);
                return 0;
            }
            catch (Exception ex)
            {
                UiLog.Error("主循环异常", ex);
                try { MessageBox.Show("内存小憩遇到意外错误：\n" + ex.Message, "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception) { }
                return 1;
            }
            finally
            {
                try { Animator.Dispose(); } catch (Exception) { }
                try { if (form != null) { form.Dispose(); } } catch (Exception) { }
                try { if (engine != null) { engine.Dispose(); } } catch (Exception) { }
                try { if (showEvent != null) { showEvent.Set(); showEvent.Close(); showEvent = null; } } catch (Exception) { }
                try { if (mutex != null) { try { mutex.ReleaseMutex(); } catch (Exception) { } mutex.Dispose(); } } catch (Exception) { }
                if (themeInited) { try { Theme.DisposeFonts(); } catch (Exception) { } }
            }
        }

        /// <summary>Returns true when an existing instance was signalled to show its window.</summary>
        private static bool SignalExistingInstance()
        {
            try
            {
                using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                {
                    ev.Set();
                    return true;
                }
            }
            catch (WaitHandleCannotBeOpenedException) { }
            catch (UnauthorizedAccessException) { return true; }
            catch (Exception) { }

            // The event may not have been created yet while another instance is still starting: wait briefly.
            bool mutexExists = false;
            try
            {
                using (Mutex m = Mutex.OpenExisting(MutexName)) { mutexExists = true; }
            }
            catch (WaitHandleCannotBeOpenedException) { mutexExists = false; }
            catch (UnauthorizedAccessException) { return true; }
            catch (Exception) { mutexExists = false; }
            if (!mutexExists) return false;
            for (int i = 0; i < 10; i++)
            {
                Thread.Sleep(120);
                try
                {
                    using (EventWaitHandle ev = EventWaitHandle.OpenExisting(ShowEventName))
                    {
                        ev.Set();
                        return true;
                    }
                }
                catch (WaitHandleCannotBeOpenedException) { }
                catch (Exception) { break; }
            }
            // A previous instance still owns the mutex; do not create a second main window.
            return true;
        }

        private static string QuoteArg(string a)
        {
            if (a == null) return "\"\"";
            if (a.Length == 0) return "\"\"";
            bool need = false;
            for (int i = 0; i < a.Length; i++)
            {
                char c = a[i];
                if (c == ' ' || c == '\t' || c == '"') { need = true; break; }
            }
            if (!need) return a;
            return "\"" + a.Replace("\"", "\\\"") + "\"";
        }

        /// <summary>Keep --minimized and --data-dir (quoted), drop --no-elevate, append --elevated.</summary>
        private static string BuildElevatedArgs(string[] args)
        {
            List<string> parts = new List<string>();
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i] ?? "";
                    if (a == "--no-elevate" || a == "--elevated") continue;
                    if (a == "--data-dir")
                    {
                        parts.Add(a);
                        if (i + 1 < args.Length) { parts.Add(QuoteArg(args[++i])); }
                        continue;
                    }
                    if (a.StartsWith("--data-dir=", StringComparison.Ordinal))
                    {
                        parts.Add("--data-dir");
                        parts.Add(QuoteArg(a.Substring("--data-dir=".Length)));
                        continue;
                    }
                    parts.Add(QuoteArg(a));
                }
            }
            parts.Add("--elevated");
            return string.Join(" ", parts.ToArray());
        }

        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            HandleUiException(e != null ? e.Exception : null, false);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Exception ex = e != null ? e.ExceptionObject as Exception : null;
            HandleUiException(ex, true);
        }

        private static void HandleUiException(Exception ex, bool fatal)
        {
            try { UiLog.Error(fatal ? "未处理的异常" : "界面线程异常", ex); } catch (Exception) { }
            if (Interlocked.Exchange(ref _errorDialogOpen, 1) == 1) return;
            try
            {
                string msg = ex != null ? ex.Message : "未知错误";
                if (msg.Length > 260) msg = msg.Substring(0, 260) + "…";
                string text = "内存小憩遇到意外错误，但已记录到运行日志，程序会尽量继续运行。\n\n" + msg + "\n\n如果问题反复出现，请重启内存小憩，并查看日志文件。";
                try
                {
                    MessageBox.Show(text, "内存小憩", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch (Exception) { }
            }
            finally
            {
                Interlocked.Exchange(ref _errorDialogOpen, 0);
            }
        }
    }
}
