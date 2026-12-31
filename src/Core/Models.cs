using System;
using System.Collections.Generic;
using System.Globalization;

namespace MemGuard.Core
{
    public enum CleanLevel { Light, Deep }
    public enum PressureLevel { Normal, High, Critical }
    public enum CleanTrigger { Manual, Threshold, Schedule, PreGame }

    public sealed class MemorySnapshot
    {
        public long TotalBytes;
        public long AvailableBytes;
        public long UsedBytes;
        public int LoadPercent;
        public long CommitUsedBytes;
        public long CommitLimitBytes;
        public int CommitPercent;
        public long SystemCacheBytes;
    }

    public sealed class ProcessRow
    {
        public string Name;
        public int Id;
        public long WorkingSetBytes;
        public long PrivateBytes;
        public bool IsGame;
        public bool IsProtected;
        public bool IsForeground;
    }

    public sealed class CleanResult
    {
        public CleanLevel Level;
        public CleanTrigger Trigger;
        public string Reason;
        public DateTime StartedAt;
        public DateTime FinishedAt;
        public MemorySnapshot Before;
        public MemorySnapshot After;
        public long AvailableDeltaBytes;
        public long ReleasedBytes;
        public int ProcessesTrimmed;
        public int ProcessesSkipped;
        public int ProcessesFailed;
        public long WorkingSetReducedBytes;
        public bool StandbyPurged;
        public bool ModifiedListFlushed;
        public bool SystemCacheTrimmed;
        public bool Elevated;
        public string[] Errors;
        public string Summary;
        public int DurationMs;
    }

    public sealed class GuardSnapshot
    {
        public DateTime Timestamp;
        public MemorySnapshot Memory;
        public PressureLevel Pressure;
        public bool AutoGuard;
        public bool IsElevated;
        public bool IsCleaning;
        public bool ManualGameMode;
        public bool GameDetected;
        public bool IsGameMode;
        public string ActiveGameName;
        public string JvmNotice;
        public ProcessRow[] TopProcesses;
        public DateTime? NextScheduledCheck;
        public CleanResult LastClean;
        public long ReleasedTodayBytes;
        public int CleanCountToday;
        public string TriggerMode;
        public DateTime StartedAt;
    }

    public sealed class AppConfig
    {
        public int Version = 1;
        public bool AutoGuard = true;
        public bool AutoDetectGames = true;
        public bool ManualGameMode = false;
        public string TriggerMode = "smart"; // smart | interval
        public bool SimpleMode = true; // beginner-friendly single-page UI; false = professional dashboard
        public bool RunAsAdmin = true; // default: request administrator rights at startup; false = launch in limited mode without UAC
        public string ThemeId = "dopamine"; // dopamine | peach | macaron | matcha | lemon | miku | glass
        public int OfficeIntervalMinutes = 10;
        public int GameIntervalMinutes = 5;
        public int OfficeThresholdPercent = 78;
        public int GameThresholdPercent = 84;
        public int CriticalThresholdPercent = 92;
        public int MinAvailableMB = 1800;
        public int CriticalMinAvailableMB = 800;
        public int ThresholdCooldownSeconds = 120;
        public bool PreGameClean = true;
        public bool TrimSystemCache = true;
        public bool AllowTrimGameProcesses = false;
        public bool StartMinimized = false;
        public bool AutoUpdateCheck = true; // default: automatically check for updates once when the main window opens (manual check always available)
        public int LightMinWorkingSetMB = 120;
        public int DeepMinWorkingSetMB = 50;
        public string[] GameProcesses = new string[] { "nightreign", "r5apex", "r5apex_dx12", "eldenring" };
        public string[] ExtraExcluded = new string[0];
        // Apps the user explicitly cares about (office leak-prone). They get scheduled Deep maintenance at the normal office interval even below the pressure threshold and a lower minimum working-set size (50 MB) for cleanup.
        public string[] FocusApps = new string[] { "wps", "wpp", "et", "wpspdf", "wpscloudsvr", "wpscenter", "wpsupdate", "wpsnotify", "wpscloud", "wpsmail", "acad", "acadlt", "acadstart", "acadltstart", "acwebbrowser" };

