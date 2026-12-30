using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace MemGuard.Core
{
    internal sealed class ProcessEntry
    {
        public int Id;
        public string Name;
        public long WorkingSetBytes;
        public long PrivateBytes;
        public int ThreadCount;
    }

    internal sealed class GameDetection
    {
        public bool Detected;
        public string Name;
    }

    internal static class ProcessCatalog
    {
        public static List<ProcessEntry> Snapshot()
        {
            List<ProcessEntry> list = new List<ProcessEntry>();
            Process[] all = null;
            try { all = Process.GetProcesses(); }
            catch { return list; }
            if (all == null) return list;
            foreach (Process p in all)
            {
                try
                {
                    int id = p.Id;
                    string name = p.ProcessName;
                    if (string.IsNullOrEmpty(name)) continue;
                    long ws = 0;
                    long priv = 0;
                    int threads = 0;
                    try { ws = p.WorkingSet64; } catch { ws = 0; }
                    try { priv = p.PrivateMemorySize64; } catch { priv = 0; }
                    try { threads = p.Threads.Count; } catch { threads = 0; }
                    ProcessEntry e = new ProcessEntry();
                    e.Id = id;
                    e.Name = name;
                    e.WorkingSetBytes = ws < 0 ? 0 : ws;
                    e.PrivateBytes = priv < 0 ? 0 : priv;
                    e.ThreadCount = threads < 0 ? 0 : threads;
                    list.Add(e);
                }
                catch { }
                finally
                {
                    try { p.Dispose(); } catch { }
                }
            }
            return list;
        }

        public static int GetForegroundProcessId()
        {
            try
            {
                IntPtr hwnd = Native.GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return 0;
                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                return (int)pid;
            }
            catch { return 0; }
        }

        /// <summary>Auto-detection of configured game processes. Uses the lowest matching PID so the result is stable while multiple games run.</summary>
        public static GameDetection DetectGame(IList<ProcessEntry> processes, AppConfig cfg)
        {
            GameDetection result = new GameDetection();
            if (processes == null || cfg == null) return result;
            int bestPid = int.MaxValue;
            for (int i = 0; i < processes.Count; i++)
            {
                ProcessEntry p = processes[i];
                if (p == null || string.IsNullOrEmpty(p.Name)) continue;
                if (!ProcessPolicy.IsGameName(p.Name, cfg)) continue;
                if (p.Id < bestPid)
                {
                    bestPid = p.Id;
                    result.Detected = true;
                    result.Name = ProcessPolicy.NormalizeName(p.Name);
                }
            }
            return result;
        }
    }

    internal static class ProcessPolicy
    {
        // Never trimmed, even in Deep mode and even when "AllowTrimGameProcesses" is on.
        private static readonly HashSet<string> AlwaysProtected = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "system", "registry", "memory compression", "idle", "system idle process", "secure system",
            "smss", "csrss", "wininit", "winlogon", "services", "lsass", "lsaiso", "dwm", "fontdrvhost",
            "audiodg", "msmpeng", "nissrv", "securityhealthservice", "securityhealthsystray", "sgrmbroker",
            "wudfhost", "svchost", "spoolsv", "vmmem", "vmmemwsl", "memguard", "memguardcli",
            // GPU control & display services (AMD Radeon software)
            "radeonsoftware", "amdrsserv", "amdrssrc", "amdfendrsr", "amdexternalevents", "amdexternaleventsutility", "amdow", "amdsoftware", "amdmicrosoft",
            // Anti-cheat / game protection components (default excluded for safety)
            "easyanticheat", "easyanticheat_eos", "easyanticheat_service",
            "beservice", "beclient", "beclient_x64",
            "vgc", "vgtray", "riotclientservices",
            "sguard64", "sguardsvc64", "ace-base", "ace-guard client", "ace-guard",
            "startprotectionservice", "start_protected_game", "tpns", "anticheatexpert", "anticheatexpertservice", "eaaanticheat.gameservice", "eaanticheat.gameservice",
            // Extra anti-cheat aliases (BattlEye / Riot / Tencent / NetEase / ACE / nProtect / XignCode / PunkBuster / FACEIT / others)
            "easyanticheat_eos_setup", "beservice_x64", "battleyelauncher", "beclient_x86",
            "riotclientux", "riotclientuxrender", "riotclientcrashhandler",
            "tenprotect", "tencentprotect", "qqprotect", "qqprotectserver", "tprotect", "tensafe",
            "neacsafe", "neacsafe64", "neteaseanticheat",
            "ace-guardclient", "ace-guardservice", "ace-guardsvc", "acegamecenter",
            "gamemon.des", "gamemon64.des", "npggnt.des", "npggnt64.des", "gameguard", "nprotect",
            "xigncode", "xigncode3", "xigncodebrowser", "wellbia",
            "pnkbstra", "pnkbstrb", "pnkbstrk", "faceitclient", "faceit-ac", "eseadriver2", "ricochet",
            "denuvoanticheat", "hyperion",
            // Windows input / shell infrastructure / system services / security & update components
            "ctfmon", "textinputhost", "sihost", "taskhostw", "logonui", "userinit",
            // Nightreign modding helpers (Mod Engine / ME3 / Hajimi helpers; family matching also covers hajimi*/nightreign*)
            "modengine", "modengine2", "modengine3", "me3", "nightreignmodmanager", "nightreignmodloader",
            "dllhost", "wmiprvse", "gamebar", "gamebarftserver",
            "mssense", "senseir", "sensecncproxy", "mpdefendercoreservice",
            "trustedinstaller", "tiworker", "mousocoreworker", "usocoreworker",
            // Security software (China office PCs + common international suites)
            "hipsdaemon", "hipstray", "wsctrl",
            "360tray", "360sd", "360rp", "zhudongfangyu",
            "qqpctray", "qqpcrtp", "qqpcmgr", "mspcmanagerservice", "mspcmanager",
            "avp", "avpui", "ekrn", "egui", "bdagent",
            // Laptop vendor control / lighting / performance centers (tiny footprint; avoid breaking fan/performance modes)
            "armourycrate", "armourycrate.service", "armourycrate.usersessionhelper", "auraservice", "lightingservice",
            "asusoptimization", "myasus",
            "lenovovantageservice", "lenovovantage", "legionzone", "legionzone.service",
            "omencommandcenter", "omencommandcenter.service", "predatorsense", "predatorsense.service",
            "msicenter", "mysticlight", "lghub", "razercentral", "razer synapse", "icue", "steelseriesgg",
            // Game launcher main clients (web helpers are still trimmable)
            "steam", "epicgameslauncher", "battle.net", "origin", "eadesktop", "ubisoftconnect", "wegame", "galaxyclient"
        };

        private static readonly HashSet<string> ShellProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "startmenuexperiencehost", "searchhost", "searchapp", "searchui",
            "shellexperiencehost", "textinputhost", "applicationframehost", "lockapp",
            "widgetservice", "widgetboard"
        };

        public static string NormalizeName(string name)
        {
            if (name == null) return string.Empty;
            string s = name.Trim().ToLowerInvariant();
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4);
            return s;
        }

        // v1.4.0: live streaming / game-making / AI creation apps are never trimmed, to avoid dropped frames, model reloads or editor stalls.
        // Matching is conservative name/prefix based only (no content, prompt or memory access). If an app is missed, users can add it to 永不整理的进程名单.
        private static readonly string[] CreatorStreamPrefixes = new string[]
        {
            "obs", "livehime", "douyin", "huya", "douyu", "kuaishou", "kslive",
            "unity", "unrealeditor", "ue4editor", "ue5editor", "godot", "rpgmaker", "rpg maker", "renpy",
            "jianying", "capcut", "blender", "resolve", "adobe premiere", "premiere", "afterfx", "kdenlive"
        };

        private static readonly string[] AiToolPrefixes = new string[]
        {
            "chatgpt", "claude", "cursor", "windsurf", "copilot", "perplexity",
            "ollama", "lmstudio", "lm-studio", "lm studio", "llama", "gpt4all", "msty", "jan",
            "cherrystudio", "cherry-studio", "cherry studio", "chatbox", "anythingllm", "open-webui", "openwebui", "open webui", "sillytavern",
            "comfyui", "fooocus", "invokeai", "stable-diffusion", "stable diffusion", "sd-webui", "sd webui", "kohya", "vllm", "a1111",
            "text-generation-webui", "oobabooga", "koboldcpp", "llamafile", "nextchat", "lobechat", "chatall",
            "doubao", "kimi", "tongyi", "yuanbao", "yiyan", "zhipu", "chatglm", "xinghuo", "metaso", "ima", "qoder",
            "trae", "lingma", "codebuddy", "comate"
        };

        /// <summary>Common desktop AI clients and local-model tools. Name-based only; web AI services inside a browser cannot be singled out.</summary>
        public static bool IsAiToolApp(string name)
        {
            string n = NormalizeName(name);
            if (n.Length == 0) return false;
            for (int i = 0; i < AiToolPrefixes.Length; i++)
            {
                string prefix = AiToolPrefixes[i];
                // Short entries (jan/ima/msty/trae/vllm/kimi) match only the exact executable name, to avoid catching unrelated apps.
                if (prefix.Length <= 4)
                {
                    if (string.Equals(n, prefix, StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (n.Length >= prefix.Length && n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Conservative name-based match for common streaming / game-making / video-creation tools; never trimmed by MemGuard.</summary>
        public static bool IsCreatorOrStreamingApp(string name)
        {
            string n = NormalizeName(name);
            if (n.Length == 0) return false;
            for (int i = 0; i < CreatorStreamPrefixes.Length; i++)
            {
                string prefix = CreatorStreamPrefixes[i];
                if (n.Length >= prefix.Length && n.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool IsAlwaysProtected(string name, AppConfig cfg)
        {
            string n = NormalizeName(name);
            if (n.Length == 0) return true;
            if (AlwaysProtected.Contains(n)) return true;
            if (IsCreatorOrStreamingApp(n)) return true;
            if (IsAiToolApp(n)) return true;
            if (NightreignProfile.IsHajimi(n)) return true;
            if (cfg != null && cfg.ExtraExcluded != null)
            {
                for (int i = 0; i < cfg.ExtraExcluded.Length; i++)
                {
                    if (string.Equals(NormalizeName(cfg.ExtraExcluded[i]), n, StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        public static bool IsShellProcess(string name)
        {
            return ShellProcesses.Contains(NormalizeName(name));
        }

        public static bool IsGameName(string name, AppConfig cfg)
        {
            string n = NormalizeName(name);
            if (n.Length == 0) return false;
            // Built-in Nightreign family (nightreign*, *hajimi*) is always recognized/protected, even if the list is edited.
            if (NightreignProfile.IsFamily(n)) return true;
            if (cfg == null || cfg.GameProcesses == null) return false;
            for (int i = 0; i < cfg.GameProcesses.Length; i++)
            {
                if (string.Equals(NormalizeName(cfg.GameProcesses[i]), n, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool IsFocusApp(string name, AppConfig cfg)
        {
            if (cfg == null || cfg.FocusApps == null) return false;
            string n = NormalizeName(name);
            if (n.Length == 0) return false;
            for (int i = 0; i < cfg.FocusApps.Length; i++)
            {
                if (string.Equals(NormalizeName(cfg.FocusApps[i]), n, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        public static bool IsProtectedForDisplay(string name, AppConfig cfg, bool isGame)
        {
            if (IsAlwaysProtected(name, cfg)) return true;
            if (isGame && (cfg == null || !cfg.AllowTrimGameProcesses)) return true;
            return false;
        }
    }

    internal sealed class ProcessPlan
    {
        public List<ProcessEntry> Targets = new List<ProcessEntry>();
        public int Skipped;
    }

    /// <summary>Pure candidate selection, unit-testable without touching real processes.</summary>
    internal static class ProcessSelector
    {
        public static ProcessPlan BuildPlan(IList<ProcessEntry> processes, AppConfig cfg, CleanLevel level, bool gameMode, int foregroundPid, int ownPid)
        {
            ProcessPlan plan = new ProcessPlan();
            if (processes == null || cfg == null) return plan;
            long minBytes = (long)(level == CleanLevel.Light ? cfg.LightMinWorkingSetMB : cfg.DeepMinWorkingSetMB) * 1024L * 1024L;
            if (minBytes < 0) minBytes = 0;

            for (int i = 0; i < processes.Count; i++)
            {
                ProcessEntry p = processes[i];
                if (p == null || p.Id <= 0) continue;
                string name = ProcessPolicy.NormalizeName(p.Name);
                if (name.Length == 0) { plan.Skipped++; continue; }
                if (p.Id == ownPid) { plan.Skipped++; continue; }
                if (DynamicProtection.IsProtected(p.Id)) { plan.Skipped++; continue; }

                bool alwaysProtected = ProcessPolicy.IsAlwaysProtected(name, cfg);
                if (alwaysProtected) { plan.Skipped++; continue; }

                bool isGame = ProcessPolicy.IsGameName(name, cfg);
                if (isGame && (level == CleanLevel.Light || !cfg.AllowTrimGameProcesses))
                {
                    plan.Skipped++;
                    continue;
                }

                bool isForeground = p.Id == foregroundPid;
                if (isForeground)
                {
                    if (level == CleanLevel.Light)
                    {
                        plan.Skipped++;
                        continue;
                    }
                    // Deep while gaming: protect whatever is in front unless the user explicitly asked to trim game processes.
                    if (gameMode && !(isGame && cfg.AllowTrimGameProcesses))
                    {
                        plan.Skipped++;
                        continue;
                    }
                }

                if (ProcessPolicy.IsShellProcess(name) && (level == CleanLevel.Light || gameMode))
                {
                    plan.Skipped++;
                    continue;
                }

                long required = minBytes;
                if (level == CleanLevel.Light && ProcessPolicy.IsFocusApp(name, cfg))
                {
                    long focusMin = 50L * 1024L * 1024L;
                    if (required > focusMin) required = focusMin;
                }
                if (p.WorkingSetBytes < required)
                {
                    plan.Skipped++;
                    continue;
                }

                plan.Targets.Add(p);
            }

            plan.Targets.Sort(delegate(ProcessEntry a, ProcessEntry b)
            {
                int cmp = b.WorkingSetBytes.CompareTo(a.WorkingSetBytes);
                if (cmp != 0) return cmp;
                return a.Id.CompareTo(b.Id);
            });
            return plan;
        }
    }
}
