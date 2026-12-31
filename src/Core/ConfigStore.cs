using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MemGuard.Core
{
    internal static class ConfigStore
    {
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        /// <summary>Recommended defaults for the machine's physical RAM tier.</summary>
        public static AppConfig CreateDefaultsForMachine(long totalBytes)
        {
            AppConfig c = AppConfig.CreateDefault();
            double gb = totalBytes > 0 ? totalBytes / 1073741824.0 : 0;
            if (gb > 0 && gb < 11.0)
            {
                c.OfficeThresholdPercent = 72;
                c.GameThresholdPercent = 78;
                c.CriticalThresholdPercent = 88;
                c.MinAvailableMB = 1024;
                c.CriticalMinAvailableMB = 400;
            }
            else if (gb > 20.0)
            {
                c.OfficeThresholdPercent = 82;
                c.GameThresholdPercent = 86;
                c.CriticalThresholdPercent = 94;
                c.MinAvailableMB = 3072;
                c.CriticalMinAvailableMB = 1200;
            }
            c.Normalize();
            return c;
        }

        public static AppConfig LoadOrCreate(out string notice)
        {
            notice = null;
            AppConfig defaults = CreateDefaultsForMachine(MemoryProbe.GetTotalPhysicalBytes());
            string path = AppPaths.ConfigFile;
            try
            {
                if (!File.Exists(path))
                {
                    Save(defaults);
                    double gb = MemoryProbe.GetTotalPhysicalBytes() / 1073741824.0;
                    notice = string.Format(CultureInfo.InvariantCulture, "首次运行：已按本机内存 {0:0.0} GB 生成推荐默认配置", gb);
                    return defaults;
                }

                string text = File.ReadAllText(path, Encoding.UTF8);
                AppConfig parsed = Parse(text, defaults);
                if (parsed == null) throw new InvalidDataException("配置内容不是有效的 JSON 对象");
                parsed.Normalize();
                return parsed;
            }
            catch (Exception ex)
            {
                string backup = null;
                try
                {
                    if (File.Exists(path))
                    {
                        backup = path + ".bad-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                        File.Copy(path, backup, true);
                    }
                }
                catch { }
                try { Save(defaults); } catch { }
                notice = "配置文件损坏或无法读取，已恢复为推荐默认值" + (backup != null ? "；原文件备份为 " + Path.GetFileName(backup) : "") + "（" + ex.Message + "）";
                return defaults;
            }
        }

        public static void Save(AppConfig cfg)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            AppConfig copy = cfg.Clone();
            copy.Normalize();
            string path = AppPaths.ConfigFile;
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, WriteJson(copy), Utf8NoBom);
            try
            {
                if (File.Exists(path))
                {
                    try
                    {
                        File.Replace(tmp, path, null);
                        return;
                    }
                    catch
                    {
                        File.Copy(tmp, path, true);
                        File.Delete(tmp);
                        return;
                    }
                }
                File.Move(tmp, path);
            }
            catch
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                throw;
            }
        }

        public static AppConfig Parse(string text, AppConfig defaults)
        {
            if (defaults == null) defaults = CreateDefaultsForMachine(0);
            try
            {
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 1024 * 1024;
                Dictionary<string, object> obj = ser.DeserializeObject(text) as Dictionary<string, object>;
                if (obj == null) return null;
                AppConfig c = defaults.Clone();
                c.Version = GetInt(obj, "Version", c.Version);
                c.AutoGuard = GetBool(obj, "AutoGuard", c.AutoGuard);
                c.AutoDetectGames = GetBool(obj, "AutoDetectGames", c.AutoDetectGames);
                c.ManualGameMode = GetBool(obj, "ManualGameMode", c.ManualGameMode);
                c.TriggerMode = GetString(obj, "TriggerMode", c.TriggerMode);
                c.SimpleMode = GetBool(obj, "SimpleMode", c.SimpleMode);
                c.RunAsAdmin = GetBool(obj, "RunAsAdmin", c.RunAsAdmin);
                c.ThemeId = GetString(obj, "ThemeId", c.ThemeId);
                c.OfficeIntervalMinutes = GetInt(obj, "OfficeIntervalMinutes", c.OfficeIntervalMinutes);
                c.GameIntervalMinutes = GetInt(obj, "GameIntervalMinutes", c.GameIntervalMinutes);
                c.OfficeThresholdPercent = GetInt(obj, "OfficeThresholdPercent", c.OfficeThresholdPercent);
                c.GameThresholdPercent = GetInt(obj, "GameThresholdPercent", c.GameThresholdPercent);
                c.CriticalThresholdPercent = GetInt(obj, "CriticalThresholdPercent", c.CriticalThresholdPercent);
                c.MinAvailableMB = GetInt(obj, "MinAvailableMB", c.MinAvailableMB);
                c.CriticalMinAvailableMB = GetInt(obj, "CriticalMinAvailableMB", c.CriticalMinAvailableMB);
                c.ThresholdCooldownSeconds = GetInt(obj, "ThresholdCooldownSeconds", c.ThresholdCooldownSeconds);
                c.PreGameClean = GetBool(obj, "PreGameClean", c.PreGameClean);
                c.TrimSystemCache = GetBool(obj, "TrimSystemCache", c.TrimSystemCache);
                c.AllowTrimGameProcesses = GetBool(obj, "AllowTrimGameProcesses", c.AllowTrimGameProcesses);
                c.StartMinimized = GetBool(obj, "StartMinimized", c.StartMinimized);
                c.AutoUpdateCheck = GetBool(obj, "AutoUpdateCheck", c.AutoUpdateCheck);
                c.LightMinWorkingSetMB = GetInt(obj, "LightMinWorkingSetMB", c.LightMinWorkingSetMB);
                c.DeepMinWorkingSetMB = GetInt(obj, "DeepMinWorkingSetMB", c.DeepMinWorkingSetMB);
                c.GameProcesses = GetStringArray(obj, "GameProcesses", c.GameProcesses);
                c.ExtraExcluded = GetStringArray(obj, "ExtraExcluded", c.ExtraExcluded);
                c.FocusApps = GetStringArray(obj, "FocusApps", c.FocusApps);
                return c;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Lightweight read for the UI boot path before the engine exists. Missing/corrupt config defaults to true (admin).</summary>
        public static bool PeekRunAsAdmin()
        {
            try
            {
                if (!File.Exists(AppPaths.ConfigFile)) return true;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                ser.MaxJsonLength = 1024 * 1024;
                Dictionary<string, object> obj = ser.DeserializeObject(File.ReadAllText(AppPaths.ConfigFile, Encoding.UTF8)) as Dictionary<string, object>;
                if (obj == null) return true;
                object v;
                if (!obj.TryGetValue("RunAsAdmin", out v) || v == null) return true;
                if (v is bool) return (bool)v;
                bool b;
                if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b)) return b;
                return true;
            }
            catch { return true; }
        }

        private static bool GetBool(Dictionary<string, object> obj, string key, bool def)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b;
            if (bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b)) return b;
            return def;
        }

        private static int GetInt(Dictionary<string, object> obj, string key, int def)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return def;
            try
            {
                if (v is int) return (int)v;
                if (v is long) return checked((int)(long)v);
                if (v is double) return Convert.ToInt32((double)v, CultureInfo.InvariantCulture);
                if (v is decimal) return Convert.ToInt32((decimal)v, CultureInfo.InvariantCulture);
                int parsed;
                if (int.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) return parsed;
            }
            catch { }
            return def;
        }

        private static string GetString(Dictionary<string, object> obj, string key, string def)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return def;
            string s = v as string;
            return s == null ? def : s;
        }

        private static string[] GetStringArray(Dictionary<string, object> obj, string key, string[] def)
        {
            object v;
            if (!obj.TryGetValue(key, out v) || v == null) return (string[])def.Clone();
            string single = v as string;
            if (single != null)
            {
                List<string> one = new List<string>();
                one.Add(single);
                return one.ToArray();
            }
            IEnumerable seq = v as IEnumerable;
            if (seq == null) return (string[])def.Clone();
            List<string> list = new List<string>();
            foreach (object item in seq)
            {
                if (item == null) continue;
                string s = Convert.ToString(item, CultureInfo.InvariantCulture);
                if (!string.IsNullOrEmpty(s)) list.Add(s);
            }
            return list.ToArray();
        }

        private static string WriteJson(AppConfig c)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("{\r\n");
            AppendInt(sb, "Version", c.Version, true);
            AppendBool(sb, "AutoGuard", c.AutoGuard, true);
            AppendBool(sb, "AutoDetectGames", c.AutoDetectGames, true);
            AppendBool(sb, "ManualGameMode", c.ManualGameMode, true);
            AppendString(sb, "TriggerMode", c.TriggerMode, true);
            AppendBool(sb, "SimpleMode", c.SimpleMode, true);
            AppendBool(sb, "RunAsAdmin", c.RunAsAdmin, true);
            AppendString(sb, "ThemeId", c.ThemeId, true);
            AppendInt(sb, "OfficeIntervalMinutes", c.OfficeIntervalMinutes, true);
            AppendInt(sb, "GameIntervalMinutes", c.GameIntervalMinutes, true);
            AppendInt(sb, "OfficeThresholdPercent", c.OfficeThresholdPercent, true);
            AppendInt(sb, "GameThresholdPercent", c.GameThresholdPercent, true);
            AppendInt(sb, "CriticalThresholdPercent", c.CriticalThresholdPercent, true);
            AppendInt(sb, "MinAvailableMB", c.MinAvailableMB, true);
            AppendInt(sb, "CriticalMinAvailableMB", c.CriticalMinAvailableMB, true);
            AppendInt(sb, "ThresholdCooldownSeconds", c.ThresholdCooldownSeconds, true);
            AppendBool(sb, "PreGameClean", c.PreGameClean, true);
            AppendBool(sb, "TrimSystemCache", c.TrimSystemCache, true);
            AppendBool(sb, "AllowTrimGameProcesses", c.AllowTrimGameProcesses, true);
            AppendBool(sb, "StartMinimized", c.StartMinimized, true);
            AppendBool(sb, "AutoUpdateCheck", c.AutoUpdateCheck, true);
            AppendInt(sb, "LightMinWorkingSetMB", c.LightMinWorkingSetMB, true);
            AppendInt(sb, "DeepMinWorkingSetMB", c.DeepMinWorkingSetMB, true);
            AppendStringArray(sb, "GameProcesses", c.GameProcesses, true);
            AppendStringArray(sb, "ExtraExcluded", c.ExtraExcluded, true);
            AppendStringArray(sb, "FocusApps", c.FocusApps, false);
            sb.Append("}\r\n");
            return sb.ToString();
        }

        private static void AppendBool(StringBuilder sb, string key, bool value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value ? "true" : "false");
            sb.Append(comma ? ",\r\n" : "\r\n");
        }

        private static void AppendInt(StringBuilder sb, string key, int value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": ").Append(value.ToString(CultureInfo.InvariantCulture));
            sb.Append(comma ? ",\r\n" : "\r\n");
        }

        private static void AppendString(StringBuilder sb, string key, string value, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": \"").Append(Escape(value)).Append("\"");
            sb.Append(comma ? ",\r\n" : "\r\n");
        }

        private static void AppendStringArray(StringBuilder sb, string key, string[] values, bool comma)
        {
            sb.Append("  \"").Append(key).Append("\": [");
            if (values != null && values.Length > 0)
            {
                sb.Append("\r\n");
                for (int i = 0; i < values.Length; i++)
                {
                    sb.Append("    \"").Append(Escape(values[i])).Append("\"");
                    if (i < values.Length - 1) sb.Append(",");
                    sb.Append("\r\n");
                }
                sb.Append("  ");
            }
            sb.Append("]");
            sb.Append(comma ? ",\r\n" : "\r\n");
        }

        private static string Escape(string value)
        {
            if (value == null) return string.Empty;
            StringBuilder sb = new StringBuilder(value.Length + 8);
            for (int i = 0; i < value.Length; i++)
            {
                char ch = value[i];
                switch (ch)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (ch < 32) sb.Append("\\u").Append(((int)ch).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(ch);
                        break;
                }
            }
            return sb.ToString();
        }
    }
}
