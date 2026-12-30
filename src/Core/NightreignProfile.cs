using System;

namespace MemGuard.Core
{
    /// <summary>
    /// Built-in special profile for ELDEN RING NIGHTREIGN and its modded/Hajimi variants.
    /// Applies automatically when an auto-detected process name matches the Nightreign family
    /// (starts with "nightreign" or contains "hajimi"). No game memory is read or modified.
    /// </summary>
    internal static class NightreignProfile
    {
        public const int ThresholdReduction = 4;

        public static string Normalize(string name)
        {
            if (name == null) return string.Empty;
            string s = name.Trim().ToLowerInvariant();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s;
        }

        /// <summary>Hajimi-mod helper processes are never trimmed, even when the user enables "trim games in Deep".</summary>
        public static bool IsHajimi(string name)
        {
            string n = Normalize(name);
            return n.Length > 0 && n.IndexOf("hajimi", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool IsFamily(string name)
        {
            string n = Normalize(name);
            if (n.Length == 0) return false;
            if (n.StartsWith("nightreign", StringComparison.OrdinalIgnoreCase)) return true;
            if (n.IndexOf("hajimi", StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public static bool IsActive(string activeGameName)
        {
            return IsFamily(activeGameName);
        }

        /// <summary>Returns a policy-only config copy with a slightly lower in-game threshold; never mutates the base config.</summary>
        public static AppConfig PolicyConfig(AppConfig cfg, string activeGameName)
        {
            if (cfg == null) return null;
            if (!IsActive(activeGameName)) return cfg;
            AppConfig p = cfg.Clone();
            int t = p.GameThresholdPercent - ThresholdReduction;
            if (t < 50) t = 50;
            if (t > 95) t = 95;
            p.GameThresholdPercent = t;
            return p;
        }

        public static string Prefix(string reason)
        {
            string r = reason ?? string.Empty;
            if (r.StartsWith("黑夜君临专项", StringComparison.Ordinal)) return r;
            return "黑夜君临专项：" + r;
        }
    }
}
