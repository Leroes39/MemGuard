using System;
using System.IO;

namespace MemGuard.Core
{
    /// <summary>Resolves the portable data directory. Prefers &lt;exe&gt;\data, falls back to LocalAppData.</summary>
    public static class AppPaths
    {
        private static readonly object Sync = new object();
        private static bool _initialized;
        private static string _exeDir;
        private static string _dataDir;
        private static bool _portable;

        public static string ExeDir
        {
            get { Ensure(); return _exeDir; }
        }

        public static string DataDir
        {
            get { Ensure(); return _dataDir; }
        }

        public static bool IsPortable
        {
            get { Ensure(); return _portable; }
        }

        public static string ConfigFile { get { return Path.Combine(DataDir, "config.json"); } }
        public static string LogFile { get { return Path.Combine(DataDir, "memguard.log"); } }
        public static string StatsFile { get { return Path.Combine(DataDir, "stats.json"); } }

        /// <summary>Idempotent unless an explicit override is supplied. Env MEMGUARD_DATA_DIR is honored.</summary>
        public static void Initialize(string dataDirOverride = null)
        {
            lock (Sync)
            {
                if (_initialized && string.IsNullOrEmpty(dataDirOverride)) return;

                string exeDir;
                try { exeDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
                catch { exeDir = AppDomain.CurrentDomain.BaseDirectory; }

                // The CLI ships in <root>\tools\MemGuardCli.exe. Treat the folder above tools as the program root
                // (when it contains MemGuard.exe) so the default data folder stays <root>\data and startup helpers
                // still find the GUI exe. A standalone CLI copy elsewhere keeps its own folder as the root.
                try
                {
                    string leaf = Path.GetFileName(exeDir);
                    string parent = Path.GetDirectoryName(exeDir);
                    if (string.Equals(leaf, "tools", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrEmpty(parent)
                        && File.Exists(Path.Combine(parent, "MemGuard.exe")))
                    {
                        exeDir = parent.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    }
                }
                catch { }

                string chosen = null;
                bool portable = false;

                if (!string.IsNullOrEmpty(dataDirOverride))
                {
                    chosen = TryMakeWritable(Path.GetFullPath(dataDirOverride)) ? Path.GetFullPath(dataDirOverride) : null;
                }
                if (chosen == null)
                {
                    string envDir = Environment.GetEnvironmentVariable("MEMGUARD_DATA_DIR");
                    if (!string.IsNullOrEmpty(envDir))
                    {
                        try { envDir = Path.GetFullPath(envDir); } catch { envDir = null; }
                        if (!string.IsNullOrEmpty(envDir) && TryMakeWritable(envDir)) chosen = envDir;
                    }
                }
                if (chosen == null)
                {
                    string candidate = Path.Combine(exeDir, "data");
                    if (TryMakeWritable(candidate))
                    {
                        chosen = candidate;
                        portable = true;
                    }
                }
                if (chosen == null)
                {
                    string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    if (string.IsNullOrEmpty(local)) local = Path.GetTempPath();
                    string fallback = Path.Combine(local, "MemGuard", "data");
                    TryMakeWritable(fallback);
                    chosen = fallback;
                    portable = false;
                }

                try { _exeDir = exeDir; } catch { _exeDir = "."; }
                try { _dataDir = Path.GetFullPath(chosen); } catch { _dataDir = chosen; }
                _portable = portable && IsUnder(_dataDir, _exeDir);
                _initialized = true;
            }
        }

        private static void Ensure()
        {
            if (!_initialized) Initialize();
        }

        private static bool IsUnder(string child, string parent)
        {
            try
            {
                string c = Path.GetFullPath(child).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                string p = Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return c.StartsWith(p, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static bool TryMakeWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string probe = Path.Combine(dir, ".write-test-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch { return false; }
        }
    }
}
