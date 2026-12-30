using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace MemGuard.Core
{
    internal sealed class StatsData
    {
        public string Date;
        public long ReleasedBytes;
        public int CleanCount;
    }

    internal static class StatsStore
    {
        public static string TodayKey()
        {
            return DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        public static StatsData Load()
        {
            StatsData s = new StatsData();
            s.Date = TodayKey();
            s.ReleasedBytes = 0;
            s.CleanCount = 0;
            try
            {
                string path = AppPaths.StatsFile;
                if (!File.Exists(path)) return s;
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> obj = ser.DeserializeObject(File.ReadAllText(path, Encoding.UTF8)) as Dictionary<string, object>;
                if (obj == null) return s;
                object v;
                if (obj.TryGetValue("Date", out v) && v is string) s.Date = (string)v;
                long released = 0;
                if (obj.TryGetValue("ReleasedBytes", out v) && v != null)
                {
                    try { released = Convert.ToInt64(v, CultureInfo.InvariantCulture); } catch { released = 0; }
                }
                int count = 0;
                if (obj.TryGetValue("CleanCount", out v) && v != null)
                {
                    try { count = Convert.ToInt32(v, CultureInfo.InvariantCulture); } catch { count = 0; }
                }
                if (s.Date == TodayKey())
                {
                    s.ReleasedBytes = released > 0 ? released : 0;
                    s.CleanCount = count > 0 ? count : 0;
                }
                else
                {
                    s.Date = TodayKey();
                }
            }
            catch
            {
                s.Date = TodayKey();
                s.ReleasedBytes = 0;
                s.CleanCount = 0;
            }
            return s;
        }

        public static void Save(StatsData s)
        {
            try
            {
                if (s == null) return;
                string path = AppPaths.StatsFile;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = string.Format(CultureInfo.InvariantCulture,
                    "{{\r\n  \"Date\": \"{0}\",\r\n  \"ReleasedBytes\": {1},\r\n  \"CleanCount\": {2}\r\n}}\r\n",
                    s.Date ?? TodayKey(), s.ReleasedBytes, s.CleanCount);
                string tmp = path + ".tmp";
                File.WriteAllText(tmp, json, new UTF8Encoding(false));
                if (File.Exists(path))
                {
                    try { File.Replace(tmp, path, null); }
                    catch { File.Copy(tmp, path, true); File.Delete(tmp); }
                }
                else File.Move(tmp, path);
            }
            catch { }
        }
    }
}
