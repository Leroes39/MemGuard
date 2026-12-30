using System;
using System.Runtime.InteropServices;

namespace MemGuard.Core
{
    internal static class MemoryProbe
    {
        public static MemorySnapshot GetMemory()
        {
            MemorySnapshot s = new MemorySnapshot();
            try
            {
                Native.MEMORYSTATUSEX ms = new Native.MEMORYSTATUSEX();
                ms.dwLength = (uint)Marshal.SizeOf(typeof(Native.MEMORYSTATUSEX));
                bool gotStatus = Native.GlobalMemoryStatusEx(ref ms);
                if (gotStatus)
                {
                    s.TotalBytes = (long)ms.ullTotalPhys;
                    s.AvailableBytes = (long)ms.ullAvailPhys;
                    if (s.AvailableBytes < 0) s.AvailableBytes = 0;
                    if (s.AvailableBytes > s.TotalBytes) s.AvailableBytes = s.TotalBytes;
                    s.UsedBytes = s.TotalBytes - s.AvailableBytes;
                    s.LoadPercent = s.TotalBytes > 0 ? (int)Math.Round(s.UsedBytes * 100.0 / s.TotalBytes) : 0;
                    if (s.LoadPercent < 0) s.LoadPercent = 0;
                    if (s.LoadPercent > 100) s.LoadPercent = 100;
                }

                Native.PERFORMANCE_INFORMATION pi = new Native.PERFORMANCE_INFORMATION();
                pi.cb = (uint)Marshal.SizeOf(typeof(Native.PERFORMANCE_INFORMATION));
                bool gotPerf = Native.GetPerformanceInfo(ref pi, pi.cb);
                if (gotPerf)
                {
                    ulong page = pi.PageSize.ToUInt64();
                    if (page == 0) page = 4096;
                    s.CommitUsedBytes = (long)(pi.CommitTotal.ToUInt64() * page);
                    s.CommitLimitBytes = (long)(pi.CommitLimit.ToUInt64() * page);
                    s.SystemCacheBytes = (long)(pi.SystemCache.ToUInt64() * page);
                    if (s.CommitLimitBytes > 0)
                    {
                        s.CommitPercent = (int)Math.Round(s.CommitUsedBytes * 100.0 / s.CommitLimitBytes);
                        if (s.CommitPercent < 0) s.CommitPercent = 0;
                        if (s.CommitPercent > 100) s.CommitPercent = 100;
                    }
                    if (!gotStatus)
                    {
                        s.TotalBytes = (long)(pi.PhysicalTotal.ToUInt64() * page);
                        s.AvailableBytes = (long)(pi.PhysicalAvailable.ToUInt64() * page);
                        s.UsedBytes = s.TotalBytes - s.AvailableBytes;
                        s.LoadPercent = s.TotalBytes > 0 ? (int)Math.Round(s.UsedBytes * 100.0 / s.TotalBytes) : 0;
                    }
                }
            }
            catch
            {
                // Never let a probe failure crash the guard loop.
            }
            return s;
        }

        public static long GetTotalPhysicalBytes()
        {
            try { return GetMemory().TotalBytes; } catch { return 0; }
        }
    }
}
