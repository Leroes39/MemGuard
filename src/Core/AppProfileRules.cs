using System;

namespace MemGuard.Core
{
    /// <summary>Built-in special profiles for supported games. Mapping is name-based and does not touch game memory.</summary>
    internal static class AppProfileRules
    {
        public const int ApexThresholdReduction = 3;
        public const int MinecraftThresholdReduction = 3;

        public static string ProfileId(string activeGameName)
        {
            string n = NightreignProfile.Normalize(activeGameName);
            if (n.Length == 0) return null;
            if (NightreignProfile.IsFamily(n)) return "nightreign";
            if (n.StartsWith("r5apex", StringComparison.OrdinalIgnoreCase)) return "apex";
            if (n.StartsWith("minecraft", StringComparison.OrdinalIgnoreCase)) return "minecraft";
            return null;
        }

        public static bool IsSpecial(string activeGameName)
        {
            return ProfileId(activeGameName) != null;
        }

        public static string DisplayName(string activeGameName)
        {
            string id = ProfileId(activeGameName);
            if (id == "nightreign") return "黑夜君临";
            if (id == "apex") return "Apex";
            if (id == "minecraft") return "我的世界";
            return null;
        }

        public static int ThresholdDelta(string activeGameName)
        {
            string id = ProfileId(activeGameName);
            if (id == "nightreign") return NightreignProfile.ThresholdReduction;
            if (id == "apex") return ApexThresholdReduction;
            if (id == "minecraft") return MinecraftThresholdReduction;
            return 0;
        }

        /// <summary>All special game profiles upgrade the pre-game cleanup to Deep.</summary>
        public static bool PregameDeep(string activeGameName)
        {
            return ProfileId(activeGameName) != null;
        }

        public static long WarnBytes(string activeGameName)
        {
            string id = ProfileId(activeGameName);
            if (id == "nightreign" || id == "apex") return 8L * 1024 * 1024 * 1024;
            if (id == "minecraft") return 6L * 1024 * 1024 * 1024;
            return 10L * 1024 * 1024 * 1024;
        }

        public static double WarnRatio(string activeGameName)
        {
            string id = ProfileId(activeGameName);
            if (id == "nightreign" || id == "apex") return 0.55;
            if (id == "minecraft") return 0.60;
            return 0.65;
        }

        public static AppConfig PolicyConfig(AppConfig cfg, string activeGameName)
        {
            if (cfg == null) return null;
            int delta = ThresholdDelta(activeGameName);
            AppConfig baseCfg = cfg;
            if (delta <= 0) return baseCfg;
            AppConfig p = baseCfg.Clone();
            int t = p.GameThresholdPercent - delta;
            if (t < 50) t = 50;
            if (t > 95) t = 95;
            p.GameThresholdPercent = t;
            return p;
        }

        public static string PrefixReason(string activeGameName, string reason)
        {
            string id = ProfileId(activeGameName);
            string r = reason ?? string.Empty;
            string prefix;
            if (id == "nightreign") prefix = "黑夜君临专项：";
            else if (id == "apex") prefix = "Apex 专项：";
            else if (id == "minecraft") prefix = "我的世界专项：";
            else return r;
            if (r.StartsWith(prefix, StringComparison.Ordinal)) return r;
            return prefix + r;
        }

        public static string BuildIntroLog(string activeGameName, AppConfig cfg, AppConfig policyCfg)
        {
            string id = ProfileId(activeGameName);
            if (id == "nightreign")
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "黑夜君临专项已启用（进程：{0}）：游戏阈值临时由 {1}% 下调至 {2}%；检测到游戏启动时先做一次深度预清理；游戏/EAC/GuardIT/模组辅助进程受保护；游戏自身占用提醒提前（≥4GB 且 ≥55% 或 ≥8GB）；不触碰游戏内存。",
                    activeGameName, cfg.GameThresholdPercent, policyCfg.GameThresholdPercent);
            }
            if (id == "apex")
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Apex 专项已启用（进程：{0}）：游戏阈值临时由 {1}% 下调至 {2}%；启动预清理强制为深度整理；Apex/EAC 及辅助进程受保护；游戏自身占用提醒提前（≥4GB 且 ≥55% 或 ≥8GB）；不触碰游戏内存。",
                    activeGameName, cfg.GameThresholdPercent, policyCfg.GameThresholdPercent);
            }
            if (id == "minecraft")
            {
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "我的世界专项已启用（进程：{0}）：游戏阈值临时由 {1}% 下调至 {2}%；启动预清理强制为深度整理；Java/基岩版游戏进程永不被整理；游戏自身占用提醒提前（≥4GB 且 ≥60% 或 ≥6GB）；不触碰游戏内存。",
                    activeGameName, cfg.GameThresholdPercent, policyCfg.GameThresholdPercent);
            }
            return null;
        }
    }
}