        public static readonly string[] ThemeIds = new string[] { "dopamine", "peach", "macaron", "matcha", "lemon", "miku", "glass" };

        public static bool IsKnownTheme(string id)
        {
            if (string.IsNullOrEmpty(id)) return false;
            for (int i = 0; i < ThemeIds.Length; i++)
            {
                if (string.Equals(ThemeIds[i], id, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static AppConfig CreateDefault()
        {
            AppConfig c = new AppConfig();
            c.Normalize();
            return c;
        }

        public AppConfig Clone()
        {
            AppConfig c = (AppConfig)MemberwiseClone();
            c.GameProcesses = GameProcesses == null ? new string[0] : (string[])GameProcesses.Clone();
            c.ExtraExcluded = ExtraExcluded == null ? new string[0] : (string[])ExtraExcluded.Clone();
            c.FocusApps = FocusApps == null ? new string[0] : (string[])FocusApps.Clone();
            return c;
        }

        public void Normalize()
        {
            if (Version < 1) Version = 1;
            if (TriggerMode != "smart" && TriggerMode != "interval") TriggerMode = "smart";
            ThemeId = string.IsNullOrEmpty(ThemeId) ? "dopamine" : ThemeId.Trim().ToLowerInvariant();
            if (!IsKnownTheme(ThemeId)) ThemeId = "dopamine";
            OfficeIntervalMinutes = Clamp(OfficeIntervalMinutes, 1, 180);
            GameIntervalMinutes = Clamp(GameIntervalMinutes, 1, 180);
            OfficeThresholdPercent = Clamp(OfficeThresholdPercent, 50, 95);
            GameThresholdPercent = Clamp(GameThresholdPercent, 50, 95);
            CriticalThresholdPercent = Clamp(CriticalThresholdPercent, 60, 99);
            int highestNormal = Math.Max(OfficeThresholdPercent, GameThresholdPercent);
            if (CriticalThresholdPercent <= highestNormal) CriticalThresholdPercent = Math.Min(99, highestNormal + 1);
            MinAvailableMB = Clamp(MinAvailableMB, 300, 8192);
            CriticalMinAvailableMB = Clamp(CriticalMinAvailableMB, 200, 4096);
            if (CriticalMinAvailableMB > MinAvailableMB) CriticalMinAvailableMB = MinAvailableMB;
            ThresholdCooldownSeconds = Clamp(ThresholdCooldownSeconds, 30, 900);
            LightMinWorkingSetMB = Clamp(LightMinWorkingSetMB, 40, 800);
            DeepMinWorkingSetMB = Clamp(DeepMinWorkingSetMB, 20, 400);
            if (DeepMinWorkingSetMB > LightMinWorkingSetMB) DeepMinWorkingSetMB = LightMinWorkingSetMB;
            GameProcesses = NormalizeNames(GameProcesses);
            ExtraExcluded = NormalizeNames(ExtraExcluded);
            FocusApps = NormalizeNames(FocusApps);
        }

        public static string[] NormalizeNames(string[] raw)
        {
            List<string> result = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (raw != null)
            {
                foreach (string item in raw)
                {
                    if (item == null) continue;
                    string[] parts = item.Split(new char[] { ',', ';', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    foreach (string part in parts)
                    {
                        string name = part.Trim().ToLowerInvariant();
                        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) name = name.Substring(0, name.Length - 4);
                        if (name.Length == 0) continue;
                        if (seen.Add(name)) result.Add(name);
                    }
                }
            }
            return result.ToArray();
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }

    public sealed class StartupResult
    {
        public bool Success;
        public string Message;
    }
}
