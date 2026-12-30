using System;
using System.Globalization;
using Microsoft.Win32;

namespace MemGuard.Core
{
    internal static class OsInfo
    {
        public static string GetFriendly()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        string product = Convert.ToString(k.GetValue("ProductName"), CultureInfo.InvariantCulture);
                        string build = Convert.ToString(k.GetValue("CurrentBuildNumber"), CultureInfo.InvariantCulture);
                        string display = Convert.ToString(k.GetValue("DisplayVersion"), CultureInfo.InvariantCulture);
                        object ubrObj = k.GetValue("UBR");
                        int buildNum = 0;
                        int.TryParse(build, NumberStyles.Integer, CultureInfo.InvariantCulture, out buildNum);
                        if (buildNum >= 22000 && !string.IsNullOrEmpty(product))
                            product = product.Replace("Windows 10", "Windows 11");
                        if (string.IsNullOrEmpty(product)) product = "Windows";
                        string text = product;
                        if (!string.IsNullOrEmpty(display)) text += " " + display;
                        if (!string.IsNullOrEmpty(build))
                        {
                            text += " (build " + build;
                            if (ubrObj != null) text += "." + Convert.ToString(ubrObj, CultureInfo.InvariantCulture);
                            text += ")";
                        }
                        return text;
                    }
                }
            }
            catch { }
            try { return Environment.OSVersion.VersionString; } catch { return "Windows"; }
        }
    }
}
