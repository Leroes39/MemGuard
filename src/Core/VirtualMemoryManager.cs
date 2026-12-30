using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Management;

namespace MemGuard.Core
{
    /// <summary>One fixed drive available as a page-file location.</summary>
    public sealed class VirtualMemoryDrive
    {
        public string Root;          // e.g. "D:\\"
        public string Label;         // e.g. "D:"
        public string VolumeLabel;
        public long TotalBytes;
        public long FreeBytes;
        public bool IsSystemDrive;
        public bool HasPageFile;
        public int CurrentInitialMB;
        public int CurrentMaximumMB;
        public string DisplayText;   // e.g. "D: 剩余 115.2 / 156.0 GB · 当前页面文件"
    }

    /// <summary>Snapshot of the Windows page file / virtual-memory configuration (read-only query, no writes).</summary>
    public sealed class VirtualMemoryInfo
    {
        public bool QueryOk;
        public string Error;
        public bool AutomaticManaged;
        public string PageFilePath;
        public string DriveRoot;
        public int InitialMB;
        public int MaximumMB;
        public int AllocatedMB;
        public int CurrentUsageMB;
        public int PeakUsageMB;
        public long DriveFreeBytes;
        public string ModeText;
        public string CompactText;
        public string DetailText;
        public int PageFileCount;
        public string[] PageFilePaths;
        public VirtualMemoryDrive[] Drives;
    }

    public sealed class VirtualMemoryApplyResult
    {
        public bool Success;
        public bool RebootRequired;
        public string Message;
    }

    /// <summary>
    /// Read and update the Windows page file configuration through WMI (Win32_ComputerSystem / Win32_PageFileSetting).
    /// Writes require administrator rights, never reboot the machine, and normally take effect after a restart.
    /// Custom settings support initial/maximum sizes and a target drive letter; when moving drives, existing page-file
    /// settings on other drives are removed so the total commit limit does not silently double.
    /// </summary>
    public static class VirtualMemoryManager
    {
        public static readonly int[] PresetSizesMB = new int[] { 4096, 8192, 12288, 16384, 24576, 32768 };
        public const int MinCustomMB = 1024;
        public const int MaxCustomMB = 65536;
        private static readonly object CacheLock = new object();
        private static VirtualMemoryInfo _cached;
        private static DateTime _cachedAtUtc = DateTime.MinValue;

        public static VirtualMemoryInfo GetInfo(bool refresh = false)
        {
            lock (CacheLock)
            {
                if (!refresh && _cached != null && (DateTime.UtcNow - _cachedAtUtc).TotalSeconds < 3.0) return _cached;
            }
            VirtualMemoryInfo info = QueryInfo();
            lock (CacheLock)
            {
                _cached = info;
                _cachedAtUtc = DateTime.UtcNow;
            }
            return info;
        }

        private sealed class PageSetting
        {
            public string Name;
            public int InitialMB;
            public int MaximumMB;
        }

        private static VirtualMemoryInfo QueryInfo()
        {
            VirtualMemoryInfo info = new VirtualMemoryInfo();
            info.ModeText = "未知";
            info.Drives = new VirtualMemoryDrive[0];
            info.PageFilePaths = new string[0];
            try
            {
                bool auto = false;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT AutomaticManagedPagefile FROM Win32_ComputerSystem"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        using (o) { auto = ToBool(o["AutomaticManagedPagefile"]); break; }
                    }
                }
                info.AutomaticManaged = auto;

                List<PageSetting> settings = new List<PageSetting>();
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting"))
                    {
                        foreach (ManagementObject o in s.Get())
                        {
                            using (o)
                            {
                                PageSetting ps = new PageSetting();
                                ps.Name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? string.Empty;
                                ps.InitialMB = ToInt(o["InitialSize"]);
                                ps.MaximumMB = ToInt(o["MaximumSize"]);
                                if (ps.Name.Length > 0) settings.Add(ps);
                            }
                        }
                    }
                }
                catch { }

