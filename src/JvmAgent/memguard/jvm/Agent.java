package memguard.jvm;

import java.lang.instrument.Instrumentation;
import java.lang.management.GarbageCollectorMXBean;
import java.lang.management.ManagementFactory;
import java.lang.management.MemoryUsage;
import java.lang.management.RuntimeMXBean;
import java.lang.management.ThreadMXBean;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.nio.file.StandardCopyOption;
import java.util.List;

/**
 * MemGuard JVM Agent (optional, opt-in).
 * Loaded by the user via -javaagent:MemGuardJvmAgent.jar[=autoGc=88][;intervalMs=2000][;dir=...]
 * Only reads standard JMX metrics and writes a small stats file to the user's temp directory.
 * It NEVER modifies game classes, never injects into other processes, and never kills the JVM.
 * GC is only triggered on: (a) an explicit request file written by MemGuard (user clicked/CLI --jvm-gc),
 * or (b) opt-in autoGc threshold configured by the user in the agent arguments.
 */
public final class Agent {
    private static volatile boolean started = false;

    public static void premain(String args, Instrumentation inst) { start(args); }
    public static void agentmain(String args, Instrumentation inst) { start(args); }

    private static synchronized void start(String args) {
        if (started) return;
        started = true;
        int autoGc = 0;
        long intervalMs = 2000L;
        String dir = System.getProperty("java.io.tmpdir", ".");
        if (args != null && args.length() > 0) {
            String[] parts = args.split("[;,|]");
            for (String part : parts) {
                String p = part.trim();
                if (p.length() == 0) continue;
                int eq = p.indexOf('=');
                String k = eq > 0 ? p.substring(0, eq).trim().toLowerCase() : p.toLowerCase();
                String v = eq > 0 ? p.substring(eq + 1).trim() : "";
                try {
                    if (k.equals("autogc") || k.equals("auto-gc")) autoGc = Integer.parseInt(v);
                    else if (k.equals("intervalms") || k.equals("interval")) intervalMs = Long.parseLong(v);
                    else if (k.equals("dir")) dir = v;
                } catch (Throwable ignored) { }
            }
        }
        if (autoGc < 0) autoGc = 0;
        if (autoGc > 99) autoGc = 99;
        if (intervalMs < 500L) intervalMs = 500L;
        if (intervalMs > 60000L) intervalMs = 60000L;
        final int fAutoGc = autoGc;
        final long fInterval = intervalMs;
        final String fDir = dir;
        try {
            Thread t = new Thread(new Runnable() { public void run() { loop(fAutoGc, fInterval, fDir); } }, "MemGuard-JVM-Agent");
            t.setDaemon(true);
            t.start();
            System.err.println("[MemGuardJvmAgent] started pid=" + pid() + " autoGc=" + fAutoGc + " intervalMs=" + fInterval + " dir=" + fDir);
        } catch (Throwable ignored) { }
    }

    private static String pid() {
        try { String n = ManagementFactory.getRuntimeMXBean().getName(); int i = n.indexOf('@'); return i > 0 ? n.substring(0, i) : n; }
        catch (Throwable t) { return "unknown"; }
    }

