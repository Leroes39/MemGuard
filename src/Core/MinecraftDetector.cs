using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Management;
using System.Threading;

namespace MemGuard.Core
{
    /// <summary>Thread-safe set of PIDs (Minecraft Java/Bedrock game processes) that must never be trimmed, even in Deep mode.</summary>
    internal static class DynamicProtection
    {
        private static readonly object Sync = new object();
        private static int[] _pids = new int[0];

        public static void Set(IList<int> pids)
        {
            if (pids == null || pids.Count == 0)
            {
                lock (Sync) { _pids = new int[0]; }
                return;
            }
            int[] arr = new int[pids.Count];
            pids.CopyTo(arr, 0);
            Array.Sort(arr);
            lock (Sync) { _pids = arr; }
        }

        public static bool IsProtected(int pid)
        {
            if (pid <= 0) return false;
            int[] arr = _pids;
            if (arr.Length == 0) return false;
            return Array.BinarySearch(arr, pid) >= 0;
        }
    }

    internal sealed class MinecraftDetection
    {
        public bool Detected;
        public List<int> ProtectedPids = new List<int>();
        public string ProcessName;
    }

    /// <summary>
    /// Detects Minecraft: native Bedrock (minecraft.windows / minecraft) by process name, and Java Edition by inspecting
    /// command lines of java/javaw processes for Minecraft/Forge/Fabric/Quilt markers (cached for 10s; read-only WMI).
    /// </summary>
    internal static class MinecraftDetector
    {
        private static readonly object CacheLock = new object();
        private static DateTime _cacheAtUtc = DateTime.MinValue;
        private static int[] _javaPids = new int[0];
        private static string[] _javaNames = new string[0];

        public static MinecraftDetection Detect(IList<ProcessEntry> procs)
        {
            MinecraftDetection result = new MinecraftDetection();
            if (procs == null || procs.Count == 0)
            {
                DynamicProtection.Set(null);
                return result;
            }

            bool hasJava = false;
            for (int i = 0; i < procs.Count; i++)
            {
                ProcessEntry p = procs[i];
                if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                string n = NightreignProfile.Normalize(p.Name);
                if (n == "minecraft.windows" || n == "minecraft")
                {
                    result.Detected = true;
                    if (!result.ProtectedPids.Contains(p.Id)) result.ProtectedPids.Add(p.Id);
                    if (result.ProcessName == null) result.ProcessName = n;
                }
                if (n == "javaw" || n == "java") hasJava = true;
            }

            if (hasJava)
            {
                int[] candidates = GetCachedMinecraftJavaPids();
                for (int i = 0; i < procs.Count; i++)
                {
                    ProcessEntry p = procs[i];
                    if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                    string n = NightreignProfile.Normalize(p.Name);
                    if (n != "javaw" && n != "java") continue;
                    if (Array.IndexOf(candidates, p.Id) < 0) continue;
                    result.Detected = true;
                    if (!result.ProtectedPids.Contains(p.Id)) result.ProtectedPids.Add(p.Id);
                    if (result.ProcessName == null) result.ProcessName = "minecraft";
                }
            }

            DynamicProtection.Set(result.ProtectedPids);
            return result;
        }

        private static int[] GetCachedMinecraftJavaPids()
        {
            lock (CacheLock)
            {
                if ((DateTime.UtcNow - _cacheAtUtc).TotalSeconds < 10.0) return _javaPids;
            }
            List<int> pids = new List<int>();
            try
            {
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name='javaw.exe' OR Name='java.exe'"))
                {
                    foreach (ManagementObject o in s.Get())
                    {
                        using (o)
                        {
                            string cmd = Convert.ToString(o["CommandLine"]) ?? string.Empty;
                            string lower = cmd.ToLowerInvariant();
                            bool minecraft = lower.Contains("minecraft") || lower.Contains("net.fabricmc") || lower.Contains("fabricmc")
                                || lower.Contains("minecraftforge") || lower.Contains("neoforge") || lower.Contains("quiltmc") || lower.Contains("mojang");
                            if (!minecraft) continue;
                            object pidObj = o["ProcessId"];
                            if (pidObj == null) continue;
                            int pid = 0;
                            try { pid = Convert.ToInt32(pidObj); } catch { pid = 0; }
                            if (pid > 0) pids.Add(pid);
                        }
                    }
                }
            }
            catch { }
            int[] arr = pids.ToArray();
            lock (CacheLock)
            {
                _javaPids = arr;
                _cacheAtUtc = DateTime.UtcNow;
            }
            return arr;
        }
    }
}