                List<string> usagePaths = new List<string>();
                int alloc = 0, used = 0, peak = 0;
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, AllocatedBaseSize, CurrentUsage, PeakUsage FROM Win32_PageFileUsage"))
                    {
                        foreach (ManagementObject o in s.Get())
                        {
                            using (o)
                            {
                                string p = Convert.ToString(o["Name"], CultureInfo.InvariantCulture);
                                if (!string.IsNullOrEmpty(p) && !usagePaths.Contains(p)) usagePaths.Add(p);
                                alloc += ToInt(o["AllocatedBaseSize"]);
                                used += ToInt(o["CurrentUsage"]);
                                peak += ToInt(o["PeakUsage"]);
                            }
                        }
                    }
                }
                catch { }

                if (alloc <= 0)
                {
                    try
                    {
                        MemorySnapshot m = MemoryProbe.GetMemory();
                        long diff = m.CommitLimitBytes - m.TotalBytes;
                        if (diff > 0) alloc = (int)(diff / 1048576L);
                    }
                    catch { }
                }

                string path = settings.Count > 0 ? settings[0].Name : (usagePaths.Count > 0 ? usagePaths[0] : string.Empty);
                info.PageFilePath = path;
                info.InitialMB = settings.Count > 0 ? settings[0].InitialMB : 0;
                info.MaximumMB = settings.Count > 0 ? settings[0].MaximumMB : 0;
                info.AllocatedMB = alloc;
                info.CurrentUsageMB = used;
                info.PeakUsageMB = peak;
                List<string> allPaths = new List<string>();
                for (int i = 0; i < settings.Count; i++) if (!string.IsNullOrEmpty(settings[i].Name) && !allPaths.Contains(settings[i].Name)) allPaths.Add(settings[i].Name);
                for (int i = 0; i < usagePaths.Count; i++) if (!allPaths.Contains(usagePaths[i])) allPaths.Add(usagePaths[i]);
                if (allPaths.Count == 0 && !string.IsNullOrEmpty(path)) allPaths.Add(path);
                info.PageFilePaths = allPaths.ToArray();
                info.PageFileCount = Math.Max(settings.Count, usagePaths.Count);
                try { info.DriveRoot = string.IsNullOrEmpty(info.PageFilePath) ? string.Empty : (Path.GetPathRoot(info.PageFilePath) ?? string.Empty); } catch { info.DriveRoot = string.Empty; }
                try
                {
                    if (!string.IsNullOrEmpty(info.DriveRoot)) info.DriveFreeBytes = new DriveInfo(info.DriveRoot).AvailableFreeSpace;
                }
                catch { info.DriveFreeBytes = 0; }

                info.Drives = BuildDrives(settings, allPaths);
                info.QueryOk = true;
                info.ModeText = auto ? "系统管理" : "自定义";
                info.CompactText = BuildCompact(info);
                info.DetailText = BuildDetail(info);
            }
            catch (Exception ex)
            {
                info.QueryOk = false;
                info.Error = ex.Message;
                info.CompactText = "虚拟内存：读取失败";
                info.DetailText = "读取虚拟内存信息失败：" + ex.Message;
                info.ModeText = "未知";
            }
            return info;
        }

        private static VirtualMemoryDrive[] BuildDrives(List<PageSetting> settings, List<string> allPaths)
        {
            List<VirtualMemoryDrive> list = new List<VirtualMemoryDrive>();
            string sysRoot = null;
            try { sysRoot = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows)); } catch { sysRoot = null; }
            if (string.IsNullOrEmpty(sysRoot)) sysRoot = "C:\\";
            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                for (int i = 0; i < drives.Length; i++)
                {
                    DriveInfo d = drives[i];
                    try
                    {
                        if (d.DriveType != DriveType.Fixed || !d.IsReady) continue;
                        VirtualMemoryDrive vd = new VirtualMemoryDrive();
                        vd.Root = d.Name;
                        vd.Label = d.Name.TrimEnd('\\');
                        vd.VolumeLabel = d.VolumeLabel ?? string.Empty;
                        vd.TotalBytes = d.TotalSize;
                        vd.FreeBytes = d.AvailableFreeSpace;
                        vd.IsSystemDrive = string.Equals(d.Name, sysRoot, StringComparison.OrdinalIgnoreCase);
                        for (int s = 0; s < settings.Count; s++)
                        {
                            if (SameDrive(settings[s].Name, vd.Root))
                            {
                                vd.HasPageFile = true;
                                if (vd.CurrentInitialMB == 0) { vd.CurrentInitialMB = settings[s].InitialMB; vd.CurrentMaximumMB = settings[s].MaximumMB; }
                            }
                        }
                        for (int p = 0; p < allPaths.Count; p++) if (SameDrive(allPaths[p], vd.Root)) vd.HasPageFile = true;
                        vd.DisplayText = vd.Label + "  剩余 " + (vd.FreeBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " / " + (vd.TotalBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB" + (vd.HasPageFile ? " · 当前页面文件" : string.Empty);
                        list.Add(vd);
                    }
                    catch { }
                }
            }
            catch { }
            list.Sort(delegate(VirtualMemoryDrive a, VirtualMemoryDrive b)
            {
                if (a.IsSystemDrive != b.IsSystemDrive) return a.IsSystemDrive ? -1 : 1;
                return string.CompareOrdinal(a.Label, b.Label);
            });
            return list.ToArray();
        }

        private static string BuildCompact(VirtualMemoryInfo i)
        {
            string drive = string.IsNullOrEmpty(i.DriveRoot) ? "" : i.DriveRoot.TrimEnd('\\');
            string usedGb = (i.CurrentUsageMB / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
            if (i.AutomaticManaged)
            {
                string allocGb = (i.AllocatedMB / 1024.0).ToString("0.0", CultureInfo.InvariantCulture);
                return "虚拟内存：" + (drive.Length > 0 ? drive + " " : "") + "系统管理 · 当前 " + allocGb + " GB（已用 " + usedGb + " GB）";
            }
            if (i.MaximumMB > 0)
            {
                string maxGb = (i.MaximumMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture);
                string range = i.InitialMB > 0 && i.InitialMB != i.MaximumMB
                    ? (i.InitialMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + "–" + maxGb + " GB"
                    : maxGb + " GB";
                return "虚拟内存：" + (drive.Length > 0 ? drive + " " : "") + range + " · 自定义（已用 " + usedGb + " GB）";
            }
            return "虚拟内存：" + (drive.Length > 0 ? drive + " " : "") + "未设置（已用 " + usedGb + " GB）";
        }

        private static string BuildDetail(VirtualMemoryInfo i)
        {
            string s = "模式：" + i.ModeText + "；路径：" + (string.IsNullOrEmpty(i.PageFilePath) ? "（无）" : i.PageFilePath);
            s += "；初始/最大：" + FormatMB(i.InitialMB) + " / " + FormatMB(i.MaximumMB);
            s += "；已分配：" + FormatMB(i.AllocatedMB) + "；当前已用：" + FormatMB(i.CurrentUsageMB) + "；峰值：" + FormatMB(i.PeakUsageMB);
            if (i.PageFileCount > 1) s += "；页面文件数量：" + i.PageFileCount + "（" + string.Join("、", i.PageFilePaths) + "）";
            if (i.DriveFreeBytes > 0) s += "；所在盘剩余：" + (i.DriveFreeBytes / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
            if (i.AutomaticManaged) s += "（系统管理时初始/最大由 Windows 决定，界面显示的初始/最大可能为 0）";
            return s;
        }

        private static string FormatMB(int mb)
        {
            if (mb <= 0) return "0 GB";
            return (mb / 1024.0).ToString("0.#", CultureInfo.InvariantCulture) + " GB（" + mb.ToString(CultureInfo.InvariantCulture) + " MB）";
        }

        private static int ToInt(object v)
        {
            try { return v == null ? 0 : Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch { return 0; }
        }

        private static bool ToBool(object v)
        {
            try { return v != null && Convert.ToBoolean(v, CultureInfo.InvariantCulture); }
            catch { return false; }
        }

        /// <summary>Convert "D", "D:", "D:/" or "D:\\" to "D:\\" and verify it is a ready fixed drive.</summary>
        public static bool TryNormalizeDriveRoot(string driveRoot, out string normalized, out string error)
        {
            normalized = null;
            error = null;
            string s = (driveRoot ?? string.Empty).Trim();
            if (s.Length == 0) { error = "未选择盘符"; return false; }
            if (s.Length == 1) s += ":";
            if (s.Length < 2 || s[1] != ':') { error = "盘符格式无效（示例：C: 或 D:\\）"; return false; }
            char letter = char.ToUpperInvariant(s[0]);
            if (letter < 'A' || letter > 'Z') { error = "盘符格式无效"; return false; }
            string root = letter + ":\\";
            try
            {
                DriveInfo di = new DriveInfo(root);
                if (di.DriveType != DriveType.Fixed) { error = "只能选择本地固定磁盘（" + root + " 不是固定磁盘）"; return false; }
                if (!di.IsReady) { error = "磁盘 " + root + " 未就绪"; return false; }
            }
            catch (Exception ex)
            {
                error = "无法访问磁盘 " + root + "：" + ex.Message;
                return false;
            }
            normalized = root;
            return true;
        }

        public static string GetSystemDriveRoot()
        {
            try
            {
                string root = Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                if (!string.IsNullOrEmpty(root)) return root;
            }
            catch { }
            string sd = Environment.GetEnvironmentVariable("SystemDrive");
            if (string.IsNullOrEmpty(sd)) sd = "C:";
            return sd.TrimEnd('\\') + "\\";
        }

        /// <summary>Switch back to Windows automatic page-file management. Requires administrator; does NOT reboot.</summary>
        public static VirtualMemoryApplyResult ApplySystemManaged()
        {
            VirtualMemoryApplyResult result = new VirtualMemoryApplyResult();
            try
            {
                if (!SystemIntegration.IsElevated)
                {
                    result.Message = "需要管理员权限：请在简洁页开启“管理员模式”（或右键以管理员身份运行）后再设置虚拟内存。";
                    return result;
                }
                VirtualMemoryInfo before = GetInfo(true);
                if (before.AutomaticManaged)
                {
                    result.Success = true;
                    result.RebootRequired = false;
                    result.Message = "当前已经是“系统管理”模式，无需重复设置。";
                    return result;
                }
                SetAutomaticManaged(true);
                InvalidateCache();
                result.Success = true;
                result.RebootRequired = true;
                result.Message = "已将虚拟内存改为“系统管理（推荐）”。Windows 将在重启后自行决定页面文件的盘符与大小并生效；本程序不会自动重启电脑。";
                return result;
            }
            catch (Exception ex)
            {
                result.Message = "设置虚拟内存失败：" + ex.Message + "（请确认以管理员身份运行、未被安全软件拦截；若刚手动改过页面文件，可能需重启后再试）";
                return result;
            }
        }

        /// <summary>
        /// Custom page-file configuration: initial and maximum size (MB) on a specific fixed drive.
        /// - values: 1024..65536 MB, initial &lt;= maximum.
        /// - target drive: "C:", "D:\\", etc. Existing page-file settings on other drives are removed so the commit limit
        ///   does not silently double. Requires administrator; does NOT reboot; normally takes effect after restart.
        /// </summary>
        public static VirtualMemoryApplyResult ApplyCustom(int initialMB, int maximumMB, string driveRoot)
        {
            VirtualMemoryApplyResult result = new VirtualMemoryApplyResult();
            result.Success = false;
            result.RebootRequired = false;
            try
            {
                if (initialMB < MinCustomMB || initialMB > MaxCustomMB || maximumMB < MinCustomMB || maximumMB > MaxCustomMB)
                {
                    result.Message = string.Format(CultureInfo.InvariantCulture, "虚拟内存大小超出支持范围（{0} MB–{1} MB，即 1–64 GB）", MinCustomMB, MaxCustomMB);
                    return result;
                }
                if (initialMB > maximumMB)
                {
                    result.Message = "初始大小不能大于最大大小。";
                    return result;
                }
                if (!SystemIntegration.IsElevated)
                {
                    result.Message = "需要管理员权限：请在简洁页开启“管理员模式”（或右键以管理员身份运行）后再设置虚拟内存。";
                    return result;
                }
                string root;
                string rootError;
                if (!TryNormalizeDriveRoot(driveRoot, out root, out rootError))
                {
                    result.Message = rootError;
                    return result;
                }

                string targetPath = root + "pagefile.sys";
                VirtualMemoryInfo before = GetInfo(true);
                long free = 0;
                try { free = new DriveInfo(root).AvailableFreeSpace; } catch { free = 0; }
                long needed = (long)maximumMB * 1024L * 1024L + 512L * 1024L * 1024L;
                if (free > 0 && free < needed)
                {
                    result.Message = string.Format(CultureInfo.InvariantCulture,
                        "磁盘 {0} 可用空间不足：最大 {1} GB 的页面文件建议至少预留 {2} GB 可用空间（当前剩余 {3} GB）。请清理磁盘、减小最大大小或换一个盘符。",
                        root.TrimEnd('\\'), (maximumMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture), (needed / 1073741824.0).ToString("0.#", CultureInfo.InvariantCulture), (free / 1073741824.0).ToString("0.0", CultureInfo.InvariantCulture));
                    return result;
                }

                List<PageSetting> existing = QueryPageFileSettings();
                bool singleSame = !before.AutomaticManaged && existing.Count == 1 && SameDrive(existing[0].Name, root)
                    && existing[0].InitialMB == initialMB && existing[0].MaximumMB == maximumMB;
                if (singleSame)
                {
                    result.Success = true;
                    result.RebootRequired = false;
                    result.Message = string.Format(CultureInfo.InvariantCulture, "当前虚拟内存已经是 {0}（初始 {1} GB / 最大 {2} GB），无需重复设置。", targetPath, (initialMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture), (maximumMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture));
                    return result;
                }

                if (before.AutomaticManaged) SetAutomaticManaged(false);
                UpsertPageFile(targetPath, initialMB, maximumMB);
                int removed = 0;
                List<string> failedRemovals = new List<string>();
                RemoveOtherPageFiles(root, out removed, out failedRemovals);
                InvalidateCache();

                result.Success = true;
                result.RebootRequired = true;
                string msg = string.Format(CultureInfo.InvariantCulture,
                    "已将虚拟内存设置到 {0}：初始 {1} GB / 最大 {2} GB（共 {3} MB）。", targetPath,
                    (initialMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture), (maximumMB / 1024.0).ToString("0.#", CultureInfo.InvariantCulture), maximumMB);
                if (removed > 0) msg += "已移除其他盘符上的 " + removed + " 个旧页面文件设置。";
                if (failedRemovals.Count > 0) msg += "注意：" + failedRemovals.Count + " 个旧盘设置未能移除（" + string.Join("、", failedRemovals.ToArray()) + "），可能仍保留多个页面文件；请重启后在“系统属性→高级→性能设置→高级→虚拟内存”中核对。";
                msg += "配置已写入；重启电脑后生效（当前已分配容量可能仍是旧值）；本程序不会自动重启电脑。";
                result.Message = msg;
                return result;
            }
            catch (Exception ex)
            {
                result.Success = false;
                result.RebootRequired = false;
                result.Message = "设置虚拟内存失败：" + ex.Message + "（请确认以管理员身份运行、未被安全软件拦截；若刚手动改过页面文件，可能需重启后再试）";
                return result;
            }
        }

        /// <summary>
        /// Backwards-compatible preset helper: 0 = system managed; N = fixed initial=maximum=N MB on the current page-file
        /// drive (or the system drive when none). New UI should prefer ApplyCustom / ApplySystemManaged.
        /// </summary>
        public static VirtualMemoryApplyResult ApplyPreset(int sizeMB)
        {
            if (sizeMB == 0) return ApplySystemManaged();
            try
            {
                VirtualMemoryInfo before = GetInfo(true);
                string root = null;
                if (!string.IsNullOrEmpty(before.DriveRoot)) root = before.DriveRoot;
                else if (!string.IsNullOrEmpty(before.PageFilePath)) { try { root = Path.GetPathRoot(before.PageFilePath); } catch { root = null; } }
                if (string.IsNullOrEmpty(root)) root = GetSystemDriveRoot();
                return ApplyCustom(sizeMB, sizeMB, root);
            }
            catch (Exception ex)
            {
                VirtualMemoryApplyResult r = new VirtualMemoryApplyResult();
                r.Message = "设置虚拟内存失败：" + ex.Message;
                return r;
            }
        }

        private static List<PageSetting> QueryPageFileSettings()
        {
            List<PageSetting> list = new List<PageSetting>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Name, InitialSize, MaximumSize FROM Win32_PageFileSetting"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        using (o)
                        {
                            PageSetting ps = new PageSetting();
                            ps.Name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? string.Empty;
                            ps.InitialMB = ToInt(o["InitialSize"]);
                            ps.MaximumMB = ToInt(o["MaximumSize"]);
                            if (ps.Name.Length > 0) list.Add(ps);
                        }
                    }
                }
            }
            catch { }
            return list;
        }

        private static void UpsertPageFile(string targetPath, int initialMB, int maximumMB)
        {
            ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PageFileSetting");
            ManagementObjectCollection col = searcher.Get();
            ManagementObject target = null;
            List<ManagementObject> duplicates = new List<ManagementObject>();
            try
            {
                foreach (ManagementObject o in col)
                {
                    string name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? string.Empty;
                    if (SameDrive(name, targetPath))
                    {
                        if (target == null) target = o;
                        else duplicates.Add(o);
                    }
                }
                if (target == null)
                {
                    ManagementClass cls = new ManagementClass("Win32_PageFileSetting");
                    target = cls.CreateInstance();
                    target["Name"] = targetPath;
                }
                target["InitialSize"] = (uint)initialMB;
                target["MaximumSize"] = (uint)maximumMB;
                target.Put();
                for (int i = 0; i < duplicates.Count; i++)
                {
                    try { duplicates[i].Delete(); } catch { }
                }
            }
            finally
            {
                if (target != null) { try { target.Dispose(); } catch { } }
                for (int i = 0; i < duplicates.Count; i++) { try { duplicates[i].Dispose(); } catch { } }
                try { col.Dispose(); } catch { }
                try { searcher.Dispose(); } catch { }
            }
        }

        private static void RemoveOtherPageFiles(string keepRoot, out int removed, out List<string> failedNames)
        {
            removed = 0;
            failedNames = new List<string>();
            ManagementObjectSearcher searcher = new ManagementObjectSearcher("SELECT * FROM Win32_PageFileSetting");
            ManagementObjectCollection col = searcher.Get();
            List<ManagementObject> others = new List<ManagementObject>();
            List<string> names = new List<string>();
            try
            {
                foreach (ManagementObject o in col)
                {
                    string name = Convert.ToString(o["Name"], CultureInfo.InvariantCulture) ?? string.Empty;
                    if (name.Length == 0) continue;
                    if (!SameDrive(name, keepRoot)) { others.Add(o); names.Add(name); }
                }
                for (int i = 0; i < others.Count; i++)
                {
                    try
                    {
                        others[i].Delete();
                        removed++;
                    }
                    catch
                    {
                        failedNames.Add(names[i]);
                    }
                }
            }
            finally
            {
                for (int i = 0; i < others.Count; i++) { try { others[i].Dispose(); } catch { } }
                try { col.Dispose(); } catch { }
                try { searcher.Dispose(); } catch { }
            }
        }

        private static bool SameDrive(string pathOrRoot, string rootOrPath)
        {
            try
            {
                string a = Path.GetPathRoot((pathOrRoot ?? string.Empty).Trim());
                string b = Path.GetPathRoot((rootOrPath ?? string.Empty).Trim());
                if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b))
                {
                    a = (pathOrRoot ?? string.Empty).Trim();
                    b = (rootOrPath ?? string.Empty).Trim();
                    if (a.Length >= 2 && a[1] == ':') a = a.Substring(0, 2);
                    if (b.Length >= 2 && b[1] == ':') b = b.Substring(0, 2);
                }
                a = a.TrimEnd('\\'); b = b.TrimEnd('\\');
                return a.Length > 0 && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        private static void SetAutomaticManaged(bool enabled)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT * FROM Win32_ComputerSystem"))
            {
                foreach (ManagementObject o in s.Get())
                {
                    using (o)
                    {
                        o["AutomaticManagedPagefile"] = enabled;
                        o.Put();
                        return;
                    }
                }
            }
            throw new InvalidOperationException("未找到 Win32_ComputerSystem 实例");
        }

        private static void InvalidateCache()
        {
            lock (CacheLock)
            {
                _cached = null;
                _cachedAtUtc = DateTime.MinValue;
            }
        }
    }
}