    private static void loop(int autoGc, long intervalMs, String dir) {
        String pid = pid().replaceAll("[^0-9A-Za-z_-]", "_");
        Path base = Paths.get(dir);
        Path stats = base.resolve("MemGuardJvmAgent-" + pid + ".stats");
        Path req = base.resolve("MemGuardJvmAgent-" + pid + ".gc");
        long gcRequests = 0, autoGcRuns = 0, lastGcAt = 0, lastAutoGcAt = 0;
        String lastNonce = "";
        long lastAutoGcCheck = 0;
        while (true) {
            try {
                long now = System.currentTimeMillis();
                // (a) Explicit GC request from MemGuard (user action only)
                try {
                    if (Files.exists(req)) {
                        String nonce = new String(Files.readAllBytes(req), StandardCharsets.UTF_8).trim();
                        if (nonce.length() > 0 && !nonce.equals(lastNonce)) {
                            lastNonce = nonce;
                            gcRequests++;
                            System.gc();
                            lastGcAt = System.currentTimeMillis();
                            try { Files.deleteIfExists(req); } catch (Throwable ignored) { }
                        }
                    }
                } catch (Throwable ignored) { }
                // (b) Opt-in threshold GC (only when user configured autoGc=..)
                if (autoGc > 0) {
                    try {
                        MemoryUsage h = ManagementFactory.getMemoryMXBean().getHeapMemoryUsage();
                        long max = h.getMax();
                        long used = h.getUsed();
                        if (max > 0 && used > 0 && now - lastAutoGcAt >= 60000L && now - lastAutoGcCheck >= 1000L) {
                            lastAutoGcCheck = now;
                            if (used * 100L >= max * (long) autoGc) {
                                System.gc();
                                autoGcRuns++;
                                lastAutoGcAt = System.currentTimeMillis();
                            }
                        }
                    } catch (Throwable ignored) { }
                }
                writeStats(stats, pid, autoGc, gcRequests, autoGcRuns, lastGcAt, lastAutoGcAt);
            } catch (Throwable ignored) { }
            try { Thread.sleep(intervalMs); } catch (InterruptedException ie) { return; } catch (Throwable ignored) { }
        }
    }

    private static void writeStats(Path stats, String pid, int autoGc, long gcRequests, long autoGcRuns, long lastGcAt, long lastAutoGcAt) {
        try {
            MemoryUsage h = ManagementFactory.getMemoryMXBean().getHeapMemoryUsage();
            RuntimeMXBean rt = ManagementFactory.getRuntimeMXBean();
            ThreadMXBean tb = ManagementFactory.getThreadMXBean();
            long gcCount = 0, gcTime = 0;
            List<GarbageCollectorMXBean> gcs = ManagementFactory.getGarbageCollectorMXBeans();
            for (GarbageCollectorMXBean gc : gcs) {
                try { long c = gc.getCollectionCount(); if (c > 0) gcCount += c; } catch (Throwable ignored) { }
                try { long tm = gc.getCollectionTime(); if (tm > 0) gcTime += tm; } catch (Throwable ignored) { }
            }
            StringBuilder sb = new StringBuilder(320);
            sb.append("agentVersion=1\n");
            sb.append("pid=").append(pid).append('\n');
            sb.append("updatedMs=").append(System.currentTimeMillis()).append('\n');
            sb.append("uptimeMs=").append(rt.getUptime()).append('\n');
            sb.append("heapUsed=").append(h.getUsed()).append('\n');
            sb.append("heapCommitted=").append(h.getCommitted()).append('\n');
            sb.append("heapMax=").append(h.getMax()).append('\n');
            sb.append("gcCount=").append(gcCount).append('\n');
            sb.append("gcTimeMs=").append(gcTime).append('\n');
            sb.append("threadCount=").append(tb.getThreadCount()).append('\n');
            sb.append("peakThreadCount=").append(tb.getPeakThreadCount()).append('\n');
            sb.append("daemonThreadCount=").append(tb.getDaemonThreadCount()).append('\n');
            sb.append("gcRequests=").append(gcRequests).append('\n');
            sb.append("autoGc=").append(autoGc).append('\n');
            sb.append("autoGcRuns=").append(autoGcRuns).append('\n');
            sb.append("lastGcAt=").append(lastGcAt).append('\n');
            sb.append("lastAutoGcAt=").append(lastAutoGcAt).append('\n');
            Path tmp = stats.resolveSibling(stats.getFileName().toString() + ".tmp");
            Files.write(tmp, sb.toString().getBytes(StandardCharsets.UTF_8));
            try { Files.move(tmp, stats, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE); }
            catch (Throwable atomicFailed) { Files.move(tmp, stats, StandardCopyOption.REPLACE_EXISTING); }
        } catch (Throwable ignored) { }
    }
}
